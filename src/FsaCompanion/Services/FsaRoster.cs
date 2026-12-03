using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>One flight of a roster: a scheduled route, or (<see cref="RouteId"/> 0) a real-world route the airline does
/// not fly yet, which the pilot adds to the schedule when they come to it.</summary>
public sealed record FsaRosterLeg(string Dep, string Arr, int Minutes, int RouteId, string Number, int RealFlights = 0, bool Charter = false)
{
    /// <summary>A route the airline does not fly yet (added to the schedule when it comes up); never a charter.</summary>
    [JsonIgnore] public bool IsNew => RouteId <= 0 && !Charter;
}

/// <summary>After a diversion: the flight on from where the aircraft landed to where it was going, offered once.</summary>
public sealed record FsaCarryOn(string At, string To);

/// <summary>A day's flights in one aircraft, each leaving from where the one before arrives.</summary>
public sealed record FsaRosterPlan(int AircraftId, string AircraftIcao, string Registration, int TypeId, IReadOnlyList<FsaRosterLeg> Legs, double Score)
{
    public int FlyingMinutes => Legs.Sum(l => l.Minutes);
    /// <summary>The flying plus a turnaround between flights.</summary>
    public int DutyMinutes => FlyingMinutes + Math.Max(0, Legs.Count - 1) * FsaRoster.TurnaroundMinutes;
    /// <summary>What tells one roster from another ("Show another" never repeats one).</summary>
    public string Signature => string.Join("|", Legs.Select(l => $"{l.Dep}>{l.Arr}#{l.RouteId}")) + "@" + AircraftIcao;
}

/// <summary>What the pilot asked for.</summary>
/// <param name="Here">The airport the roster starts from (where the pilot is).</param>
/// <param name="Aircraft">The aircraft it may be flown in: free aircraft at <paramref name="Here"/>, or the one chosen.</param>
/// <param name="Routes">The schedule routes this pilot may book.</param>
/// <param name="BookedNumbers">Flights other pilots have booked right now (never offered).</param>
/// <param name="DistanceNm">Great-circle distance between two airports, or null when one is unknown.</param>
/// <param name="NewRoutes">Real-world routes, by "DEP>ARR", the pilot may add to the schedule; null: schedule only.</param>
/// <param name="Avoid">Signatures of rosters already shown.</param>
/// <param name="EndAt">With <paramref name="FinishHere"/>: the airport to end at, when not where it starts (the rest
/// of a roster replaced partway through still ends at the day's home).</param>
/// <param name="AlreadyVisited">Airports the day has already been to (a replacement keeps away from them).</param>
public sealed record FsaRosterRequest(
    string Here, int Flights, int AvailableMinutes, bool FinishHere,
    IReadOnlyList<FsaAircraft> Aircraft, IReadOnlyList<FsaRoute> Routes, IReadOnlyCollection<string> BookedNumbers,
    DateTime NowUtc, Func<string, string, double?> DistanceNm,
    IReadOnlyDictionary<string, FsaRealWorldRoute>? NewRoutes = null, IReadOnlyCollection<string>? Avoid = null,
    string? EndAt = null, IReadOnlyCollection<string>? AlreadyVisited = null,
    IReadOnlyCollection<int>? FirstLegIds = null, Func<string, FsaRunwayInfo?>? Runway = null)
{
    // FirstLegIds: the routes the pilot may book from where they are now (FS Airlines' bookable list), for the first
    // flight only, the one booked straight away. That list holds only flights from the pilot's own airport, so it
    // can never be the pool for the rest of the day (2026-12-03: EKCH, 3 flights in 12 hours gave one flight).

    /// <summary>Where the day ends when it ends at home.</summary>
    public string Home => EndAt is { Length: > 0 } e ? e : Here;
}

/// <summary>The roster found (null when none), and in plain words why it is short of what was asked, or why none.</summary>
public sealed record FsaRosterResult(FsaRosterPlan? Plan, string? Note);

/// <summary>
/// Pure: builds a roster — a day's flights in one aircraft, each leaving from where the last one arrived — from the
/// airline's schedule, within the time the pilot has. A beam search over chains of flights scores how well the day
/// uses the time (flying plus a 45-minute turnaround between flights, never over the time given), legs of similar
/// length, flights the schedule operates today, no route flown twice and no airport visited twice (apart from the
/// way home), and scheduled flights over routes still to be added. Only flights this aircraft may fly are used: its
/// type allowed by the route, within its range, not a training flight, not one another pilot has booked, not a
/// route tied to a different aircraft.
/// </summary>
public static class FsaRoster
{
    public const int TurnaroundMinutes = 45;
    /// <summary>The shortest flight worth putting on a roster, and the room left for each flight still to come.</summary>
    public const int MinLegMinutes = 25;
    public const int MaxFlights = 8;
    private const int Beam = 400;
    private const int BranchPerState = 40;
    /// <summary>An aircraft whose range is more than this many times the day's longest flight counts as too big for it,
    /// each doubling beyond costing <see cref="OversizePenalty"/>: "any aircraft" then takes the right-sized one.</summary>
    private const double OversizeFactor = 2.5, OversizePenalty = 0.3;

    /// <summary>Light aircraft are not airline flying, so never on a roster: the airline's "general aviation"
    /// fleet, and the light types wherever they are (a training fleet's Mooney).</summary>
    public static bool IsGeneralAviation(FsaAircraft a) =>
        a.FleetName.Contains("general aviation", StringComparison.OrdinalIgnoreCase) || GaTypes.Contains(a.Icao.Trim());

    private static readonly HashSet<string> GaTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "C150", "C152", "C162", "C172", "C177", "C182", "C206", "C210", "C208", "PA18", "PA28", "PA32", "PA34", "PA44", "PA46",
        "SR20", "SR22", "DA20", "DA40", "DA42", "DA62", "BE33", "BE35", "BE36", "BE55", "BE58", "M20P", "M20T", "TBM7", "TBM8",
        "TBM9", "PC6", "PC12", "P28A", "P28R", "C82R", "B350", "BE20", "BE9L", "KODI", "EPIC",
    };

    /// <summary>Business jets: flown on a roster when the pilot picks one, never taken for "any aircraft" while an
    /// airliner is free (sized-for-the-day scoring otherwise preferred a Citation for two-hour hops).</summary>
    public static bool IsBusinessJet(FsaAircraft a) => BizTypes.Contains(a.Icao.Trim());

    private static readonly HashSet<string> BizTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "C25A", "C25B", "C25C", "C25M", "C510", "C525", "C550", "C560", "C56X", "C680", "C68A", "C700", "C750", "E50P", "E55P",
        "LJ35", "LJ45", "LJ60", "LJ75", "H25B", "CL30", "CL35", "CL60", "F2TH", "F900", "FA7X", "FA8X", "F7X", "FA50", "GLF4",
        "GLF5", "GLF6", "G280", "GLEX", "GL5T", "GL7T", "PC24", "HDJT", "SF50",
    };

    public static FsaRosterResult Build(FsaRosterRequest q)
    {
        // every distance asked once: the same airport pairs come up for every aircraft type and every flight count,
        // and a navigation-database lookup is far slower than the search itself (measured: 10-40 s without this)
        var known = new Dictionary<(string, string), double?>();
        var distance = q.DistanceNm;
        q = q with
        {
            DistanceNm = (a, b) =>
            {
                var key = (a.ToUpperInvariant(), b.ToUpperInvariant());
                if (!known.TryGetValue(key, out var d)) known[key] = d = distance(a, b);
                return d;
            },
        };
        if (q.Flights < 1) return new(null, "Ask for at least one flight.");
        int flights = Math.Min(q.Flights, MaxFlights);
        if (q.AvailableMinutes < MinLegMinutes) return new(null, "That is not enough time for a flight.");
        var aircraft = q.Aircraft.Where(a => a.Id > 0 && !IsGeneralAviation(a))
            .GroupBy(a => a.TypeId > 0 ? $"T{a.TypeId}" : a.Icao.ToUpperInvariant())
            .Select(g => g.OrderByDescending(a => a.Condition).First()).ToList();
        // "any aircraft": an airliner when there is one; a business jet only when it is all there is (or was picked)
        if (aircraft.Any(a => !IsBusinessJet(a))) aircraft = aircraft.Where(a => !IsBusinessJet(a)).ToList();
        if (aircraft.Count == 0)
            return new(null, q.Aircraft.Any(a => a.Id > 0)
                ? $"Rosters are flown in the airline's airliners, and the only aircraft free at {q.Here} are light aircraft."
                : $"No aircraft of the airline is free at {q.Here}, so there is nothing to fly the roster in.");
        var avoid = new HashSet<string>(q.Avoid ?? Array.Empty<string>());
        string today = ((int)q.NowUtc.DayOfWeek == 0 ? 7 : (int)q.NowUtc.DayOfWeek).ToString(CultureInfo.InvariantCulture);
        var ctx = new Ctx(
            q.Routes.ToLookup(r => r.Dep.Trim().ToUpperInvariant()),
            q.Routes.Where(r => r.Days.Length == 0 || r.Days.Contains(today)).Select(r => r.Id).ToHashSet(),
            new HashSet<string>(q.BookedNumbers.Select(b => b.Trim()), StringComparer.OrdinalIgnoreCase),
            q.NewRoutes?.Values.ToLookup(w => w.Dep.Trim().ToUpperInvariant()));

        // fewer flights only when the number asked for cannot be found at all (or only rosters already shown)
        for (int n = flights; n >= 1; n--)
        {
            FsaRosterPlan? best = null;
            foreach (var ac in aircraft)
            {
                var plan = Search(q, ctx, ac, n, avoid);
                if (plan != null && (best == null || plan.Score > best.Score)) best = plan;
            }
            if (best == null) continue;
            // short because every roster of the full length has been shown already, not because none fits
            bool shownAll = n < flights && avoid.Count > 0 && aircraft.Any(ac => Search(q, ctx, ac, flights, new HashSet<string>()) != null);
            string? note = n >= flights ? null
                : shownAll ? $"No other roster of {Count(flights)} fits what you asked; this one has {Count(n)}."
                : $"Only {Count(n)} fit{(n == 1 ? "s" : "")} {Hours(q.AvailableMinutes)}" + (q.FinishHere ? $" ending at {q.Home}" : "") + $" from the airline's schedule, so the roster has {Count(n)}." +
                  WhyNoMore(q, ctx, aircraft.FirstOrDefault(a => a.Id == best.AircraftId) ?? aircraft[0], best);
            return new(best, note);
        }
        return new(null, avoid.Count > 0
            ? "No other roster fits what you asked for. Try more time, fewer flights, or another aircraft."
            : $"No roster of flights fits {Hours(q.AvailableMinutes)} from {q.Here}" + (q.FinishHere ? $" ending at {q.Home}" : "") +
              ". Try more time, fewer flights" + (q.FinishHere ? ", not ending back home" : "") + ", or another aircraft.");
    }

    /// <summary>
    /// Why the roster stops short of what was asked, as a sentence (with its leading space): the shortest flight on
    /// from where it ends and how far past the time it would take the day; or that the schedule has no flight on from
    /// there this aircraft can fly. Empty when the day must end at home (the way home decides that, not one flight).
    /// </summary>
    private static string WhyNoMore(FsaRosterRequest q, Ctx ctx, FsaAircraft ac, FsaRosterPlan plan)
    {
        if (q.FinishHere || plan.Legs.Count == 0) return "";
        string at = plan.Legs[^1].Arr;
        var onward = Options(q, ctx, ac, at).Where(l => !plan.Legs.Any(x => Same(x.Dep, l.Dep) && Same(x.Arr, l.Arr))).OrderBy(l => l.Minutes).FirstOrDefault();
        if (onward == null) return $" The airline's schedule has no flight on from {at} that this aircraft can fly.";
        int day = plan.DutyMinutes + TurnaroundMinutes + onward.Minutes;
        if (day <= q.AvailableMinutes) return "";   // it would fit: this is not the reason, so say nothing rather than something false
        return $" The shortest flight on from {at}, to {onward.Arr} ({Hours(onward.Minutes)}), would make the day {Hours(day)}, over the {Hours(q.AvailableMinutes)} you have.";
    }

    /// <summary>The schedule indexed once: by departure, the routes running today, the numbers others have booked.</summary>
    private sealed record Ctx(ILookup<string, FsaRoute> ByDep, HashSet<int> RunsToday, HashSet<string> Booked, ILookup<string, FsaRealWorldRoute>? NewByDep);

    private sealed record State(string At, List<FsaRosterLeg> Legs, int Used, double Score, HashSet<string> Visited);

    private static FsaRosterPlan? Search(FsaRosterRequest q, Ctx ctx, FsaAircraft ac, int n, HashSet<string> avoid)
    {
        var options = new Dictionary<string, List<FsaRosterLeg>>(StringComparer.OrdinalIgnoreCase);
        List<FsaRosterLeg> From(string icao)
        {
            if (!options.TryGetValue(icao, out var list)) options[icao] = list = Options(q, ctx, ac, icao);
            return list;
        }
        double target = Math.Max(MinLegMinutes, (q.AvailableMinutes - TurnaroundMinutes * (n - 1)) / (double)n * 0.92);
        var seen = new HashSet<string>(q.AlreadyVisited ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase) { q.Here };
        var beam = new List<State> { new(q.Here, new List<FsaRosterLeg>(), 0, 0, seen) };
        for (int depth = 0; depth < n; depth++)
        {
            bool last = depth == n - 1;
            int after = n - depth - 1;   // flights still to come after this one
            var next = new List<State>();
            foreach (var s in beam)
            {
                int turn = s.Legs.Count > 0 ? TurnaroundMinutes : 0;
                var fits = From(s.At)
                    .Where(l => depth > 0 || q.FirstLegIds == null || l.IsNew || q.FirstLegIds.Contains(l.RouteId))
                    .Where(l => s.Used + turn + l.Minutes + after * (TurnaroundMinutes + MinLegMinutes) <= q.AvailableMinutes)
                    .Where(l => !s.Legs.Any(x => Same(x.Dep, l.Dep) && Same(x.Arr, l.Arr)))
                    .Where(l => !last || !q.FinishHere || Same(l.Arr, q.Home))
                    // the flight before the last must reach an airport with a way home
                    .Where(l => !q.FinishHere || after != 1 || From(l.Arr).Any(h => Same(h.Arr, q.Home)))
                    .Select(l => (leg: l, score: LegScore(l, target, ctx, s, last, q)))
                    .OrderByDescending(x => x.score).Take(BranchPerState);
                foreach (var (leg, score) in fits)
                {
                    var visited = new HashSet<string>(s.Visited, StringComparer.OrdinalIgnoreCase) { leg.Arr };
                    next.Add(new State(leg.Arr, s.Legs.Append(leg).ToList(), s.Used + turn + leg.Minutes, s.Score + score, visited));
                }
            }
            if (next.Count == 0) return null;
            beam = next.OrderByDescending(s => s.Score).Take(Beam).ToList();
        }
        // the day: how much of the time it uses (the more the better, never over) and how even the flights are; and an
        // aircraft sized for its longest flight (a 747 on two-hour hops was the pick when "any aircraft" was asked)
        double rangeNm = FsaAircraftRange.Of(ac.Icao) ?? FsaAircraftRange.UnknownTypeMaxNm;
        var plans = beam.Select(s =>
        {
            double longest = s.Legs.Max(l => q.DistanceNm(l.Dep, l.Arr) ?? 0);
            double oversize = longest > 0 ? Math.Max(0, Math.Log2(rangeNm / (longest * OversizeFactor))) : 0;
            double use = s.Used / (double)q.AvailableMinutes;
            double mean = s.Legs.Average(l => l.Minutes);
            double spread = s.Legs.Count > 1 ? Math.Sqrt(s.Legs.Average(l => (l.Minutes - mean) * (l.Minutes - mean))) / mean : 0;
            return new FsaRosterPlan(ac.Id, ac.Icao, ac.Registration, ac.TypeId, s.Legs, s.Score / n + 2.5 * use - 0.6 * spread - OversizePenalty * oversize);
        });
        return plans.Where(p => !avoid.Contains(p.Signature)).OrderByDescending(p => p.Score).FirstOrDefault();
    }

    private static double LegScore(FsaRosterLeg l, double target, Ctx ctx, State s, bool last, FsaRosterRequest q)
    {
        double score = -Math.Abs(l.Minutes - target) / target;
        if (l.IsNew) score -= 0.35 - Math.Min(0.15, l.RealFlights / 100.0);   // the schedule first; a busy real route less so
        else if (ctx.RunsToday.Contains(l.RouteId)) score += 0.15;
        bool home = last && q.FinishHere && Same(l.Arr, q.Home);
        if (!home && s.Visited.Contains(l.Arr)) score -= 0.3;   // been there today: a different airport is a nicer day
        return score;
    }

    /// <summary>The flights this aircraft may fly from an airport: scheduled ones first, then routes to be added.</summary>
    private static List<FsaRosterLeg> Options(FsaRosterRequest q, Ctx ctx, FsaAircraft ac, string icao)
    {
        var list = new List<FsaRosterLeg>();
        var scheduledPairs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in ctx.ByDep[icao.Trim().ToUpperInvariant()])
        {
            scheduledPairs.Add(r.Arr);
            if (r.FlightType == 1 || r.State != 0 || Same(r.Arr, r.Dep)) continue;                 // training, or taken
            if (ctx.Booked.Contains(r.Number.Trim())) continue;                             // another pilot has it
            if (r.AircraftId > 0 && r.AircraftId != ac.Id) continue;                                // tied to another aircraft
            if (!FsaFlyNext.Allowed(r, ac)) continue;
            if (q.Runway != null && !FsaAirportFit.Suits(ac.Icao, q.Runway(r.Arr))) continue;   // no A321 into London City
            double? d = q.DistanceNm(r.Dep, r.Arr);
            if (d is double nm && !FsaAircraftRange.CanFly(ac.Icao, nm)) continue;
            int minutes = d == null && r.DurationMinutes <= 0 ? 0 : FsaScheduleTimes.FlightMinutes(r, ac.Icao, d);
            if (minutes < MinLegMinutes) continue;
            list.Add(new FsaRosterLeg(r.Dep.ToUpperInvariant(), r.Arr.ToUpperInvariant(), minutes, r.Id, r.Number));
        }
        if (ctx.NewByDep != null)
            foreach (var rw in ctx.NewByDep[icao.Trim().ToUpperInvariant()])
            {
                if (scheduledPairs.Contains(rw.Arr) || Same(rw.Arr, icao)) continue;   // the airline has it already
                if (q.Runway != null && !FsaAirportFit.Suits(ac.Icao, q.Runway(rw.Arr))) continue;
                if (q.DistanceNm(rw.Dep, rw.Arr) is not double nm || nm < 60 || !FsaAircraftRange.CanFly(ac.Icao, nm)) continue;
                int minutes = FsaScheduleTimes.EstimateMinutes(nm, ac.Icao);
                if (minutes < MinLegMinutes) continue;
                list.Add(new FsaRosterLeg(rw.Dep.ToUpperInvariant(), rw.Arr.ToUpperInvariant(), minutes, 0, "", rw.Flights));
            }
        // one flight per destination: the scheduled one (several numbers for the same pair are the same day)
        // (of several numbers for one pair, one that runs today)
        return list.GroupBy(l => l.Arr, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderBy(l => l.IsNew).ThenByDescending(l => ctx.RunsToday.Contains(l.RouteId)).First()).ToList();
    }

    /// <summary>A distance function over airport positions, each airport looked up once (a navigation-database
    /// lookup opens a connection; a roster asks for thousands of pairs). Not thread-safe: one per roster build.</summary>
    public static Func<string, string, double?> Distances(Func<string, (double lat, double lon)?> position)
    {
        var at = new Dictionary<string, (double, double)?>(StringComparer.OrdinalIgnoreCase);
        (double, double)? P(string icao) { if (!at.TryGetValue(icao, out var p)) at[icao] = p = position(icao); return p; }
        return (a, b) => P(a) is var (la, lo) && P(b) is var (lb, lob) ? FsaFuelCheck.Nm(la, lo, lb, lob) : null;
    }

    // ---------------- words ----------------

    /// <summary>The roster's lines: a summary, then each flight; the first <paramref name="done"/> are marked flown,
    /// and the rest carry the time they might leave and land if the next one leaves at <paramref name="startUtc"/>.</summary>
    public static List<string> Lines(FsaRosterPlan p, DateTime startUtc, Func<string, string> place, Func<string, string> typeName, int done = 0)
    {
        string end = p.Legs.Count > 0 ? p.Legs[^1].Arr : "";
        var lines = new List<string>
        {
            Count(p.Legs.Count) + (p.AircraftIcao.Length > 0 ? $" in {typeName(p.AircraftIcao)}" + (p.Registration.Length > 0 ? $" {p.Registration}" : "") : "") +
            $": {Hours(p.FlyingMinutes)} flying, {Hours(p.DutyMinutes)} with turnarounds, ending at {place(end)}.",
        };
        var t = startUtc;
        for (int i = 0; i < p.Legs.Count; i++)
        {
            var l = p.Legs[i];
            string head = $"{i + 1}. " + (l.Charter ? "Charter" : l.IsNew ? "New route (you add it to the schedule)" : l.Number) + $", {place(l.Dep)} to {place(l.Arr)}, {Hours(l.Minutes)}";
            if (i < done) { lines.Add(head + ". Flown."); continue; }
            var land = t.AddMinutes(l.Minutes);
            lines.Add(head + $", off about {t:HH:mm}, landing about {land:HH:mm} UTC." + (i == done && done > 0 ? " Next." : ""));
            t = land.AddMinutes(TurnaroundMinutes);
        }
        if (p.Legs.Any(l => l.IsNew)) lines.Add("Routes the airline does not fly yet come from real-world traffic; when you get to one, FSA Companion helps you add it to the schedule before booking it.");
        return lines;
    }

    public static string Count(int n) => n == 1 ? "1 flight" : $"{n} flights";

    public static string Hours(int minutes)
    {
        int h = minutes / 60, m = minutes % 60;
        return h == 0 ? $"{m} minutes" : m == 0 ? (h == 1 ? "1 hour" : $"{h} hours") : $"{h} h {m:00} min";
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}

/// <summary>A roster under way, kept on this computer (%APPDATA%\FSACompanion\roster.json): the flights, how many are
/// flown, and the aircraft. It survives a restart and is cleared when finished or cancelled.</summary>
public sealed class FsaRosterState
{
    public int AircraftId { get; set; }
    public string AircraftIcao { get; set; } = "";
    public string Registration { get; set; } = "";
    public int TypeId { get; set; }
    public List<FsaRosterLeg> Legs { get; set; } = new();
    /// <summary>How many flights are flown; Legs[Done] is the next one.</summary>
    public int Done { get; set; }
    public string Here { get; set; } = "";
    public bool FinishHere { get; set; }
    public int AvailableMinutes { get; set; }
    public DateTime CreatedUtc { get; set; }
    /// <summary>The filed reports counted against the roster: the same report never moves it on twice.</summary>
    public List<int> CountedReportIds { get; set; } = new();

    public bool Counted(int reportId) => reportId > 0 && CountedReportIds.Contains(reportId);

    /// <summary>Made by hand (Create roster, "I'll pick the flights myself"): kept even with no flights on it yet.</summary>
    public bool Manual { get; set; }

    /// <summary>Built with real-world routes the airline does not fly yet: the rest, built again, may use them too.</summary>
    public bool RealWorld { get; set; }

    /// <summary>After a diversion, the flight on to where the aircraft was going: offered until the pilot says yes or no.</summary>
    public FsaCarryOn? CarryOn { get; set; }

    /// <summary>Every flight on it flown (a roster with none on it is not finished: flights are still to be added), and
    /// no flight on from a diversion still to be offered.</summary>
    [JsonIgnore] public bool Finished => Legs.Count > 0 && Done >= Legs.Count && CarryOn == null;
    [JsonIgnore] public FsaRosterLeg? Next => Done >= 0 && Done < Legs.Count ? Legs[Done] : null;

    public FsaRosterPlan AsPlan() => new(AircraftId, AircraftIcao, Registration, TypeId, Legs, 0);

    public static FsaRosterState From(FsaRosterPlan p, string here, bool finishHere, int available, DateTime now) => new()
    {
        AircraftId = p.AircraftId, AircraftIcao = p.AircraftIcao, Registration = p.Registration, TypeId = p.TypeId,
        Legs = p.Legs.ToList(), Here = here, FinishHere = finishHere, AvailableMinutes = available, CreatedUtc = now,
    };

    /// <summary>What a filed flight from <paramref name="dep"/> to <paramref name="arr"/> means for the roster. The
    /// next flight flown as planned moves it on; flown from the right airport but landed elsewhere (a diversion)
    /// moves it on too, with a note that the next one leaves from somewhere else; any other flight leaves it where it
    /// was, said so.</summary>
    public (bool advanced, string note) AfterFlight(string dep, string arr)
    {
        if (Next is not { } leg) return (false, "");
        if (Same(leg.Dep, dep) && Same(leg.Arr, arr)) { Done++; return (true, ""); }
        if (Same(leg.Dep, dep))
        {
            Done++;
            // the flight on to where it was going is offered, unless the next roster flight leaves from here anyway
            CarryOn = Next is { } nx && Same(nx.Dep, arr) ? null : new FsaCarryOn(arr.Trim().ToUpperInvariant(), leg.Arr);
            return (true, Next is { } n && !Same(n.Dep, arr)
                ? $"You landed at {arr}, not {leg.Arr}; your next roster flight leaves from {n.Dep}, so you will be offered a move there."
                : $"You landed at {arr}, not {leg.Arr}.");
        }
        return (false, $"That flight, {dep} to {arr}, was not on your roster. Your next roster flight is still {(leg.IsNew ? "the new route" : leg.Number)}, {leg.Dep} to {leg.Arr}.");
    }

    /// <summary>
    /// Catches up with flights filed while FSA Companion was not running: the pilot's own flights since the roster was
    /// made, oldest first, each moving it on when it leaves from the next flight's airport. Only when the pilot is not
    /// at the next flight's departure (standing there, it has not been flown). Returns how many it moved on.
    /// </summary>
    public int CatchUp(IEnumerable<FsaAirlineFlight> mine, string pilotAt)
    {
        if (Next is not { } first || pilotAt.Length == 0 || Same(first.Dep, pilotAt)) return 0;
        int moved = 0;
        foreach (var f in mine.Where(f => f.When is { } w && w >= CreatedUtc.AddHours(-1) && !Counted(f.Id)).OrderBy(f => f.When))
        {
            if (Next is not { } leg) break;
            if (!Same(f.Dep, leg.Dep)) continue;
            if (AfterFlight(f.Dep, f.Arr).advanced) { CountedReportIds.Add(f.Id); moved++; }
        }
        return moved;
    }

    /// <summary>The flight on from a diversion, as the next roster flight.</summary>
    public void AcceptCarryOn(FsaRosterLeg leg)
    {
        Legs.Insert(Math.Min(Done, Legs.Count), leg);
        CarryOn = null;
    }

    /// <summary>The flight on from a diversion not wanted: the roster carries on from its next flight.</summary>
    public void DeclineCarryOn() => CarryOn = null;

    /// <summary>A flight added at the end.</summary>
    public void Append(FsaRosterLeg leg) => Legs.Add(leg);

    /// <summary>A flight not flown yet taken off; false for one already flown.</summary>
    public bool Remove(int index)
    {
        if (index < Done || index >= Legs.Count) return false;
        Legs.RemoveAt(index);
        return true;
    }

    /// <summary>The rest of the roster replaced (a flight no longer free): the flown ones kept.</summary>
    public void ReplaceRest(IReadOnlyList<FsaRosterLeg> rest) => Legs = Legs.Take(Done).Concat(rest).ToList();

    /// <summary>A leg added to the schedule: the new route's id and number from now on.</summary>
    public void Scheduled(int index, int routeId, string number)
    {
        if (index >= 0 && index < Legs.Count) Legs[index] = Legs[index] with { RouteId = routeId, Number = number };
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    // ---------------- kept on this computer ----------------

    private static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FSACompanion", "roster.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static FsaRosterState? Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            var s = JsonSerializer.Deserialize<FsaRosterState>(File.ReadAllText(FilePath), Json);
            return s != null && (s.Legs.Count > 0 || s.Manual) && !s.Finished ? s : null;
        }
        catch (Exception ex) { Log.Warn("roster", $"load: {ex.Message}"); return null; }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception ex) { Log.Warn("roster", $"save: {ex.Message}"); }
    }

    public static void Clear()
    {
        try { if (File.Exists(FilePath)) File.Delete(FilePath); }
        catch (Exception ex) { Log.Warn("roster", $"clear: {ex.Message}"); }
    }
}
