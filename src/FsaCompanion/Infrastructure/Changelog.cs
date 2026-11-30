using System.Net.Http;

namespace FsaCompanion.Infrastructure;

/// <summary>
/// CHANGELOG.md (the repository's, shipped beside the app): "## 1.15.1 - 30 November 2026" headings, newest first,
/// each followed by "- " lines. An update offer shows the entries newer than the running version, read from the
/// NEW release's own copy of the file on GitHub (one anonymous request for a plain file, nothing about the pilot
/// sent); Help, What's new shows the shipped file. Parsing is pure.
/// </summary>
public static class Changelog
{
    public sealed record Entry(string Version, string Date, IReadOnlyList<string> Changes);

    /// <summary>The new release's CHANGELOG.md, at the tag the release was built from.</summary>
    public static string RawUrl(string version) =>
        $"https://raw.githubusercontent.com/blindflightsimmer/fsa-companion/v{version.TrimStart('v', 'V')}/CHANGELOG.md";

    public static string ShippedPath => Path.Combine(AppContext.BaseDirectory, "CHANGELOG.md");

    public static List<Entry> Parse(string? text)
    {
        var entries = new List<Entry>();
        if (string.IsNullOrWhiteSpace(text)) return entries;
        string? version = null, date = "";
        var changes = new List<string>();
        void Close() { if (version != null) entries.Add(new Entry(version, date ?? "", changes.ToList())); changes.Clear(); }
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                Close();
                string head = line[3..].Trim();
                int dash = head.IndexOf(" - ", StringComparison.Ordinal);
                version = (dash >= 0 ? head[..dash] : head).Trim().TrimStart('v', 'V');
                date = dash >= 0 ? head[(dash + 3)..].Trim() : "";
            }
            else if (version != null && line.StartsWith("- ", StringComparison.Ordinal)) changes.Add(line[2..].Trim());
            else if (version != null && line.Length > 0 && changes.Count > 0 && !line.StartsWith('#')) changes[^1] += " " + line;   // a wrapped line
        }
        Close();
        return entries;
    }

    /// <summary>The entries newer than <paramref name="current"/> and no newer than <paramref name="latest"/>
    /// (empty = no upper limit), newest first.</summary>
    public static List<Entry> Since(IEnumerable<Entry> entries, string current, string latest = "") =>
        entries.Where(e => UpdateChecker.IsNewer(e.Version, current) && (latest.Length == 0 || !UpdateChecker.IsNewer(e.Version, latest))).ToList();

    /// <summary>The entries as lines for a list a screen reader arrows through: a heading line per version, then its changes.</summary>
    public static List<string> Lines(IEnumerable<Entry> entries)
    {
        var lines = new List<string>();
        foreach (var e in entries)
        {
            lines.Add($"Version {e.Version}" + (e.Date.Length > 0 ? $", {e.Date}" : "") + $": {e.Changes.Count} {(e.Changes.Count == 1 ? "change" : "changes")}");
            lines.AddRange(e.Changes);
        }
        return lines;
    }

    /// <summary>What is new between the running version and <paramref name="latest"/>, as list lines; empty when the
    /// file could not be read in time (the offer is then made without it).</summary>
    public static async Task<List<string>> NewSinceAsync(string current, string latest, CancellationToken ct = default)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("FSACompanion/" + AppPaths.Version);
            string text = await http.GetStringAsync(RawUrl(latest), ct).ConfigureAwait(false);
            return Lines(Since(Parse(text), current, latest));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Log.Debug("Update", $"changelog: {ex.Message}");
            return new List<string>();
        }
    }

    /// <summary>The shipped changelog as list lines (Help, What's new); empty when the file is missing.</summary>
    public static List<string> ShippedLines()
    {
        try { return File.Exists(ShippedPath) ? Lines(Parse(File.ReadAllText(ShippedPath))) : new List<string>(); }
        catch (IOException) { return new List<string>(); }
    }
}
