using System.Text.Json;
using System.Text.RegularExpressions;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>
/// The runways ATC is landing aircraft on at an airport, from the ATIS the pilot hears: SayIntentions' flight.json
/// (its <c>active_runways_arriving</c>, the same runways its ATIS reads out) or a VATSIM ATIS text. Suggest runway
/// asks this before the METAR wind, which cannot tell parallel runways apart (2026-12-02: the wind chose 16L while
/// the SayIntentions ATIS gave 16R). Designators come back cleaned ("6L", never "06L" or "RWY 06 LEFT"); the caller
/// keeps only those the airport really has. Pure apart from <see cref="ReadSayIntentions"/>.
/// </summary>
public static class FsaAtcRunways
{
    /// <summary>"RWY 06 LEFT", "06L", "6 l" → "6L"; empty when it is not a runway designator.</summary>
    public static string Clean(string? s)
    {
        var m = Regex.Match((s ?? "").Trim().ToUpperInvariant(),
            @"^(?:RWY|RUNWAY)?\s*0*(\d{1,2})\s*(L|R|C|LEFT|RIGHT|CENT(?:ER|RE))?$");
        if (!m.Success) return "";
        int n = int.Parse(m.Groups[1].Value);
        if (n < 1 || n > 36) return "";
        string side = m.Groups[2].Value.Length > 0 ? m.Groups[2].Value[..1] : "";
        return n + side;
    }

    /// <summary>A list as SayIntentions writes it ("22L,22R", "16R", "27L / 27R", "04R and 04L").</summary>
    public static List<string> SplitList(string? s) =>
        Regex.Split(s ?? "", @"\s*(?:,|/|;|\band\b|&)\s*", RegexOptions.IgnoreCase)
            .Select(Clean).Where(r => r.Length > 0).Distinct().ToList();

    /// <summary>The arrival runways SayIntentions gives for this airport in a flight.json document (pure, for tests).</summary>
    public static List<string> FromSayIntentions(JsonElement root, string icao)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("flight_details", out var fd) || fd.ValueKind != JsonValueKind.Object)
            return new();
        foreach (string block in new[] { "arrival_wx", "departure_wx" })
        {
            if (!fd.TryGetProperty(block, out var wx) || wx.ValueKind != JsonValueKind.Object) continue;
            string S(string n) => wx.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() ?? "" : "";
            if (!S("airport").Equals(icao.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            var list = SplitList(S("active_runways_arriving"));
            if (list.Count > 0) return list;
        }
        return new();
    }

    /// <summary>SayIntentions' arrival runways for the airport, from its flight.json while SayIntentions is running
    /// (written in the last 10 minutes); empty otherwise. Only the two weather blocks are read: the file also holds
    /// the pilot's e-mail and key, never touched.</summary>
    public static List<string> ReadSayIntentions(string icao)
    {
        try
        {
            var path = SayIntentionsStand.FlightJsonPath;
            if (!SayIntentionsStand.Running()) return new();
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return FromSayIntentions(doc.RootElement, icao);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Info("runway", $"SayIntentions runways: {ex.Message}");
            return new();
        }
    }

    private static readonly HashSet<string> ArrivalWords = new(StringComparer.Ordinal)
    {
        "ARR", "ARRS", "ARRIVAL", "ARRIVALS", "ARRIVING", "LDG", "LANDING", "LAND", "APCH", "APCHS", "APPROACH", "APPROACHES",
        "APP", "APPS", "ILS", "RNAV", "RNP", "VISUAL", "LOC", "VOR", "GLS", "LPV", "EXPECT", "EXP", "INBOUND",
    };

    private static readonly HashSet<string> DepartureWords = new(StringComparer.Ordinal)
    {
        "DEP", "DEPS", "DEPG", "DEPTG", "DEPARTURE", "DEPARTURES", "DEPARTING", "TAKEOFF", "TKOF", "TKOFF", "TAKE", "OFF", "OUTBOUND",
    };

    /// <summary>
    /// The arrival runways a VATSIM ATIS names. Each "RWY"/"RUNWAY" mention is read with the words just before it in
    /// the same sentence: landing, approach or arrival words make it an arrival runway, departure words a departure
    /// one; with neither ("RWY 27L IN USE") it serves both. A list carries on only over "AND" or "/" ("RWYS 27L AND
    /// 28R", "27L/27R"), so a runway condition code after it ("RWY 27L 5/5/5") is never read as runways. A departure
    /// ATIS (<paramref name="kind"/> "departure") gives none; an arrival ATIS counts its plain mentions as arrivals.
    /// </summary>
    public static List<string> FromAtisText(string? text, string kind = "")
    {
        if (string.IsNullOrWhiteSpace(text) || kind == "departure") return new();
        var tokens = Regex.Matches(text.ToUpperInvariant(), @"[A-Z0-9]+|/|\.").Select(m => m.Value).ToList();
        var arrival = new List<string>();
        var neutral = new List<string>();
        string? mode = null;   // "arr", "dep", or null since the sentence began
        for (int i = 0; i < tokens.Count; i++)
        {
            string t = tokens[i];
            if (t == ".") { mode = null; continue; }
            if (ArrivalWords.Contains(t)) { mode = "arr"; continue; }
            if (DepartureWords.Contains(t)) { mode = "dep"; continue; }
            if (t is not ("RWY" or "RWYS" or "RUNWAY" or "RUNWAYS")) continue;
            var found = new List<string>();
            int j = i + 1;
            while (j < tokens.Count)
            {
                string d = Designator(tokens, ref j);
                if (d.Length == 0) break;
                found.Add(d);
                if (j < tokens.Count && (tokens[j] == "AND" || tokens[j] == "/") && j + 1 < tokens.Count && Designator(tokens, j + 1).Length > 0) { j++; continue; }
                break;
            }
            if (mode == "arr" || (mode == null && kind == "arrival")) arrival.AddRange(found);
            else if (mode == null) neutral.AddRange(found);
            i = j - 1;
        }
        var list = arrival.Count > 0 ? arrival : neutral;
        return list.Distinct().ToList();
    }

    private static string Designator(List<string> tokens, int at) { int j = at; return Designator(tokens, ref j); }

    /// <summary>A designator at <paramref name="j"/> ("27L", or "27" then "L"/"LEFT"), moving past it; empty if none.</summary>
    private static string Designator(List<string> tokens, ref int j)
    {
        if (j >= tokens.Count) return "";
        var m = Regex.Match(tokens[j], @"^0*(\d{1,2})([LRC]?)$");
        if (!m.Success) return "";
        int n = int.Parse(m.Groups[1].Value);
        if (n < 1 || n > 36) return "";
        string side = m.Groups[2].Value;
        j++;
        if (side.Length == 0 && j < tokens.Count && tokens[j] is "L" or "R" or "C" or "LEFT" or "RIGHT" or "CENTER" or "CENTRE")
        {
            side = tokens[j][..1];
            j++;
        }
        return n + side;
    }

    /// <summary>The runway the pilot was given is no longer among those ATC names for arrivals (both cleaned): a
    /// runway change. Not when ATC names none (no ATIS, or one that names no runway) or nothing was given.</summary>
    public static bool NoLongerNamed(string? told, IReadOnlyCollection<string> named) =>
        Clean(told) is { Length: > 0 } t && named.Count > 0 && !named.Select(Clean).Contains(t);

    /// <summary>The airport's runways that ATC named, in the airport's own order; matched by cleaned designator.</summary>
    public static List<NavData.Runway> Match(IReadOnlyList<NavData.Runway> runways, IEnumerable<string> named)
    {
        var want = named.Select(Clean).Where(n => n.Length > 0).ToHashSet();
        return runways.Where(r => want.Contains(Clean(r.RunwayID))).ToList();
    }
}
