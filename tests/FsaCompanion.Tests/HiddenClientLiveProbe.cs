using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>
/// Manual: FSA_LIVE_CLIENT=1 reads the RUNNING FSAirlines client exactly as FSA Companion does (capture, OCR, page
/// builder, controls) and reports whether it is off the desktop — the check that hiding it in the tray costs
/// nothing. FSA_PROBE_PNG=path also saves the capture. Skipped otherwise, and in CI.
/// </summary>
public class HiddenClientLiveProbe(ITestOutputHelper output)
{
    [Fact]
    public async Task Read_the_running_client()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE_CLIENT") != "1") return;
        IntPtr w = FsaClientWindow.Find();
        Assert.True(w != IntPtr.Zero, "the FSAirlines client is not running");
        output.WriteLine($"off the desktop: {FsaClientWindow.IsOffDesktop(w)}");
        var controls = FsaClientWindow.Controls(w);
        output.WriteLine($"visible controls: {controls.Count}: " + string.Join(", ", controls.Select(c => $"{c.Id} {c.Kind} '{c.Text}'")));
        using var bmp = FsaClientWindow.Capture(w);
        Assert.NotNull(bmp);
        int dark = 0, samples = 0;
        for (int y = 0; y < bmp!.Height; y += 7)
            for (int x = 0; x < bmp.Width; x += 7) { var c = bmp.GetPixel(x, y); samples++; if (c.R + c.G + c.B < 60) dark++; }
        output.WriteLine($"capture {bmp.Width}x{bmp.Height}, {100 * dark / Math.Max(1, samples)} percent near-black");
        if (Environment.GetEnvironmentVariable("FSA_PROBE_PNG") is { Length: > 0 } png) bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
        using var ocr = new FsaOcr();
        var words = await ocr.ReadAsync(bmp, FsaPageBuilder.OcrRegions, controls.Where(c => c.Bounds.X >= 190 || c.Kind != FsaControlKind.Button).Select(c => c.Bounds).ToList());
        Assert.NotNull(words);
        foreach (var line in FsaPageBuilder.MissingPilotValues(words!))
            if (await ocr.ReadEnlargedAsync(bmp, line, a => FsaPageBuilder.PilotValueWords(a, line).Count > 0) is { } again)
            {
                var value = FsaPageBuilder.PilotValueWords(again, line);
                output.WriteLine($"read again {line}: {string.Join(" ", value.Select(v => v.Text))}");
                words!.AddRange(value);
            }
        var page = FsaPageBuilder.Build(words!, controls);
        output.WriteLine($"page title: '{page.Title}'");
        foreach (var l in page.Lines) output.WriteLine("line: " + l.Text);
        foreach (var p in page.Pilot) output.WriteLine("pilot: " + p);
        foreach (var c in page.Controls) output.WriteLine("control: " + c.Name);
    }
}
