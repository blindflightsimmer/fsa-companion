using System.Globalization;
using System.Text.RegularExpressions;
using FsaCompanion.NavData;

namespace FsaCompanion.Services;

/// <summary>Where the weather for the asked time came from.</summary>
public enum WeatherAtTimeSource { Forecast, CurrentReport, None }

/// <summary>What a finding is about. AutolandNeeded is information only, never a warning.</summary>
public enum WeatherFindingKind
{
    Thunderstorm, Snow, FreezingRain, CrosswindNearLimit, CrosswindOverLimit, Windshear, StrongWind, AutolandNeeded,
}

/// <summary>How sure the forecast is of a finding, most certain first.</summary>
public enum WeatherCertainty { Prevailing, Temporary, Probable40, Probable30, Probable30Temporary }

/// <summary>One thing about the weather at the asked time that a pilot should know, as a whole sentence.</summary>
public sealed record WeatherFinding(WeatherFindingKind Kind, WeatherCertainty Certainty, string Words);

/// <summary>The weather at an airport at a given time.</summary>
/// <param name="Prevailing">The conditions planned on for that time (the worst of what applies from one hour before
/// to one hour after); null when <paramref name="Source"/> is None.</param>
/// <param name="Lines">The description in plain English, one fact per line: the conditions, each temporary or
/// probable change, then the likely runway. The findings' own words are NOT repeated here.</param>
/// <param name="LikelyRunway">The runway the forecast wind favours ("27L"); null without runway data.</param>
/// <param name="CrosswindKts">Across the likely runway, from the gust when one is forecast; null when it cannot be worked out.</param>
/// <param name="DeIcingLikely">Departures only: snow, freezing precipitation, or a reported temperature of 1 degree
/// or less with precipitation or freezing fog.</param>
public sealed record WeatherAtTime(WeatherAtTimeSource Source, DateTime WhenUtc, FsaTafPeriod? Prevailing,
    IReadOnlyList<WeatherFinding> Findings, IReadOnlyList<string> Lines,
    string? LikelyRunway, bool LikelyRunwayHasIls, int? CrosswindKts, bool DeIcingLikely);

/// <summary>
/// Pure: the forecast weather at an airport AT A GIVEN TIME (the landing time, or the departure time), as findings
/// and plain-English lines. The rules, every number a constant here:
/// <list type="bullet">
/// <item>The TAF is used when the time is inside its validity; else the METAR, as the prevailing condition, when the
/// time is within <see cref="ReportHours"/> hours of now; else nothing ("No forecast covers your landing time.").</item>
/// <item>EASA's planning rule (AMC3 CAT.OP.MPA.182 table 1): the forecast is taken from <see cref="WindowHours"/>
/// hour before to one hour after the time. An FM period applies from its start; a BECMG deterioration from the START
/// of its change period and an improvement from its END, so during the change the worse of old and new counts,
/// element by element. A TEMPO or PROB period (not PROB TEMPO) of a PERSISTENT phenomenon (fog, mist, haze, dust,
/// precipitation that is not a shower or thunderstorm) counts as prevailing for snow, freezing rain and low
/// visibility; showers, thunderstorms and wind keep the period's own certainty.</item>
/// <item>Crosswind: across the runway <see cref="FsaRunwayPicker"/> picks for the forecast wind, from the GUST when
/// there is one; the limit is <see cref="DryCrosswindLimitKts"/> knots, <see cref="WetCrosswindLimitKts"/> when rain
/// or snow is forecast (general figures: there is no table per aircraft type). Within
/// <see cref="NearLimitKts"/> knots under the limit is "near".</item>
/// <item>Strong wind: <see cref="FsaWeatherCheck.PoorWindKts"/> knots or gusts of <see cref="FsaWeatherCheck.PoorGustKts"/>.</item>
/// <item>Visibility under <see cref="AutolandVisibilityMetres"/> metres or cloud under <see cref="AutolandCeilingFeet"/>
/// feet is INFORMATION ONLY (the owner's ruling: these pilots fly ILS autolands): one calm line, arrivals only.</item>
/// </list>
/// </summary>
public static class FsaWeatherAtTime
{
    public const double WindowHours = 1, ReportHours = 2;
    public const int DryCrosswindLimitKts = 35, WetCrosswindLimitKts = 30, NearLimitKts = 5,
        AutolandVisibilityMetres = 550, AutolandCeilingFeet = 200, DeIcingTemperatureC = 1, MentionCrosswindKts = 5;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <param name="metar">The airport's latest report: the fallback when no forecast covers the time, and the only
    /// source of temperature (for de-icing).</param>
    /// <param name="runways">The airport's runways; null or empty leaves the runway and crosswind out.</param>
    /// <param name="aircraftIcao">Not used yet: the crosswind limits are general ones.</param>
    /// <param name="arrival">True for a landing time, false for a departure time.</param>
    public static WeatherAtTime Assess(FsaTaf? taf, string? metar, DateTime whenUtc, DateTime nowUtc,
        IReadOnlyList<Runway>? runways, string? aircraftIcao, bool arrival)
    {
        _ = aircraftIcao;
        DateTime lo = whenUtc.AddHours(-WindowHours), hi = whenUtc.AddHours(WindowHours);
        bool nearNow = Math.Abs((whenUtc - nowUtc).TotalHours) <= ReportHours;
        var report = nearNow ? FromMetar(metar, whenUtc) : null;

        FsaTafPeriod? prevailing = null;
        var changes = new List<FsaTafPeriod>();
        var source = WeatherAtTimeSource.None;
        if (taf != null && whenUtc >= taf.FromUtc && whenUtc <= taf.ToUtc)
        {
            foreach (var (from, to, state) in Timeline(taf))
                if (from < hi && to > lo) prevailing = prevailing == null ? state : Worst(prevailing, state);
            if (prevailing != null)
            {
                source = WeatherAtTimeSource.Forecast;
                changes = taf.Periods.Where(p => p.Kind is FsaTafPeriodKind.Temporary or FsaTafPeriodKind.Probable && p.FromUtc < hi && p.ToUtc > lo)
                    .OrderBy(p => p.FromUtc).ThenBy(p => CertaintyOf(p)).ToList();
            }
        }
        if (prevailing == null && report != null)
        {
            prevailing = report.State;
            source = WeatherAtTimeSource.CurrentReport;
        }
        if (prevailing == null)
            return new WeatherAtTime(WeatherAtTimeSource.None, whenUtc, null, Array.Empty<WeatherFinding>(),
                new[] { arrival ? "No forecast covers your landing time." : "No forecast covers your departure time." }, null, false, null, false);

        var usable = Usable(runways, arrival);
        var found = new List<WeatherFinding>();
        Find(found, prevailing, prevailing, WeatherCertainty.Prevailing, "", promote: false, usable, arrival, whole: true);
        foreach (var p in changes)
            Find(found, p, prevailing, CertaintyOf(p), Prefix(p), promote: Promotes(p), usable, arrival, whole: false);
        // one kind at several certainties: only the most certain; and "near the limit" says nothing beside "over the limit"
        var findings = found.GroupBy(f => f.Kind).Select(g => g.OrderBy(f => f.Certainty).First()).OrderBy(f => f.Kind).ToList();
        if (findings.FirstOrDefault(f => f.Kind == WeatherFindingKind.CrosswindOverLimit) is { } over)
            findings.RemoveAll(f => f.Kind == WeatherFindingKind.CrosswindNearLimit && f.Certainty >= over.Certainty);

        var lines = new List<string>();
        string time = whenUtc.ToString("HH:mm", Inv);
        string described = string.Join(", ", Describe(prevailing));
        lines.Add((source == WeatherAtTimeSource.Forecast ? $"Forecast for {time} UTC: " : $"Latest report, used for {time} UTC: ")
            + (described.Length > 0 ? described : "nothing significant") + ".");
        foreach (var p in changes)
            if (string.Join(", ", Describe(p)) is { Length: > 0 } words) lines.Add(Capital(Prefix(p) + words + "."));

        string? runway = null;
        bool ils = false;
        int? crosswind = null;
        if (usable.Count > 0 && Picked(usable, prevailing) is { } pick)
        {
            runway = pick.RunwayID;
            ils = HasIls(pick);
            string name = RunwayWords(pick.RunwayID);
            string line = !arrival ? $"Likely runway {name}." : ils ? $"Likely runway {name}, with an ILS." : $"Likely runway {name}. Runway {name} has no ILS.";
            if (Across(prevailing, pick) is { } x)
            {
                crosswind = x.knots;
                // under 5 knots is not worth a sentence
                if (x.knots >= MentionCrosswindKts) line += $" Crosswind {x.knots.ToString(Inv)} knots{(x.gust ? " in gusts" : "")}.";
            }
            lines.Add(line);
        }

        bool deIcing = false;
        if (!arrival)
        {
            // what is prevailing, at times, or 40 percent likely; a 30 percent chance is not "likely"
            var states = new List<FsaTafPeriod> { prevailing };
            states.AddRange(changes.Where(p => CertaintyOf(p) <= WeatherCertainty.Probable40));
            bool cold = report?.TemperatureC is int t && t <= DeIcingTemperatureC;
            deIcing = states.Any(s => IsSnow(s.Weather) || IsFreezingRain(s.Weather)
                || cold && (IsWet(s.Weather) || Tokens(s.Weather).Any(k => k.Contains("FZ") && k.Contains("FG"))));
        }
        return new WeatherAtTime(source, whenUtc, prevailing, findings, lines, runway, ils, crosswind, deIcing);
    }

    // ---- the forecast as spans of prevailing conditions ----

    /// <summary>The base, FM and BECMG periods as spans of what counts: during a BECMG's change period the worse of
    /// old and new, element by element (a deterioration from its start, an improvement from its end).</summary>
    private static List<(DateTime from, DateTime to, FsaTafPeriod state)> Timeline(FsaTaf taf)
    {
        var spans = new List<(DateTime, DateTime, FsaTafPeriod)>();
        FsaTafPeriod? current = null;
        var chain = taf.Periods.Where(p => p.Kind is FsaTafPeriodKind.Base or FsaTafPeriodKind.From or FsaTafPeriodKind.Becoming)
            .OrderBy(p => p.FromUtc).ThenBy(p => p.Kind).ToList();
        for (int i = 0; i < chain.Count; i++)
        {
            var p = chain[i];
            // a period ends where the next begins, whatever end the service gave it (a base period followed at once
            // by a BECMG was given the end of the whole forecast: YSSY, 2026-12-11)
            DateTime to = i + 1 < chain.Count && chain[i + 1].FromUtc < p.ToUtc ? chain[i + 1].FromUtc : p.ToUtc;
            if (p.Kind == FsaTafPeriodKind.Becoming && current != null && p.BecomesUtc is { } done && done > p.FromUtc)
            {
                var changing = Worst(current, p);
                // the next period can begin before this change is complete: what counts then stays the worse of the two
                if (done >= to) { spans.Add((p.FromUtc, to, changing)); current = changing; continue; }
                spans.Add((p.FromUtc, done, changing));
                spans.Add((done, to, p));
            }
            else spans.Add((p.FromUtc, to, p));
            current = p;
        }
        return spans;
    }

    /// <summary>The worse of two conditions, element by element: the stronger wind (by gust, else mean), the lower
    /// visibility and ceiling, the weather of both.</summary>
    private static FsaTafPeriod Worst(FsaTafPeriod a, FsaTafPeriod b)
    {
        static int Strength(FsaTafPeriod p) => p.WindKts == null ? -1 : Math.Max(p.WindKts ?? 0, p.GustKts ?? 0);
        var wind = Strength(b) > Strength(a) ? b : a;
        var cloud = b.CeilingFt is int cb && (a.CeilingFt is not int ca || cb < ca) ? b : a;
        return a with
        {
            WindDir = wind.WindDir, WindKts = wind.WindKts, GustKts = wind.GustKts,
            VisibilityMetres = a.VisibilityMetres is int va && b.VisibilityMetres is int vb ? Math.Min(va, vb) : a.VisibilityMetres ?? b.VisibilityMetres,
            Weather = string.Join(" ", Tokens(a.Weather).Concat(Tokens(b.Weather)).Distinct()),
            CeilingFt = cloud.CeilingFt, CeilingCover = cloud.CeilingCover,
            HasCb = a.HasCb || b.HasCb,
            WindshearFt = a.WindshearFt is int wa && b.WindshearFt is int wb ? Math.Min(wa, wb) : a.WindshearFt ?? b.WindshearFt,
        };
    }

    // ---- certainty ----

    private static WeatherCertainty CertaintyOf(FsaTafPeriod p) => p.Kind switch
    {
        FsaTafPeriodKind.Temporary => p.Probability is not int pr ? WeatherCertainty.Temporary : pr >= 40 ? WeatherCertainty.Probable40 : WeatherCertainty.Probable30Temporary,
        FsaTafPeriodKind.Probable => p.Probability >= 40 ? WeatherCertainty.Probable40 : WeatherCertainty.Probable30,
        _ => WeatherCertainty.Prevailing,
    };

    private static string Prefix(FsaTafPeriod p) => p.Kind switch
    {
        FsaTafPeriodKind.Temporary => p.Probability is int pr ? $"{pr.ToString(Inv)} percent chance, at times: " : "at times: ",
        FsaTafPeriodKind.Probable => $"{(p.Probability ?? 30).ToString(Inv)} percent chance: ",
        _ => "",
    };

    /// <summary>EASA: a TEMPO or PROB period on its own (not PROB TEMPO) of a persistent phenomenon applies in full;
    /// persistent here means the period forecasts no shower and no thunderstorm.</summary>
    private static bool Promotes(FsaTafPeriod p) =>
        (p.Kind == FsaTafPeriodKind.Probable || p.Kind == FsaTafPeriodKind.Temporary && p.Probability == null)
        && !p.HasCb && !Tokens(p.Weather).Any(k => k.Contains("SH") || k.Contains("TS"));

    // ---- findings ----

    /// <param name="p">The period looked at: the prevailing conditions (<paramref name="whole"/>), or a temporary or
    /// probable change carrying only what changes.</param>
    private static void Find(List<WeatherFinding> found, FsaTafPeriod p, FsaTafPeriod prevailing, WeatherCertainty certainty, string prefix,
        bool promote, IReadOnlyList<Runway> runways, bool arrival, bool whole)
    {
        void Add(WeatherFindingKind kind, string sentence, bool persistent = false) =>
            found.Add(new WeatherFinding(kind, persistent && promote ? WeatherCertainty.Prevailing : certainty, Capital(prefix + sentence + ".")));

        var tokens = Tokens(p.Weather);
        var storms = tokens.Where(k => k.Contains("TS")).ToList();
        if (storms.Count > 0) Add(WeatherFindingKind.Thunderstorm, WeatherWords(string.Join(" ", storms)));
        else if (p.HasCb) Add(WeatherFindingKind.Thunderstorm, "thunderstorm cloud");

        var snow = tokens.Where(k => Pairs(k).Any(c => c is "SN" or "SG")).ToList();
        if (snow.Count > 0) Add(WeatherFindingKind.Snow, WeatherWords(string.Join(" ", snow)), persistent: true);

        var freezing = tokens.Where(k => IsFreezingRain(k)).ToList();
        if (freezing.Count > 0) Add(WeatherFindingKind.FreezingRain, WeatherWords(string.Join(" ", freezing)), persistent: true);

        // the wind of this period, or the prevailing wind under this period's weather
        var windOf = p.WindKts != null ? p : prevailing;
        bool wet = IsWet(p.Weather) || IsWet(prevailing.Weather);
        bool changed = whole || p.WindKts != null || IsWet(p.Weather) && !IsWet(prevailing.Weather);
        if (changed && runways.Count > 0 && Picked(runways, windOf) is { } pick && Across(windOf, pick) is { } x)
        {
            int limit = wet ? WetCrosswindLimitKts : DryCrosswindLimitKts;
            string what = $"crosswind {x.knots.ToString(Inv)} knots{(x.gust ? " in gusts" : "")} on runway {RunwayWords(pick.RunwayID)}";
            string of = $"the {limit.ToString(Inv)} knot limit{(wet ? " for a wet runway" : "")}";
            if (x.knots > limit) Add(WeatherFindingKind.CrosswindOverLimit, $"{what}, over {of}");
            else if (x.knots >= limit - NearLimitKts) Add(WeatherFindingKind.CrosswindNearLimit, $"{what}, near {of}");
        }

        if (p.WindshearFt is int shear) Add(WeatherFindingKind.Windshear, shear > 0 ? $"wind shear at {shear.ToString("N0", Inv)} feet" : "wind shear");

        if (p.WindKts is int mean && (mean >= FsaWeatherCheck.PoorWindKts || p.GustKts >= FsaWeatherCheck.PoorGustKts))
            Add(WeatherFindingKind.StrongWind, WindWords(p)!);

        if (arrival)
        {
            var low = new List<string>();
            if (p.VisibilityMetres is int vis && vis < AutolandVisibilityMetres) low.Add("visibility " + FsaWeatherCheck.Visibility(vis));
            if (p.CeilingFt is int ceiling && ceiling < AutolandCeilingFeet) low.Add($"cloud at {ceiling.ToString("N0", Inv)} feet");
            if (low.Count > 0) Add(WeatherFindingKind.AutolandNeeded, string.Join(" and ", low) + ": an autoland will be needed", persistent: true);
        }
    }

    // ---- runway and crosswind ----

    private static bool HasIls(Runway r) => r.ILSFreq > 0 && r.ILSHasGlideslope;

    /// <summary>The runways open for this use; all of them when the data marks none as usable.</summary>
    private static IReadOnlyList<Runway> Usable(IReadOnlyList<Runway>? runways, bool arrival)
    {
        if (runways == null || runways.Count == 0) return Array.Empty<Runway>();
        var open = runways.Where(r => !r.IsClosed && (arrival ? r.IsLanding : r.IsTakeoff)).ToList();
        return open.Count > 0 ? open : runways;
    }

    private static Runway? Picked(IReadOnlyList<Runway> runways, FsaTafPeriod p) =>
        FsaRunwayPicker.Pick(runways, p.WindKts is int kts ? (p.WindDir ?? -1, kts) : null)?.runway;

    /// <summary>The wind across the runway, whole knots, from the gust when there is one; null with no wind, a
    /// variable direction, or a wind too light to choose a runway by.</summary>
    private static (int knots, bool gust)? Across(FsaTafPeriod p, Runway runway)
    {
        if (p.WindKts is not int mean || p.WindDir is not int dir || dir < 0 || mean <= FsaRunwayPicker.CalmKts) return null;
        bool gust = p.GustKts is int g && g > mean;
        return ((int)Math.Round(FsaFlyNextWeather.CrosswindComponent(dir, gust ? p.GustKts!.Value : mean, runway.Heading)), gust);
    }

    /// <summary>"27L" as "27 left", so a screen reader does not say "27 L".</summary>
    public static string RunwayWords(string runwayId)
    {
        var m = Regex.Match(runwayId.Trim().ToUpperInvariant(), @"^(\d{1,2})([LRC])$");
        return !m.Success ? runwayId.Trim() : m.Groups[1].Value + m.Groups[2].Value switch { "L" => " left", "R" => " right", _ => " centre" };
    }

    // ---- words ----

    /// <summary>What a period says, in the order a pilot reads it: wind, visibility (under 5 kilometres), weather,
    /// the cloud ceiling, wind shear. Only what the period carries.</summary>
    private static List<string> Describe(FsaTafPeriod p)
    {
        var parts = new List<string>();
        if (WindWords(p) is { } wind) parts.Add(wind);
        if (p.VisibilityMetres is int vis && vis < 5000) parts.Add("visibility " + FsaWeatherCheck.Visibility(vis));
        if (WeatherWords(p.Weather) is { Length: > 0 } weather) parts.Add(weather);
        if (p.CeilingFt is int feet)
        {
            string height = feet.ToString("N0", Inv);
            parts.Add(p.CeilingCover switch
            {
                "BKN" => $"broken cloud at {height} feet",
                "OVC" => $"overcast at {height} feet",
                "VV" => $"sky obscured, vertical visibility {height} feet",
                _ => $"cloud at {height} feet",
            });
        }
        if (p.HasCb && !Tokens(p.Weather).Any(k => k.Contains("TS"))) parts.Add("thunderstorm cloud");
        if (p.WindshearFt is int shear) parts.Add(shear > 0 ? $"wind shear at {shear.ToString("N0", Inv)} feet" : "wind shear");
        return parts;
    }

    private static string? WindWords(FsaTafPeriod p)
    {
        if (p.WindKts is not int kts) return null;
        if (kts == 0) return "wind calm";
        string wind = p.WindDir is int dir && dir >= 0 ? $"wind {dir.ToString("000", Inv)} degrees at {kts.ToString(Inv)} knots" : $"variable wind at {kts.ToString(Inv)} knots";
        return wind + (p.GustKts is int g && g > kts ? $" gusting {g.ToString(Inv)}" : "");
    }

    /// <summary>Coded weather ("+TSRA BR") in the words <see cref="FsaMetarWords"/> uses everywhere else ("heavy
    /// thunderstorm with rain, mist"); empty when there is none.</summary>
    private static string WeatherWords(string weather)
    {
        if (string.IsNullOrWhiteSpace(weather)) return "";
        // read as the weather of a report with nothing else in it, so the vocabulary is the app's one
        var lines = FsaMetarWords.Metar("ZZZZ 010000Z " + weather);
        if (lines.Count == 0) return "";
        string words = lines[0].Replace("showers of in the vicinity", "showers in the vicinity");
        return char.ToLowerInvariant(words[0]) + words[1..];
    }

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    // ---- coded weather ----

    /// <summary>The weather groups AT the airport: "in the vicinity" ones are left out.</summary>
    private static List<string> Tokens(string? weather) =>
        (weather ?? "").ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(k => !k.StartsWith("VC", StringComparison.Ordinal)).ToList();

    private static IEnumerable<string> Pairs(string token)
    {
        string codes = token.TrimStart('+', '-');
        for (int i = 0; i + 1 < codes.Length; i += 2) yield return codes.Substring(i, 2);
    }

    private static bool IsSnow(string weather) => Tokens(weather).Any(k => Pairs(k).Any(c => c is "SN" or "SG"));

    private static bool IsFreezingRain(string weather) =>
        Tokens(weather).Any(k => Pairs(k).Contains("FZ") && Pairs(k).Any(c => c is "RA" or "DZ"));

    /// <summary>Rain or snow of any kind: what makes a runway wet.</summary>
    private static bool IsWet(string weather) =>
        Tokens(weather).Any(k => Pairs(k).Any(c => c is "RA" or "DZ" or "SN" or "SG" or "PL" or "GR" or "GS" or "UP"));

    // ---- the METAR as a prevailing condition ----

    private sealed record Report(FsaTafPeriod State, int? TemperatureC);

    /// <summary>The present weather of a METAR (not its trend or remarks) as one period; null when unreadable.</summary>
    private static Report? FromMetar(string? metar, DateTime whenUtc)
    {
        if (FsaWeatherCheck.Assess(metar) is not { } w) return null;
        var tokens = metar!.ToUpperInvariant().Split(new[] { ' ', '\n', '\r', '\t', '=' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        int cut = tokens.FindIndex(t => t is "TEMPO" or "BECMG" or "RMK" or "NOSIG");
        if (cut >= 0) tokens = tokens.Take(cut).ToList();
        string present = string.Join(" ", tokens);

        var weather = new List<string>();
        string cover = "";
        int? lowest = null, temperature = null;
        bool cb = false, sawWind = false, shear = false;
        foreach (string t in tokens)
        {
            if (Regex.IsMatch(t, @"^(\d{3}|VRB|/{3})\d{0,3}/*(G\d{2,3})?(KT|MPS)$")) { sawWind = true; continue; }
            if (!sawWind) continue;
            if (t == "WS") { shear = true; continue; }
            var cloud = Regex.Match(t, @"^(FEW|SCT|BKN|OVC|VV)(\d{3})(CB|TCU)?$");
            if (cloud.Success)
            {
                if (cloud.Groups[3].Value == "CB") cb = true;
                int feet = int.Parse(cloud.Groups[2].Value, Inv) * 100;
                if (cloud.Groups[1].Value is "BKN" or "OVC" or "VV" && (lowest is not int low || feet < low)) { lowest = feet; cover = cloud.Groups[1].Value; }
                continue;
            }
            var temp = Regex.Match(t, @"^(M)?(\d{2})/(M?\d{2})?$");
            if (temp.Success) { temperature = int.Parse(temp.Groups[2].Value, Inv) * (temp.Groups[1].Success ? -1 : 1); continue; }
            if (Regex.IsMatch(t, @"^([-+]|VC)?(?:MI|BC|PR|DR|BL|SH|TS|FZ|DZ|RA|SN|SG|PL|GR|GS|UP|BR|FG|FU|VA|DU|SA|HZ|PY|PO|SQ|FC|SS|DS)+$")) weather.Add(t);
        }
        var wind = FsaRunwayPicker.WindFromMetar(present);
        var state = new FsaTafPeriod(whenUtc, whenUtc, null, FsaTafPeriodKind.Base, null, w.WindKts == null ? null : wind?.dir ?? -1, w.WindKts, w.GustKts,
            w.VisibilityMetres, string.Join(" ", weather), w.CeilingFeet, cb, w.CeilingFeet == lowest ? cover : "", shear ? 0 : null);
        return new Report(state, temperature);
    }
}
