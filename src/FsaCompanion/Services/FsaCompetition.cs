using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>
/// The friendly competition around the airline's flights, all worked out from the flight reports FSA Companion
/// already reads (nothing is posted anywhere): places climbed after a flight, who passed you, the Monday recap of
/// last week's winners, the airline's weekly goal, personal bests and records, week streaks, firsts (airports,
/// aircraft types) and career milestones. Standings follow the Airline tab's rule (<see cref="FsaLeaderboard"/>):
/// time in the air, from Monday 00:00 UTC. Every sentence names what was done; nothing here ever ranks a pilot
/// without saying how to climb. Pure, so every rule is tested.
/// </summary>
public static class FsaCompetition
{
    /// <summary>Flights on record before personal bests, firsts and the best week are called (a new pilot's every
    /// flight would otherwise be a record).</summary>
    public const int MinHistoryForRecords = 3;

    /// <summary>Landings needed for the most-consistent-landings award.</summary>
    public const int MinLandingsForLeague = 3;

    // ------------------------------------------------------------------ helpers

    /// <summary>The week a time falls in, by its Monday (UTC), as "2026-11-23".</summary>
    public static string WeekKey(DateTime utc)
    {
        var d = utc.Date;
        return d.AddDays(-(((int)d.DayOfWeek + 6) % 7)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private static DateTime Monday(DateTime utc)
    {
        var d = utc.Date;
        return DateTime.SpecifyKind(d.AddDays(-(((int)d.DayOfWeek + 6) % 7)), DateTimeKind.Utc);
    }

    /// <summary>"1st", "2nd", "3rd", "11th", "22nd".</summary>
    public static string Ordinal(int n)
    {
        int lastTwo = n % 100, last = n % 10;
        string suffix = lastTwo is >= 11 and <= 13 ? "th" : last switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
        return n.ToString(CultureInfo.InvariantCulture) + suffix;
    }

    /// <summary>"Gus", "Gus and Robin", "Gus, Robin and Tom", "Gus, Robin, Tom and 2 others".</summary>
    public static string Names(IReadOnlyList<string> names)
    {
        if (names.Count == 0) return "";
        if (names.Count == 1) return names[0];
        if (names.Count <= 3) return string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];
        return string.Join(", ", names.Take(3)) + $" and {names.Count - 3} other{(names.Count - 3 == 1 ? "" : "s")}";
    }

    private static string H(double hours) => FsaLeaderboard.Hours(hours);

    /// <summary>"10 minutes behind Robin", "2 hours ahead of Gus": the true gap, and "level with Gus" when it
    /// rounds to no minutes at all.</summary>
    private static string Gap(double hours, string word, string pilot) =>
        (int)Math.Round(Math.Max(0, hours) * 60) == 0 ? $"level with {pilot}" : $"{H(hours)} {word} {pilot}";
    private static string Inv(FormattableString s) => FormattableString.Invariant(s);

    private static List<FsaAirlineFlight> InWeek(IEnumerable<FsaAirlineFlight> all, DateTime weekStart) =>
        all.Where(f => f.When is { } w && w >= weekStart && w < weekStart.AddDays(7)).ToList();

    // ------------------------------------------------------------------ standings after a flight

    /// <summary>
    /// After the pilot's flight: where it puts them in this week's standings, who it passed, and how far to the
    /// next place. Null when the flight is not in this week (a late upload of last week's flight).
    /// </summary>
    public static string? Climb(IReadOnlyList<FsaAirlineFlight> all, FsaAirlineFlight mine, DateTime nowUtc)
    {
        var start = Monday(nowUtc);
        if (mine.When is not { } when || when < start) return null;
        var week = InWeek(all, start);
        if (week.All(f => f.Id != mine.Id)) week.Add(mine);
        var after = FsaLeaderboard.Totals(week);
        var before = FsaLeaderboard.Totals(week.Where(f => f.Id != mine.Id));
        int ra = after.FindIndex(p => p.PilotId == mine.PilotId);
        if (ra < 0) return null;
        int rb = before.FindIndex(p => p.PilotId == mine.PilotId);
        var passed = before.Take(rb < 0 ? before.Count : rb)
            .Where(p => after.FindIndex(q => q.PilotId == p.PilotId) > ra)
            .Select(p => p.Pilot).ToList();

        string gap = ra == 0
            ? (after.Count > 1 ? Gap(after[0].Hours - after[1].Hours, "ahead of", after[1].Pilot) : "")
            : Gap(after[ra - 1].Hours - after[ra].Hours, "behind", after[ra - 1].Pilot);

        if (rb < 0)   // the pilot's first flight this week
            return ra == 0
                ? "You lead the airline this week" + (gap.Length > 0 ? $", {gap}." : ".")
                : $"You are {Ordinal(ra + 1)} this week" + (passed.Count > 0 ? $", ahead of {Names(passed)}" : "") + $", {gap}.";
        if (ra < rb)
            return $"You moved up to {Ordinal(ra + 1)} this week, passing {Names(passed)}. " +
                   (ra == 0 ? "You lead the airline" + (gap.Length > 0 ? $", {gap}." : ".") : char.ToUpperInvariant(gap[0]) + gap[1..] + ".");
        return ra == 0
            ? "You still lead the airline this week" + (gap.Length > 0 ? $", {gap}." : ".")
            : $"You are still {Ordinal(ra + 1)} this week, {gap}.";
    }

    /// <summary>The pilots below the pilot in this week's standings, remembered so the next start can say who passed them.</summary>
    public static (string week, List<int> behind) Snapshot(IReadOnlyList<FsaAirlineFlight> all, int myPilotId, DateTime nowUtc)
    {
        var standings = FsaLeaderboard.Totals(InWeek(all, Monday(nowUtc)));
        int me = standings.FindIndex(p => p.PilotId == myPilotId);
        return (WeekKey(nowUtc), me < 0 ? new List<int>() : standings.Skip(me + 1).Select(p => p.PilotId).ToList());
    }

    /// <summary>"Gus passed you this week.": pilots who were behind the pilot last time, and are now ahead. Only
    /// within the same week (a new week starts everyone at nothing).</summary>
    public static string? PassedYou(IReadOnlyList<FsaAirlineFlight> all, int myPilotId, string? snapshotWeek, IReadOnlyList<int> behind, DateTime nowUtc)
    {
        if (snapshotWeek != WeekKey(nowUtc) || behind.Count == 0) return null;
        var standings = FsaLeaderboard.Totals(InWeek(all, Monday(nowUtc)));
        int me = standings.FindIndex(p => p.PilotId == myPilotId);
        if (me < 0) return null;
        var passed = standings.Take(me).Where(p => behind.Contains(p.PilotId)).Select(p => p.Pilot).ToList();
        if (passed.Count == 0) return null;
        var ahead = standings[me - 1];
        return $"{Names(passed)} passed you this week. You are {Ordinal(me + 1)}, {Gap(ahead.Hours - standings[me].Hours, "behind", ahead.Pilot)}.";
    }

    // ------------------------------------------------------------------ the airline's week

    /// <summary>The airline's weekly goal: this week's time in the air against last week's.</summary>
    public static string? WeeklyGoal(IReadOnlyList<FsaAirlineFlight> all, DateTime nowUtc)
    {
        var start = Monday(nowUtc);
        double last = InWeek(all, start.AddDays(-7)).Sum(f => f.Hours), now = InWeek(all, start).Sum(f => f.Hours);
        if (last <= 0) return null;
        return now < last
            ? $"Weekly goal: the airline needs {H(last - now + 1.0 / 60)} more in the air to beat last week's {H(last)}."
            : $"Weekly goal reached: the airline has beaten last week's {H(last)}, by {H(now - last)}.";
    }

    /// <summary>"Your flight took the airline past last week's 85 hours." when this flight crossed the goal.</summary>
    public static string? GoalCrossed(IReadOnlyList<FsaAirlineFlight> all, FsaAirlineFlight mine, DateTime nowUtc)
    {
        var start = Monday(nowUtc);
        if (mine.When is not { } when || when < start) return null;
        double last = InWeek(all, start.AddDays(-7)).Sum(f => f.Hours);
        if (last <= 0) return null;
        double without = InWeek(all, start).Where(f => f.Id != mine.Id).Sum(f => f.Hours);
        return without < last && without + mine.Hours >= last ? $"Your flight took the airline past last week's {H(last)}. Weekly goal reached!" : null;
    }

    /// <summary>The most consistent landings: the lowest average landing rate over at least
    /// <see cref="MinLandingsForLeague"/> landings in the period.</summary>
    public static (string pilot, int average, int landings)? LandingLeague(IEnumerable<FsaAirlineFlight> flights) =>
        flights.Where(f => f.LandingVs != 0).GroupBy(f => f.PilotId)
            .Where(g => g.Count() >= MinLandingsForLeague)
            .Select(g => (pilot: g.First().Pilot, average: (int)Math.Round(g.Average(f => Math.Abs(f.LandingVs))), landings: g.Count()))
            .OrderBy(x => x.average).ThenByDescending(x => x.landings)
            .Select(x => ((string, int, int)?)x).FirstOrDefault();

    /// <summary>Cleanest flying: the most flights rated 100 (nothing recorded against them), at least two.</summary>
    public static (string pilot, int flights)? CleanFlying(IEnumerable<FsaAirlineFlight> flights) =>
        flights.Where(f => f.Rating >= 99.95).GroupBy(f => f.PilotId)
            .Select(g => (pilot: g.First().Pilot, flights: g.Count(), hours: g.Sum(f => f.Hours)))
            .Where(x => x.flights >= 2)
            .OrderByDescending(x => x.flights).ThenByDescending(x => x.hours)
            .Select(x => ((string, int)?)(x.pilot, x.flights)).FirstOrDefault();

    /// <summary>
    /// The first start of a new week: last week's winners and this week's target. Null when nobody flew last week.
    /// </summary>
    public static string? Recap(IReadOnlyList<FsaAirlineFlight> all, DateTime nowUtc)
    {
        var start = Monday(nowUtc).AddDays(-7);
        var week = InWeek(all, start);
        if (week.Count == 0) return null;
        var pilots = FsaLeaderboard.Totals(week);
        var parts = new List<string> { $"{pilots[0].Pilot} was longest in the cockpit, {H(pilots[0].Hours)}" };
        var earner = pilots.MaxBy(p => p.Earned)!;
        if (earner.Earned > 0) parts.Add(Inv($"{earner.Pilot} earned the airline the most, {earner.Earned:N0} v$"));
        var smooth = week.Where(f => f.LandingVs != 0).MinBy(f => Math.Abs(f.LandingVs));
        if (smooth != null) parts.Add($"{smooth.Pilot} had the smoothest landing, {Math.Abs(smooth.LandingVs)} feet per minute at {smooth.Arr}");
        if (LandingLeague(week) is { } league) parts.Add($"{league.pilot} had the most consistent landings, {league.average} feet per minute on average");
        if (CleanFlying(week) is { } clean) parts.Add($"{clean.pilot} flew cleanest, {clean.flights} flights rated 100");
        double total = week.Sum(f => f.Hours);
        return $"Last week's winners: {string.Join("; ", parts)}. The airline flew {H(total)} last week. Beat it this week!";
    }

    // ------------------------------------------------------------------ the pilot's own history

    /// <summary>Consecutive weeks with a flight, counting back from this week (or from last week while this week
    /// has no flight yet, so the streak is still alive), and whether this week already counts.</summary>
    public static (int weeks, bool flownThisWeek) WeekStreak(IEnumerable<DateTime> flightTimes, DateTime nowUtc)
    {
        var weeks = flightTimes.Select(t => Monday(t)).ToHashSet();
        var start = Monday(nowUtc);
        bool thisWeek = weeks.Contains(start);
        var w = thisWeek ? start : start.AddDays(-7);
        int n = 0;
        while (weeks.Contains(w)) { n++; w = w.AddDays(-7); }
        return (n, thisWeek);
    }

    /// <summary>The streak at start-up, from 2 weeks on, and only while this week is still to fly: once it is flown
    /// there is nothing to do about it, and every flight's news already says "That is N weeks in a row".</summary>
    public static string? StreakLine(int weeks, bool flownThisWeek)
    {
        if (weeks < 2 || flownThisWeek) return null;
        return $"You have flown {weeks} weeks in a row. Fly this week to make it {weeks + 1}.";
    }

    /// <summary>The Airline tab's streak line, always a line (unlike <see cref="StreakLine"/>, which is only the
    /// reminder while this week is still to fly). A 2+ week streak already flown this week has no reminder, and the
    /// tab once added that null to its list, which threw and stopped the bank and standings loading.</summary>
    public static string StreakTabLine(int weeks, bool flownThisWeek)
    {
        if (weeks >= 2) return StreakLine(weeks, flownThisWeek) ?? $"You have flown {weeks} weeks in a row, including this week.";
        if (weeks == 1 && flownThisWeek) return "You have flown this week. Fly next week too to start a streak.";
        return "Fly this week to start a streak.";
    }

    /// <summary>How long before, and after, a flight left the live map its report may have been filed.</summary>
    public static readonly TimeSpan ReportWindow = TimeSpan.FromMinutes(30);

    /// <summary>Whether a filed report is the flight that just left the live map: same pilot and flight number,
    /// filed within <see cref="ReportWindow"/> of it leaving (the report is filed first, then the map drops it; the
    /// log is looked at for eleven minutes afterwards).</summary>
    public static bool IsReportOf(FsaAirlineFlight r, string pilot, string number, DateTime endedUtc) =>
        IsReportOf(r, pilot, number, endedUtc, null, null);

    /// <summary>
    /// As above, and on the same airports when they are given (ICAO codes; null or empty is not checked). Every
    /// charter shares one flight number, so the number alone would take a pilot's other charter for this one. Give
    /// <paramref name="arr"/> only for a flight that left the map at its destination: one that ended elsewhere may
    /// have filed a different arrival.
    /// </summary>
    public static bool IsReportOf(FsaAirlineFlight r, string pilot, string number, DateTime endedUtc, string? dep, string? arr) =>
        string.Equals(r.Pilot.Trim(), pilot.Trim(), StringComparison.OrdinalIgnoreCase)
        && string.Equals(r.Number.Trim(), number.Trim(), StringComparison.OrdinalIgnoreCase)
        && r.When is { } w && w >= endedUtc - ReportWindow && w <= endedUtc + ReportWindow
        && (string.IsNullOrWhiteSpace(dep) || Same(r.Dep, dep))
        && (string.IsNullOrWhiteSpace(arr) || Same(r.Arr, arr));

    /// <summary>A landing gentle enough to call "butter" (about 1 in 80 of the airline's landings, measured
    /// 2026-11-29 over 2,000 flights).</summary>
    public const int ButterLandingFpm = 60;

    /// <summary>
    /// Another pilot's flight has left the live map and its report is filed: how it went, in one line, with an
    /// achievement for a landing worth hearing about. A landing rate of 0 is FS Airlines' "not recorded" (4 of the
    /// airline's last 2,000 flights, across sims; the gentlest real ones are 6 to 30 feet per minute), never a
    /// perfect landing, so it is said as not recorded and never wins anything.
    /// </summary>
    public static string OtherPilotReport(IReadOnlyList<FsaAirlineFlight> airline, FsaAirlineFlight f, string toName, DateTime nowUtc, bool landed = true)
    {
        var parts = new List<string> { Inv($"rating {f.Rating:0.#}") };
        parts.Add(f.LandingVs != 0 ? $"landed at {Math.Abs(f.LandingVs)} feet per minute" : "landing rate not recorded");
        if (f.Earned > 0) parts.Add(Inv($"earned the airline {f.Earned:N0} v$"));
        string where = toName.Trim().Length > 0 ? toName.Trim() : f.Arr;
        // "is in" only for a flight that left the map at its destination; one that ended elsewhere was not "in"
        string line = landed ? $"{f.Pilot}'s flight to {where} is in: {string.Join(", ", parts)}."
                             : $"{f.Pilot}'s report for the flight to {where}: {string.Join(", ", parts)}.";
        return LandingAchievement(airline, f, nowUtc) is { } a ? line + " " + a : line;
    }

    /// <summary>
    /// The best thing a landing achieved, or null: the smoothest in the airline's whole log, then the smoothest this
    /// week (only once someone else has landed this week), then the pilot's own smoothest on record, then simply
    /// under <see cref="ButterLandingFpm"/>.
    /// </summary>
    public static string? LandingAchievement(IReadOnlyList<FsaAirlineFlight> airline, FsaAirlineFlight f, DateTime nowUtc)
    {
        if (f.LandingVs == 0) return null;
        int v = Math.Abs(f.LandingVs);
        var others = airline.Where(x => x.Id != f.Id && x.LandingVs != 0).ToList();
        if (others.Count >= 20 && v < others.Min(x => Math.Abs(x.LandingVs)))
            return Inv($"Achievement: the smoothest landing in the airline's last {others.Count + 1:N0} flights!");
        string week = WeekKey(f.When ?? nowUtc);
        var thisWeek = others.Where(x => x.When is { } w && WeekKey(w) == week).ToList();
        if (thisWeek.Count > 0 && v < thisWeek.Min(x => Math.Abs(x.LandingVs)))
            return "Achievement: the smoothest landing in the airline this week!";
        var own = others.Where(x => x.PilotId == f.PilotId).ToList();
        if (own.Count >= MinHistoryForRecords && v < own.Min(x => Math.Abs(x.LandingVs)))
            return $"Achievement: {f.Pilot}'s smoothest landing on record!";
        return v <= ButterLandingFpm ? "A butter landing!" : null;
    }

    /// <summary>Personal bests this flight set, against every earlier flight the pilot has on record.</summary>
    public static List<string> PersonalBests(IReadOnlyList<FsaAirlineFlight> history, FsaAirlineFlight mine, DateTime nowUtc)
    {
        var said = new List<string>();
        var prev = history.Where(f => f.Id != mine.Id).ToList();
        if (prev.Count < MinHistoryForRecords) return said;
        var landings = prev.Where(f => f.LandingVs != 0).Select(f => Math.Abs(f.LandingVs)).ToList();
        if (mine.LandingVs != 0 && landings.Count > 0 && Math.Abs(mine.LandingVs) < landings.Min())
            said.Add($"Your smoothest landing ever, {Math.Abs(mine.LandingVs)} feet per minute.");
        if (mine.Hours > prev.Max(f => f.Hours)) said.Add($"Your longest flight ever, {H(mine.Hours)}.");
        if (mine.Passengers > 0 && mine.Passengers > prev.Max(f => f.Passengers))
            said.Add(Inv($"The most passengers you have ever carried, {mine.Passengers:N0}."));
        var thisWeek = WeekKey(nowUtc);
        var byWeek = prev.Where(f => f.When != null).GroupBy(f => WeekKey(f.When!.Value)).ToDictionary(g => g.Key, g => g.Sum(f => f.Hours));
        double thisWeekHours = (byWeek.TryGetValue(thisWeek, out var h) ? h : 0) + mine.Hours;
        var earlier = byWeek.Where(kv => string.CompareOrdinal(kv.Key, thisWeek) < 0).Select(kv => kv.Value).ToList();
        // said by the flight that took the week past the old best, not again by every flight after it
        if (mine.When is { } w && WeekKey(w) == thisWeek && earlier.Count >= 2 && thisWeekHours > earlier.Max()
            && thisWeekHours - mine.Hours <= earlier.Max())
            said.Add($"Your best week ever, {H(thisWeekHours)} in the air.");
        return said;
    }

    /// <summary>
    /// Firsts this flight made: an airport new to the pilot, an aircraft type new to them, and the airline's first
    /// flight into the airport in as long as the airline's log reaches back.
    /// </summary>
    public static List<string> Firsts(IReadOnlyList<FsaAirlineFlight> airline, IReadOnlyList<FsaAirlineFlight> history, FsaAirlineFlight mine,
        Func<string, string> airportName)
    {
        var said = new List<string>();
        var prev = history.Where(f => f.Id != mine.Id).ToList();
        string arr = mine.Arr.Trim();
        if (prev.Count >= MinHistoryForRecords && arr.Length > 0
            && !prev.Any(f => Same(f.Arr, arr) || Same(f.Dep, arr)))
            said.Add($"A new airport for you: {airportName(arr)}.");
        if (prev.Count >= MinHistoryForRecords && mine.AircraftType.Trim().Length > 0
            && !prev.Any(f => Same(f.AircraftType, mine.AircraftType)))
            said.Add($"Your first flight in the {mine.AircraftType.Trim()}.");
        var others = airline.Where(f => f.Id != mine.Id && f.When != null).ToList();
        if (arr.Length > 0 && others.Count > 0 && mine.When is { } when && !others.Any(f => Same(f.Arr, arr) || Same(f.Dep, arr)))
        {
            var oldest = others.Min(f => f.When!.Value);
            if ((when - oldest).TotalDays >= 90)
                said.Add($"The airline's first flight into {airportName(arr)} since at least {oldest.ToString("MMMM yyyy", CultureInfo.InvariantCulture)}.");
        }
        return said;
    }

    private static readonly double[] HourMarks = { 50, 100, 250, 500, 750, 1000, 1500, 2000, 3000, 4000, 5000 };
    private static readonly int[] FlightMarks = { 10, 25, 50, 100, 250, 500, 750, 1000, 1500, 2000, 2500, 3000 };
    private static readonly double[] DistanceMarks = { 10_000, 25_000, 50_000, 100_000, 250_000, 500_000, 1_000_000 };

    /// <summary>Career milestones this flight crossed with the airline: flights, hours, distance.</summary>
    public static List<string> Milestones(IReadOnlyList<FsaAirlineFlight> history, FsaAirlineFlight mine)
    {
        var said = new List<string>();
        var prev = history.Where(f => f.Id != mine.Id).ToList();
        int flightsBefore = prev.Count, flightsAfter = prev.Count + 1;
        foreach (var m in FlightMarks)
            if (flightsBefore < m && flightsAfter >= m) said.Add(Inv($"Milestone: {m:N0} flights with the airline!"));
        double hb = prev.Sum(f => f.Hours), ha = hb + mine.Hours;
        foreach (var m in HourMarks)
            if (hb < m && ha >= m) said.Add(Inv($"Milestone: {m:N0} hours in the air with the airline!"));
        double db = prev.Sum(f => f.Distance), da = db + mine.Distance;
        foreach (var m in DistanceMarks)
            if (db < m && da >= m) said.Add(Inv($"Milestone: {m:N0} nautical miles with the airline!"));
        return said;
    }

    /// <summary>The pilot's records, for the Airline tab: smoothest landing, longest flight, most passengers, best week.</summary>
    public static List<string> Records(IReadOnlyList<FsaAirlineFlight> history)
    {
        var lines = new List<string>();
        if (history.Count == 0) return lines;
        var smooth = history.Where(f => f.LandingVs != 0).MinBy(f => Math.Abs(f.LandingVs));
        if (smooth != null) lines.Add($"Your smoothest landing: {Math.Abs(smooth.LandingVs)} feet per minute at {smooth.Arr}{When(smooth)}");
        var longest = history.MaxBy(f => f.Hours)!;
        lines.Add($"Your longest flight: {H(longest.Hours)}, {longest.Dep} to {longest.Arr}{When(longest)}");
        var pax = history.MaxBy(f => f.Passengers)!;
        if (pax.Passengers > 0) lines.Add(Inv($"Most passengers: {pax.Passengers:N0}, {pax.Dep} to {pax.Arr}{When(pax)}"));
        var best = history.Where(f => f.When != null).GroupBy(f => WeekKey(f.When!.Value)).Select(g => (week: g.Key, hours: g.Sum(f => f.Hours))).MaxBy(x => x.hours);
        if (best.hours > 0)
            lines.Add($"Your best week: {H(best.hours)}, the week of {DateTime.ParseExact(best.week, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}");
        lines.AddRange(LandingTrend(history).Select(l => l.TrimEnd('.')));
        return lines;
    }

    /// <summary>How many landings make a trend worth saying, and how far two averages must differ to call it a change.</summary>
    public const int TrendLandings = 10, TrendMinimum = 5, TrendChangeFpm = 15;

    /// <summary>
    /// How the pilot's landings are going: the average of the last ten against the ten before them, and the
    /// aircraft type they land best (three landings or more of a type among the last fifty, two types or more to
    /// compare). Flights FS Airlines recorded no landing rate for (0) are left out. Empty until five landings.
    /// </summary>
    public static List<string> LandingTrend(IReadOnlyList<FsaAirlineFlight> history)
    {
        var lines = new List<string>();
        var landed = history.Where(f => f.LandingVs != 0).OrderByDescending(f => f.When ?? DateTime.MinValue).ThenByDescending(f => f.Id).ToList();
        if (landed.Count < TrendMinimum) return lines;
        var recent = landed.Take(TrendLandings).ToList();
        int now = (int)Math.Round(recent.Average(f => (double)Math.Abs(f.LandingVs)));
        string line = recent.Count == TrendLandings
            ? $"Your last ten landings average {now} feet per minute"
            : $"Your last {recent.Count} landings average {now} feet per minute";
        var before = landed.Skip(TrendLandings).Take(TrendLandings).ToList();
        if (before.Count >= TrendMinimum)
        {
            int was = (int)Math.Round(before.Average(f => (double)Math.Abs(f.LandingVs)));
            line += now <= was - TrendChangeFpm ? $", smoother than the {was} of the {Count(before.Count)} before them"
                : now >= was + TrendChangeFpm ? $", firmer than the {was} of the {Count(before.Count)} before them"
                : $", about the same as the {Count(before.Count)} before them ({was})";
        }
        lines.Add(line + ".");
        var types = landed.Take(50).Where(f => f.AircraftType.Trim().Length > 0)
            .GroupBy(f => f.AircraftType.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() >= 3)
            .Select(g => (type: g.Key, average: (int)Math.Round(g.Average(f => (double)Math.Abs(f.LandingVs))), count: g.Count()))
            .OrderBy(x => x.average).ToList();
        if (types.Count >= 2)
            lines.Add($"You land the {types[0].type} best: {types[0].average} feet per minute over {types[0].count} landings.");
        return lines;
    }

    private static string Count(int n) => n == TrendLandings ? "ten" : n.ToString(CultureInfo.InvariantCulture);

    private static string When(FsaAirlineFlight f) => f.When is { } w ? ", " + w.ToString("d MMMM yyyy", CultureInfo.InvariantCulture) : "";

    // ------------------------------------------------------------------ bringing it together

    /// <summary>
    /// What a just-uploaded flight did, in the order a pilot cares about it: the standings, the airline's goal, the
    /// streak, personal bests, firsts, milestones. With <paramref name="includePersonal"/> false the pilot's own firsts
    /// and milestones are left out (the debrief gives them their own section, FsaPassport.FlightNews) and only the
    /// airline's first flight into an airport stays.
    /// </summary>
    public static List<string> FlightNews(IReadOnlyList<FsaAirlineFlight> airline, IReadOnlyList<FsaAirlineFlight> history, FsaAirlineFlight mine,
        DateTime nowUtc, Func<string, string> airportName, bool includePersonal = true)
    {
        var news = new List<string>();
        if (Climb(airline, mine, nowUtc) is { } climb) news.Add(climb);
        if (GoalCrossed(airline, mine, nowUtc) is { } goal) news.Add(goal);
        var all = history.Any(f => f.Id == mine.Id) ? history : history.Append(mine).ToList();
        var (weeks, _) = WeekStreak(all.Where(f => f.When != null).Select(f => f.When!.Value), nowUtc);
        bool firstThisWeek = mine.When is { } w && WeekKey(w) == WeekKey(nowUtc)
                             && !history.Any(f => f.Id != mine.Id && f.When is { } x && WeekKey(x) == WeekKey(nowUtc));
        if (firstThisWeek && weeks >= 2) news.Add($"That is {weeks} weeks in a row.");
        news.AddRange(PersonalBests(history, mine, nowUtc));
        if (includePersonal)
        {
            news.AddRange(Firsts(airline, history, mine, airportName));
            news.AddRange(Milestones(history, mine));
        }
        else news.AddRange(Firsts(airline, history, mine, airportName).Where(s => s.StartsWith("The airline's first", StringComparison.Ordinal)));
        if (LandingTrend(all).FirstOrDefault() is { } trend) news.Add(trend);
        return news;
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
