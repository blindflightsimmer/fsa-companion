using System.Text.RegularExpressions;

namespace FsaCompanion.Services;

/// <summary>How big a VATSIM event is. The calendar has no such field: it is worked out from the name, the
/// description, the length and the controllers booked (<see cref="VatsimEventImpact.SizeOf"/>).</summary>
public enum VatsimEventSize { Small, Regional, Network }

/// <summary>Where an event touches a flight.</summary>
public enum VatsimEventWhere { Departure, Arrival, Alternate, NearDeparture, NearArrival, EnRoute, Oceanic }

/// <summary>An event that affects a flight: where, how big, whether it speaks of slots, and the line to read out.</summary>
public sealed record VatsimEventHit(VatsimEvent Event, VatsimEventWhere Where, VatsimEventSize Size, bool MentionsSlots, string Words);

/// <summary>
/// Pure: whether a VATSIM event affects a flight, and how big it is. Worked out from the events calendar alone, so it
/// answers days ahead: the traffic at the end of a long flight cannot be known when it is planned, but whether an
/// event is on at the arrival time, and whether it is a big one, always can.
/// </summary>
public static class VatsimEventImpact
{
    private const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    // whole words only: matched anywhere in a word, "cross the" hit controller exams, "light up" an unrelated event
    // and "flyin" nearly everything
    private static readonly Regex CrossThePond = new(@"\b(cross the pond|ctp)\b", Opt);
    private static readonly Regex NetworkName = new(@"\b(cross the pond|ctp|world\s?flight|cross the land|24\s?h|24\s?hours?|24\s?hrs?)\b", Opt);
    private static readonly Regex RegionalName = new(@"\b(real\s?ops|fno|friday night ops|overload|light up)\b|\S\s+live\b", Opt);
    private static readonly Regex Slots = new(@"\bslots?\b|\bctots?\b|booking\.vatsim\.net", Opt);
    private static readonly Regex NoSlots = new(@"\bno (slots?|slot bookings?|bookings?)( are| is)? (required|needed|necessary)\b|\bslots? (are |is )?not (required|needed|necessary)\b", Opt);
    private static readonly Regex ExamCallsign = new(@"\b([A-Z0-9]{3,4}(?:_[A-Z0-9]{1,3})?_(?:DEL|RMP|GND|TWR|DEP|APP|CTR|FSS))\b", RegexOptions.CultureInvariant);

    /// <summary>A controller examination, not an event for pilots (as <see cref="VatsimEvents.Filter"/> tells them).</summary>
    public static bool IsExam(VatsimEvent e) =>
        e.Type.Contains("Exam", StringComparison.OrdinalIgnoreCase) || e.Name.Contains("Exam]", StringComparison.OrdinalIgnoreCase);

    /// <summary>The event's description speaks of slots: "slot", "CTOT" or VATSIM's booking site, unless only to say
    /// none are needed. An examination never does.</summary>
    public static bool MentionsSlots(VatsimEvent e)
    {
        if (IsExam(e)) return false;
        string text = e.Summary + " " + e.Description;
        return Slots.IsMatch(NoSlots.Replace(text, " "));
    }

    /// <summary>Named Cross the Pond (or CTP).</summary>
    public static bool IsCrossThePond(VatsimEvent e) => !IsExam(e) && CrossThePond.IsMatch(e.Name);

    /// <summary>
    /// The event's size, the name weighed before the description, and never from a controller examination (always
    /// small). Network: named Cross the Pond, CTP, WorldFlight, Cross the Land or a 24-hour event, or organised by
    /// VATSIM itself with four or more airports. Regional: named Real Ops, FNO, Friday Night Ops, Overload, "... Live"
    /// or Light Up, or its description speaks of slots, or it lasts six hours or more, or four or more controllers
    /// are booked for it as an event (<paramref name="eventBookings"/>, from <see cref="EventBookings"/>). Otherwise
    /// small: the weekly evenings, city links, fly-ins, shuttles and milk runs.
    /// </summary>
    /// <summary>
    /// The United States' Friday Night Ops, whatever the event is called (they carry their own names: "GTOUT",
    /// "Honk"): organised in the USA division, starting on Friday evening in America (22:00 UTC on Friday to 02:00
    /// UTC on Saturday) and lasting three hours or more. These are the division's main weekly event and draw a
    /// crowd; no controller bookings exist there to show it.
    /// </summary>
    public static bool IsFridayNightOps(VatsimEvent e)
    {
        if (!e.Divisions.Contains("USA") || e.EndUtc - e.StartUtc < TimeSpan.FromHours(3)) return false;
        var s = e.StartUtc;
        return s.DayOfWeek == DayOfWeek.Friday && s.Hour >= 22 || s.DayOfWeek == DayOfWeek.Saturday && s.Hour < 2;
    }

    public static VatsimEventSize SizeOf(VatsimEvent e, int eventBookings = 0)
    {
        if (IsExam(e)) return VatsimEventSize.Small;
        if (NetworkName.IsMatch(e.Name) || e.OrganisedByVatsim && VatsimEvents.AirportsOf(e).Count() >= 4) return VatsimEventSize.Network;
        if (RegionalName.IsMatch(e.Name) || MentionsSlots(e) || e.EndUtc - e.StartUtc >= TimeSpan.FromHours(6) || eventBookings >= 4 || IsFridayNightOps(e))
            return VatsimEventSize.Regional;
        return VatsimEventSize.Small;
    }

    /// <summary>How many positions are booked, as an event booking, at the event's airports during it (a position
    /// booked in two shifts is one).</summary>
    public static int EventBookings(VatsimEvent e, IEnumerable<VatsimBooking> bookings, Func<string, bool>? isAirport = null)
    {
        var airports = VatsimEvents.AirportsOf(e).ToList();
        return bookings.Where(b => b.IsEvent && b.StartUtc < e.EndUtc && b.EndUtc > e.StartUtc && airports.Any(a => VatsimBookings.IsAt(b.Callsign, a, isAirport)))
            .Select(b => b.Callsign).Distinct(StringComparer.OrdinalIgnoreCase).Count();
    }

    /// <summary>
    /// The events (never the examinations) that affect a flight, the most serious first: over the ocean during Cross
    /// the Pond, then at the arrival, the departure, an alternate, near the arrival or departure, and near the route;
    /// the bigger event first within each.
    /// At the departure: it is an event airport and the departure time is from 30 minutes before the event to 30
    /// after. At the arrival or an alternate: from 30 minutes before to 90 after (the traffic an event draws lands
    /// after it ends). Near: another event airport within 60 nautical miles of the departure or arrival, the same
    /// hours. Near the route: an event airport within 100 nautical miles of a route point passed from 60 minutes
    /// before the event to 90 after; only when the event touches the flight in no other way.
    /// <paramref name="routePoints"/> are points along the route with the time each is passed, in order;
    /// <paramref name="airportAt"/> gives an airport's position (without it only the airports themselves are checked);
    /// <paramref name="nameOf"/> names an airport in the words (its code when null); <paramref name="eventBookings"/>
    /// gives the controllers booked for an event, for its size.
    /// </summary>
    public static List<VatsimEventHit> Affecting(IEnumerable<VatsimEvent> events, string dep, string arr, IEnumerable<string>? alternates,
        DateTime depUtc, DateTime arrUtc, IReadOnlyList<(double lat, double lon, DateTime passUtc)>? routePoints,
        Func<string, (double lat, double lon)?>? airportAt, Func<string, string>? nameOf = null, Func<VatsimEvent, int>? eventBookings = null)
    {
        dep = dep.Trim().ToUpperInvariant();
        arr = arr.Trim().ToUpperInvariant();
        var alts = (alternates ?? Array.Empty<string>()).Select(a => a.Trim().ToUpperInvariant()).Where(a => a.Length > 0 && a != dep && a != arr).Distinct().ToList();
        nameOf ??= icao => icao;
        var points = routePoints ?? Array.Empty<(double lat, double lon, DateTime passUtc)>();
        var positions = new Dictionary<string, (double lat, double lon)?>(StringComparer.OrdinalIgnoreCase);
        (double lat, double lon)? At(string icao) => airportAt == null ? null : positions.TryGetValue(icao, out var p) ? p : positions[icao] = airportAt(icao);

        var hits = new List<VatsimEventHit>();
        foreach (var e in events)
        {
            if (IsExam(e) || e.EndUtc <= e.StartUtc) continue;
            var airports = VatsimEvents.AirportsOf(e).ToList();
            var size = SizeOf(e, eventBookings?.Invoke(e) ?? 0);
            bool slots = MentionsSlots(e);
            string span = $"{VatsimBookings.Clock(e.StartUtc)} to {VatsimBookings.Clock(e.EndUtc)} UTC";
            string sized = size switch { VatsimEventSize.Network => "a very large event", VatsimEventSize.Regional => "a large event", _ => "an event" };
            string slotWords = slots ? " Slot booking is mentioned: traffic without a slot is delayed." : "";
            string leave = $" You leave at {VatsimBookings.Clock(depUtc)}.", land = $" You land at {VatsimBookings.Clock(arrUtc)}.";
            int before = hits.Count;
            void Add(VatsimEventWhere where, string words) => hits.Add(new VatsimEventHit(e, where, size, slots, words));

            bool depTime = Within(depUtc, e.StartUtc.AddMinutes(-30), e.EndUtc.AddMinutes(30));
            bool arrTime = Within(arrUtc, e.StartUtc.AddMinutes(-30), e.EndUtc.AddMinutes(90));
            bool atDep = depTime && airports.Contains(dep), atArr = arrTime && airports.Contains(arr);
            if (atArr) Add(VatsimEventWhere.Arrival, $"Event at your arrival: {e.Name}, {span}, {sized}.{land}{slotWords}");
            if (atDep) Add(VatsimEventWhere.Departure, $"Event at your departure: {e.Name}, {span}, {sized}.{leave}{slotWords}");
            if (arrTime)
                foreach (var alt in alts.Where(airports.Contains))
                    Add(VatsimEventWhere.Alternate, $"Event at your alternate {nameOf(alt)}: {e.Name}, {span}, {sized}.{slotWords}");

            // another of the event's airports close by: its traffic shares the same sky
            (string icao, double nm)? Nearest(string own)
            {
                if (At(own) is not { } here) return null;
                (string icao, double nm)? best = null;
                foreach (var a in airports)
                {
                    if (a == dep || a == arr || alts.Contains(a) || At(a) is not { } p) continue;
                    double nm = FsaFuelCheck.Nm(here.lat, here.lon, p.lat, p.lon);
                    if (nm <= 60 && (best == null || nm < best.Value.nm)) best = (a, nm);
                }
                return best;
            }
            if (arrTime && !atArr && Nearest(arr) is { } nearArr)
                Add(VatsimEventWhere.NearArrival, $"Event near your arrival: {e.Name} at {nameOf(nearArr.icao)}, {Miles(nearArr.nm)} away, {span}, {sized}.{land}{slotWords}");
            if (depTime && !atDep && Nearest(dep) is { } nearDep)
                Add(VatsimEventWhere.NearDeparture, $"Event near your departure: {e.Name} at {nameOf(nearDep.icao)}, {Miles(nearDep.nm)} away, {span}, {sized}.{leave}{slotWords}");

            // Cross the Pond: the whole North Atlantic is run on slots that day, wherever the flight starts and ends
            bool oceanic = IsCrossThePond(e) && points.Any(p => OverNorthAtlantic(p.lat, p.lon) && p.passUtc.Date >= e.StartUtc.Date && p.passUtc.Date <= e.EndUtc.Date);
            if (oceanic)
                Add(VatsimEventWhere.Oceanic, $"{e.Name} is on. Traffic without a slot is held on the ground, kept at low levels around flight level 280, and may get no oceanic ATC.");

            if (hits.Count == before && EnRoute(e, airports, points, At) is { } near)
                Add(VatsimEventWhere.EnRoute, $"Event near your route: {e.Name} at {nameOf(near.icao)}, {near.offset}, as you pass around {VatsimBookings.Clock(RoundTo10(near.passUtc))} UTC, {sized}.{slotWords}");
        }
        return hits.OrderBy(h => Rank(h.Where)).ThenByDescending(h => h.Size).ThenBy(h => h.Event.StartUtc).ToList();
    }

    /// <summary>
    /// The mild notes for controller examinations at the departure or arrival, when the flight is there from 30
    /// minutes before the examination to 30 after: "A trainee is being examined on Tower at ENBR at your arrival
    /// time; expect slower service." The position is read from the examination's name ("[ENBR_TWR] | S2 Exam") and
    /// left out when it names none.
    /// </summary>
    public static List<string> ExamNotes(IEnumerable<VatsimEvent> events, string dep, string arr, DateTime depUtc, DateTime arrUtc, Func<string, string>? nameOf = null)
    {
        dep = dep.Trim().ToUpperInvariant();
        arr = arr.Trim().ToUpperInvariant();
        nameOf ??= icao => icao;
        var notes = new List<string>();
        foreach (var e in events.Where(IsExam).OrderBy(e => e.StartUtc))
        {
            string? callsign = ExamCallsign.Match(e.Name.ToUpperInvariant()) is { Success: true } m ? m.Groups[1].Value : null;
            var airports = VatsimEvents.AirportsOf(e).ToList();
            string position = callsign == null ? ""
                : VatsimAtc.Position(callsign) is { } kind ? $" on {VatsimAtc.KindName(kind)}"
                : callsign.EndsWith("_CTR", StringComparison.Ordinal) ? " on Centre" : callsign.EndsWith("_FSS", StringComparison.Ordinal) ? " on oceanic control" : "";
            bool At(string icao) => airports.Contains(icao) || callsign != null && VatsimBookings.IsAt(callsign, icao);
            foreach (var (icao, at, when) in new[] { (dep, depUtc, "departure"), (arr, arrUtc, "arrival") })
                if (At(icao) && Within(at, e.StartUtc.AddMinutes(-30), e.EndUtc.AddMinutes(30)))
                {
                    string note = $"A trainee is being examined{position} at {nameOf(icao)} at your {when} time; expect slower service.";
                    if (!notes.Contains(note)) notes.Add(note);
                }
        }
        return notes;
    }

    /// <summary>Roughly the North Atlantic's oceanic airspace: 40 to 68 north, 60 west to 10 west.</summary>
    public static bool OverNorthAtlantic(double lat, double lon) => lat >= 40 && lat <= 68 && lon >= -60 && lon <= -10;

    private static (string icao, string offset, DateTime passUtc)? EnRoute(VatsimEvent e, List<string> airports,
        IReadOnlyList<(double lat, double lon, DateTime passUtc)> points, Func<string, (double lat, double lon)?> at)
    {
        DateTime from = e.StartUtc.AddMinutes(-60), to = e.EndUtc.AddMinutes(90);   // the pass time is an estimate: half an hour's grace each way is in these
        (string icao, int index, double nm)? best = null;
        foreach (var a in airports)
        {
            if (at(a) is not { } p) continue;
            for (int i = 0; i < points.Count; i++)
            {
                if (!Within(points[i].passUtc, from, to)) continue;
                double nm = FsaFuelCheck.Nm(points[i].lat, points[i].lon, p.lat, p.lon);
                if (nm <= 100 && (best == null || nm < best.Value.nm)) best = (a, i, nm);
            }
        }
        if (best is not { } b) return null;
        var pos = at(b.icao)!.Value;
        var here = points[b.index];
        string offset;
        if (b.nm < 10) offset = "on your route";
        else if (points.Count < 2) offset = $"{Miles(b.nm)} from your route";
        else
        {
            // the track here: on to the next point, or from the one before at the route's end
            var (from2, to2) = b.index + 1 < points.Count ? (here, points[b.index + 1]) : (points[b.index - 1], here);
            double track = FsaLiveFlights.BearingDeg(from2.lat, from2.lon, to2.lat, to2.lon);
            double rel = ((FsaLiveFlights.BearingDeg(here.lat, here.lon, pos.lat, pos.lon) - track) % 360 + 360) % 360;
            offset = $"{Miles(b.nm)} {(rel < 180 ? "right" : "left")} of track";
        }
        return (b.icao, offset, here.passUtc);
    }

    private static int Rank(VatsimEventWhere where) => where switch
    {
        VatsimEventWhere.Oceanic => 0, VatsimEventWhere.Arrival => 1, VatsimEventWhere.Departure => 2, VatsimEventWhere.Alternate => 3,
        VatsimEventWhere.NearArrival => 4, VatsimEventWhere.NearDeparture => 5, _ => 6,
    };

    private static bool Within(DateTime t, DateTime from, DateTime to) => t >= from && t <= to;

    /// <summary>"60 nautical miles": to the nearest ten from ten up, to the mile below.</summary>
    private static string Miles(double nm)
    {
        int n = nm >= 10 ? (int)Math.Round(nm / 10, MidpointRounding.AwayFromZero) * 10 : Math.Max(1, (int)Math.Round(nm));
        return $"{n} nautical {(n == 1 ? "mile" : "miles")}";
    }

    private static DateTime RoundTo10(DateTime t) =>
        new DateTime(t.Year, t.Month, t.Day, t.Hour, 0, 0, DateTimeKind.Utc).AddMinutes(Math.Round((t.Minute + t.Second / 60.0) / 10, MidpointRounding.AwayFromZero) * 10);
}
