using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FsaCompanion.Services;

/// <summary>What a challenge asks of a flight, and how many such flights complete it. Every field is optional; a
/// flight qualifies when it meets all that are set.</summary>
public sealed class FsaChallengeGoal
{
    // ---- each flight ----
    public string[]? Arrive { get; set; }
    public string[]? Depart { get; set; }
    /// <summary>Between the two lists, either way round.</summary>
    public string[][]? Between { get; set; }
    public string[]? ArriveCountries { get; set; }
    public string[]? DepartCountries { get; set; }
    public string[]? ArriveContinents { get; set; }
    /// <summary>Between the two continents, either way round.</summary>
    public string[]? BetweenContinents { get; set; }
    public bool Domestic { get; set; }
    /// <summary>ICAO type codes or their beginnings: "B74" is any 747.</summary>
    public string[]? Aircraft { get; set; }
    public double? MinDistanceNm { get; set; }
    public double? MaxDistanceNm { get; set; }
    public double? MinHours { get; set; }
    public int? MaxLandingFpm { get; set; }
    public int? MinPassengers { get; set; }
    /// <summary>Cargo and packages together, kilograms.</summary>
    public double? MinCargoKg { get; set; }
    public double? MinPackagesKg { get; set; }
    /// <summary>Off blocks between these UTC times (HHMM; may wrap past midnight).</summary>
    public int? DepUtcFrom { get; set; }
    public int? DepUtcTo { get; set; }
    public bool CrossesMidnightUtc { get; set; }
    /// <summary>A rating of 100: no penalties.</summary>
    public bool Clean { get; set; }

    // ---- how many ----
    public int Flights { get; set; } = 1;
    /// <summary>Different arrival airports among the qualifying flights.</summary>
    public int Distinct { get; set; }
    public int DistinctCountries { get; set; }
    public int DistinctContinents { get; set; }
    public double TotalHours { get; set; }
    /// <summary>This many qualifying flights on one UTC day.</summary>
    public int SameDay { get; set; }
}

/// <summary>A yearly window, month and day ("12-01" to "12-24"); it may run over the new year.</summary>
public sealed class FsaSeason
{
    public string From { get; set; } = "";
    public string To { get; set; } = "";
}

/// <summary>One challenge: a title, a story, the task in words, when it runs, and its goal.</summary>
public sealed class FsaChallenge
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Story { get; set; } = "";
    public string Task { get; set; } = "";
    public string Difficulty { get; set; } = "medium";
    /// <summary>"season" (with <see cref="Season"/>), "week", "month" or "always".</summary>
    public string Period { get; set; } = "always";
    public FsaSeason? Season { get; set; }
    /// <summary>For an any-time challenge added later: the day (yyyy-MM-dd) flights start to count, so it is a fresh
    /// goal for everyone. Never earlier than <see cref="FsaChallenges.LastingFrom"/>.</summary>
    public string? Since { get; set; }
    public FsaChallengeGoal Goal { get; set; } = new();
    /// <summary>Airports in the goal with short runways (under 6,000 feet): only small aircraft fit.</summary>
    public string[]? SmallOnly { get; set; }

    /// <summary>The note for the short-runway airports, or null with none.</summary>
    public string? SmallOnlyNote(Func<string, string> name) => SmallOnly is { Length: > 0 } s
        ? $"Short runway{(s.Length == 1 ? "" : "s")}, only for small aircraft such as the 737-600, A318, A319, A220 or E-jets: {string.Join(", ", s.Select(name))}."
        : null;

    public bool IsSmallOnly(string icao) => SmallOnly?.Contains(icao, StringComparer.OrdinalIgnoreCase) == true;
}

/// <summary>How far a pilot is with a challenge in its current window.</summary>
public sealed record FsaChallengeProgress(bool Done, DateTime? CompletedUtc, int Have, int Need, List<string> Lines);

/// <summary>
/// Pure: the airline challenges. Seasonal ones (Christmas in Lapland, the ski season, the Greek islands in summer),
/// rolling ones (this week, this month) and lasting ones (European capitals, around the world). Whether a pilot has
/// done one is worked out from flights alone, the airline's logbook rows, so the same check serves the pilot's own
/// progress and who in the airline has completed it, with no server of our own.
/// </summary>
public static class FsaChallenges
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static List<FsaChallenge> Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var arr = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement
                : doc.RootElement.TryGetProperty("challenges", out var wrapped) ? wrapped : default;
            if (arr.ValueKind != JsonValueKind.Array) return new();
            var list = new List<FsaChallenge>();
            foreach (var e in arr.EnumerateArray())
            {
                // one bad entry (a JSON null where text is expected, a wrong type) is skipped, never the whole list
                FsaChallenge? c;
                try { c = e.Deserialize<FsaChallenge>(Json); }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException) { continue; }
                if (c == null || string.IsNullOrWhiteSpace(c.Id) || string.IsNullOrWhiteSpace(c.Title)) continue;
                c.Story ??= "";
                c.Task ??= "";
                c.Difficulty = string.IsNullOrWhiteSpace(c.Difficulty) ? "medium" : c.Difficulty.Trim().ToLowerInvariant();
                c.Period = string.IsNullOrWhiteSpace(c.Period) ? "always" : c.Period.Trim().ToLowerInvariant();
                c.Goal ??= new FsaChallengeGoal();
                if (c.Period == "season" && (c.Season == null || string.IsNullOrWhiteSpace(c.Season.From) || string.IsNullOrWhiteSpace(c.Season.To))) continue;
                list.Add(c);
            }
            return list;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException) { return new(); }
    }

    /// <summary>The built-in list with a newer list laid over it: the same id replaces, a new one is added.</summary>
    public static List<FsaChallenge> Merge(IEnumerable<FsaChallenge> builtIn, IEnumerable<FsaChallenge>? newer)
    {
        var map = builtIn.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.Last());
        foreach (var c in newer ?? Enumerable.Empty<FsaChallenge>()) map[c.Id] = c;
        return map.Values.ToList();
    }

    // ---------------- when ----------------

    /// <summary>When the any-time challenges began: flights from before do not count, so they are a goal for everyone
    /// rather than already done by years of flying. A challenge's own <see cref="FsaChallenge.Since"/> can start later.</summary>
    public static readonly DateTime LastingFrom = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>The day an any-time challenge's flights start to count.</summary>
    public static DateTime LastingStart(FsaChallenge c) =>
        DateTime.TryParseExact(c.Since, "yyyy-MM-dd", Inv, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) && d > LastingFrom
            ? DateTime.SpecifyKind(d.Date, DateTimeKind.Utc) : LastingFrom;

    /// <summary>The window running at this moment, or null when the challenge is not on now.</summary>
    public static (DateTime from, DateTime to)? Window(FsaChallenge c, DateTime nowUtc)
    {
        switch (c.Period.ToLowerInvariant())
        {
            case "always": return nowUtc >= LastingStart(c) ? (LastingStart(c), DateTime.MaxValue) : null;
            case "week":
            {
                int back = ((int)nowUtc.DayOfWeek + 6) % 7;   // Monday
                var from = nowUtc.Date.AddDays(-back);
                return (from, from.AddDays(7).AddTicks(-1));
            }
            case "month":
            {
                var from = new DateTime(nowUtc.Year, nowUtc.Month, 1, 0, 0, 0, DateTimeKind.Utc);
                return (from, from.AddMonths(1).AddTicks(-1));
            }
            case "season":
                foreach (int y in new[] { nowUtc.Year - 1, nowUtc.Year })
                    if (SeasonIn(c, y) is { } w && w.from <= nowUtc && nowUtc <= w.to) return w;
                return null;
        }
        return null;
    }

    /// <summary>The next window that starts after this moment (seasonal challenges only).</summary>
    public static (DateTime from, DateTime to)? Next(FsaChallenge c, DateTime nowUtc)
    {
        if (c.Period.Equals("always", StringComparison.OrdinalIgnoreCase))
            return LastingStart(c) > nowUtc ? (LastingStart(c), DateTime.MaxValue) : null;
        if (!c.Period.Equals("season", StringComparison.OrdinalIgnoreCase)) return null;
        foreach (int y in new[] { nowUtc.Year, nowUtc.Year + 1 })
            if (SeasonIn(c, y) is { } w && w.from > nowUtc) return w;
        return null;
    }

    /// <summary>The season that starts in this year (ending in the next when it runs over the new year).</summary>
    private static (DateTime from, DateTime to)? SeasonIn(FsaChallenge c, int year)
    {
        if (c.Season == null || !MonthDay(c.Season.From, out int fm, out int fd) || !MonthDay(c.Season.To, out int tm, out int td)) return null;
        var from = Day(year, fm, fd);
        var to = Day(tm < fm || tm == fm && td < fd ? year + 1 : year, tm, td).AddDays(1).AddTicks(-1);
        return (from, to);
    }

    private static DateTime Day(int y, int m, int d) => new(y, m, Math.Min(d, DateTime.DaysInMonth(y, m)), 0, 0, 0, DateTimeKind.Utc);

    private static bool MonthDay(string s, out int m, out int d)
    {
        m = d = 0;
        var p = s.Split('-');
        return p.Length == 2 && int.TryParse(p[0], out m) && int.TryParse(p[1], out d) && m is >= 1 and <= 12 && d is >= 1 and <= 31;
    }

    public static bool IsActive(FsaChallenge c, DateTime nowUtc) => Window(c, nowUtc) != null;

    /// <summary>"until 24 December", "this week, until Sunday", "this month", "any time".</summary>
    public static string WhenWords(FsaChallenge c, DateTime nowUtc)
    {
        if (Window(c, nowUtc) is not { } w) return Next(c, nowUtc) is { } n
            ? n.to == DateTime.MaxValue ? $"from {n.from.Day} {n.from.ToString("MMMM yyyy", Inv)}" : $"from {n.from.Day} {n.from.ToString("MMMM", Inv)} to {n.to.Day} {n.to.ToString("MMMM", Inv)}"
            : "not running";
        return c.Period.ToLowerInvariant() switch
        {
            "always" => "any time",
            "week" => "this week, until Sunday",
            "month" => $"this month, until {w.to.Day} {w.to.ToString("MMMM", Inv)}",
            _ => $"until {w.to.Day} {w.to.ToString("MMMM", Inv)}" + (DaysLeft(w.to, nowUtc) is int d and <= 14 ? $", {d} {(d == 1 ? "day" : "days")} left" : ""),
        };
    }

    private static int DaysLeft(DateTime to, DateTime now) => Math.Max(0, (int)Math.Ceiling((to - now).TotalDays));

    // ---------------- does a flight qualify ----------------

    public static bool Qualifies(FsaChallengeGoal g, FsaAirlineFlight f)
    {
        string dep = f.Dep.ToUpperInvariant(), arr = f.Arr.ToUpperInvariant();
        if (g.Arrive is { Length: > 0 } && !g.Arrive.Contains(arr, StringComparer.OrdinalIgnoreCase)) return false;
        if (g.Depart is { Length: > 0 } && !g.Depart.Contains(dep, StringComparer.OrdinalIgnoreCase)) return false;
        if (g.Between is { Length: 2 } b && !(In(b[0], dep) && In(b[1], arr) || In(b[1], dep) && In(b[0], arr))) return false;
        string? depC = CountryForCount(dep), arrC = CountryForCount(arr);
        if (g.ArriveCountries is { Length: > 0 } && !g.ArriveCountries.Any(c => SameCountry(c, arrC))) return false;
        if (g.DepartCountries is { Length: > 0 } && !g.DepartCountries.Any(c => SameCountry(c, depC))) return false;
        if (g.Domestic && (depC == null || depC != arrC)) return false;
        string depK = ContinentOf(dep), arrK = ContinentOf(arr);
        if (g.ArriveContinents is { Length: > 0 } && !g.ArriveContinents.Contains(arrK, StringComparer.OrdinalIgnoreCase)) return false;
        if (g.BetweenContinents is { Length: 2 } bc && !(Eq(bc[0], depK) && Eq(bc[1], arrK) || Eq(bc[1], depK) && Eq(bc[0], arrK))) return false;
        if (g.Aircraft is { Length: > 0 } && !g.Aircraft.Any(a => f.AircraftType.StartsWith(a, StringComparison.OrdinalIgnoreCase))) return false;
        if (g.MinDistanceNm is double dn && f.Distance < dn) return false;
        if (g.MaxDistanceNm is double dx && (f.Distance <= 0 || f.Distance >= dx)) return false;   // "under 100": 100 is not under
        if (g.MinHours is double h && f.Hours < h) return false;
        if (g.MaxLandingFpm is int vs && (f.LandingVs == 0 || Math.Abs(f.LandingVs) >= vs)) return false;
        if (g.MinPassengers is int p && f.Passengers < p) return false;
        if (g.MinCargoKg is double cg && f.CargoKg + f.PackagesKg < cg) return false;
        if (g.MinPackagesKg is double pk && f.PackagesKg < pk) return false;
        if (g.DepUtcFrom is int from && g.DepUtcTo is int to)
        {
            if (f.DepTime < 0) return false;
            bool inside = from <= to ? f.DepTime >= from && f.DepTime <= to : f.DepTime >= from || f.DepTime <= to;
            if (!inside) return false;
        }
        if (g.CrossesMidnightUtc && (f.DepTime < 0 || f.ArrTime < 0 || f.ArrTime >= f.DepTime)) return false;
        if (g.Clean && f.Rating < 100) return false;
        return true;
    }

    /// <summary>
    /// The country an airport counts as for a challenge: one per country, so Hawaii, Alaska, Puerto Rico and the US
    /// Virgin Islands are the United States, the Canaries Spain, Brunei Brunei (not Malaysia), Reunion and Mayotte
    /// France (not Madagascar), and Uzbekistan, Tajikistan and Turkmenistan each themselves. Null when unknown.
    /// </summary>
    public static string? CountryForCount(string icao)
    {
        string c = icao.Trim().ToUpperInvariant();
        if (c.Length != 4) return null;
        if (c.StartsWith("WBS", StringComparison.Ordinal)) return "Brunei";
        if (c.StartsWith("FME", StringComparison.Ordinal) || c == "FMCZ") return "France";
        if (c.StartsWith("UTT", StringComparison.Ordinal)) return "Uzbekistan";
        if (c.StartsWith("UTD", StringComparison.Ordinal)) return "Tajikistan";
        if (c.StartsWith("UTA", StringComparison.Ordinal)) return "Turkmenistan";
        string? country = IcaoCountries.CountryOf(c);
        if (country == null) return null;
        if (country.EndsWith("United States", StringComparison.Ordinal) || c[..2] is "PH" or "PA" or "TJ" or "TI" or "PG") return "the United States";
        if (c[..2] == "GC") return "Spain";
        return country;
    }

    private static bool In(string[] list, string icao) => list.Contains(icao, StringComparer.OrdinalIgnoreCase);
    private static bool Eq(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static bool SameCountry(string wanted, string? actual) =>
        actual != null && (Eq(wanted, actual) || Eq("the " + wanted, actual) || Eq(wanted, "the " + actual));

    // ---------------- progress ----------------

    /// <summary>A pilot's progress in the window running now (or the window given): the qualifying flights in time
    /// order, the moment the goal was met, and lines saying what is done and what is left.</summary>
    public static FsaChallengeProgress Progress(FsaChallenge c, IEnumerable<FsaAirlineFlight> pilotFlights, DateTime nowUtc,
        Func<string, string>? airportName = null, (DateTime from, DateTime to)? window = null)
    {
        var w = window ?? Window(c, nowUtc) ?? (DateTime.MinValue, DateTime.MinValue);
        var g = c.Goal;
        var q = pilotFlights.Where(f => f.When is { } t && t >= w.from && t <= w.to && Qualifies(g, f)).OrderBy(f => f.When).ToList();
        airportName ??= i => i;

        // walk the flights in order, keeping running totals: the first moment every threshold is met is when it was
        // completed (one pass, so a long history stays quick)
        DateTime? done = null;
        var places = new HashSet<string>();
        var countries = new HashSet<string>();
        var continents = new HashSet<string>();
        var perDay = new Dictionary<DateTime, int>();
        int count = 0, bestDay = 0;
        double hours = 0;
        foreach (var f in q)
        {
            count++;
            places.Add(f.Arr.ToUpperInvariant());
            if (CountryForCount(f.Arr) is { } ctry) countries.Add(ctry);
            if (ContinentOf(f.Arr) is { Length: > 0 } k) continents.Add(k);
            hours += f.Hours;
            var day = f.When!.Value.Date;
            perDay[day] = perDay.GetValueOrDefault(day) + 1;
            bestDay = Math.Max(bestDay, perDay[day]);
            if (done == null
                && count >= Math.Max(1, g.Flights)
                && (g.Distinct <= 0 || places.Count >= g.Distinct)
                && (g.DistinctCountries <= 0 || countries.Count >= g.DistinctCountries)
                && (g.DistinctContinents <= 0 || continents.Count >= g.DistinctContinents)
                && (g.TotalHours <= 0 || hours >= g.TotalHours)
                && (g.SameDay <= 0 || bestDay >= g.SameDay))
                done = f.When;
        }
        var (have, need) = Measure(g, q);
        var lines = new List<string>();
        if (done is { } at) lines.Add($"Completed {at.Day} {at.ToString("MMMM", Inv)}.");
        else lines.Add(need > 1 ? $"Progress: {Math.Min(have, need)} of {need}." : "Not done yet.");
        if (g.Distinct > 0)
        {
            var visited = q.Select(f => f.Arr.ToUpperInvariant()).Distinct().ToList();
            if (visited.Count > 0) lines.Add("Visited: " + string.Join(", ", visited.Select(airportName)) + ".");
            if (g.Arrive is { Length: > 0 } && done == null)
            {
                var left = g.Arrive.Select(a => a.ToUpperInvariant()).Except(visited).ToList();
                if (left.Count > 0) lines.Add("Still to visit: " + string.Join(", ", left.Take(12).Select(airportName)) + (left.Count > 12 ? $", and {left.Count - 12} more" : "") + ".");
            }
        }
        if (g.DistinctCountries > 0)
        {
            if (countries.Count > 0) lines.Add("Countries: " + string.Join(", ", countries) + ".");
        }
        if (g.DistinctContinents > 0)
        {
            var conts = q.Select(f => ContinentOf(f.Arr)).Where(x => x.Length > 0).Distinct().ToList();
            if (conts.Count > 0) lines.Add("Continents: " + string.Join(", ", conts) + ".");
        }
        if (g.TotalHours > 0) lines.Add($"Hours flown: {q.Sum(f => f.Hours):0.#} of {g.TotalHours:0.#}.");
        return new FsaChallengeProgress(done != null, done, have, need, lines);
    }

    /// <summary>The headline count: what the goal mostly counts, done and needed.</summary>
    private static (int have, int need) Measure(FsaChallengeGoal g, List<FsaAirlineFlight> q)
    {
        if (g.Distinct > 0) return (q.Select(f => f.Arr.ToUpperInvariant()).Distinct().Count(), g.Distinct);
        if (g.DistinctCountries > 0) return (q.Select(f => CountryForCount(f.Arr)).Where(x => x != null).Distinct().Count(), g.DistinctCountries);
        if (g.DistinctContinents > 0) return (q.Select(f => ContinentOf(f.Arr)).Where(x => x.Length > 0).Distinct().Count(), g.DistinctContinents);
        if (g.TotalHours > 0) return ((int)Math.Floor(q.Sum(f => f.Hours)), (int)Math.Ceiling(g.TotalHours));
        if (g.SameDay > 0) return (q.Count == 0 ? 0 : q.GroupBy(f => f.When!.Value.Date).Max(d => d.Count()), g.SameDay);
        return (q.Count, Math.Max(1, g.Flights));
    }

    /// <summary>Who in the airline has completed it in this window, first first: pilot and when.</summary>
    public static List<(int pilotId, string pilot, DateTime when)> CompletedBy(FsaChallenge c, IEnumerable<FsaAirlineFlight> airline, DateTime nowUtc,
        (DateTime from, DateTime to)? window = null)
    {
        var list = new List<(int, string, DateTime)>();
        foreach (var g in airline.GroupBy(f => f.PilotId))
            if (Progress(c, g, nowUtc, null, window) is { Done: true, CompletedUtc: { } at })
                list.Add((g.Key, g.First().Pilot, at));
        return list.OrderBy(x => x.Item3).ToList();
    }

    /// <summary>The challenges this flight completed for its pilot (it was the flight that met the goal).</summary>
    public static List<FsaChallenge> CompletedByFlight(IEnumerable<FsaChallenge> challenges, IReadOnlyList<FsaAirlineFlight> pilotFlights, FsaAirlineFlight flight, DateTime nowUtc)
    {
        var list = new List<FsaChallenge>();
        if (flight.When is not { } when) return list;
        foreach (var c in challenges)
        {
            if (Window(c, when) is not { } w) continue;
            var p = Progress(c, pilotFlights, nowUtc, null, w);
            if (p.Done && p.CompletedUtc == when) list.Add(c);
        }
        return list;
    }

    // ---------------- where ----------------

    /// <summary>The continent of an airport from its ICAO code: Europe, Asia, Africa, North America, South America
    /// or Oceania; "" when unknown.</summary>
    public static string ContinentOf(string icao)
    {
        if (icao.Length < 2) return "";
        string c = icao.ToUpperInvariant();
        string two = c[..2];
        switch (two)
        {
            case "BI": case "BK": return "Europe";   // Iceland, Kosovo
            case "BG": return "North America";   // Greenland
            case "PH": case "PG": case "PK": case "PT": case "PW": case "PM": case "PL": case "PJ": return "Oceania";   // Hawaii and the Pacific
            case "GC": case "GE": return "Europe";   // the Canaries and Melilla: Spain, counted with Europe
            case "LL": case "LV": case "OJ": case "OS": case "OL": case "OI": case "OR": case "OB": case "OE": case "OM": case "OO": case "OT": case "OK": case "OA": case "OP":
                return "Asia";
            case "UK": case "UM": case "UL": case "UU": case "UW": case "UR": return "Europe";   // Ukraine, Belarus, western Russia
            case "UB": case "UG": case "UD": case "UA": case "UT": case "UC": return "Asia";
        }
        return c[0] switch
        {
            'E' or 'L' => "Europe",
            'K' or 'C' or 'M' or 'T' or 'P' => "North America",
            'S' => "South America",
            'D' or 'F' or 'G' or 'H' => "Africa",
            'O' or 'V' or 'W' or 'Z' or 'R' or 'U' => "Asia",
            'Y' or 'N' or 'A' => "Oceania",
            _ => "",
        };
    }

    // ---------------- flights for a challenge ----------------

    /// <summary>
    /// The flights the challenge can be flown with, still to do: for a route challenge (between two lists) every
    /// pairing both ways, those from <paramref name="here"/> first; for a list of places, each one not yet visited
    /// (any departure). Empty for a challenge not about named places (countries, continents, how it is flown).
    /// </summary>
    public static List<FsaChallengeLeg> Legs(FsaChallenge c, IReadOnlyCollection<string> visited, string? here)
    {
        var g = c.Goal;
        var legs = new List<FsaChallengeLeg>();
        if (g.Between is { Length: 2 } b)
        {
            foreach (var x in b[0]) foreach (var y in b[1]) { legs.Add(new(x.ToUpperInvariant(), y.ToUpperInvariant())); legs.Add(new(y.ToUpperInvariant(), x.ToUpperInvariant())); }
            return legs.Distinct().OrderByDescending(l => string.Equals(l.Dep, here, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        if (g.Arrive is { Length: > 0 } a)
        {
            bool counts = g.Distinct > 0 || g.DistinctCountries > 0;
            var countriesDone = visited.Select(CountryForCount).Where(x => x != null).ToHashSet();
            foreach (var arr in a.Select(x => x.ToUpperInvariant()).Distinct())
            {
                if (counts && visited.Contains(arr)) continue;
                if (g.DistinctCountries > 0 && CountryForCount(arr) is { } ct && countriesDone.Contains(ct)) continue;
                if (string.Equals(arr, here, StringComparison.OrdinalIgnoreCase)) continue;   // already there: fly to another
                legs.Add(new(g.Depart is { Length: 1 } d ? d[0].ToUpperInvariant() : null, arr));
            }
        }
        return legs;
    }

    /// <summary>
    /// A suggested order for a challenge counting places: from where the pilot is, each time to the nearest place
    /// still to visit that the schedule reaches directly, else the nearest one as a charter. "Copenhagen to Oslo
    /// (BVI12), then Oslo to Stockholm (BVI34), then Stockholm to Helsinki (no scheduled flight: a charter)."
    /// Null when there is nothing to order.
    /// </summary>
    public static string? Tour(FsaChallenge c, IReadOnlyList<FsaRoute> routes, string? here, IReadOnlyCollection<string> visited,
        Func<string, (double lat, double lon)?> position, Func<string, string> name)
    {
        var g = c.Goal;
        if (g.Arrive is not { Length: > 1 } || g.Distinct <= 1 || string.IsNullOrWhiteSpace(here)) return null;
        var left = g.Arrive.Select(x => x.ToUpperInvariant()).Distinct().Where(x => !visited.Contains(x)).ToList();
        int need = Math.Max(0, g.Distinct - visited.Count(v => g.Arrive.Contains(v, StringComparer.OrdinalIgnoreCase)));
        if (need == 0 || left.Count == 0) return null;
        string at = here.ToUpperInvariant();
        double Dist(string a, string b) => position(a) is { } p && position(b) is { } q ? FsaFuelCheck.Nm(p.lat, p.lon, q.lat, q.lon) : double.MaxValue;
        var steps = new List<string>();
        string home = at;
        for (int i = 0; i < need && left.Count > 0; i++)
        {
            // where the pilot starts counts only as a landing there: kept for the end, when nothing else is left
            var pool = left.Count > 1 ? left.Where(t => t != home).ToList() : left;
            var direct = pool.Select(t => (t, r: routes.FirstOrDefault(r => r.Dep.Equals(at, StringComparison.OrdinalIgnoreCase) && r.Arr.Equals(t, StringComparison.OrdinalIgnoreCase) && r.FlightType != 1)))
                .Where(x => x.r != null).OrderBy(x => Dist(at, x.t)).FirstOrDefault();
            string next = direct.r != null ? direct.t : pool.OrderBy(t => Dist(at, t)).First();
            steps.Add(direct.r != null ? $"{name(at)} to {name(next)} ({direct.r.Number})" : $"{name(at)} to {name(next)} (no scheduled flight: a charter)");
            left.Remove(next);
            at = next;
        }
        return "Suggested order: " + string.Join(", then ", steps) + ".";
    }

    /// <summary>Whether the challenge is about where to fly (so a schedule route can be found for it).</summary>
    public static bool IsAboutPlaces(FsaChallengeGoal g) =>
        g.Arrive is { Length: > 0 } || g.Between is { Length: 2 } || g.ArriveCountries is { Length: > 0 } || g.ArriveContinents is { Length: > 0 }
        || g.BetweenContinents is { Length: 2 } || g.Depart is { Length: > 0 } || g.DepartCountries is { Length: > 0 } || g.Domestic || g.DistinctCountries > 0
        || g.DistinctContinents > 0;

    /// <summary>Whether a flight from one airport to another counts for the parts of the goal about places (where it
    /// leaves from and goes to, countries, continents); how it is flown is not judged here.</summary>
    public static bool PlaceQualifies(FsaChallengeGoal g, string dep, string arr)
    {
        var places = new FsaChallengeGoal
        {
            Arrive = g.Arrive, Depart = g.Depart, Between = g.Between, ArriveCountries = g.ArriveCountries, DepartCountries = g.DepartCountries,
            ArriveContinents = g.ArriveContinents, BetweenContinents = g.BetweenContinents, Domestic = g.Domestic,
        };
        return Qualifies(places, new FsaAirlineFlight(0, 0, "", "", dep, arr, null, "", 0, 0, 0, 0, 0, 0, 0, 100, 0));
    }

    /// <summary>A schedule route fits the parts of the goal a route can show: where it goes, its distance, its
    /// time, and the aircraft types it allows. (How the flight is flown, landed or loaded is up to the pilot.)</summary>
    public static bool RouteFits(FsaChallengeGoal g, FsaRoute r, double distanceNm)
    {
        var placeGoal = new FsaChallengeGoal
        {
            Arrive = g.Arrive, Depart = g.Depart, Between = g.Between, ArriveCountries = g.ArriveCountries, DepartCountries = g.DepartCountries,
            ArriveContinents = g.ArriveContinents, BetweenContinents = g.BetweenContinents, Domestic = g.Domestic,
            MinDistanceNm = g.MinDistanceNm, MaxDistanceNm = g.MaxDistanceNm,
            MinHours = g.MinHours is double h && r.DurationMinutes > 0 ? h : null,
        };
        var pseudo = new FsaAirlineFlight(0, 0, "", r.Number, r.Dep, r.Arr, null, "", r.DurationMinutes / 60.0, distanceNm, 0, 0, 0, 0, 0, 100, 0);
        if (!Qualifies(placeGoal, pseudo)) return false;
        if (g.Aircraft is { Length: > 0 } && r.AircraftTypes.Trim().Length > 0
            && !g.Aircraft.Any(a => r.AircraftTypes.Split(new[] { ',', ' ', ';', '/' }, StringSplitOptions.RemoveEmptyEntries).Any(t => t.StartsWith(a, StringComparison.OrdinalIgnoreCase))))
            return false;
        return true;
    }

    /// <summary>
    /// Flights in the airline's schedule that count towards the challenge, best first: from where the pilot is, then
    /// with one connection from there, then from elsewhere (the pilot is offered the move first), nearest first. For
    /// a challenge counting different places, places already visited are left out. At most <paramref name="max"/>.
    /// </summary>
    public static List<FsaChallengeOption> Options(FsaChallenge c, IReadOnlyList<FsaRoute> routes, string? location,
        Func<string, (double lat, double lon)?> position, IReadOnlyCollection<string> visited, Func<string, string> name, int max = 15)
    {
        var g = c.Goal;
        double Dist(FsaRoute r) => position(r.Dep) is { } a && position(r.Arr) is { } b ? FsaFuelCheck.Nm(a.lat, a.lon, b.lat, b.lon) : 0;
        bool countsPlaces = g.Distinct > 0 || g.DistinctCountries > 0 || g.DistinctContinents > 0;
        var visitedCountries = visited.Select(CountryForCount).Where(x => x != null).ToHashSet();
        var visitedContinents = visited.Select(ContinentOf).Where(x => x.Length > 0).ToHashSet();
        bool New(FsaRoute r)
        {
            if (!countsPlaces) return true;
            if (g.DistinctCountries > 0) return CountryForCount(r.Arr) is { } ct && !visitedCountries.Contains(ct);
            if (g.DistinctContinents > 0) return !visitedContinents.Contains(ContinentOf(r.Arr));
            return !visited.Contains(r.Arr.ToUpperInvariant());
        }
        var fits = routes.Where(r => RouteFits(g, r, Dist(r)) && New(r)).ToList();
        var list = new List<FsaChallengeOption>();
        string here = (location ?? "").ToUpperInvariant();
        string Small(FsaRoute r) => c.IsSmallOnly(r.Arr) ? " Short runway: small aircraft only." : "";
        foreach (var r in fits.Where(r => r.Dep.Equals(here, StringComparison.OrdinalIgnoreCase)))
            list.Add(new FsaChallengeOption(r, null, $"{r.Number}: {name(r.Dep)} to {name(r.Arr)}, from where you are.{Small(r)}"));
        if (here.Length == 4 && IsAboutPlaces(g))
        {
            var starts = fits.Select(r => r.Dep.ToUpperInvariant()).ToHashSet();
            foreach (var first in routes.Where(r => r.Dep.Equals(here, StringComparison.OrdinalIgnoreCase) && starts.Contains(r.Arr.ToUpperInvariant())))
            {
                var then = fits.FirstOrDefault(r => r.Dep.Equals(first.Arr, StringComparison.OrdinalIgnoreCase));
                if (then != null && list.All(o => o.Route.Id != first.Id))
                    list.Add(new FsaChallengeOption(first, then, $"{first.Number}: {name(first.Dep)} to {name(first.Arr)}, then {then.Number} on to {name(then.Arr)}.{Small(then)}"));
            }
        }
        var origin = here.Length == 4 ? position(here) : null;
        foreach (var r in fits.Where(r => !r.Dep.Equals(here, StringComparison.OrdinalIgnoreCase))
                     .OrderBy(r => origin is { } o && position(r.Dep) is { } d ? FsaFuelCheck.Nm(o.lat, o.lon, d.lat, d.lon) : double.MaxValue))
        {
            if (list.Count >= max) break;
            list.Add(new FsaChallengeOption(r, null, $"{r.Number}: {name(r.Dep)} to {name(r.Arr)}, leaving from {name(r.Dep)} (you are moved there first).{Small(r)}"));
        }
        return list.Take(max).ToList();
    }
}

/// <summary>One flight a challenge can be flown with: from an airport (null when any departure will do) to one.</summary>
public sealed record FsaChallengeLeg(string? Dep, string Arr);

/// <summary>A flight towards a challenge: the route to book, the onward one when it needs a connection, and a line.</summary>
public sealed record FsaChallengeOption(FsaRoute Route, FsaRoute? Then, string Line);
