using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>
/// Pure: the pilot's month or year, wrapped: the flights, hours and miles, the aircraft, airports and routes they
/// flew most, the new airports and countries, the longest flight, the smoothest and the hardest landing, the busiest
/// day, what they earned, a title for the kind of pilot they were, the change on the period before, and (when the
/// airline's log covers the whole period) where they came among the airline's pilots. Everything from the pilot's own
/// flights the app already keeps (and the airline log it keeps for the standings): no FS Airlines request.
/// </summary>
public static class FsaWrapped
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public const double EarthNm = 21_600, MoonNm = 207_000;

    /// <summary>A month: its first instant, the next month's, and its name ("November 2026").</summary>
    public static (DateTime from, DateTime to, string name) Month(int year, int month)
    {
        var from = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc);
        return (from, from.AddMonths(1), from.ToString("MMMM yyyy", Inv));
    }

    /// <summary>A year: its first instant, the next year's, and its name ("2026").</summary>
    public static (DateTime from, DateTime to, string name) Year(int year)
    {
        var from = new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        return (from, from.AddYears(1), year.ToString(Inv));
    }

    /// <param name="history">The pilot's whole history (to tell new airports and countries, and the period before).</param>
    /// <param name="airlineLog">The airline's recent flights, for the ranking; null to leave it out.</param>
    public static List<string> Build(IReadOnlyList<FsaAirlineFlight> history, DateTime from, DateTime to, string name,
        DateTime prevFrom, string prevName, IReadOnlyList<FsaAirlineFlight>? airlineLog, int pilotId,
        Func<string, string> airportName, Func<string, string?> countryOf, Func<string, string> typeName)
    {
        bool In(FsaAirlineFlight f, DateTime a, DateTime b) => f.When is { } w && w >= a && w < b;
        var mine = history.Where(f => In(f, from, to)).OrderBy(f => f.When).ToList();
        var l = new List<string>();
        if (mine.Count == 0) return l;
        var before = history.Where(f => f.When is { } w && w < from).ToList();
        double hours = mine.Sum(f => f.Hours), nm = mine.Sum(f => f.Distance);
        int pax = mine.Sum(f => f.Passengers);
        double cargo = mine.Sum(f => f.CargoKg + f.PackagesKg);

        l.Add($"Your {name}, wrapped.");
        l.Add($"You flew {Count(mine.Count, "flight")} and {Hrs(hours)}, covering {nm:N0} nautical miles: " + Distance(nm) + ".");
        if (pax > 0 || cargo > 0)
            l.Add("You carried " + string.Join(" and ", new[] { pax > 0 ? Count(pax, "passenger") : "", cargo > 0 ? FsaWeight.Text(Math.Round(cargo)) + " of cargo and packages" : "" }.Where(x => x.Length > 0)) + ".");

        var types = mine.Where(f => f.AircraftType.Trim().Length > 0).GroupBy(f => f.AircraftType.Trim().ToUpperInvariant())
            .Select(g => (type: g.Key, n: g.Count(), h: g.Sum(x => x.Hours))).OrderByDescending(x => x.h).ThenByDescending(x => x.n).ToList();
        if (types.Count > 0)
        {
            var t = types[0];
            l.Add($"Your aircraft of the {(IsYear(from, to) ? "year" : "month")}: the {typeName(t.type)}, {Count(t.n, "flight")} and {Hrs(t.h)}."
                  + (types.Count > 1 ? $" You flew {Count(types.Count, "type")} in all." : ""));
        }

        var visits = mine.SelectMany(f => new[] { f.Dep, f.Arr }).Select(a => a.Trim().ToUpperInvariant()).Where(a => a.Length > 0)
            .GroupBy(a => a).Select(g => (icao: g.Key, n: g.Count())).OrderByDescending(x => x.n).ThenBy(x => x.icao, StringComparer.Ordinal).ToList();
        if (visits.Count > 0) l.Add($"Your most visited airport: {airportName(visits[0].icao)}, {Count(visits[0].n, "visit")}. You saw {Count(visits.Count, "airport")}.");

        var seenBefore = before.SelectMany(f => new[] { f.Dep, f.Arr }).Select(a => a.Trim().ToUpperInvariant()).ToHashSet();
        var newAirports = visits.Select(v => v.icao).Where(a => !seenBefore.Contains(a)).ToList();
        if (newAirports.Count > 0 && before.Count > 0)
            l.Add($"New to you: {Count(newAirports.Count, "airport")}" + ", " + FsaCompetition.Names(newAirports.Take(5).Select(airportName).ToList())
                  + (newAirports.Count > 5 ? $" and {newAirports.Count - 5} more" : "") + ".");
        var countriesBefore = seenBefore.Select(countryOf).Where(c => c != null).ToHashSet();
        var newCountries = visits.Select(v => countryOf(v.icao)).Where(c => c != null && !countriesBefore.Contains(c)).Distinct().Select(c => c!).ToList();
        if (newCountries.Count > 0 && before.Count > 0)
            l.Add($"New countries: {FsaCompetition.Names(newCountries.Take(6).ToList())}" + (newCountries.Count > 6 ? $" and {newCountries.Count - 6} more" : "") + ".");

        var route = mine.GroupBy(f => (f.Dep.Trim().ToUpperInvariant(), f.Arr.Trim().ToUpperInvariant())).Select(g => (g.Key, n: g.Count()))
            .OrderByDescending(x => x.n).First();
        if (route.n >= 2) l.Add($"Your favourite route: {airportName(route.Key.Item1)} to {airportName(route.Key.Item2)}, flown {Times(route.n)}.");

        var longest = mine.MaxBy(f => f.Hours)!;
        l.Add($"Your longest flight: {airportName(longest.Dep)} to {airportName(longest.Arr)}, {Hrs(longest.Hours)}" + (longest.Number.Trim().Length > 0 ? $" ({longest.Number.Trim()})" : "") + ".");

        var landed = mine.Where(f => f.LandingVs != 0).ToList();
        if (landed.Count > 0)
        {
            var soft = landed.MinBy(f => Math.Abs(f.LandingVs))!;
            var hard = landed.MaxBy(f => Math.Abs(f.LandingVs))!;
            int avg = (int)Math.Round(landed.Average(f => Math.Abs(f.LandingVs)));
            l.Add($"Your smoothest landing: {Math.Abs(soft.LandingVs)} feet per minute at {airportName(soft.Arr)}. Average landing {avg} feet per minute, {FlightDebrief.LandingWord(avg)}.");
            if (landed.Count > 1 && Math.Abs(hard.LandingVs) > 300)
                l.Add($"And the one we don't talk about: {Math.Abs(hard.LandingVs)} feet per minute at {airportName(hard.Arr)}.");
        }

        var days = mine.GroupBy(f => f.When!.Value.Date).Select(g => (day: g.Key, n: g.Count(), h: g.Sum(x => x.Hours))).OrderByDescending(x => x.n).ThenByDescending(x => x.h).ToList();
        if (days[0].n >= 2) l.Add($"Your busiest day: {days[0].day.ToString("dddd d MMMM", Inv)}, {Count(days[0].n, "flight")}.");
        if (IsYear(from, to))
        {
            var months = mine.GroupBy(f => f.When!.Value.Month).Select(g => (m: g.Key, h: g.Sum(x => x.Hours))).OrderByDescending(x => x.h).First();
            l.Add($"Your busiest month: {new DateTime(from.Year, months.m, 1).ToString("MMMM", Inv)}, {Hrs(months.h)}.");
        }

        var night = mine.Count(f => f.DepTime >= 0 && (f.DepTime >= 2200 || f.DepTime < 500));
        if (mine.Count >= 4 && night * 2 >= mine.Count) l.Add($"Night owl: {night} of your departures were between 10 at night and 5 in the morning, UTC.");

        double pay = mine.Sum(f => f.Salary), earned = mine.Sum(f => f.Earned);
        if (pay > 0 || earned > 0)
            l.Add("Money: " + string.Join(", ", new[] { pay > 0 ? $"you earned {Math.Round(pay):N0} v$" : "", earned > 0 ? $"and made the airline {Math.Round(earned):N0} v$" : "" }.Where(x => x.Length > 0)) + ".");
        var rated = mine.Where(f => f.Rating > 0).ToList();
        if (rated.Count > 0) l.Add($"Average FS Airlines rating: {rated.Average(f => f.Rating).ToString("0.#", Inv)} percent.");

        l.Add("Your title: " + Title(mine, visits.Count, newCountries.Count, landed, route.n) + ".");

        var prev = history.Where(f => In(f, prevFrom, from)).ToList();
        if (prev.Count > 0)
        {
            double dh = hours - prev.Sum(f => f.Hours);
            l.Add(Math.Abs(dh) < 0.5 ? $"About the same flying as {prevName}."
                : dh > 0 ? $"{Hrs(dh)} more than {prevName}." : $"{Hrs(-dh)} less than {prevName}.");
        }
        else if (before.Count == 0) l.Add("Your first flights with the airline. Welcome aboard.");

        if (airlineLog is { Count: > 0 } log && log.Min(f => f.When ?? DateTime.MaxValue) <= from)
        {
            var ranks = log.Where(f => In(f, from, to)).GroupBy(f => f.PilotId).Select(g => (id: g.Key, h: g.Sum(x => x.Hours))).OrderByDescending(x => x.h).ToList();
            int place = ranks.FindIndex(r => r.id == pilotId);
            if (place >= 0 && ranks.Count >= 3)
                l.Add(place == 0 ? $"Most hours of all {ranks.Count} pilots who flew. Top of the airline."
                    : $"You came {Ordinal(place + 1)} of {ranks.Count} pilots by hours flown.");
        }
        return l;
    }

    private static bool IsYear(DateTime from, DateTime to) => (to - from).TotalDays > 300;

    /// <summary>The kind of pilot the period shows, from the most striking figure.</summary>
    public static string Title(IReadOnlyList<FsaAirlineFlight> flights, int airports, int newCountries, IReadOnlyList<FsaAirlineFlight> landed, int favouriteRouteFlights)
    {
        double avgHours = flights.Average(f => f.Hours);
        int avgLanding = landed.Count > 0 ? (int)Math.Round(landed.Average(f => Math.Abs(f.LandingVs))) : 999;
        if (landed.Count >= 3 && avgLanding <= 120) return "The Butter Chef, landings so soft the passengers asked if we had arrived";
        if (avgHours >= 6) return "The Long-Hauler, more time over the ocean than on the ground";
        if (newCountries >= 4 || airports >= 15) return "The Globetrotter, collecting airports like stamps";
        if (favouriteRouteFlights >= 4 && favouriteRouteFlights * 2 >= flights.Count) return "The Commuter, who could fly that route with eyes shut";
        if (flights.Count >= 20) return "The Workhorse, always on the roster";
        if (avgHours <= 1.2) return "The Island Hopper, short sectors and quick turns";
        return "The Steady Hand, quietly getting the job done";
    }

    private static string Distance(double nm) =>
        nm >= MoonNm ? $"{nm / MoonNm:0.#} times the way to the Moon"
        : nm >= EarthNm ? $"{nm / EarthNm:0.#} times around the world"
        : $"{Math.Round(nm / EarthNm * 100)} percent of the way around the world";

    private static string Hrs(double h)
    {
        int m = (int)Math.Round(h * 60);
        int hh = m / 60, mm = m % 60;
        return hh == 0 ? $"{mm} minutes" : $"{hh} {(hh == 1 ? "hour" : "hours")}" + (mm > 0 ? $" {mm} minutes" : "");
    }

    private static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n:N0} {what}s";
    private static string Times(int n) => n == 2 ? "twice" : $"{n} times";
    private static string Ordinal(int n) => n + (n % 100 is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });
}
