using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>The runways an ATIS has in use, and where the ATIS came from.</summary>
public sealed record FsaAtisRunways(string Source, string Letter, IReadOnlyList<string> Landing, IReadOnlyList<string> Departing)
{
    public bool Any => Landing.Count > 0 || Departing.Count > 0;
}

/// <summary>
/// The real-world ATIS of an airport, for the runways in use: atis.info for airports in the United States (the
/// FAA's digital ATIS), atis.guru's page for the rest of the world (airline datalink requests, so it can be hours
/// old: only one from the last hour is used). Neither is asked more than once in ten minutes per airport.
/// The reading of runways out of ATIS text is pure, and also serves a VATSIM or SayIntentions ATIS.
/// </summary>
public static class FsaRealAtis
{
    public const string DatisUrl = "https://atis.info/api/";
    public const string GuruUrl = "https://atis.guru/atis/";
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(60);
    private static readonly TimeSpan Keep = TimeSpan.FromMinutes(10);
    private static readonly HttpClient Http = MakeHttp();
    private static readonly Dictionary<string, (DateTime at, FsaAtisRunways? value)> Cache = new(StringComparer.OrdinalIgnoreCase);

    private static HttpClient MakeHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd($"FSACompanion/{AppPaths.Version}");
        return h;
    }

    /// <summary>Airports the FAA publishes a digital ATIS for: the contiguous states (K), Alaska and Hawaii (PA, PH)
    /// and San Juan.</summary>
    public static bool IsUs(string icao) =>
        icao.Length == 4 && (icao[0] is 'K' or 'k' || icao.StartsWith("PA", StringComparison.OrdinalIgnoreCase)
                             || icao.StartsWith("PH", StringComparison.OrdinalIgnoreCase) || icao.Equals("TJSJ", StringComparison.OrdinalIgnoreCase));

    /// <summary>The runways in use from the airport's own ATIS; null when there is none, it is too old, it names no
    /// runway, or the service cannot be reached.</summary>
    public static async Task<FsaAtisRunways?> GetAsync(string icao)
    {
        icao = icao.Trim().ToUpperInvariant();
        if (icao.Length != 4) return null;
        lock (Cache)
            if (Cache.TryGetValue(icao, out var kept) && DateTime.UtcNow - kept.at < Keep) return kept.value;
        FsaAtisRunways? found = null;
        if (IsUs(icao))
            try { found = ParseDatis(await Http.GetStringAsync(DatisUrl + icao), DateTime.UtcNow); }
            catch (Exception ex) { Log.Info("briefing", $"atis.info {icao}: {ex.Message}"); }
        if (found == null)
            try { found = ParseGuru(await Http.GetStringAsync(GuruUrl + icao), DateTime.UtcNow); }
            catch (Exception ex) { Log.Info("briefing", $"atis.guru {icao}: {ex.Message}"); }
        lock (Cache) Cache[icao] = (DateTime.UtcNow, found);
        return found;
    }

    /// <summary>atis.info's answer: an array of {type: "combined"|"arr"|"dep", code, datis, updatedAt}.</summary>
    public static FsaAtisRunways? ParseDatis(string json, DateTime nowUtc)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
            var parts = new List<(string kind, string letter, string text)>();
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                string text = e.TryGetProperty("datis", out var d) ? d.GetString() ?? "" : "";
                if (text.Length == 0) continue;
                if (e.TryGetProperty("updatedAt", out var u) && DateTime.TryParse(u.GetString(), null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var at)
                    && nowUtc - at > MaxAge) continue;
                string type = e.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
                parts.Add((type == "arr" ? "arrival" : type == "dep" ? "departure" : "", e.TryGetProperty("code", out var c) ? c.GetString() ?? "" : "", text));
            }
            return Combine("the airport's own ATIS", parts);
        }
        catch (JsonException) { return null; }
    }

    private static readonly Regex GuruCard = new(
        @"<h5 class=""card-title""[^>]*>\s*([^<]*ATIS[^<]*?)\s*</h5>\s*<h6[^>]*>\s*(\d{4}-\d{2}-\d{2} \d{2}:\d{2}) UTC\s*</h6>\s*<div class=""atis"">(.*?)</div>",
        RegexOptions.Singleline | RegexOptions.IgnoreCase);

    /// <summary>atis.guru's page: one card per ATIS (Arrival ATIS, Departure ATIS, or one for both), each with the
    /// time it was received.</summary>
    public static FsaAtisRunways? ParseGuru(string html, DateTime nowUtc)
    {
        var parts = new List<(string kind, string letter, string text)>();
        foreach (Match m in GuruCard.Matches(html))
        {
            if (!DateTime.TryParseExact(m.Groups[2].Value, "yyyy-MM-dd HH:mm", null,
                    System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var at) || nowUtc - at > MaxAge) continue;
            string title = m.Groups[1].Value;
            bool arr = title.Contains("Arrival", StringComparison.OrdinalIgnoreCase), dep = title.Contains("Departure", StringComparison.OrdinalIgnoreCase);
            string text = WebUtility.HtmlDecode(m.Groups[3].Value);
            var letter = Regex.Match(text, @"\b(?:ATIS|INFORMATION|INFO)\s+([A-Z])\b");
            parts.Add((arr && !dep ? "arrival" : dep && !arr ? "departure" : "", letter.Success ? letter.Groups[1].Value : "", text));
        }
        return Combine("the airport's own ATIS", parts);
    }

    /// <summary>Several ATIS texts of one airport (arrival, departure, or one for both) as one answer; null when no
    /// runway is named.</summary>
    public static FsaAtisRunways? Combine(string source, IEnumerable<(string kind, string letter, string text)> parts)
    {
        var landing = new List<string>();
        var departing = new List<string>();
        var letters = new List<string>();
        foreach (var (kind, letter, text) in parts)
        {
            var (l, d) = Runways(text, kind);
            landing.AddRange(l);
            departing.AddRange(d);
            if ((l.Count > 0 || d.Count > 0) && letter.Length > 0) letters.Add(letter);
        }
        var r = new FsaAtisRunways(source, string.Join(" and ", letters.Distinct()), landing.Distinct().ToList(), departing.Distinct().ToList());
        return r.Any ? r : null;
    }

    private static readonly HashSet<string> ArrivalWords = new() { "LANDING", "LNDG", "LDG", "ARRIVAL", "ARRIVALS", "ARR", "ARRIVING", "APPROACH", "APPROACHES", "APCH", "APCHS", "ILS", "RNAV", "RNP", "VISUAL", "VIS", "LOC", "VOR", "EXPECT", "XPECT" };
    private static readonly HashSet<string> DepartureWords = new() { "DEPARTURE", "DEPARTURES", "DEPARTING", "DEPG", "DEPTG", "DEP", "DEPS", "TAKEOFF", "TKOF" };
    /// <summary>The kinds of approach the FAA lists runways straight after, with no "RWY": "VIS 26R, VIS 27L, VIS 28".</summary>
    private static readonly HashSet<string> ApproachKinds = new() { "ILS", "VIS", "VISUAL", "RNAV", "RNP", "LOC", "APCH", "APCHS" };
    private static readonly HashSet<string> RunwayWords = new() { "RWY", "RWYS", "RY", "RYS", "RUNWAY", "RUNWAYS" };
    private static readonly HashSet<string> NotInUseWords = new() { "CLSD", "CLOSED", "OTS", "UNAVBL", "UNAVAILABLE", "UNSERVICEABLE", "WIP", "INOP" };

    /// <summary>How far before "RWY" a word such as LANDING or DEPG still says what the runway is for.</summary>
    private const int ModeReach = 6;

    /// <summary>
    /// The landing and departing runways an ATIS names. A runway counts for landing when a landing or approach word
    /// stands shortly before it ("LANDING RWY 27R", "ILS RY 31R", "VISUAL APCH RY 31L"), for departing after a
    /// departure word ("DEPG RWYS 22R, 31L"), for both after both ("LNDG AND DEPG RWY 4") or when it is plainly
    /// "in use" ("RWY 27 IN USE"; an arrival or departure ATIS counts that for its own side only). Everything after
    /// the FAA's "NOTAMS" is left out, and so is a runway said to be closed or out of service.
    /// </summary>
    public static (List<string> landing, List<string> departing) Runways(string? text, string kind = "")
    {
        var landing = new List<string>();
        var departing = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return (landing, departing);
        string upper = text.ToUpperInvariant();
        int notams = Regex.Match(upper, @"\bNOTAMS?\b|\bNOTICE TO AIR").Index;
        if (notams > 0) upper = upper[..notams];
        var tokens = Regex.Matches(upper, @"[A-Z0-9]+|/|\.|,").Select(m => m.Value).ToList();
        bool arr = false, dep = false;
        int modeAt = -100;
        bool runwaySinceMode = false;
        for (int i = 0; i < tokens.Count; i++)
        {
            string t = tokens[i];
            if (t == ".") { arr = dep = false; modeAt = -100; continue; }
            bool isArr = ArrivalWords.Contains(t), isDep = DepartureWords.Contains(t);
            // "VIS 26R": an approach kind with the runway straight after it. Only a designator that is plainly a
            // runway counts (a side letter, or the end of the item), never "VIS 10 KM"
            if (ApproachKinds.Contains(t) && kind != "departure" && i + 1 < tokens.Count)
            {
                int k = i + 1;
                string bare = Designator(tokens, ref k);
                bool plain = bare.Length > 0 && (char.IsLetter(bare[^1]) || k >= tokens.Count || tokens[k] is "," or "." or "AND");
                if (plain && !tokens.Skip(k).Take(3).Any(NotInUseWords.Contains))
                {
                    landing.Add(bare);
                    arr = true; dep = false; modeAt = k - 1; runwaySinceMode = true;
                    i = k - 1;
                    continue;
                }
            }
            if (isArr || isDep)
            {
                // "LNDG AND DEPG": the second word joins the first; otherwise a new word replaces what came before
                bool joins = i > 0 && tokens[i - 1] == "AND" && !runwaySinceMode && i - modeAt <= 3;
                // words of one side run on ("VISUAL APCH", "ILS APPROACH"): they keep the side
                if (!joins && !(isArr && arr && !dep) && !(isDep && dep && !arr)) { arr = dep = false; }
                if (isArr) arr = true; else dep = true;
                modeAt = i;
                runwaySinceMode = false;
                continue;
            }
            if (!RunwayWords.Contains(t)) continue;
            var found = new List<string>();
            int j = i + 1;
            if (j < tokens.Count && tokens[j] == ",") j++;   // the FAA writes "DEPG RWYS, 26L, 27R"
            while (j < tokens.Count)
            {
                string d = Designator(tokens, ref j);
                if (d.Length == 0) break;
                found.Add(d);
                if (j + 1 < tokens.Count && tokens[j] is "AND" or "/" or "," && Designator(tokens, j + 1).Length > 0) { j++; continue; }
                break;
            }
            if (found.Count == 0) continue;
            var after = tokens.Skip(j).Take(3).ToList();
            bool notInUse = after.Any(NotInUseWords.Contains);
            bool moded = (arr || dep) && i - modeAt <= ModeReach;
            bool inUse = after.Count >= 2 && after[0] == "IN" && after[1] == "USE";
            if (!notInUse)
            {
                // an ATIS for one side only speaks for that side, whatever word led in ("XPECT RNAV OFF THE GROUND
                // DEPTG RWY 26L" in a departure ATIS is no landing runway)
                if (moded && kind == "departure") departing.AddRange(found);
                else if (moded && kind == "arrival") landing.AddRange(found);
                else if (moded) { if (arr) landing.AddRange(found); if (dep) departing.AddRange(found); }
                else if (inUse)
                {
                    if (kind != "departure") landing.AddRange(found);
                    if (kind != "arrival") departing.AddRange(found);
                }
            }
            runwaySinceMode = true;
            modeAt = moded ? i : modeAt;   // a list goes on: "ILS RWY 22L, RWY 22R"
            i = j - 1;
        }
        return (landing.Distinct().ToList(), departing.Distinct().ToList());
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
}
