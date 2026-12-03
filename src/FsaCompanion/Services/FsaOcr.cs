using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Text;
using System.Text.Json;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>One recognised word, in WINDOW pixels (the capture's 1x coordinates).</summary>
public sealed record FsaWord(string Text, int X, int Y, int W, int H, bool Red);

/// <summary>
/// Windows' own OCR engine (Windows.Media.Ocr) for the FSAirlines client's painted text. BA's target framework
/// has no WinRT projection, so the engine runs in ONE long-lived Windows PowerShell 5.1 process (present on every
/// Windows 10/11) fed image paths on stdin and answering one JSON line per image — about 0.3 s a page once warm,
/// instead of a process start per read. Measured on the client's pages 2026-11-27: labels exact; grey text (the
/// pilot panel's values) needs the contrast step <see cref="Prepare"/> does. Disposed with the service.
/// </summary>
public sealed class FsaOcr : IDisposable
{
    private const string Script = @"
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
[Console]::InputEncoding = [Text.UTF8Encoding]::new($false)
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null=[Windows.Media.Ocr.OcrEngine,Windows.Foundation,ContentType=WindowsRuntime]
$null=[Windows.Graphics.Imaging.BitmapDecoder,Windows.Graphics.Imaging,ContentType=WindowsRuntime]
$null=[Windows.Storage.StorageFile,Windows.Storage,ContentType=WindowsRuntime]
$null=[Windows.Globalization.Language,Windows.Globalization,ContentType=WindowsRuntime]
$asTask=([System.WindowsRuntimeSystemExtensions].GetMethods()|?{$_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'})[0]
function Await($op,[Type]$t){ $task=$asTask.MakeGenericMethod($t).Invoke($null,@($op)); $task.Wait(); $task.Result }
$eng=[Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage([Windows.Globalization.Language]::new('en-US'))
if(-not $eng){ foreach($l in [Windows.Media.Ocr.OcrEngine]::AvailableRecognizerLanguages){ if($l.LanguageTag -like 'en*'){ $eng=[Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage($l); if($eng){ break } } } }
if(-not $eng){ $eng=[Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages() }
$tag = if($eng){ $eng.RecognizerLanguage.LanguageTag } else { 'none' }
[Console]::Out.WriteLine('READY ' + $tag); [Console]::Out.Flush()
while($true){
  $path=[Console]::In.ReadLine()
  if($path -eq $null -or $path -eq 'QUIT'){ break }
  try{
    $file=Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync($path)) ([Windows.Storage.StorageFile])
    $stream=Await ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
    $dec=Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
    $bmp=Await ($dec.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
    $res=Await ($eng.RecognizeAsync($bmp)) ([Windows.Media.Ocr.OcrResult])
    $words=@(); foreach($l in $res.Lines){ foreach($w in $l.Words){ $r=$w.BoundingRect; $words+= @{t=$w.Text;x=[int]$r.X;y=[int]$r.Y;w=[int]$r.Width;h=[int]$r.Height} } }
    $stream.Dispose()
    [Console]::Out.WriteLine((ConvertTo-Json -Compress -Depth 5 -InputObject @{ok=$true;words=$words}))
  } catch { [Console]::Out.WriteLine((ConvertTo-Json -Compress -InputObject @{ok=$false;error=$_.Exception.Message})) }
  [Console]::Out.Flush()
}
";

    public enum OcrProblem { None, NoLanguage, NotEnglish, HelperFailed }

    /// <summary>What is wrong with Windows text recognition, once the helper has tried to start.</summary>
    public OcrProblem Problem { get; private set; }

    /// <summary>The recognizer language in use ("en-US"), or "none".</summary>
    public string Language { get; private set; } = "";

    /// <summary>What to tell the pilot when the client cannot be read, naming the exact fix.</summary>
    public static string Explain(OcrProblem problem) => problem switch
    {
        OcrProblem.NoLanguage or OcrProblem.NotEnglish =>
            "Windows English text recognition is not installed, so FSA Companion cannot read the FS Airlines client. " +
            "To install it, open Windows Settings, Time and language, Language and region, and add English (United States). " +
            "Or run this command in PowerShell opened as administrator: Add-WindowsCapability -Online -Name Language.OCR~~~en-US~0.0.1.0",
        OcrProblem.HelperFailed =>
            "Windows text recognition could not be started, so FSA Companion cannot read the FS Airlines client. " +
            "It needs Windows PowerShell, which is part of Windows 10 and 11. The log has the details.",
        _ => "Could not read the FS Airlines client's window. Make sure it is not minimized.",
    };

    private const int Scale = 3;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Process? _proc;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "FSACompanion");

    /// <summary>Reads the given window regions (window coordinates) of one capture. Null when OCR is unavailable.</summary>
    public async Task<List<FsaWord>?> ReadAsync(Bitmap capture, IReadOnlyList<(Rectangle area, bool inverted)> regions,
        IReadOnlyList<Rectangle>? masks = null, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!EnsureStarted()) return null;
            Directory.CreateDirectory(_dir);
            string png = Path.Combine(_dir, "fsa_ocr.png");
            using (var prepared = Prepare(capture, regions, masks)) prepared.Save(png, ImageFormat.Png);
            await _proc!.StandardInput.WriteLineAsync(png).ConfigureAwait(false);
            await _proc.StandardInput.FlushAsync(ct).ConfigureAwait(false);
            var lineTask = _proc.StandardOutput.ReadLineAsync(ct).AsTask();
            if (await Task.WhenAny(lineTask, Task.Delay(8000, ct)).ConfigureAwait(false) != lineTask)
            {
                Log.Warn("fsairlines", "OCR timed out; restarting it");
                Kill();
                return null;
            }
            string? line = await lineTask.ConfigureAwait(false);
            if (line == null) { Kill(); return null; }
            using var doc = JsonDocument.Parse(line);
            if (!doc.RootElement.TryGetProperty("ok", out var ok) || !ok.GetBoolean())
            {
                Log.Warn("fsairlines", "OCR failed: " + (doc.RootElement.TryGetProperty("error", out var e) ? e.GetString() : "?"));
                return null;
            }
            var words = new List<FsaWord>();
            if (doc.RootElement.TryGetProperty("words", out var arr))
            {
                var items = arr.ValueKind == JsonValueKind.Array ? arr.EnumerateArray().ToList()
                    : arr.ValueKind == JsonValueKind.Object ? new List<JsonElement> { arr } : new List<JsonElement>();
                foreach (var w in items)
                {
                    int x = w.GetProperty("x").GetInt32() / Scale, y = w.GetProperty("y").GetInt32() / Scale;
                    int ww = Math.Max(1, w.GetProperty("w").GetInt32() / Scale), hh = Math.Max(1, w.GetProperty("h").GetInt32() / Scale);
                    words.Add(new FsaWord(w.GetProperty("t").GetString() ?? "", x, y, ww, hh, IsRed(capture, x, y, ww, hh)));
                }
            }
            return words;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or JsonException or System.ComponentModel.Win32Exception)
        {
            Log.Warn("fsairlines", $"OCR error: {ex.Message}");
            Kill();
            return null;
        }
        finally { _gate.Release(); }
    }

    private readonly Dictionary<string, List<FsaWord>> _enlarged = new();

    /// <summary>
    /// Reads one small area again on its own, enlarged, in window coordinates, until <paramref name="good"/> accepts
    /// what came back. Windows OCR drops a whole value now and then for no visible reason (2026-12-03: the pilot
    /// panel's "1,678,017 v$" was missed on the page and, cropped alone, at most sizes); measured on two captures,
    /// the whole line with its label read it at 2x on a margin, at 1x, and at 4x, so those are tried in turn. The
    /// answer is kept for the same pixels, so a screen that has not changed is not read again every poll.
    /// </summary>
    public async Task<List<FsaWord>?> ReadEnlargedAsync(Bitmap capture, Rectangle area, Func<IReadOnlyList<FsaWord>, bool> good, CancellationToken ct = default)
    {
        area = Rectangle.Intersect(area, new Rectangle(0, 0, capture.Width, capture.Height));
        if (area.Width <= 0 || area.Height <= 0) return new List<FsaWord>();
        string key;
        using (var crop = capture.Clone(area, PixelFormat.Format24bppRgb)) key = PixelKey(crop) + "|" + area;
        lock (_enlarged) if (_enlarged.TryGetValue(key, out var kept)) return kept;
        List<FsaWord>? placed = null;
        foreach (var (factor, margin) in new[] { (2, 60), (1, 60), (4, 10) })
        {
            // on a white page with a margin round it: text at the very edge of the picture reads as nothing
            using var big = new Bitmap(area.Width * factor + 2 * margin, area.Height * factor + 2 * margin, PixelFormat.Format24bppRgb);
            var inner = new Rectangle(margin, margin, area.Width * factor, area.Height * factor);
            using (var g = Graphics.FromImage(big))
            {
                g.Clear(Color.White);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(capture, inner, area, GraphicsUnit.Pixel);
            }
            var words = await ReadAsync(big, new[] { (inner, false) }, null, ct).ConfigureAwait(false);
            if (words == null) return null;
            placed = words.Select(w => w with
            {
                X = area.X + (w.X - margin) / factor, Y = area.Y + (w.Y - margin) / factor,
                W = Math.Max(1, w.W / factor), H = Math.Max(1, w.H / factor),
            }).ToList();
            if (good(placed)) break;
        }
        placed ??= new List<FsaWord>();
        lock (_enlarged)
        {
            if (_enlarged.Count > 32) _enlarged.Clear();
            _enlarged[key] = placed;
        }
        return placed;
    }

    private static string PixelKey(Bitmap b)
    {
        var data = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            var bytes = new byte[data.Stride * b.Height];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
            return Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(bytes));
        }
        finally { b.UnlockBits(data); }
    }

    /// <summary>Starts the helper in the background (it takes a couple of seconds), so the first page read is quick.</summary>
    public Task WarmAsync() => Task.Run(async () =>
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try { EnsureStarted(); }
        finally { _gate.Release(); }
    });

    private bool EnsureStarted()
    {
        if (_proc is { HasExited: false }) return true;
        Kill();
        Directory.CreateDirectory(_dir);
        string scriptPath = Path.Combine(_dir, "fsa_ocr.ps1");
        File.WriteAllText(scriptPath, Script, new UTF8Encoding(true));
        var psi = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{scriptPath}\"",
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(false),   // the image path is under %TEMP%, which can hold any letter
        };
        try
        {
            _proc = Process.Start(psi);
            if (_proc == null) return false;
            _proc.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) Log.Debug("fsairlines", "ocr stderr: " + e.Data); };
            _proc.BeginErrorReadLine();
            var ready = _proc.StandardOutput.ReadLineAsync();
            if (!ready.Wait(15000) || ready.Result is not { } line || !line.StartsWith("READY", StringComparison.Ordinal))
            {
                Log.Warn("fsairlines", "OCR helper did not start");
                Problem = OcrProblem.HelperFailed;
                Kill();
                return false;
            }
            Language = line.Length > 6 ? line[6..].Trim() : "";
            Log.Info("fsairlines", $"OCR language: {Language}");
            if (Language is "" or "none")
            {
                Problem = OcrProblem.NoLanguage;
                Kill();
                return false;
            }
            Problem = Language.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? OcrProblem.None : OcrProblem.NotEnglish;
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            Log.Warn("fsairlines", $"OCR helper failed to start: {ex.Message}");
            Problem = OcrProblem.HelperFailed;
            Kill();
            return false;
        }
    }

    /// <summary>
    /// The regions only, 3x, on white. Body text stays GREY-LEVEL (binarising small anti-aliased text before
    /// enlarging it mangled the letters: "Oætination", "Distance 200.8" for 260.8); only the faint map lines of
    /// the skin (lighter than 225) are whitened. A title bar (white on blue) is inverted and binarised — the
    /// grey-level form read nothing there. <paramref name="masks"/> (the client's own controls, read directly)
    /// are blanked so their captions do not turn up as page text. Measured on captures 2026-11-27.
    /// </summary>
    internal static Bitmap Prepare(Bitmap src, IReadOnlyList<(Rectangle area, bool inverted)> regions, IReadOnlyList<Rectangle>? masks = null)
    {
        var mask = new Bitmap(src.Width, src.Height, PixelFormat.Format24bppRgb);
        var srcData = src.LockBits(new Rectangle(0, 0, src.Width, src.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        var dstData = mask.LockBits(new Rectangle(0, 0, mask.Width, mask.Height), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        try
        {
            int stride = srcData.Stride;
            var s = new byte[stride * src.Height];
            System.Runtime.InteropServices.Marshal.Copy(srcData.Scan0, s, 0, s.Length);
            var d = new byte[dstData.Stride * mask.Height];
            Array.Fill(d, (byte)255);
            var blank = masks ?? Array.Empty<Rectangle>();
            foreach (var (area, inverted) in regions)
            {
                var a = Rectangle.Intersect(area, new Rectangle(0, 0, src.Width, src.Height));
                for (int y = a.Top; y < a.Bottom; y++)
                    for (int x = a.Left; x < a.Right; x++)
                    {
                        bool masked = false;
                        foreach (var m in blank) if (m.Contains(x, y)) { masked = true; break; }
                        if (masked) continue;
                        int i = y * stride + x * 3;
                        int b = s[i], gg = s[i + 1], r = s[i + 2];
                        int lum = (r * 30 + gg * 59 + b * 11) / 100;
                        byte v;
                        if (inverted) v = lum > 200 ? (byte)0 : (byte)255;
                        else if (r > 150 && gg < 90 && b < 90) v = (byte)Math.Min(255, lum);   // red warnings: keep as ink
                        else v = lum >= 225 ? (byte)255 : (byte)lum;
                        int o = y * dstData.Stride + x * 3;
                        d[o] = d[o + 1] = d[o + 2] = v;
                    }
            }
            System.Runtime.InteropServices.Marshal.Copy(d, 0, dstData.Scan0, d.Length);
        }
        finally
        {
            src.UnlockBits(srcData);
            mask.UnlockBits(dstData);
        }
        var big = new Bitmap(src.Width * Scale, src.Height * Scale, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(big))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(mask, 0, 0, big.Width, big.Height);
        }
        mask.Dispose();
        return big;
    }

    /// <summary>True when most of a word's ink is red (the client's warnings: over MTOW, weight mismatch).</summary>
    private static bool IsRed(Bitmap bmp, int x, int y, int w, int h)
    {
        int red = 0, ink = 0;
        for (int yy = Math.Max(0, y); yy < Math.Min(bmp.Height, y + h); yy++)
            for (int xx = Math.Max(0, x); xx < Math.Min(bmp.Width, x + w); xx++)
            {
                var c = bmp.GetPixel(xx, yy);
                int lum = (c.R * 30 + c.G * 59 + c.B * 11) / 100;
                if (c.R > 150 && c.G < 90 && c.B < 90) { red++; ink++; }
                else if (lum < 175) ink++;
            }
        return ink > 0 && red * 2 > ink;
    }

    private void Kill()
    {
        try
        {
            if (_proc is { HasExited: false })
            {
                try { _proc.StandardInput.WriteLine("QUIT"); } catch (IOException) { }
                if (!_proc.WaitForExit(500)) _proc.Kill();
            }
        }
        catch (InvalidOperationException) { }
        _proc?.Dispose();
        _proc = null;
    }

    public void Dispose()
    {
        Kill();
        _gate.Dispose();
    }
}
