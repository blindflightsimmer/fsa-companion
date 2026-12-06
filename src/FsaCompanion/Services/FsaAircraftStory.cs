using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>What the story needs to know about places, handed in so that this class has no database in it.</summary>
/// <param name="Place">An airport as it is said: "Kastrup (EKCH)", or the code alone when its name is not known.</param>
/// <param name="Position">Where an airport is; null when the navigation database is missing or lacks it.</param>
/// <param name="Country">The country an airport is in; null when not known.</param>
/// <param name="Continent">The continent an airport is on; empty when not known.</param>
public sealed record AircraftStoryPlaces(
    Func<string, string> Place,
    Func<string, (double lat, double lon)?> Position,
    Func<string, string?> Country,
    Func<string, string> Continent);

/// <summary>
/// Pure: one aircraft's story, a sentence or two per line, from its row in the fleet list and the airline's kept
/// logbook. The flights are matched BY AIRCRAFT ID, never by registration or type. Facts only: a line whose data is
/// missing is left out. FS Airlines gives no build or purchase date (the website's aircraft export has "total
/// flights" and "total hours", read 2026-11-29, and nothing dated but the last flight and the last maintenance), so
/// the first flight in the logbook is never called the aircraft's age. A touchdown of 0 is "not recorded" and is
/// ignored. The money is the report's income as it is (<see cref="FsaAirlineFlight.Earned"/>).
/// </summary>
public static class FsaAircraftStory
{
    /// <param name="typeName">The type as the Fleet tab says it ("Airbus A320neo (A20N)").</param>
    /// <param name="fleetName">The fleet's name; empty when not known.</param>
    /// <param name="airlineLog">The airline's whole kept logbook (every aircraft); null when it could not be read.</param>
    public static List<string> Lines(FsaAircraft a, string typeName, string fleetName, IReadOnlyList<FsaAirlineFlight>? airlineLog,
        DateTime nowUtc, AircraftStoryPlaces places)
    {
        var l = new List<string>();
        var log = airlineLog ?? Array.Empty<FsaAirlineFlight>();
        // oldest first; a flight with no time keeps its place by its report number
        var mine = log.Where(f => f.AircraftId == a.Id && a.Id != 0).OrderBy(f => f.When ?? DateTime.MinValue).ThenBy(f => f.Id).ToList();
        var dated = mine.Where(f => f.When != null).ToList();
        DateTime? logOldest = log.Where(f => f.When != null).Select(f => f.When!.Value).Cast<DateTime?>().Min();

        l.Add(Identity(a, typeName, fleetName, places));

        // ---- age ----
        string age = "FS Airlines gives no build or purchase date, so its true age is not known.";
        if (a.TotalFlights > 0 || a.TotalHours > 0)
        {
            var parts = new List<string>();
            if (a.TotalFlights > 0) parts.Add(Count(a.TotalFlights, "flight"));
            if (a.TotalHours > 0) parts.Add(Inv($"{Math.Round(a.TotalHours):N0} hour{S((int)Math.Round(a.TotalHours))}"));
            age += $" FS Airlines counts {string.Join(" and ", parts)} for it in all.";
        }
        l.Add(age);
        if (a.LeasedFrom.Any(char.IsLetter) && a.LeasedFrom.Trim().ToLowerInvariant() is not ("none" or "n/a" or "no" or "null")) l.Add($"It is leased from {a.LeasedFrom}.");

        if (airlineLog == null)
        {
            l.Add("The airline's logbook could not be read, so there is no more to tell for now.");
            return l;
        }
        if (mine.Count == 0)
        {
            l.Add("It has no flights in the airline's logbook" + (logOldest is { } o ? $", which goes back to {Day(o)}." : "."));
            if (a.LastFlightUtc is { } lf) l.Add($"FS Airlines says it last flew on {Day(lf)}.");
            if (Closing(a, mine, null, nowUtc, places) is { } c0) l.Add(c0);
            return l;
        }
        if (dated.Count > 0 && logOldest is { } oldest)
            l.Add($"First seen in the airline's logbook on {Day(dated[0].When!.Value)}. The logbook only goes back to {Day(oldest)}, so it may well be older.");

        // ---- work ----
        double hours = mine.Sum(f => Math.Max(0, f.Hours)), nm = mine.Sum(f => Math.Max(0, f.Distance)), earned = mine.Sum(f => f.Earned);
        string work = $"In the logbook it has flown {Count(mine.Count, "flight")}";
        if (hours > 0) work += (nm > 0 ? ", " : " and ") + FsaLeaderboard.Hours(hours);
        if (nm > 0) work += Inv($" and {nm:N0} nautical miles");
        l.Add(work + ".");
        if (earned > 0) l.Add(Inv($"It earned the airline {earned:N0} v$."));
        if (mine.Count > 1 && hours > 0)
            l.Add($"Its average flight is {FsaLeaderboard.Hours(hours / mine.Count)}" + (nm > 0 ? Inv($", {nm / mine.Count:N0} nautical miles.") : "."));

        // ---- people: by pilot id (two pilots can share a name) ----
        var names = PilotNames(log);
        var pilots = mine.GroupBy(f => f.PilotId).Select(g => (id: g.Key, flights: g.Count(), last: g.Last())).ToList();
        var lastFlight = mine[^1];
        if (pilots.Count == 1)
            l.Add($"Only {names(pilots[0].id)} has flown it" + (lastFlight.When is { } w1 ? $", last on {Day(w1)}." : "."));
        else
        {
            int top = pilots.Max(p => p.flights);
            // a tie names them all, the one who flew it most recently first
            var most = pilots.Where(p => p.flights == top).OrderByDescending(p => mine.IndexOf(p.last)).Select(p => names(p.id)).ToList();
            string who = top == 1 ? "each of them once"
                : most.Count == 1 ? $"{most[0]} most, {Count(top, "flight")}"
                : $"{FsaCompetition.Names(most)} most, {Count(top, "flight")} each";
            l.Add($"{pilots.Count} different pilots have flown it, {who}.");
            l.Add($"Last flown by {names(lastFlight.PilotId)}" + (lastFlight.When is { } w2 ? $" on {Day(w2)}." : "."));
        }

        // ---- landings: 0 is "not recorded", never a smooth one ----
        var landed = mine.Where(f => f.LandingVs != 0).ToList();
        string Landing(FsaAirlineFlight f) =>
            $"{Math.Abs(f.LandingVs)} feet per minute, by {names(f.PilotId)} at {places.Place(Code(f.Arr))}" + (f.When is { } w ? $" on {Day(w)}." : ".");
        if (landed.Count == 1) l.Add("Its one recorded landing: " + Landing(landed[0]));
        else if (landed.Count > 1)
        {
            // a tie goes to the earlier flight: the one that set the mark
            var soft = landed.MinBy(f => Math.Abs(f.LandingVs))!;
            var hard = landed.MaxBy(f => Math.Abs(f.LandingVs))!;
            if (Math.Abs(soft.LandingVs) == Math.Abs(hard.LandingVs))
                l.Add($"Every one of its {landed.Count} recorded landings was at {Math.Abs(soft.LandingVs)} feet per minute.");
            else
            {
                l.Add("Smoothest recorded landing: " + Landing(soft));
                l.Add("Hardest recorded landing: " + Landing(hard));
            }
        }

        // ---- where it has been ----
        var airports = mine.SelectMany(f => new[] { Code(f.Dep), Code(f.Arr) }).Where(x => x.Length > 0).Distinct().ToList();
        var countries = airports.Select(x => places.Country(x)).Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var continents = airports.Select(x => places.Continent(x)).Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (airports.Count > 0)
        {
            string been = $"It has been to {Count(airports.Count, "airport")}";
            if (countries.Count == 1) been += $", all in {countries[0]}";
            else if (countries.Count > 1) been += $" in {countries.Count} countries";
            if (continents.Count == 1 && countries.Count != 1) been += $", all in {continents[0]}";
            else if (continents.Count > 1) been += $", on {continents.Count} continents: {FsaCompetition.Names(continents!)}";
            l.Add(been + ".");
        }
        l.AddRange(Extremes(airports, places));

        var longest = mine.Where(f => f.Distance > 0).MaxBy(f => f.Distance) ?? mine.Where(f => f.Hours > 0).MaxBy(f => f.Hours);
        if (longest != null && mine.Count > 1)
        {
            var bits = new List<string>();
            if (longest.Distance > 0) bits.Add(Inv($"{longest.Distance:N0} nautical miles"));
            if (longest.Hours > 0) bits.Add(FsaLeaderboard.Hours(longest.Hours));
            l.Add($"Its longest flight: {places.Place(Code(longest.Dep))} to {places.Place(Code(longest.Arr))}, {string.Join(", ", bits)}" +
                  (longest.When is { } w ? $", on {Day(w)}." : "."));
        }

        // the route either way round; a tie goes to the one flown most recently
        var route = mine.Where(f => Code(f.Dep).Length > 0 && Code(f.Arr).Length > 0 && Code(f.Dep) != Code(f.Arr))
            .GroupBy(f => string.CompareOrdinal(Code(f.Dep), Code(f.Arr)) < 0 ? (Code(f.Dep), Code(f.Arr)) : (Code(f.Arr), Code(f.Dep)))
            .Select(g => (g.Key, n: g.Count(), last: mine.IndexOf(g.Last())))
            .OrderByDescending(r => r.n).ThenByDescending(r => r.last).FirstOrDefault();
        if (route.n >= 2)
            l.Add($"Its most-flown route is between {places.Place(route.Key.Item1)} and {places.Place(route.Key.Item2)}, {route.n} times.");

        var home = MostVisited(mine);
        if (home is { n: >= 2 })
            l.Add($"It lands most often at {places.Place(home.Value.icao)}, {home.Value.n} times.");

        if (mine.Count > 1) l.Add(Lately(mine, places));

        if (Closing(a, mine, home?.icao, nowUtc, places) is { } c) l.Add(c);
        return l;
    }

    /// <summary>"N0332YR, Airbus A320neo, in the Europe fleet. Standing at Kastrup (EKCH). Condition 97 percent."</summary>
    private static string Identity(FsaAircraft a, string typeName, string fleetName, AircraftStoryPlaces places)
    {
        string s = a.Registration.Length > 0 ? a.Registration : "This aircraft";
        if (a.Name.Length > 0) s += $" \"{a.Name}\"";
        if (typeName.Length > 0) s += $", {typeName}";
        if (fleetName.Length > 0)
            s += fleetName.EndsWith("fleet", StringComparison.OrdinalIgnoreCase) ? $", in the {fleetName}" : $", in the {fleetName} fleet";
        s += ".";
        if (a.Location.Length > 0) s += $" Standing at {places.Place(Code(a.Location))}.";
        if (a.Condition > 0) s += Inv($" Condition {a.Condition:0.#} percent.");
        string status = a.StatusText.Length > 0 ? a.StatusText : a.Status != 0 ? FsaAircraft.StatusWords(a.Status) : "";
        if (status.Length > 0 && !a.FreeForBooking) s += $" Status: {status.ToLowerInvariant()}.";
        return s;
    }

    /// <summary>Each pilot's name by id (the latest one the logbook has); a name two pilots share gets its pilot number.</summary>
    private static Func<int, string> PilotNames(IReadOnlyList<FsaAirlineFlight> log)
    {
        var byId = new Dictionary<int, string>();
        foreach (var f in log.OrderBy(f => f.When ?? DateTime.MinValue).ThenBy(f => f.Id))
            if (!string.IsNullOrWhiteSpace(f.Pilot)) byId[f.PilotId] = f.Pilot.Trim();
        var shared = byId.Values.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return id => !byId.TryGetValue(id, out var n) ? "an unnamed pilot" : shared.Contains(n) ? Inv($"{n} (pilot {id})") : n;
    }

    /// <summary>The airport it has landed at most; a tie goes to the one it landed at most recently. Null with no arrivals.</summary>
    private static (string icao, int n)? MostVisited(List<FsaAirlineFlight> mine)
    {
        var best = mine.Where(f => Code(f.Arr).Length > 0).GroupBy(f => Code(f.Arr))
            .Select(g => (icao: g.Key, n: g.Count(), last: mine.IndexOf(g.Last())))
            .OrderByDescending(x => x.n).ThenByDescending(x => x.last).FirstOrDefault();
        return best.icao == null ? null : (best.icao, best.n);
    }

    /// <summary>
    /// The furthest north and south, and east and west, of the airports whose position is known (two or more needed).
    /// East and west are told on the smallest arc of longitude that holds them all, so an aircraft that has crossed
    /// the date line has Fiji to its EAST of Japan, not its west; one that has been right round the world (no gap of
    /// 90 degrees anywhere) has neither.
    /// </summary>
    private static List<string> Extremes(List<string> airports, AircraftStoryPlaces places)
    {
        var l = new List<string>();
        var at = airports.OrderBy(x => x, StringComparer.Ordinal).Select(x => (icao: x, pos: places.Position(x))).Where(x => x.pos != null)
            .Select(x => (x.icao, lat: x.pos!.Value.lat, lon: Wrap(x.pos!.Value.lon))).ToList();
        if (at.Count < 2) return l;
        var north = at.MaxBy(x => x.lat);
        var south = at.MinBy(x => x.lat);
        if (north.icao != south.icao && north.lat > south.lat)
            l.Add($"Furthest north: {places.Place(north.icao)}. Furthest south: {places.Place(south.icao)}.");

        var byLon = at.OrderBy(x => x.lon).ToList();
        if (byLon[^1].lon - byLon[0].lon < 1e-9) return l;   // all on one meridian
        // the widest empty stretch of longitude: the arc that holds every airport starts just east of it
        int after = 0;
        double widest = -1;
        for (int i = 0; i < byLon.Count; i++)
        {
            int next = (i + 1) % byLon.Count;
            double gap = byLon[next].lon - byLon[i].lon + (next == 0 ? 360 : 0);
            if (gap > widest) { widest = gap; after = next; }
        }
        if (widest < 90) { l.Add("It has been right round the world, so it has no furthest east or west."); return l; }
        var west = byLon[after];
        var east = byLon[(after + byLon.Count - 1) % byLon.Count];
        l.Add($"Furthest east: {places.Place(east.icao)}. Furthest west: {places.Place(west.icao)}.");
        return l;
    }

    private static double Wrap(double lon) => lon > 180 ? lon - 360 : lon < -180 ? lon + 360 : lon;

    /// <summary>"Lately: Dublin (EIDW) to Kastrup (EKCH), then to Arlanda (ESSA), then from Oslo (ENGM) to Bergen (ENBR)."
    /// — its last four flights, oldest first.</summary>
    private static string Lately(List<FsaAirlineFlight> mine, AircraftStoryPlaces places)
    {
        var last = mine.Skip(Math.Max(0, mine.Count - 4)).ToList();
        string s = $"Lately: {places.Place(Code(last[0].Dep))} to {places.Place(Code(last[0].Arr))}";
        for (int i = 1; i < last.Count; i++)
            s += Code(last[i].Dep) == Code(last[i - 1].Arr)
                ? $", then to {places.Place(Code(last[i].Arr))}"
                : $", then from {places.Place(Code(last[i].Dep))} to {places.Place(Code(last[i].Arr))}";
        return s + ".";
    }

    /// <summary>How long it must stand before the closing line calls it idle, and how recent a flight makes it busy.</summary>
    public const int IdleDays = 14, LongIdleDays = 60, BusyFlights = 10;

    /// <summary>One light line, only where the dates are there to back it: an aircraft standing a long time away from
    /// the airport it lands at most, one standing a long time anywhere, or a busy one that has just flown.</summary>
    private static string? Closing(FsaAircraft a, List<FsaAirlineFlight> mine, string? home, DateTime nowUtc, AircraftStoryPlaces places)
    {
        DateTime? last = mine.Where(f => f.When != null).Select(f => f.When).Max();
        if (a.LastFlightUtc is { } lf && (last == null || lf > last)) last = lf;
        if (last == null) return null;
        var idle = nowUtc - last.Value;
        string here = Code(a.Location);
        if (idle.TotalDays >= IdleDays && home != null && here.Length > 0 && here != home)
            return $"It has not flown for {FsaPassport.Ago(idle)} and is away from {places.Place(home)}, where it lands most. It may be homesick.";
        if (idle.TotalDays >= LongIdleDays)
            return $"It has not flown for {FsaPassport.Ago(idle)}" + (here.Length > 0 ? $" and is waiting at {places.Place(here)}" : "") + ". It could do with a flight.";
        if (idle.TotalDays >= 0 && idle.TotalDays < 2 && mine.Count >= BusyFlights)
            return "A busy aircraft: it flew within the last " + (idle.TotalDays < 1 ? "day." : "two days.");
        return null;
    }

    private static string Code(string icao) => icao.Trim().ToUpperInvariant();
    private static string Count(int n, string noun) => Inv($"{n:N0} {noun}{S(n)}");
    private static string S(int n) => n == 1 ? "" : "s";
    private static string Day(DateTime d) => d.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
    private static string Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
}
