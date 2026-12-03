using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>A crew-centre message. <see cref="From"/> is "FS Airlines" for the system's own (the site shows
/// "(Unknown)"); <see cref="Sent"/> marks one the pilot sent; <see cref="Unread"/> one the site had not shown yet.</summary>
public sealed record FsaMessage(int Id, string From, string To, string Date, IReadOnlyList<string> Body, bool Unread, bool Sent);

/// <summary>
/// Pure: the crew centre's messages, read off the website (shapes captured 2026-12-03). Every crew-centre page's menu
/// says "Messages" or, with unread ones, "&lt;b&gt;Messages (3)&lt;/b&gt;" — so any page read already says whether
/// there is something new, at no cost. The Messages page itself (status=messages) lists them all, newest first; each
/// is a div of class "message" (unread), "message message_read" or "message message_from" (sent by the pilot).
/// Opening that page marks the unread ones read on the site.
/// </summary>
public static class FsaMessages
{
    private static readonly Regex Menu = new(@"status=messages&(?:amp;)?status2=logged[^""']*[""']>\s*(?:<b>)?\s*Messages(?:\s*\((\d+)\))?\s*(?:</b>)?\s*</a>",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>How many unread messages the page's menu shows; null when the page has no menu (not a crew-centre
    /// page, or not signed in).</summary>
    public static int? UnreadCount(string? html)
    {
        if (string.IsNullOrEmpty(html)) return null;
        var m = Menu.Match(html);
        if (!m.Success) return null;
        return m.Groups[1].Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
    }

    private static readonly Regex Start = new(@"<div class='message(?<kind>(?: message_[a-z]+)*)' id='message\d+'>", RegexOptions.CultureInvariant);
    private static readonly Regex IdAttr = new(@"name=""check\[\]""\s+value=""(\d+)""", RegexOptions.CultureInvariant);
    private static readonly Regex Header = new(@"<div class='message_header'[^>]*>\s*<b>From</b>:\s*(?<from>.*?)<b>To</b>:\s*(?<to>.*?)</div>", RegexOptions.Singleline | RegexOptions.CultureInvariant);
    private static readonly Regex DateDiv = new(@"<div class='message_date'[^>]*>(.*?)</div>", RegexOptions.Singleline | RegexOptions.CultureInvariant);
    private static readonly Regex Content = new(@"<div class='message_content'[^>]*>(.*?)</div>\s*<center>", RegexOptions.Singleline | RegexOptions.CultureInvariant);
    private static readonly Regex Br = new(@"<br\s*/?>|<p\s*/?>|</p>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The Messages page's messages, newest first; null when the page has no message list at all (not
    /// signed in, the site changed) — an empty list is a real empty inbox.</summary>
    public static List<FsaMessage>? Parse(string? html)
    {
        if (string.IsNullOrEmpty(html)) return null;
        int form = html.IndexOf("id='deletemessage'", StringComparison.Ordinal);
        if (form < 0) form = html.IndexOf("id=\"deletemessage\"", StringComparison.Ordinal);
        if (form < 0) return html.Contains("<h2>Messages</h2>", StringComparison.Ordinal) ? new List<FsaMessage>() : null;
        var list = new List<FsaMessage>();
        string page = html[form..];
        int end = page.IndexOf("</form>", StringComparison.OrdinalIgnoreCase);
        if (end > 0) page = page[..end];
        var starts = Start.Matches(page).Cast<Match>().ToList();
        for (int i = 0; i < starts.Count; i++)
        {
            int from0 = starts[i].Index + starts[i].Length, to0 = i + 1 < starts.Count ? starts[i + 1].Index : page.Length;
            string kind = starts[i].Groups["kind"].Value, body = page[from0..to0];
            if (IdAttr.Match(body) is not { Success: true } id) continue;
            var h = Header.Match(body);
            string from = h.Success ? FsaLiveFlights.Clean(h.Groups["from"].Value) : "";
            if (from.Length == 0 || from == "(Unknown)") from = "FS Airlines";
            string to = h.Success ? FsaLiveFlights.Clean(h.Groups["to"].Value) : "";
            string date = DateDiv.Match(body) is { Success: true } d ? FsaLiveFlights.Clean(d.Groups[1].Value) : "";
            var lines = Content.Match(body) is { Success: true } c
                ? Br.Split(c.Groups[1].Value).Select(FsaLiveFlights.Clean).Where(x => x.Length > 0).ToList()
                : new List<string>();
            bool sent = kind.Contains("message_from", StringComparison.Ordinal);
            bool read = kind.Contains("message_read", StringComparison.Ordinal);
            list.Add(new FsaMessage(int.Parse(id.Groups[1].Value, CultureInfo.InvariantCulture), from, to, date, lines, !read && !sent, sent));
        }
        return list;
    }

    /// <summary>The lines a message is read as: who and when, then its text line by line.</summary>
    public static List<string> Lines(FsaMessage m, int index = 0, int count = 0)
    {
        string where = count > 1 ? $"{index + 1} of {count}. " : "";
        string who = m.Sent ? $"You to {m.To}" : $"From {m.From}";
        var lines = new List<string> { $"{where}{(m.Unread ? "New. " : "")}{who}, {m.Date}." };
        lines.AddRange(m.Body);
        return lines;
    }

    /// <summary>One line to speak for new messages when no window can be shown.</summary>
    public static string Spoken(IReadOnlyList<FsaMessage> fresh)
    {
        if (fresh.Count == 0) return "";
        var first = fresh[0];
        string text = string.Join(" ", first.Body.Take(3));
        if (fresh.Count == 1) return $"New message from {first.From}: {text}";
        var from = fresh.Select(m => m.From).Distinct().ToList();
        return $"{fresh.Count} new messages, from {string.Join(" and ", from.Take(3))}. The newest: {text}";
    }
}

/// <summary>The message ids already shown, kept on this computer so a message is never shown twice.</summary>
public sealed class FsaMessagesSeen
{
    public List<int> Ids { get; set; } = new();

    private static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FSACompanion", "messages_seen.json");

    public static FsaMessagesSeen Load()
    {
        try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<FsaMessagesSeen>(File.ReadAllText(FilePath)) ?? new() : new(); }
        catch (Exception ex) { Log.Warn("messages", $"load seen: {ex.Message}"); return new(); }
    }

    public void Save()
    {
        try
        {
            if (Ids.Count > 500) Ids = Ids.Skip(Ids.Count - 500).ToList();
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch (Exception ex) { Log.Warn("messages", $"save seen: {ex.Message}"); }
    }
}
