using System.IO.Compression;
using System.Text;

namespace FsaCompanion.Infrastructure;

/// <summary>
/// Help, Save logs for support: one zip on the desktop holding what a problem is diagnosed from (FSA Companion's own
/// logs, and the FS Airlines client's newest debug logs, which say when it froze and what it recorded), so a pilot
/// does not have to find and zip two folders by hand. Never the settings, the client's ini (its password) or the
/// kept API answers; the FS Airlines and SimBrief usernames are blanked wherever they appear (none did on
/// 2026-12-01, but a log line may name one some day).
/// </summary>
public static class SupportLogs
{
    public const int ClientLogs = 3;

    /// <summary>Writes the zip into <paramref name="folder"/> and returns its path.</summary>
    public static string Save(string folder, DateTime nowLocal, IEnumerable<string> blank)
    {
        string path = Path.Combine(folder, $"FSA Companion logs {nowLocal:yyyy-MM-dd HHmm}.zip");
        var secrets = blank.Where(s => s.Trim().Length >= 3).Select(s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var file in Directory.Exists(AppPaths.LogsFolder) ? Directory.GetFiles(AppPaths.LogsFolder) : Array.Empty<string>())
            Add(zip, file, "FSA Companion/" + Path.GetFileName(file), secrets);
        string client = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FSAirlines");
        if (Directory.Exists(client))
            foreach (var file in Directory.GetFiles(client, "fsairlines_debug*.txt").OrderByDescending(File.GetLastWriteTimeUtc).Take(ClientLogs))
                Add(zip, file, "FS Airlines client/" + Path.GetFileName(file), secrets);
        return path;
    }

    private static void Add(ZipArchive zip, string file, string name, List<string> secrets)
    {
        string text;
        // the logs are open for writing: read them shared, as a copy
        using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
            text = reader.ReadToEnd();
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(Blank(text, secrets));
    }

    /// <summary>Each of <paramref name="secrets"/> replaced by "[removed]", in any case.</summary>
    public static string Blank(string text, IEnumerable<string> secrets)
    {
        foreach (var s in secrets)
            text = System.Text.RegularExpressions.Regex.Replace(text, System.Text.RegularExpressions.Regex.Escape(s), "[removed]",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        return text;
    }
}
