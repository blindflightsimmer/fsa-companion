using System.Text;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>
/// Follows the FSAirlines client's live debug log, <c>%APPDATA%\FSAirlines\fsairlines_debug.v&lt;version&gt;.&lt;date&gt;.txt</c>
/// (v2.6.2 writes there; v2.6.0 wrote to Documents\FSAirlines, also checked). The client starts a new file each day
/// and appends each session to it, so the NEWEST file is followed and a newer one is switched to when it appears.
/// Attaching starts at the END of the file: a session already logged is history, not news. Polled (the client
/// flushes a line at a time), opened shared so the client keeps writing.
/// </summary>
public sealed class FsaLogWatcher
{
    private string? _path;
    private long _offset;
    private readonly StringBuilder _partial = new();

    public static IEnumerable<string> Folders()
    {
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FSAirlines");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "FSAirlines");
    }

    private static string? NewestLog() =>
        Folders().Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d, "fsairlines_debug*.txt"))
            .Select(f => new FileInfo(f))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .FirstOrDefault()?.FullName;

    /// <summary>Starts following, from the end of the newest log.</summary>
    public void Attach()
    {
        _path = NewestLog();
        _offset = _path != null && File.Exists(_path) ? new FileInfo(_path).Length : 0;
        _partial.Clear();
        AttachedAt = (_path, _offset);
        Log.Info("fsairlines", $"following {(_path == null ? "no log yet" : Path.GetFileName(_path))}");
    }

    /// <summary>The file being followed and where following started (what came before is history).</summary>
    public (string? path, long offset) AttachedAt { get; private set; }

    /// <summary>
    /// The log written BEFORE following started, for working out a flight already under way: the day's file up to
    /// <paramref name="offset"/>, after the previous day's file (a flight can cross midnight, and the client starts
    /// a new file each day). Worker-thread safe; empty on any read failure.
    /// </summary>
    public static List<string> ReadHistory(string path, long offset)
    {
        var lines = new List<string>();
        try
        {
            var dir = Path.GetDirectoryName(path);
            var previous = dir == null ? null : Directory.EnumerateFiles(dir, "fsairlines_debug*.txt")
                .Select(f => new FileInfo(f))
                .Where(f => !string.Equals(f.FullName, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .FirstOrDefault();
            if (previous != null && DateTime.UtcNow - previous.LastWriteTimeUtc < TimeSpan.FromDays(2))
                lines.AddRange(ReadRange(previous.FullName, previous.Length));
            lines.AddRange(ReadRange(path, offset));
        }
        catch (IOException ex) { Log.Debug("fsairlines", $"log history: {ex.Message}"); }
        catch (UnauthorizedAccessException ex) { Log.Debug("fsairlines", $"log history: {ex.Message}"); }
        return lines;
    }

    private static IEnumerable<string> ReadRange(string path, long length)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        long n = Math.Min(length, fs.Length);
        var buffer = new byte[n];
        int read = 0;
        while (read < n) { int r = fs.Read(buffer, read, (int)(n - read)); if (r <= 0) break; read += r; }
        return Encoding.Latin1.GetString(buffer, 0, read).Split('\n').Select(l => l.TrimEnd('\r'));
    }

    /// <summary>The complete lines written since the last call.</summary>
    public List<string> ReadNewLines()
    {
        var lines = new List<string>();
        try
        {
            string? newest = NewestLog();
            if (newest != null && newest != _path)
            {
                // a new day's file (or the first file of the session): read it from its start
                _path = newest;
                _offset = 0;
                _partial.Clear();
            }
            if (_path == null || !File.Exists(_path)) return lines;
            long len = new FileInfo(_path).Length;
            if (len < _offset) { _offset = 0; _partial.Clear(); }
            if (len == _offset) return lines;
            using var fs = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            fs.Seek(_offset, SeekOrigin.Begin);
            using var sr = new StreamReader(fs, Encoding.Latin1);
            string chunk = sr.ReadToEnd();
            _offset = fs.Position;
            _partial.Append(chunk);
            string all = _partial.ToString();
            int last = all.LastIndexOf('\n');
            if (last < 0) return lines;
            foreach (var l in all[..last].Split('\n')) lines.Add(l.TrimEnd('\r'));
            _partial.Clear();
            _partial.Append(all[(last + 1)..]);
        }
        catch (IOException ex) { Log.Debug("fsairlines", $"log read: {ex.Message}"); }
        catch (UnauthorizedAccessException ex) { Log.Debug("fsairlines", $"log read: {ex.Message}"); }
        return lines;
    }
}
