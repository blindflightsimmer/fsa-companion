using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>A place in the pilot's passport: an airport or a country, when they first went there, and how often.</summary>
public sealed record PassportPlace(string Key, DateTime? First, int Flights, IReadOnlyList<string> Airports);

/// <summary>One aircraft type in the pilot's logbook: flights, hours, and the first and last time they flew it.</summary>
public sealed record TypeLog(string Type, int Flights, double Hours, DateTime? First, DateTime? Last);

/// <summary>
/// Pure: the pilot's passport (every airport and country they have flown to or from, with the day of the first
/// visit), their hours on each aircraft type, and what a just-filed flight added to either — all from the pilot's own
/// FS Airlines flights (getFlightReports for the pilot: the whole career, the same totals as the profile — 875 flights
/// and 3,046.6 hours both ways, checked 2026-12-01). No extra FS Airlines requests. Countries are counted the way the
/// country challenges count them (<see cref="FsaChallenges.CountryForCount"/>): one per country, from the airport's
/// ICAO code.
/// </summary>
public static class FsaPassport
{
    /// <summary>Back in a type after this long away is worth a word.</summary>
    public const int BackAfterDays = 60;

    private static readonly double[] TypeHourMarks = { 10, 25, 50, 100, 250, 500, 1000, 2000, 3000 };
    private static readonly int[] PassengerMarks = { 10_000, 25_000, 50_000, 100_000, 250_000, 500_000, 1_000_000 };

    /// <summary>Every airport the pilot has flown from or to, first visit first.</summary>
    public static List<PassportPlace> Airports(IEnumerable<FsaAirlineFlight> history)
    {
        var first = new Dictionary<string, DateTime?>(StringComparer.OrdinalIgnoreCase);
        var count = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in history)
            foreach (var icao in new[] { f.Dep, f.Arr }.Select(x => x.Trim().ToUpperInvariant()).Where(x => x.Length > 0).Distinct())
            {
                count[icao] = count.GetValueOrDefault(icao) + 1;
                if (!first.TryGetValue(icao, out var seen) || Earlier(f.When, seen)) first[icao] = f.When;
            }
        return first.Select(kv => new PassportPlace(kv.Key, kv.Value, count[kv.Key], new[] { kv.Key }))
            .OrderBy(p => p.First ?? DateTime.MaxValue).ThenBy(p => p.Key, StringComparer.Ordinal).ToList();
    }

    /// <summary>Every country the pilot has flown from or to, first visit first, each with its airports.</summary>
    public static List<PassportPlace> Countries(IEnumerable<FsaAirlineFlight> history, Func<string, string?> countryOf)
    {
        var byCountry = new Dictionary<string, (DateTime? first, int flights, List<string> airports)>(StringComparer.OrdinalIgnoreCase);
        foreach (var ap in Airports(history))
        {
            if (countryOf(ap.Key) is not { Length: > 0 } c) continue;
            var e = byCountry.TryGetValue(c, out var x) ? x : (null, 0, new List<string>());
            e.airports.Add(ap.Key);
            byCountry[c] = (e.first == null || Earlier(ap.First, e.first) ? ap.First : e.first, e.flights + ap.Flights, e.airports);
        }
        return byCountry.Select(kv => new PassportPlace(kv.Key, kv.Value.first, kv.Value.flights, kv.Value.airports))
            .OrderBy(p => p.First ?? DateTime.MaxValue).ThenBy(p => p.Key, StringComparer.Ordinal).ToList();
    }

    /// <summary>Every aircraft type in the logbook, most hours first.</summary>
    public static List<TypeLog> Types(IEnumerable<FsaAirlineFlight> history) =>
        history.Where(f => f.AircraftType.Trim().Length > 0)
            .GroupBy(f => f.AircraftType.Trim().ToUpperInvariant())
            .Select(g => new TypeLog(g.Key, g.Count(), g.Sum(f => f.Hours),
                g.Where(f => f.When != null).Select(f => f.When).DefaultIfEmpty().Min(), g.Where(f => f.When != null).Select(f => f.When).DefaultIfEmpty().Max()))
            .OrderByDescending(t => t.Hours).ThenBy(t => t.Type, StringComparer.Ordinal).ToList();

    // ------------------------------------------------------------------ after a flight

    /// <summary>
    /// What a just-filed flight added to the pilot's own record, for the debrief's "Your milestones": a new airport
    /// (and how many that makes), a new country, a first flight in a type or the first back in one after
    /// <see cref="BackAfterDays"/> days, hours on a type, the career milestones (flights, hours, distance, passengers)
    /// and an anniversary with the airline. Firsts wait for <see cref="FsaCompetition.MinHistoryForRecords"/> earlier
    /// flights, or a new pilot's every flight would be one.
    /// </summary>
    public static List<string> FlightNews(IReadOnlyList<FsaAirlineFlight> history, FsaAirlineFlight mine,
        Func<string, string?> countryOf, Func<string, string> airportName, Func<string, string>? typeName = null)
    {
        typeName ??= t => t;
        var said = new List<string>();
        var prev = history.Where(f => f.Id != mine.Id).ToList();
        bool established = prev.Count >= FsaCompetition.MinHistoryForRecords;

        // places: the arrival, then the departure (a flight from an airport reached some other way than by flying)
        var airportsBefore = new HashSet<string>(prev.SelectMany(f => new[] { f.Dep.Trim(), f.Arr.Trim() }), StringComparer.OrdinalIgnoreCase);
        var countriesBefore = new HashSet<string>(airportsBefore.Select(countryOf).Where(c => c is { Length: > 0 })!, StringComparer.OrdinalIgnoreCase);
        int airportCount = airportsBefore.Count, countryCount = countriesBefore.Count;
        foreach (var icao in new[] { mine.Arr.Trim(), mine.Dep.Trim() }.Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (airportsBefore.Contains(icao)) continue;
            airportsBefore.Add(icao);
            airportCount++;
            if (established) said.Add($"A new airport for you: {airportName(icao)}, your {Ordinal(airportCount)}.");
            if (countryOf(icao) is { Length: > 0 } country && countriesBefore.Add(country))
            {
                countryCount++;
                if (established) said.Add($"Your first time in {country}: your {Ordinal(countryCount)} country.");
            }
        }

        // the type
        string type = mine.AircraftType.Trim();
        if (type.Length > 0)
        {
            var onType = prev.Where(f => Same(f.AircraftType, type)).ToList();
            if (onType.Count == 0)
            {
                if (established) said.Add($"Your first flight in the {typeName(type)}.");
            }
            else if (mine.When is { } w && onType.Where(f => f.When != null).Select(f => f.When!.Value).DefaultIfEmpty().Max() is var last
                     && last != default && (w - last).TotalDays >= BackAfterDays)
                said.Add($"Back in the {typeName(type)} after {Ago(w - last)}.");
            double hb = onType.Sum(f => f.Hours), ha = hb + mine.Hours;
            foreach (var m in TypeHourMarks)
                if (hb < m && ha >= m) said.Add(Inv($"Milestone: {m:N0} hours on the {typeName(type)}!"));
        }

        // the career: flights, hours and distance (FsaCompetition's), and passengers
        said.AddRange(FsaCompetition.Milestones(history, mine));
        int pb = prev.Sum(f => f.Passengers), pa = pb + mine.Passengers;
        foreach (var m in PassengerMarks)
            if (pb < m && pa >= m) said.Add(Inv($"Milestone: {m:N0} passengers carried with the airline!"));

        // an anniversary: the first flight since a whole number of years from the pilot's first
        if (mine.When is { } when && history.Where(f => f.When != null).Select(f => f.When!.Value).DefaultIfEmpty().Min() is var firstEver && firstEver != default)
        {
            DateTime? lastBefore = prev.Where(f => f.When != null && f.When < when).Select(f => f.When).DefaultIfEmpty().Max();
            for (int years = 1; firstEver.AddYears(years) <= when; years++)
            {
                var day = firstEver.AddYears(years);
                if (lastBefore is { } lb && lb >= day) continue;
                said.Add($"{(years == 1 ? "One year" : Inv($"{years} years"))} with the airline: your first flight was on {firstEver.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}.");
                break;
            }
        }
        return said;
    }

    // ------------------------------------------------------------------ the lists the Logbook shows

    /// <summary>The Passport window: a summary line, then each country, first visit first.</summary>
    public static List<string> PassportLines(IReadOnlyList<FsaAirlineFlight> history, Func<string, string?> countryOf, Func<string, string> airportName)
    {
        var airports = Airports(history);
        var countries = Countries(history, countryOf);
        if (airports.Count == 0) return new List<string> { "No flights on record yet. Your passport fills in as you fly." };
        var lines = new List<string>
        {
            Inv($"{airports.Count:N0} airports in {countries.Count:N0} countries") + (airports[0].First is { } d ? $", since {Day(d)}." : ".")
        };
        foreach (var c in countries)
        {
            string names = string.Join(", ", c.Airports.Take(5).Select(airportName)) + (c.Airports.Count > 5 ? Inv($" and {c.Airports.Count - 5} more") : "");
            lines.Add(Inv($"{Capital(c.Key)}: first visit {(c.First is { } f ? Day(f) : "date unknown")}, {c.Airports.Count} airport{(c.Airports.Count == 1 ? "" : "s")}: {names}."));
        }
        return lines;
    }

    /// <summary>The Airports visited window: every airport, first visit first, with how many flights touched it.</summary>
    public static List<string> AirportLines(IReadOnlyList<FsaAirlineFlight> history, Func<string, string> airportName)
    {
        var airports = Airports(history);
        if (airports.Count == 0) return new List<string> { "No flights on record yet." };
        return airports.Select((a, i) => Inv($"{i + 1}. {airportName(a.Key)}: first visit {(a.First is { } f ? Day(f) : "date unknown")}, {a.Flights} flight{(a.Flights == 1 ? "" : "s")}.")).ToList();
    }

    /// <summary>The Aircraft types window: each type, most hours first.</summary>
    public static List<string> TypeLines(IReadOnlyList<FsaAirlineFlight> history, DateTime nowUtc, Func<string, string>? typeName = null)
    {
        typeName ??= t => t;
        var types = Types(history);
        if (types.Count == 0) return new List<string> { "No flights on record yet." };
        return types.Select(t => Inv($"{typeName(t.Type)}: {FsaLeaderboard.Hours(t.Hours)}, {t.Flights:N0} flight{(t.Flights == 1 ? "" : "s")}") +
                                 (t.Last is { } l ? $", last flown {((nowUtc - l).TotalDays < 1 ? "today" : Ago(nowUtc - l) + " ago")}" : "") + ".").ToList();
    }

    // ------------------------------------------------------------------ words

    public static string Ordinal(int n)
    {
        int h = n % 100;
        string s = h is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
        return n.ToString("N0", CultureInfo.InvariantCulture) + s;
    }

    /// <summary>"3 months", "5 weeks", "2 years".</summary>
    public static string Ago(TimeSpan span)
    {
        double d = span.TotalDays;
        if (d >= 365) { int y = (int)(d / 365); return y == 1 ? "a year" : Inv($"{y} years"); }
        if (d >= 60) return Inv($"{(int)(d / 30.4)} months");
        if (d >= 14) return Inv($"{(int)(d / 7)} weeks");
        int days = Math.Max(1, (int)d);
        return days == 1 ? "a day" : Inv($"{days} days");
    }

    private static string Day(DateTime d) => d.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
    private static string Capital(string s) => s.Length > 0 ? char.ToUpperInvariant(s[0]) + s[1..] : s;
    private static bool Earlier(DateTime? a, DateTime? b) => a != null && (b == null || a < b);
    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
    private static string Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
}
