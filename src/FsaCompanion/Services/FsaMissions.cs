using System.Text.Json;

namespace FsaCompanion.Services;

/// <summary>One of today's missions: a flight worth flying today because of something really happening.</summary>
/// <param name="From">The departure's ICAO code when the event says where people come from; empty when the pilot
/// starts wherever suits them.</param>
/// <param name="Cargo">A cargo flight (a relief flight, say): a charter for it carries no passengers.</param>
public sealed record FsaMission(string Id, string Title, string Why, string Task, bool Cargo, string From, string To, string ToName, string Source);

/// <summary>
/// Pure: today's missions (missions.json, written each day by the Missions job on FSA Companion's GitHub repository
/// from public news and earthquake feeds; tools/missions/build_missions.py). Nothing about the pilot is in it or sent.
/// </summary>
public static class FsaMissions
{
    /// <summary>The missions of a file made today or yesterday (UTC); older ones are no longer "today's".</summary>
    public static List<FsaMission> Parse(string json, DateTime utcNow)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var list = new List<FsaMission>();
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("date", out var d) || !DateTime.TryParse(d.GetString(), out var day)) return list;
        if ((utcNow.Date - day.Date).TotalDays is < 0 or > 1) return list;
        if (!root.TryGetProperty("missions", out var ms) || ms.ValueKind != JsonValueKind.Array) return list;
        foreach (var m in ms.EnumerateArray())
        {
            string S(string name) => m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";
            string to = S("to").ToUpperInvariant(), from = S("from").ToUpperInvariant();
            if (to.Length != 4 || S("title").Length == 0) continue;
            if (from.Length != 4 || from == to) from = "";
            list.Add(new FsaMission(S("id"), S("title"), S("why"), S("task"), S("kind") == "cargo", from, to, S("to_name"), S("source")));
        }
        return list;
    }

    /// <summary>"Mission: Champions League Night in Birmingham. Aston Villa faces ... Transport ... LFPG to Birmingham (EGBB)."</summary>
    public static string Line(FsaMission m, Func<string, string> airportLabel) =>
        $"Mission: {Sentence(m.Title)} {Sentence(m.Why)} {Sentence(m.Task)} " +
        (m.From.Length > 0 ? $"{airportLabel(m.From)} to {airportLabel(m.To)}." : $"To {airportLabel(m.To)}, from any airport you like.") +
        (m.Cargo ? " Cargo." : "");

    /// <summary>"3 missions today: ..., ... and .... They are in Flight suggestions." With more than three, the first
    /// three and "and 9 more".</summary>
    public static string Today(IReadOnlyList<FsaMission> missions) =>
        missions.Count == 0 ? "" :
        $"{missions.Count} mission{(missions.Count == 1 ? "" : "s")} today: " +
        (missions.Count <= MaxNamed ? Join(missions.Select(m => m.Title).ToList())
            : string.Join(", ", missions.Take(MaxNamed).Select(m => m.Title)) + $" and {missions.Count - MaxNamed} more") +
        $". Flight suggestions has {(missions.Count == 1 ? "it" : "them")}, under Show, Today's missions.";

    /// <summary>How many missions are named when the day's missions are announced.</summary>
    public const int MaxNamed = 3;

    private static string Join(IReadOnlyList<string> xs) =>
        xs.Count == 1 ? xs[0] : string.Join(", ", xs.Take(xs.Count - 1)) + " and " + xs[^1];

    private static string Sentence(string s)
    {
        s = s.Trim();
        return s.Length == 0 ? "" : s[^1] is '.' or '!' or '?' ? s : s + ".";
    }
}
