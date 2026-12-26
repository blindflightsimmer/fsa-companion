namespace FsaCompanion.Services;

/// <summary>A line of Find a flight's real-world list: a route real airlines fly. <see cref="Route"/> is the
/// airline's scheduled flight for it (booked the usual way), or null when the schedule has none — then
/// <see cref="Aircraft"/> is the airline's free aircraft at the departure that can fly it, closest type first, and the
/// flight is a charter or a new schedule route.</summary>
/// <remarks><see cref="Live"/> is set for a flight leaving the airport now (adsb.lol + adsbdb), with any others to the
/// same destination counted in <see cref="AlsoLeaving"/>; <see cref="Real"/> is then the file's figures for the route,
/// when it has them. Every line has at least one of the two.</remarks>
public sealed record FindRealWorldEntry(FsaRealWorldRoute? Real, FsaRoute? Route, FsaAircraft? Aircraft, int Minutes, double DistanceNm,
    LiveDeparture? Live = null, int AlsoLeaving = 0, double ShortRunwayFt = 0)
{
    /// <summary>The named aircraft is too big for the destination's longest runway (<see cref="ShortRunwayFt"/> feet):
    /// said on the line. It is only named when nothing at the departure suits that runway.</summary>
    public bool RunwayShort => ShortRunwayFt > 0;
    public string Dep => Route?.Dep ?? Live?.Dep ?? Real!.Dep;
    public string Arr => Route?.Arr ?? Live?.Arr ?? Real!.Arr;
    public bool Scheduled => Route != null;
}

/// <summary>The filters of Find a flight, as the real-world list applies them.</summary>
/// <param name="From">Departure airport, or null for any.</param>
/// <param name="To">Destination, or null for any.</param>
/// <param name="Country">Destination country, or null for any.</param>
/// <param name="LengthIndex">The Length box: 0 any, 1 under 1 hour, 2 1 to 3 hours, 3 3 to 6 hours, 4 over 6 hours.</param>
/// <param name="TodayOnly">Days: Operating today (only narrows scheduled flights; a charter flies any day).</param>
public sealed record FindRealWorldFilter(string? From, string? To, string? Country, int LengthIndex, bool TodayOnly);

/// <summary>
/// Pure: Find a flight's "Show real-world routes" list (2026-12-08). Every route in the real-world file
/// (<see cref="FsaRealWorldRoutes"/>) that the page's filters leave:
/// <list type="bullet">
/// <item>scheduled routes real airlines fly, from the schedule list the page shows (so "Only flights I can book now"
/// still applies to them), with an aircraft of the airline at the departure of a type the route allows and with the range;</item>
/// <item>real-world routes the airline's schedule does not have at all, but only where one of the airline's aircraft,
/// free and in at least <see cref="FsaFlyNext.MinCondition"/> percent condition, is parked at the departure and can fly
/// that far — those are booked as a charter, or added to the schedule.</item>
/// </list>
/// Busiest first. The file only counts departures from the airports it reads, so an airport may have none.
/// </summary>
public static class FsaFindRealWorld
{
    /// <summary>The most lines the list shows; the rest are counted in the status.</summary>
    public const int MaxLines = 300;

    /// <param name="real">The real-world routes, by "DEP>ARR".</param>
    /// <param name="shown">The schedule routes the page would list (its source, before From/To and the other filters).</param>
    /// <param name="schedule">The whole schedule: a pair in it is never offered as "not in the schedule".</param>
    /// <param name="fleet">The airline's aircraft.</param>
    /// <param name="position">An airport's position, or null when not known.</param>
    /// <param name="countryOf">An airport's country, or null when not known (then it is left out when a country is chosen).</param>
    /// <param name="today">Today as FS Airlines writes it, '1' Monday to '7' Sunday.</param>
    /// <param name="total">Every entry that matched, before <see cref="MaxLines"/>.</param>
    public static List<FindRealWorldEntry> List(IReadOnlyDictionary<string, FsaRealWorldRoute> real, IEnumerable<FsaRoute> shown,
        IEnumerable<FsaRoute> schedule, IReadOnlyList<FsaAircraft> fleet, Func<string, (double lat, double lon)?> position,
        Func<string, string?> countryOf, FindRealWorldFilter f, char today, out int total, IReadOnlyList<LiveDeparture>? live = null, int cap = MaxLines, Func<string, FsaRunwayInfo?>? runwayOf = null)
    {
        // an aircraft that suits both airports' longest runways comes before one that does not (FsaAirportFit)
        bool Fits(FsaAircraft a, string dep, string arr) => runwayOf == null
            || (FsaAirportFit.Suits(a.Icao, runwayOf(dep)) && FsaAirportFit.Suits(a.Icao, runwayOf(arr)));
        FsaAircraft? Best(IEnumerable<FsaAircraft> c, FsaRealWorldRoute? w, string dep, string arr, double nm, string? liveType = null) =>
            Closest(c.OrderBy(a => Fits(a, dep, arr) ? 0 : 1), w, liveType, nm, a => Fits(a, dep, arr));
        double ShortFt(FsaAircraft? a, string arr) =>
            a != null && runwayOf?.Invoke(arr) is { LengthFt: > 0 } r && !FsaAirportFit.Suits(a.Icao, r) ? r.LengthFt : 0;
        var result = new List<FindRealWorldEntry>();
        var positions = new Dictionary<string, (double lat, double lon)?>(StringComparer.OrdinalIgnoreCase);
        (double lat, double lon)? Pos(string icao) => positions.TryGetValue(icao, out var p) ? p : positions[icao] = position(icao);
        double Nm(string dep, string arr) => Pos(dep) is { } a && Pos(arr) is { } b ? FlightDebrief.Metres(a.lat, a.lon, b.lat, b.lon) / 1852 : 0;
        bool Same(string a, string? b) => b != null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
        bool LengthFits(int m) => f.LengthIndex switch
        {
            1 => m > 0 && m < 60,
            2 => m >= 60 && m <= 180,
            3 => m > 180 && m <= 360,
            4 => m > 360,
            _ => true,
        };

        // the training fleet is kept for trainees' training flights: never offered for a real-world route
        var parkedAt = fleet.Where(a => a.FreeForBooking && !FsaTraining.InTrainingFleet(a) && a.Condition >= FsaFlyNext.MinCondition && a.Location.Trim().Length > 0)
            .ToLookup(a => a.Location.Trim().ToUpperInvariant());

        // scheduled flights real airlines fly, as the page's own list would show them
        foreach (var r in shown)
        {
            if (f.From != null && !Same(r.Dep, f.From)) continue;
            if (f.To != null && !Same(r.Arr, f.To)) continue;
            if (f.Country != null && r.ArrCountry != f.Country) continue;
            if (!LengthFits(r.DurationMinutes)) continue;
            if (f.TodayOnly && r.Days.Length > 0 && !r.Days.Contains(today)) continue;
            if (!real.TryGetValue(Key(r.Dep, r.Arr), out var w)) continue;
            if (ScheduledAircraft(r) is not { } rac) continue;
            result.Add(new FindRealWorldEntry(w, r, rac, r.DurationMinutes, Nm(r.Dep, r.Arr), ShortRunwayFt: ShortFt(rac, r.Arr)));
        }

        // only with an aircraft of the airline there that may fly it (the route's types) and has the range
        FsaAircraft? ScheduledAircraft(FsaRoute r, LiveDeparture? lv = null)
        {
            double rnm = Nm(r.Dep, r.Arr);
            var candidates = parkedAt[r.Dep.Trim().ToUpperInvariant()].Where(a => FsaFlyNext.Allowed(r, a) && FsaAircraftRange.CanFly(a.Icao, rnm));
            return Best(candidates, real.TryGetValue(Key(r.Dep, r.Arr), out var rw) ? rw : null, r.Dep, r.Arr, rnm, lv?.Type);
        }

        // real-world routes the schedule lacks, where an aircraft of the airline at the departure can fly it
        var scheduled = new HashSet<string>(schedule.Select(r => Key(r.Dep, r.Arr)), StringComparer.OrdinalIgnoreCase);
        foreach (var w in real.Values)
        {
            if (f.From != null && !Same(w.Dep, f.From)) continue;
            if (f.To != null && !Same(w.Arr, f.To)) continue;
            if (Same(w.Dep, w.Arr) || scheduled.Contains(Key(w.Dep, w.Arr))) continue;
            var here = parkedAt[w.Dep.ToUpperInvariant()];
            if (!here.Any()) continue;
            if (f.Country != null && countryOf(w.Arr) != f.Country) continue;
            double nm = Nm(w.Dep, w.Arr);
            if (nm <= 0) continue;   // an airport the navigation database does not know: no range or length to judge by
            int minutes = FsaFlyNext.MinutesFor(nm);
            if (!LengthFits(minutes)) continue;
            var ac = Best(here.Where(a => FsaAircraftRange.CanFly(a.Icao, nm)), w, w.Dep, w.Arr, nm);
            if (ac == null) continue;
            result.Add(new FindRealWorldEntry(w, null, ac, minutes, nm, ShortRunwayFt: ShortFt(ac, w.Arr)));
        }

        total = result.Count;
        var fileLines = result.OrderByDescending(e => e.Real!.Flights).ThenBy(e => e.Scheduled ? 0 : 1)
            .ThenBy(e => e.Dep, StringComparer.Ordinal).ThenBy(e => e.Arr, StringComparer.Ordinal)
            .ThenBy(e => e.Route?.DepTime ?? 0).ToList();

        // leaving now (live): one line per destination at the top, by the same rules; the file's line for that pair
        // is folded into it (its figures said on the live line), never counted twice. Arriving now (To alone): one line
        // per airport the flights came from, with an aircraft of the airline there to fly the same route.
        var liveLines = new List<FindRealWorldEntry>();
        var shownList = shown as IList<FsaRoute> ?? shown.ToList();
        foreach (var g in (live ?? Array.Empty<LiveDeparture>()).GroupBy(d => d.Arriving ? d.Dep : d.Arr, StringComparer.OrdinalIgnoreCase))
        {
            var d = g.First();   // already in phase order: taxiing, at the stand, just departed; or landing, taxiing in, arrived
            if (f.From != null && !Same(d.Dep, f.From)) continue;
            if (f.To != null && !Same(d.Arr, f.To)) continue;
            if (Same(d.Dep, d.Arr)) continue;
            if (f.Country != null && countryOf(d.Arr) != f.Country) continue;
            real.TryGetValue(Key(d.Dep, d.Arr), out var w);
            double nm = Nm(d.Dep, d.Arr);
            FindRealWorldEntry? e = null;
            if (scheduled.Contains(Key(d.Dep, d.Arr)))
            {
                // in the schedule: the page's own list of it (filters and "can book now" included), first one an aircraft here may fly
                foreach (var r in shownList.Where(r => Same(r.Dep, d.Dep) && Same(r.Arr, d.Arr)
                                                       && (!f.TodayOnly || r.Days.Length == 0 || r.Days.Contains(today)) && LengthFits(r.DurationMinutes))
                                           .OrderBy(r => r.DepTime))
                    if (ScheduledAircraft(r, d) is { } rac) { e = new FindRealWorldEntry(w, r, rac, r.DurationMinutes, nm, d, g.Count() - 1, ShortFt(rac, d.Arr)); break; }
            }
            else if (nm > 0 && LengthFits(FsaFlyNext.MinutesFor(nm)))
            {
                var ac = Best(parkedAt[d.Dep.ToUpperInvariant()].Where(a => FsaAircraftRange.CanFly(a.Icao, nm)), w, d.Dep, d.Arr, nm, d.Type);
                if (ac != null) e = new FindRealWorldEntry(w, null, ac, FsaFlyNext.MinutesFor(nm), nm, d, g.Count() - 1, ShortFt(ac, d.Arr));
            }
            if (e == null) continue;
            liveLines.Add(e);
            fileLines.RemoveAll(x => Same(x.Dep, e.Dep) && Same(x.Arr, e.Arr));
        }
        total = liveLines.Count + fileLines.Count;
        return liveLines.Concat(fileLines.Take(cap)).ToList();
    }

    /// <summary>The aircraft of the closest type to what really flies the route, best condition first.</summary>
    /// <param name="liveType">The type of the real flight leaving now, when there is one: wanted first.</param>
    /// <param name="fits">Suits both runways: ranked before everything else.</param>
    private static FsaAircraft? Closest(IEnumerable<FsaAircraft> candidates, FsaRealWorldRoute? w, string? liveType, double nm, Func<FsaAircraft, bool> fits)
    {
        var types = new Dictionary<string, int>(w?.Types ?? new Dictionary<string, int>(), StringComparer.OrdinalIgnoreCase);
        var wanted = new List<string?>();
        if (!string.IsNullOrWhiteSpace(liveType)) { wanted.Add(liveType); types[liveType] = types.GetValueOrDefault(liveType) + 1; }
        wanted.AddRange(types.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => (string?)kv.Key));
        var basis = new FsaRealWorldRoute("", "", 0, types, "");
        // the same type, then the family, then the size nearest what really flies it (an MD-11 is no match for an ATR route)
        return candidates.OrderBy(a => fits(a) ? 0 : 1).ThenBy(a => FsaRealWorldRoutes.Closeness(a.Icao, wanted.ToArray()))
            .ThenBy(a => FsaRealWorldRoutes.SizeGap(a.Icao, basis, nm))
            .ThenByDescending(a => a.Condition)
            .ThenBy(a => a.Registration, StringComparer.Ordinal).FirstOrDefault();
    }

    private static string Key(string dep, string arr) => dep.Trim().ToUpperInvariant() + ">" + arr.Trim().ToUpperInvariant();

    /// <summary>One line of the list.
    /// "BVI0949, Newcastle to Heathrow, 1 hour 35 minutes, daily. Flown 10 times on 7 December in the real world, mostly
    /// A320 family. Aircraft at Newcastle: G-ABCD, A320neo, one of the types that flies it."
    /// "Not in the schedule: Newcastle to Paris Charles de Gaulle, about 1 hour 25 minutes. Flown 12 times on 7 December in
    /// the real world, mostly A320 family. Aircraft at Newcastle: G-ABCD, A320neo. Add it to the schedule, or book it as a charter."</summary>
    public static string Line(FindRealWorldEntry e, Func<string, string> airportName, Func<FsaRoute, string> scheduledLine, Func<string, string> typeName, bool canAdd)
    {
        bool flownBy(FsaAircraft a) => (e.Real != null && FsaRealWorldRoutes.FlownBy(e.Real, a.Icao))
                                       || (e.Live is { Type.Length: > 0 } l && FsaRealWorldRoutes.Family(l.Type) == FsaRealWorldRoutes.Family(a.Icao));
        string aircraft = e.Aircraft is { } a
            ? $" Aircraft at {airportName(e.Dep)}: {a.Registration}, {typeName(a.Icao)}{(flownBy(a) ? ", one of the types that flies it" : "")}." +
              (e.RunwayShort ? $" {airportName(e.Arr)}'s longest runway, {e.ShortRunwayFt:#,0} feet, is short for it." : "")
            : "";
        string figures = e.Real != null ? " " + FsaRealWorldRoutes.Describe(e.Real) : "";
        string action = canAdd ? "Add it to the schedule, or book it as a charter." : "Book it as a charter.";
        string length = e.Minutes > 0 ? $", about {FsaOnTime.Span(e.Minutes)}" : "";
        if (e.Live is { } lv)
        {
            string lead;
            if (lv.Arriving)
            {
                string from = e.AlsoLeaving switch { 0 => "", 1 => ", and 1 more flight from there", _ => $", and {e.AlsoLeaving} more flights from there" };
                lead = $"Arriving now in the real world: {FsaLiveDepartures.Describe(lv, typeName)}, from {airportName(e.Dep)}{from}.";
            }
            else
            {
                string more = e.AlsoLeaving switch { 0 => "", 1 => ", and 1 more flight there", _ => $", and {e.AlsoLeaving} more flights there" };
                lead = $"Leaving now in the real world: {FsaLiveDepartures.Describe(lv, typeName)}, to {airportName(e.Arr)}{more}.";
            }
            if (e.Route is { } lr) return $"{lead} In the schedule: {scheduledLine(lr)}.{figures}{aircraft}";
            return $"{lead} Not in the schedule{length}.{figures}{aircraft} {action}";
        }
        if (e.Route is { } r) return $"{scheduledLine(r)}.{figures}{aircraft}";
        return $"Not in the schedule: {airportName(e.Dep)} to {airportName(e.Arr)}{length}.{figures}{aircraft} {action}";
    }

    /// <summary>The status line for "Leaving now only".</summary>
    /// <param name="seen">Flights seen leaving at all, before the aircraft rule; -1 when not known.</param>
    /// <param name="to">With From empty, the airport in To: then the lines are what is arriving there now.</param>
    public static string LeavingNowStatus(int shown, string? from, bool read, int scheduled, int seen = -1, string? to = null)
    {
        if (from == null && to != null) return ArrivingNowStatus(shown, to, read, scheduled, seen);
        if (from == null) return "Type an airport in From to see what is leaving there now, or only one in To to see what is arriving there.";
        if (!read) return $"What is leaving {from} right now could not be read. Try Refresh in a moment, or choose All real-world routes.";
        if (shown == 0 && seen == 0) return NoneSeen(from) + " Try Refresh in a few minutes, or choose All real-world routes.";
        if (shown == 0)
            return $"Nothing leaving {from} right now goes somewhere the airline's aircraft there can fly, or the filters leave none. " +
                   "Only flights at the stand, taxiing or just airborne are seen; try Refresh in a few minutes, or choose All real-world routes.";
        return $"{shown} destination{(shown == 1 ? "" : "s")} with a real flight leaving {from} now: {scheduled} in the airline schedule, {shown - scheduled} not in it. " +
               "Each has an aircraft of the airline there that can fly it. Press Enter on one to book it.";
    }

    /// <summary>The status line for "Leaving or arriving now only" with only To filled in.</summary>
    public static string ArrivingNowStatus(int shown, string to, bool read, int scheduled, int seen = -1)
    {
        if (!read) return $"What is arriving at {to} right now could not be read. Try Refresh in a moment, or choose All real-world routes.";
        if (shown == 0 && seen == 0) return NoneSeenArriving(to) + " Try Refresh in a few minutes, or choose All real-world routes.";
        if (shown == 0)
            return $"Flights are arriving at {to} right now, but the airline has no aircraft at the airports they came from that can fly the route, or the filters leave none. " +
                   "Only flights landing, taxiing in or just on the stand are seen; try Refresh in a few minutes, or choose All real-world routes.";
        return $"{shown} airport{(shown == 1 ? "" : "s")} with a real flight arriving at {to} now: {scheduled} in the airline schedule, {shown - scheduled} not in it. " +
               "Each has an aircraft of the airline at that airport that can fly the same route. Press Enter on one to book it.";
    }

    /// <summary>Nothing at all was seen arriving.</summary>
    public static string NoneSeenArriving(string to) => "No flights are seen arriving at " + to + " right now. Aircraft on the ground are only heard where a volunteer receiver is close to the airport, so some airports show flights only while they land, or none.";

    /// <summary>Why an airport in From has no lines, said instead of the general "match the filters": the file has
    /// no routes from it, the airline has no free aircraft there, those there are below the condition limit, or there
    /// are both but none can fly the routes (or the filters leave none). ESSA had 81 routes and said only "no routes". No
    /// routes never says "not read yet": ZSPD had been read and had none, with no receiver near it (2026-12-26).</summary>
    public static string EmptyReason(string from, int fileRoutes, int freeAircraftThere, int fitAircraftThere)
    {
        if (fileRoutes == 0)
            return $"No real-world routes are recorded from {from}. The figures come from volunteers' receivers, which miss many or all flights at some airports. " +
                   "Try another airport, or untick Show real-world routes to see the airline's own schedule.";
        string routes = $"{from} has {fileRoutes} real-world route{(fileRoutes == 1 ? "" : "s")}";
        if (freeAircraftThere == 0)
            return $"{routes}, but none of the airline's aircraft is free there, and every line needs one. Type an airport where the airline has aircraft in From " +
                   "(the Fleet tab's Location list shows where they are), or untick Show real-world routes and use Aircraft that can fly there.";
        if (fitAircraftThere == 0)
            return $"{routes}, but the airline's aircraft there are below {FsaFlyNext.MinCondition} percent condition. Try another airport, or untick Show real-world routes.";
        return $"{routes} and the airline has aircraft there, but none of them can fly those routes, or the filters leave none. Change the filters, or untick Show real-world routes.";
    }

    /// <summary>Nothing at all was seen leaving: a quiet hour, or no receiver near the airport to hear the ground.</summary>
    public static string NoneSeen(string? from) => "No flights are seen leaving " + (from ?? "there") + " right now. Aircraft on the ground are only heard where a volunteer receiver is close to the airport, so some airports show flights only just after take-off, or none.";

    /// <summary>The status line after the real-world list is filled.</summary>
    /// <param name="leavingNow">Lines for flights leaving now; null when what is leaving now was not read.</param>
    /// <param name="liveNote">Said after, about what is leaving now ("checking", "could not be read", "type an airport in From").</param>
    /// <param name="seen">Flights seen leaving From at all, before the aircraft rule; -1 when not known.</param>
    /// <param name="emptyReason">With nothing shown, why (<see cref="EmptyReason"/>); null for the general line.</param>
    /// <param name="arriving">The live lines are arrivals at To (From empty), not departures from From.</param>
    public static string Status(int shown, int total, int scheduled, string? from, string? to, bool haveFile, int? leavingNow = null, string liveNote = "", int seen = -1,
        string? emptyReason = null, bool arriving = false)
    {
        string tail = liveNote.Length > 0 ? " " + liveNote : "";
        string where = FsaFindFlight.Where(from, to);
        string sp = where.Length > 0 ? " " + where : "";
        if (!haveFile && shown == 0) return "The real-world routes could not be downloaded. Untick Show real-world routes to see the schedule, or try Refresh in a moment." + tail;
        if (shown == 0 && emptyReason != null) return emptyReason + tail;
        if (shown == 0)
            return $"No real-world routes{sp} match the filters. The figures come from yesterday's departures at the airports the airline flies from " +
                   "and the busiest others, so a small airport may have none. Change the filters, or untick Show real-world routes." + tail;
        int unscheduled = shown - scheduled;
        string more = total > shown ? $" Showing the busiest {shown} of {total}; narrow From or To to see the rest." : "";
        string now = leavingNow is not int ln ? ""
            : arriving
                ? (ln > 0 ? $" {ln} arriving now at the top, then busiest first."
                   : seen == 0 ? " " + NoneSeenArriving(to ?? "there")
                   : " Real flights are arriving there now, but the airline has no aircraft at the airports they came from that can fly the route, or the filters leave none.")
                : (ln > 0 ? $" {ln} leaving now at the top, then busiest first."
                   : seen == 0 ? " " + NoneSeen(from)
                   : " Real flights are leaving there now, but none goes somewhere the airline's aircraft there can fly, or the filters leave none.");
        return $"{shown} real-world route{(shown == 1 ? "" : "s")}{sp}: {scheduled} in the airline schedule, " +
               $"{unscheduled} not in it.{now}{more} Each has an aircraft of the airline at its departure that can fly it. Press Enter on one to book it." + tail;
    }
}
