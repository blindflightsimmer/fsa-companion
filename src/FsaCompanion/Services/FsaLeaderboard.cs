using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>
/// One flight in the airline's logbook (<c>getFlightReports</c> without a pilot: every pilot's flights, newest
/// first — measured 2026-11-28, 400 rows reach back 110 days at BVI). <see cref="Earned"/> is what the flight
/// earned the AIRLINE: the report's <c>income</c>, exactly the "Flight revenue" the airline's own Finances,
/// Transactions page credits for it (631,425 v$ for report 4727473, checked 2026-11-28). It already includes the
/// airline's multiplier; never divide it back out (getReportDetail's smaller "profit" is the figure before it, and
/// is not what reaches the airline's account). <see cref="Salary"/> is the pilot's own pay.
/// </summary>
public sealed record FsaAirlineFlight(int Id, int PilotId, string Pilot, string Number, string Dep, string Arr, DateTime? When,
    string AircraftType, double Hours, double Distance, int Passengers, double CargoKg, double PackagesKg,
    double Salary, double Earned, double Rating, int LandingVs)
{
    // the rest of the same getFlightReports row (measured 2026-11-29, BVI0948 EIDW-EKCH): block times as HHMM UTC
    // ("deptime" 1707, "arrtime" 1910), the aircraft, and the report's money and fuel figures. Optional, so the
    // records built elsewhere (and in tests) stay as they are.
    public string PlannedArr { get; init; } = "";
    public int DepTime { get; init; } = -1;
    public int ArrTime { get; init; } = -1;
    public int AircraftId { get; init; }
    public int RouteId { get; init; }
    public int PaxEconomy { get; init; }
    public int PaxBusiness { get; init; }
    public int PaxFirst { get; init; }
    public double PaxIncome { get; init; }
    public double CargoIncome { get; init; }
    public double PackagesIncome { get; init; }
    public double CrewCost { get; init; }
    public double FuelUsedKg { get; init; }
    public double FuelBoughtKg { get; init; }
    public double FuelPrice { get; init; }
    public double FuelStartKg { get; init; }
    public double FuelTakeoffKg { get; init; }
    public double FuelLandKg { get; init; }
    public double Multiplier { get; init; }

    /// <summary>Block time in minutes from the block-out and block-in times (wrapping midnight); 0 when unknown.</summary>
    public int BlockMinutes
    {
        get
        {
            if (DepTime < 0 || ArrTime < 0) return 0;
            int d = DepTime / 100 * 60 + DepTime % 100, a = ArrTime / 100 * 60 + ArrTime % 100;
            int m = a - d;
            if (m <= 0) m += 24 * 60;
            return m;
        }
    }
}

/// <summary>A pilot's totals over the period.</summary>
public sealed record FsaPilotTotals(int PilotId, string Pilot, int Flights, double Hours, double Distance, int Passengers,
    double CargoKg, double Pay, double Earned, double AverageRating, int? SmoothestLanding, int Airports);

/// <summary>The airline's period, ready to read: totals, awards, the standings, and the pilot's own place.</summary>
public sealed record FsaLeaderboardView(IReadOnlyList<string> Totals, IReadOnlyList<string> Awards,
    IReadOnlyList<string> Standings, IReadOnlyList<string> You, IReadOnlyList<string> Recent, int Flights);

/// <summary>
/// Pure: the airline's "big hitters" for a period, written to encourage — every line names a pilot and what they
/// did, and the pilot's own section says what it takes to climb (never a ranking without the way up).
/// </summary>
public static class FsaLeaderboard
{
    /// <summary>The start of the period, UTC: this week from Monday 00:00, last week the Monday before, this month
    /// from the 1st.</summary>
    public static (DateTime from, DateTime to) Period(int kind, DateTime nowUtc)
    {
        var today = nowUtc.Date;
        int sinceMonday = ((int)today.DayOfWeek + 6) % 7;
        var monday = today.AddDays(-sinceMonday);
        return kind switch
        {
            1 => (monday.AddDays(-7), monday),
            2 => (new DateTime(today.Year, today.Month, 1, 0, 0, 0, DateTimeKind.Utc), DateTime.MaxValue),
            _ => (monday, DateTime.MaxValue),
        };
    }

    public static List<FsaPilotTotals> Totals(IEnumerable<FsaAirlineFlight> flights) =>
        flights.GroupBy(f => f.PilotId)
            .Select(g =>
            {
                var landings = g.Where(f => f.LandingVs != 0).Select(f => Math.Abs(f.LandingVs)).ToList();
                return new FsaPilotTotals(g.Key, g.First().Pilot, g.Count(), g.Sum(f => f.Hours), g.Sum(f => f.Distance),
                    g.Sum(f => f.Passengers), g.Sum(f => f.CargoKg + f.PackagesKg), g.Sum(f => f.Salary), g.Sum(f => f.Earned),
                    g.Average(f => f.Rating), landings.Count > 0 ? landings.Min() : null,
                    g.SelectMany(f => new[] { f.Dep, f.Arr }).Where(a => a.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            })
            .OrderByDescending(t => t.Hours).ThenByDescending(t => t.Flights).ThenBy(t => t.Pilot, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public static FsaLeaderboardView Build(IReadOnlyList<FsaAirlineFlight> all, DateTime from, DateTime to, int myPilotId, string periodName)
    {
        var flights = all.Where(f => f.When is { } w && w >= from && w < to).ToList();
        var pilots = Totals(flights);
        if (flights.Count == 0)
        {
            string none = $"No flights {periodName} yet. The first one to land takes every award.";
            return new FsaLeaderboardView(new[] { none }, Array.Empty<string>(), Array.Empty<string>(),
                new[] { "Book a flight on the Flight tab and put the airline on the board." }, Recent(all), 0);
        }

        var totals = new List<string>
        {
            $"{flights.Count} flight{S(flights.Count)} by {pilots.Count} pilot{S(pilots.Count)} {periodName}",
            "Time in the air: " + Hours(flights.Sum(f => f.Hours)),
            Inv($"Distance flown: {flights.Sum(f => f.Distance):N0} nautical miles"),
            Inv($"Passengers carried: {flights.Sum(f => f.Passengers):N0}"),
            Inv($"Cargo and packages: {flights.Sum(f => f.CargoKg + f.PackagesKg) / 1000:N1} tonnes"),
            Inv($"Earned for the airline: {flights.Sum(f => f.Earned):N0} v$"),
            Inv($"Paid to pilots: {flights.Sum(f => f.Salary):N0} v$"),
            Inv($"Average rating: {flights.Average(f => f.Rating):0.0} percent"),
            "Airports visited: " + flights.SelectMany(f => new[] { f.Dep, f.Arr }).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
        };

        var awards = new List<string>();
        void Award(string title, FsaPilotTotals? p, string what) { if (p != null) awards.Add($"{title}: {p.Pilot}, {what}"); }
        Award("Longest in the cockpit", pilots.MaxBy(p => p.Hours), $"{Hours(pilots.Max(p => p.Hours))} in the air");
        var earner = pilots.MaxBy(p => p.Earned);
        Award("Biggest earner", earner, Inv($"{earner!.Earned:N0} v$ earned for the airline from {earner.Flights} flight{S(earner.Flights)}"));
        var busiest = pilots.MaxBy(p => p.Flights);
        Award("Most flights", busiest, $"{busiest!.Flights} flight{S(busiest.Flights)}");
        var far = pilots.MaxBy(p => p.Distance);
        Award("Furthest flown", far, Inv($"{far!.Distance:N0} nautical miles"));
        var pax = pilots.MaxBy(p => p.Passengers);
        if (pax!.Passengers > 0) Award("Most passengers", pax, Inv($"{pax.Passengers:N0} carried"));
        var hauler = pilots.MaxBy(p => p.CargoKg);
        if (hauler!.CargoKg > 0) Award("Top hauler", hauler, Inv($"{hauler.CargoKg / 1000:N1} tonnes of cargo and packages"));
        var explorer = pilots.MaxBy(p => p.Airports);
        if (explorer!.Airports > 2) Award("Explorer", explorer, $"{explorer.Airports} different airports");
        var longest = flights.MaxBy(f => f.Hours)!;
        awards.Add(Inv($"Longest single flight: {longest.Pilot}, {longest.Dep} to {longest.Arr}, {Hours(longest.Hours)}"));
        var smooth = flights.Where(f => f.LandingVs != 0).MinBy(f => Math.Abs(f.LandingVs));
        if (smooth != null) awards.Add($"Smoothest landing: {smooth.Pilot}, {Math.Abs(smooth.LandingVs)} feet per minute at {smooth.Arr}");
        if (FsaCompetition.LandingLeague(flights) is { } league)
            awards.Add($"Most consistent landings: {league.pilot}, {league.average} feet per minute on average over {league.landings} landings");
        if (FsaCompetition.CleanFlying(flights) is { } clean)
            awards.Add($"Cleanest flying: {clean.pilot}, {clean.flights} flights rated 100");
        var perfect = pilots.Where(p => p.Flights >= 2 && p.AverageRating >= 99.95).ToList();
        if (perfect.Count > 0) awards.Add("Perfect record, every flight rated 100: " + string.Join(", ", perfect.Select(p => p.Pilot)));

        var standings = pilots.Select((p, i) =>
            Inv($"{i + 1}. {p.Pilot}: {Hours(p.Hours)}, {p.Flights} flight{S(p.Flights)}, {p.Distance:N0} nautical miles, earned the airline {p.Earned:N0} v$, average rating {p.AverageRating:0.#}")).ToList();

        return new FsaLeaderboardView(totals, awards, standings, You(pilots, myPilotId, periodName), Recent(all), flights.Count);
    }

    /// <summary>
    /// The sentence spoken when FSA Companion starts: the pilot's FS Airlines location, and a congratulation for
    /// whoever leads this week's standings (the Airline tab's rule: time in the air). Either half may be missing —
    /// no location without a sign-in, no flights early in the week — and nothing at all returns "".
    /// </summary>
    public static string Welcome(string? location, string? airportName, IReadOnlyList<FsaAirlineFlight>? all, int myPilotId, DateTime nowUtc)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(location))
            parts.Add(string.IsNullOrWhiteSpace(airportName)
                ? $"Pilot location is {location.Trim()}."
                : $"Pilot location is {airportName.Trim()}, {location.Trim()}.");
        if (all != null)
        {
            var (from, to) = Period(0, nowUtc);
            var pilots = Totals(all.Where(f => f.When is { } w && w >= from && w < to));
            if (pilots.Count == 0) parts.Add("Nobody has flown this week yet, so the lead is yours for the taking.");
            else if (pilots[0].PilotId == myPilotId) parts.Add("Congratulations, you are leading the standings this week!");
            else parts.Add($"Congratulations {pilots[0].Pilot}, leading the standings this week!");
        }
        return string.Join(" ", parts);
    }

    /// <summary>The pilot's own place, and the one step that moves them up (time in the air decides the standings).</summary>
    internal static List<string> You(List<FsaPilotTotals> pilots, int myPilotId, string periodName)
    {
        int i = pilots.FindIndex(p => p.PilotId == myPilotId);
        if (i < 0)
            return new List<string> { pilots.Count > 0
                ? $"You have not flown {periodName} yet. One flight of {Hours(pilots[^1].Hours + 0.1)} puts you ahead of {pilots[^1].Pilot}."
                : $"You have not flown {periodName} yet." };
        var me = pilots[i];
        var lines = new List<string> { Inv($"You are number {i + 1} of {pilots.Count}, with {Hours(me.Hours)} from {me.Flights} flight{S(me.Flights)}, earning the airline {me.Earned:N0} v$.") };
        if (i == 0)
        {
            lines.Add(pilots.Count > 1
                ? $"You lead the airline {periodName}, {Hours(me.Hours - pilots[1].Hours)} ahead of {pilots[1].Pilot}. Keep flying."
                : $"You lead the airline {periodName}. Keep flying.");
        }
        else
        {
            var ahead = pilots[i - 1];
            lines.Add($"{Hours(ahead.Hours - me.Hours + 0.05)} more in the air passes {ahead.Pilot}" +
                      (i > 1 ? $", and {Hours(pilots[0].Hours - me.Hours + 0.05)} catches the leader, {pilots[0].Pilot}." : " for the lead."));
        }
        return lines;
    }

    private static List<string> Recent(IReadOnlyList<FsaAirlineFlight> all) =>
        all.OrderByDescending(f => f.When).Take(15).Select(f =>
            (f.When is { } w ? w.ToString("ddd d MMM", CultureInfo.InvariantCulture) + ": " : "") +
            $"{f.Pilot}, {f.Dep} to {f.Arr}" + (f.AircraftType.Length > 0 ? $", {f.AircraftType}" : "") + $", {Hours(f.Hours)}" +
            Inv($", rating {f.Rating:0.#}") + (f.Earned > 0 ? Inv($", earned the airline {f.Earned:N0} v$") : "") + (f.LandingVs != 0 ? $", landed at {Math.Abs(f.LandingVs)} feet per minute" : "")).ToList();

    /// <summary>"48 hours 48 minutes", "1 hour 6 minutes", "35 minutes".</summary>
    public static string Hours(double hours)
    {
        int total = (int)Math.Round(Math.Max(0, hours) * 60);
        int h = total / 60, m = total % 60;
        if (h == 0) return $"{m} minute{S(m)}";
        return $"{h} hour{S(h)}" + (m > 0 ? $" {m} minute{S(m)}" : "");
    }

    private static string S(int n) => n == 1 ? "" : "s";
    private static string Inv(FormattableString s) => FormattableString.Invariant(s);
}
