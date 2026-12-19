using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>
/// The four times a SimBrief plan expects, UTC: off blocks, airborne, landed, on blocks. SimBrief's ESTIMATED times
/// are used, not its "scheduled" ones: those are copied from the booking, and FS Airlines' schedule is often wrong
/// (BVI0090, Heathrow to Lanzarote, is listed 13:30 to 50:20), while the estimate is the plan's own flight time from
/// the pilot's chosen departure (est_out is that departure; est_in adds the flight and the taxi times).
/// </summary>
public sealed record FsaPlanTimes(DateTime OutUtc, DateTime OffUtc, DateTime OnUtc, DateTime InUtc)
{
}

/// <summary>
/// The flight's own clock: real time until the flight starts, then advanced by the SIMULATOR's clock, so a raised sim
/// rate (FS Airlines allows up to 16 times) does not make every flight hours early and a paused sim does not make it
/// late. A sim clock that jumps (a flight reloaded, the time of day changed) counts real time for that step instead.
/// While the aircraft is airborne and not moving (paused), the clock does not run at all.
/// </summary>
public sealed class FsaFlightClock
{
    public DateTime? LastReal { get; set; }
    public double? LastSim { get; set; }
    public DateTime? Now { get; set; }
    /// <summary>Real seconds the clock stood still because the simulator was paused in the air: not counted, and
    /// said beside the arrival verdict so the times and the verdict make sense together.</summary>
    public double PausedSeconds { get; set; }

    /// <param name="frozen">The simulator is paused in the air (the aircraft not moving): the flight's clock stands
    /// still. A paused simulator's own clock does not always stop (live 2026-12-07: five paused hours over the Atlantic
    /// were all counted, and the flight was "five hours late").</param>
    public DateTime Step(DateTime realUtc, double? simSeconds, double simRate, bool frozen = false)
    {
        if (frozen && LastReal is { } frozenSince && Now is { } stood)
        {
            PausedSeconds += Math.Max(0, (realUtc - frozenSince).TotalSeconds);
            LastReal = realUtc;
            if (simSeconds != null) LastSim = simSeconds;
            return stood;
        }
        if (LastReal is not { } lastReal || Now is not { } now)
        {
            LastReal = realUtc;
            LastSim = simSeconds;
            Now = realUtc;
            return realUtc;
        }
        double realDt = Math.Max(0, (realUtc - lastReal).TotalSeconds);
        double dt = realDt;
        if (simSeconds is double s && LastSim is double ls)
        {
            double simDt = s - ls;
            double max = realDt * Math.Max(1, simRate) * 1.5 + 5;
            if (simDt >= 0 && simDt <= max) dt = simDt;
        }
        LastReal = realUtc;
        if (simSeconds != null) LastSim = simSeconds;
        Now = now.AddSeconds(dt);
        return Now.Value;
    }
}

/// <summary>
/// Pure: how the flight is keeping to its SimBrief plan, timed by <see cref="Clock"/>. Off blocks and airborne are
/// the client's own Taxi and Take-off states (it switches them the moment the aircraft moves and leaves the ground);
/// landed is its touchdown; on blocks is when the aircraft last stopped with the parking brake set before End
/// flight, because the client's "On Block" is End flight itself, often minutes after parking. Speaks briefly at off
/// blocks (one short sentence, queued behind whatever is being said), then at calm moments only: one summary on
/// reaching cruise, a word in cruise when the expected landing drifts 15 minutes (or another 15) behind or ahead,
/// and the verdict at End flight. Arrival within 15
/// minutes of the plan counts as on time, the airline industry's usual measure. Serialised as is, so a restart
/// mid-flight keeps it.
/// </summary>
public sealed class FsaOnTime
{
    public const int OnTimeMinutes = 15, BandMinutes = 15;

    public string Flight { get; set; } = "";
    public string Dep { get; set; } = "";
    public string Arr { get; set; } = "";
    public FsaPlanTimes? Plan { get; set; }
    public DateTime? Out { get; set; }
    public DateTime? Off { get; set; }
    public DateTime? On { get; set; }
    public DateTime? In { get; set; }
    public FsaFlightClock Clock { get; set; } = new();

    /// <summary>
    /// The planned minutes still to fly from where the aircraft is now (<see cref="FsaEta.MinutesToGo"/>), set by the
    /// caller before each read-out; not saved. When set, the expected landing is now plus this, instead of the
    /// straight-line distance at the present ground speed, which read a climbing aircraft 40 minutes late (it ignores
    /// the winds ahead, the route's length and the slower climb and descent; 2026-12-07).
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double? MinutesToGo { get; set; }

    /// <summary>The expected landing: <see cref="MinutesToGo"/> when known, else distance at the ground speed.</summary>
    private DateTime ExpectedLanding(DateTime now, double distanceNm, double groundSpeedKts) =>
        MinutesToGo is double m ? now.AddMinutes(m) : now.AddHours(distanceNm / groundSpeedKts);
    /// <summary>The delay band last spoken en route: 1 = 15 minutes behind, -1 = 15 ahead, 0 = on schedule.</summary>
    public int SpokenBand { get; set; }
    public int? CandidateBand { get; set; }
    /// <summary>The summary on reaching cruise has been said.</summary>
    public bool CruiseSummarySaid { get; set; }
    /// <summary>Off blocks was said when it happened, so the cruise summary leaves it out.</summary>
    public bool OffBlocksSaid { get; set; }

    /// <summary>Late enough to ask the pilot why: more than <see cref="OnTimeMinutes"/> (an arrival within them
    /// counts as on time everywhere else, so the question must not come at exactly 15).</summary>
    public static bool AsksForReason(int? lateMinutes) => lateMinutes > OnTimeMinutes;

    /// <summary>Off blocks came more than this long after the plan's: the plan was made for another time of day
    /// (generated in the morning, flown in the afternoon), not a flight running late. No delay reason is asked for
    /// then, and "about 6 hours late" is not written into the report comment the airline's managers read.</summary>
    public const int StalePlanMinutes = 90;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool PlanLooksStale => Plan is { } p && Out is { } o && (o - p.OutUtc).TotalMinutes > StalePlanMinutes;

    public static FsaOnTime For(string flight, string dep, string arr) => new() { Flight = flight, Dep = dep, Arr = arr };

    public bool IsFor(string flight, string dep, string arr) =>
        Same(Flight, flight) && Same(Dep, dep) && Same(Arr, arr);

    /// <summary>A plan is used only when its off-block time is at most this many hours BEFORE the flight (now, or the
    /// actual off blocks): its date is the pilot's own choice and is never moved. Further back, which day was meant
    /// cannot be told (07:00 seen at 20:00 is 13 hours late or 11 hours early: SimBrief's date starts on today), so
    /// the plan is left out and the pilot is asked for a new one instead (<see cref="WrongDateLine"/>).</summary>
    public const double PlanWindowHours = 12;

    /// <summary>A plan departing AHEAD of the flight is used up to a day ahead: a departure later than now is one
    /// the pilot chose on purpose (SimBrief starts on the current time), so a plan for this evening made this
    /// morning is for this flight. At 12 hours a 23:00 plan seen at 10:00 was called the wrong date and the
    /// pilot told to make a new one (Andreas, 2026-12-19).</summary>
    public const double PlanAheadHours = 24;

    /// <summary>Off blocks of the latest SimBrief plan for this flight's airports that was too far from the flight
    /// to use; null once a plan is taken.</summary>
    public DateTime? WrongDatePlanOut { get; set; }

    /// <summary>True when a plan off blocks at <paramref name="planOut"/> may be timed against a flight at
    /// <paramref name="reference"/>.</summary>
    public static bool PlanDateFits(DateTime planOut, DateTime reference) =>
        (reference - planOut).TotalHours is var late && late <= PlanWindowHours && -late <= PlanAheadHours;

    /// <summary>
    /// Takes the plan when it is for this flight's airports and its date fits the flight (<see cref="PlanWindowHours"/>);
    /// a plan for these airports on another date is noted in <see cref="WrongDatePlanOut"/> and not taken. True when taken.
    /// </summary>
    public bool AttachPlan(FsaPlanTimes? times, string planDep, string planArr, DateTime nowUtc)
    {
        if (times == null) return false;
        if (!Same(planDep, Dep) || !Same(planArr, Arr)) { WrongDatePlanOut = null; return false; }
        DateTime reference = Out ?? Off ?? nowUtc;
        DateTime planned = Out == null && Off != null ? times.OffUtc : times.OutUtc;
        if (!PlanDateFits(planned, reference)) { WrongDatePlanOut = times.OutUtc; return false; }
        Plan = times;
        WrongDatePlanOut = null;
        return true;
    }

    /// <summary>"Your SimBrief plan departs 07:00 UTC on 1 December, 13 hours ago. For timings, generate a new
    /// SimBrief plan for when you are flying. Your FS Airlines booking is not affected."</summary>
    public static string WrongDateLine(DateTime planOut, DateTime nowUtc)
    {
        int mins = (int)Math.Round((planOut - nowUtc).TotalMinutes);
        string when = mins >= 0 ? $"in {Span(mins)}" : $"{Span(-mins)} ago";
        string day = planOut.ToString("d MMMM", System.Globalization.CultureInfo.InvariantCulture);
        return $"Your SimBrief plan departs {Clock24(planOut)} UTC on {day}, {when}. For timings, generate a new SimBrief plan " +
               "for when you are flying. Your FS Airlines booking is not affected.";
    }

    // ---------------- milestones: each returns what to say, or null ----------------

    /// <summary>The aircraft moved off its stand (the client's Taxi state): "Off blocks 12 minutes late.", kept short.</summary>
    public string? OffBlocks(DateTime now)
    {
        if (Out != null || Off != null) return null;
        Out = now;
        if (Plan == null) return null;
        OffBlocksSaid = true;
        return $"Off blocks {Delay(Minutes(now - Plan.OutUtc))}.";
    }

    /// <summary>Airborne (the client's Take-off state). Recorded, not said.</summary>
    public void Airborne(DateTime now) { if (Off == null) Off = now; }

    /// <summary>The touchdown. Recorded even when the take-off was never seen (FSA Companion started in the air with
    /// no saved timings): without it there was no arrival report, no delay question and no on-time record at all.</summary>
    public void Landed(DateTime now) { if (On == null) On = now; }

    /// <summary>
    /// End flight (the client's On Block): on blocks is <paramref name="parkedSince"/>, when the aircraft last stopped
    /// with the parking brake set, else now. Returns the verdict to say.
    /// </summary>
    public string? OnBlocks(DateTime now, DateTime? parkedSince = null)
    {
        if (In != null || (Off == null && On == null)) return null;
        In = parkedSince is { } p && p <= now && (On == null || p >= On) ? p : now;
        if (Plan == null) return null;
        int late = Minutes(In.Value - Plan.InUtc);
        string s = $"On blocks {Delay(late)}{NotCountingPause()}. {ArrivalVerdict(late)}";
        if (Out is { } o && Minutes(o - Plan.OutUtc) - late >= 5)
            s += $" You made up {Span(Minutes(o - Plan.OutUtc) - late)} after a late start.";
        return s;
    }

    /// <summary>
    /// Once, on reaching cruise, the first calm moment after the departure: how the departure went and, with a
    /// distance and ground speed, the expected arrival. The en-route updates count on from what this said.
    /// </summary>
    public string? CruiseSummary(DateTime now, double? distanceNm, double? groundSpeedKts)
    {
        if (Plan == null || Off == null || On != null || CruiseSummarySaid) return null;
        CruiseSummarySaid = true;
        var parts = new List<string>();
        if (Out is { } o && !OffBlocksSaid) parts.Add($"off blocks {Delay(Minutes(o - Plan.OutUtc))}");
        parts.Add($"airborne {Delay(Minutes(Off.Value - Plan.OffUtc))}");
        string s = "Schedule: " + string.Join(", ", parts) + ".";
        if (distanceNm is double d && groundSpeedKts is double gs && gs >= 100)
        {
            var expectedOn = ExpectedLanding(now, d, gs);
            int late = Minutes(expectedOn - Plan.OnUtc);
            SpokenBand = BandOf(late, 0);
            s += $" Expected on blocks {Clock24(expectedOn + (Plan.InUtc - Plan.OnUtc))} UTC, {Standing(late)}" + (Math.Abs(late) > 2 ? " schedule." : ".");
        }
        return s;
    }

    /// <summary>
    /// In cruise, about once a minute: the expected landing (distance to go at the ground speed) against the
    /// plan's. Speaks when it moves into another 15-minute band and stays there for two checks running; back within
    /// 10 minutes is "back on schedule". Silent below 100 knots, inside 30 miles (the approach slows the aircraft), on
    /// a diversion (the caller passes no distance), before take-off, and outside cruise (the caller only asks in
    /// cruise: the climb and the descent are busy). The caller passes a ground speed averaged over several minutes
    /// (with thousands of miles to go, a 20-knot gust moved the estimate by 25 minutes, and every band edge was
    /// crossed back and forth: Tyler, 2026-12-02), and <paramref name="mayAnnounce"/> false while its own spacing
    /// (real minutes, not the flight's clock) holds the next update back: a change waits, it is not lost.
    /// </summary>
    public string? Progress(DateTime now, double? distanceNm, double? groundSpeedKts, bool mayAnnounce = true)
    {
        if (Plan == null || Off == null || On != null || distanceNm is not double d || groundSpeedKts is not double gs) return null;
        if (gs < 100 || d < 30) return null;
        var expectedOn = ExpectedLanding(now, d, gs);
        int late = Minutes(expectedOn - Plan.OnUtc);
        int band = BandOf(late, SpokenBand);
        if (band == SpokenBand) { CandidateBand = null; return null; }
        if (CandidateBand != band) { CandidateBand = band; return null; }
        if (!mayAnnounce) return null;   // held back: the candidate stays, so it is said once the spacing allows
        CandidateBand = null;
        int was = SpokenBand;
        SpokenBand = band;
        string expect = $"Expected on blocks {Clock24(expectedOn + (Plan.InUtc - Plan.OnUtc))} UTC.";
        if (band == 0) return was > 0 ? $"Back on schedule. {expect}" : $"Back on schedule, no longer ahead. {expect}";
        int mins = Math.Abs(band) * BandMinutes;
        return band > 0
            ? $"You are about {Span(mins)} behind schedule. {expect}"
            : $"You are about {Span(mins)} ahead of schedule. {expect}";
    }

    /// <summary>The band for a delay, with 5 minutes of hysteresis so a delay hovering on a boundary is said once.</summary>
    internal static int BandOf(int lateMinutes, int current)
    {
        int raw = Math.Sign(lateMinutes) * (Math.Abs(lateMinutes) / BandMinutes);
        if (raw == current) return current;
        // leaving a band toward zero needs 5 minutes past its edge; so does leaving the on-schedule band
        if (current != 0 && Math.Sign(raw) == Math.Sign(current) && Math.Abs(raw) < Math.Abs(current))
            return Math.Abs(lateMinutes) <= Math.Abs(current) * BandMinutes - 5 ? raw : current;
        if (current == 0 && raw != 0 && Math.Abs(lateMinutes) < BandMinutes) return 0;
        if (raw == 0 && current != 0) return Math.Abs(lateMinutes) <= BandMinutes - 5 ? 0 : current;
        return raw;
    }

    // ---------------- read-outs ----------------

    /// <summary>The In flight list's line: where the flight stands against the plan right now.</summary>
    public string? StatusLine(DateTime now, double? distanceNm, double? groundSpeedKts)
    {
        if (Plan == null) return null;
        if (In is { } i) return $"Schedule: on blocks {Delay(Minutes(i - Plan.InUtc))}. {ArrivalVerdict(Minutes(i - Plan.InUtc))}";
        if (On is { } on)
            return $"Schedule: landed {Delay(Minutes(on - Plan.OnUtc))}; planned on blocks {Clock24(Plan.InUtc)} UTC.";
        if (Off != null && distanceNm is double d && groundSpeedKts is double gs && gs >= 100)
        {
            var expectedOn = ExpectedLanding(now, d, gs);
            int late = Minutes(expectedOn - Plan.OnUtc);
            return $"Schedule: {Standing(late)}; expected on blocks {Clock24(expectedOn + (Plan.InUtc - Plan.OnUtc))} UTC, planned {Clock24(Plan.InUtc)}.";
        }
        if (Off is { } off) return $"Schedule: airborne {Delay(Minutes(off - Plan.OffUtc))}; planned on blocks {Clock24(Plan.InUtc)} UTC.";
        if (Out is { } o) return $"Schedule: off blocks {Delay(Minutes(o - Plan.OutUtc))}; planned take-off {Clock24(Plan.OffUtc)} UTC.";
        int toGo = Minutes(Plan.OutUtc - now);
        return toGo >= 0
            ? $"Schedule: planned off blocks {Clock24(Plan.OutUtc)} UTC, in {Span(toGo)}."
            : $"Schedule: planned off blocks {Clock24(Plan.OutUtc)} UTC, {Span(-toGo)} ago.";
    }

    /// <summary>How late the flight is running, minutes (negative is early): the expected landing in the air, else the
    /// last milestone against its plan; null without a plan or before off blocks.</summary>
    public int? LateMinutes(DateTime now, double? distanceNm, double? groundSpeedKts)
    {
        if (Plan == null) return null;
        if (In is { } i) return Minutes(i - Plan.InUtc);
        if (On is { } on) return Minutes(on - Plan.OnUtc);
        if (Off != null && distanceNm is double d && groundSpeedKts is double gs && gs >= 100) return Minutes(ExpectedLanding(now, d, gs) - Plan.OnUtc);
        if (Off is { } off) return Minutes(off - Plan.OffUtc);
        if (Out is { } o) return Minutes(o - Plan.OutUtc);
        return null;
    }

    /// <summary>
    /// A few words for a list or a sentence: "12 minutes behind schedule", "on schedule", "off blocks 5 minutes late",
    /// "on blocks 3 minutes early, on time". Null without a plan.
    /// </summary>
    public string? Brief(DateTime now, double? distanceNm, double? groundSpeedKts)
    {
        if (Plan == null) return null;
        if (In is { } i)
        {
            int late = Minutes(i - Plan.InUtc);
            return $"on blocks {Delay(late)}" + (Math.Abs(late) > 2 ? (late <= OnTimeMinutes ? ", on time" : ", a late arrival") : "");
        }
        if (On is { } on) return $"landed {Delay(Minutes(on - Plan.OnUtc))}";
        if (Off != null && distanceNm is double d && groundSpeedKts is double gs && gs >= 100)
        {
            int late = Minutes(ExpectedLanding(now, d, gs) - Plan.OnUtc);
            return Math.Abs(late) <= 2 ? "on schedule" : $"{Span(late)} {(late > 0 ? "behind" : "ahead of")} schedule";
        }
        if (Off is { } off) return $"airborne {Delay(Minutes(off - Plan.OffUtc))}";
        if (Out is { } o) return $"off blocks {Delay(Minutes(o - Plan.OutUtc))}";
        int toGo = Minutes(Plan.OutUtc - now);
        return toGo >= 0 ? $"off blocks planned in {Span(toGo)}" : $"{Span(-toGo)} past the planned off blocks";
    }

    /// <summary>
    /// The Live flights tab's Timings list: each time against the plan, one line each. "Off blocks: planned 16:40,
    /// actual 16:52, 12 minutes late"; a time still to come says when it is planned, and once airborne the landing and
    /// on-block lines say when they are expected (distance to go at the present ground speed).
    /// </summary>
    public List<string> TimingLines(DateTime now, double? distanceNm, double? groundSpeedKts)
    {
        var l = new List<string>();
        if (Plan is not { } p) return l;
        string Actual(DateTime t, DateTime planned) => $", actual {Clock24(t)}, {Delay(Minutes(t - planned))}";
        string Due(DateTime planned)
        {
            int toGo = Minutes(planned - now);
            return toGo >= 0 ? $", in {Span(toGo)}" : $", {Span(-toGo)} ago";
        }
        DateTime? expectedOn = Off != null && On == null && distanceNm is double d && groundSpeedKts is double gs && gs >= 100
            ? ExpectedLanding(now, d, gs) : null;
        string Expected(DateTime e, DateTime planned) => $", expected {Clock24(e)}, {Delay(Minutes(e - planned))}";

        l.Add($"Off blocks: planned {Clock24(p.OutUtc)}" + (Out is { } o ? Actual(o, p.OutUtc) : Off != null ? "" : Due(p.OutUtc)));
        l.Add($"Airborne: planned {Clock24(p.OffUtc)}" + (Off is { } off ? Actual(off, p.OffUtc) : Out != null ? Due(p.OffUtc) : ""));
        l.Add($"Landed: planned {Clock24(p.OnUtc)}" + (On is { } on ? Actual(on, p.OnUtc) : expectedOn is { } e1 ? Expected(e1, p.OnUtc) : ""));
        var expectedIn = expectedOn is { } e2 ? e2 + (p.InUtc - p.OnUtc) : (DateTime?)null;
        l.Add($"On blocks: planned {Clock24(p.InUtc)}" + (In is { } i ? Actual(i, p.InUtc) + NotCountingPause() + ". " + ArrivalVerdict(Minutes(i - p.InUtc))
            : expectedIn is { } e3 ? Expected(e3, p.InUtc) : ""));
        if (Out is { } o2 && Off is { } off2) l.Add($"Taxi out: {Span(Minutes(off2 - o2))}, planned {Span(Minutes(p.OffUtc - p.OutUtc))}");
        if (Off is { } off3 && On is { } on3) l.Add($"Flight time: {Span(Minutes(on3 - off3))}, planned {Span(Minutes(p.OnUtc - p.OffUtc))}");
        if (Out is { } o4 && In is { } in4) l.Add($"Block time: {Span(Minutes(in4 - o4))}, planned {Span(Minutes(p.InUtc - p.OutUtc))}");
        l.Add("Times are UTC, against your SimBrief plan.");
        return l;
    }

    /// <summary>The debrief's "On time" section: the verdict first, then each milestone against the plan.</summary>
    public List<string> Report()
    {
        var l = new List<string>();
        if (Plan is not { } p || (Out == null && Off == null && On == null && In == null)) return l;
        if (In is { } inn)
        {
            int late = Minutes(inn - p.InUtc);
            l.Add(late <= OnTimeMinutes ? $"On-time arrival: {Delay(late)}." : $"Late arrival: {Delay(late)}.");
        }
        l.Add("Times are UTC, against your SimBrief plan.");
        if (Out is { } o) l.Add($"Off blocks {Clock24(o)}, planned {Clock24(p.OutUtc)}: {Delay(Minutes(o - p.OutUtc))}.");
        if (Off is { } off)
        {
            string taxi = Out is { } o2 ? $" Taxi out {Span(Minutes(off - o2))}, planned {Span(Minutes(p.OffUtc - p.OutUtc))}." : "";
            l.Add($"Airborne {Clock24(off)}, planned {Clock24(p.OffUtc)}: {Delay(Minutes(off - p.OffUtc))}.{taxi}");
        }
        if (On is { } on)
        {
            string air = Off is { } off2 ? $" Flight time {Span(Minutes(on - off2))}, planned {Span(Minutes(p.OnUtc - p.OffUtc))}." : "";
            l.Add($"Landed {Clock24(on)}, planned {Clock24(p.OnUtc)}: {Delay(Minutes(on - p.OnUtc))}.{air}");
        }
        if (In is { } in2)
        {
            string block = Out is { } o3 ? $" Block time {Span(Minutes(in2 - o3))}, planned {Span(Minutes(p.InUtc - p.OutUtc))}." : "";
            l.Add($"On blocks {Clock24(in2)}, planned {Clock24(p.InUtc)}: {Delay(Minutes(in2 - p.InUtc))}{NotCountingPause()}.{block}");
            if (Out is { } o4 && Minutes(o4 - p.OutUtc) - Minutes(in2 - p.InUtc) >= 5)
                l.Add($"You made up {Span(Minutes(o4 - p.OutUtc) - Minutes(in2 - p.InUtc))} between pushback and the gate.");
        }
        return l;
    }

    // ---------------- words ----------------

    internal static string ArrivalVerdict(int lateMinutes) => Math.Abs(lateMinutes) <= 2 ? "Right on time!"
        : lateMinutes < 0 ? "Early, so on time."
        : lateMinutes <= OnTimeMinutes ? $"That still counts as on time, within {OnTimeMinutes} minutes."
        : "A late arrival.";

    /// <summary>"right on time", "12 minutes late", "1 hour 5 minutes early".</summary>
    public static string Delay(int lateMinutes) => Math.Abs(lateMinutes) <= 2 ? "right on time"
        : $"{Span(Math.Abs(lateMinutes))} {(lateMinutes > 0 ? "late" : "early")}";

    private static string Standing(int lateMinutes) => Math.Abs(lateMinutes) <= 2 ? "on schedule"
        : $"about {Span(Math.Abs(lateMinutes))} {(lateMinutes > 0 ? "behind" : "ahead")}";

    /// <summary>Pauses shorter than this are not mentioned.</summary>
    public const int PauseMentionMinutes = 5;

    /// <summary>", not counting 2 hours 5 minutes paused" once the simulator stood paused in the air for
    /// <see cref="PauseMentionMinutes"/> or more (the flight's clock stood still meanwhile); otherwise "".</summary>
    public string NotCountingPause()
    {
        int m = (int)Math.Round(Clock.PausedSeconds / 60.0, MidpointRounding.AwayFromZero);
        return m >= PauseMentionMinutes ? $", not counting {Span(m)} paused" : "";
    }

    public static string Span(int minutes)
    {
        minutes = Math.Abs(minutes);
        int h = minutes / 60, m = minutes % 60;
        string hs = h == 1 ? "1 hour" : $"{h} hours", ms = m == 1 ? "1 minute" : $"{m} minutes";
        return h == 0 ? ms : m == 0 ? hs : $"{hs} {ms}";
    }

    private static int Minutes(TimeSpan t) => (int)Math.Round(t.TotalMinutes, MidpointRounding.AwayFromZero);

    /// <summary>"19:20", to the nearest minute (an estimate 19:19:57 is 19:20, not 19:19).</summary>
    private static string Clock24(DateTime t) =>
        new DateTime(t.Ticks + TimeSpan.TicksPerMinute / 2, t.Kind).ToString("HH:mm", CultureInfo.InvariantCulture);

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// How long the flight still has to go by its SimBrief plan, from where the aircraft is (pure). The plan's own times
/// carry its forecast winds, the route's real length and the climb and descent, which a straight-line distance at
/// the present ground speed does not. Two ways, the first that works:
/// <list type="bullet">
/// <item>the navlog: the planned time at the point of the route abeam the aircraft (most plans have one; a pilot can
/// turn it off in SimBrief, as the one this was written for had);</item>
/// <item>proportion: the plan's flight time in the share of the route still to fly, the route taken as the straight
/// line to the destination stretched by the plan's route distance over the straight-line distance.</item>
/// </list>
/// Then a pace correction once airborne 30 minutes: how long the part flown has taken against how long the plan gave
/// it, held between 0.8 and 1.25, so stronger or weaker winds than forecast move the estimate.
/// </summary>
public static class FsaEta
{
    public const double MaxOffRouteNm = 100;

    public static double? MinutesToGo(IReadOnlyList<FsaNavFix>? navlog, double lat, double lon, double distToDestNm,
        double straightLineNm, double routeNm, double enrouteMinutes, double? airborneMinutes)
    {
        if (enrouteMinutes <= 0) return null;
        double? elapsedHere = navlog is { Count: >= 2 } ? PlannedElapsedOnNavlog(navlog, lat, lon) : null;
        double toGo;
        if (elapsedHere is double e)
        {
            double total = navlog![^1].ElapsedMinutes > 0 ? navlog[^1].ElapsedMinutes : enrouteMinutes;
            toGo = Math.Max(0, total - e);
            elapsedHere = Math.Min(e, total);
            enrouteMinutes = total;
        }
        else
        {
            if (straightLineNm <= 0 || distToDestNm < 0) return null;
            double stretch = routeNm > straightLineNm ? routeNm / straightLineNm : 1;
            double routeTotal = straightLineNm * stretch, routeToGo = Math.Min(routeTotal, distToDestNm * stretch);
            toGo = enrouteMinutes * routeToGo / routeTotal;
            elapsedHere = enrouteMinutes - toGo;
        }
        return toGo * Pace(airborneMinutes, elapsedHere.Value);
    }

    /// <summary>Actual minutes flown over the plan's minutes for the same part of the route, 0.8 to 1.25; 1 until
    /// 30 minutes airborne and 20 planned minutes behind (the climb alone would read as slow).</summary>
    public static double Pace(double? airborneMinutes, double plannedElapsedMinutes) =>
        airborneMinutes is double a && a >= 30 && plannedElapsedMinutes >= 20 ? Math.Clamp(a / plannedElapsedMinutes, 0.8, 1.25) : 1;

    /// <summary>The navlog's planned elapsed minutes at the point abeam the aircraft, or null when it is more than
    /// <see cref="MaxOffRouteNm"/> from the route (a diversion or another route).</summary>
    public static double? PlannedElapsedOnNavlog(IReadOnlyList<FsaNavFix> navlog, double lat, double lon)
    {
        double best = double.MaxValue, elapsed = 0;
        for (int i = 0; i + 1 < navlog.Count; i++)
        {
            var a = navlog[i]; var b = navlog[i + 1];
            double leg = Nm(a.Lat, a.Lon, b.Lat, b.Lon);
            double fromA = Nm(a.Lat, a.Lon, lat, lon);
            double f, off;
            if (leg < 0.5) { f = 0; off = fromA; }
            else
            {
                double brgLeg = Bearing(a.Lat, a.Lon, b.Lat, b.Lon), brgP = Bearing(a.Lat, a.Lon, lat, lon);
                double angle = (brgP - brgLeg) * Math.PI / 180, d13 = fromA / EarthNm;
                double xt = Math.Asin(Math.Clamp(Math.Sin(d13) * Math.Sin(angle), -1, 1));
                double at = Math.Acos(Math.Clamp(Math.Cos(d13) / Math.Cos(xt), -1, 1)) * EarthNm * Math.Sign(Math.Cos(angle));
                f = Math.Clamp(at / leg, 0, 1);
                off = f is 0 ? fromA : f is 1 ? Nm(b.Lat, b.Lon, lat, lon) : Math.Abs(xt) * EarthNm;
            }
            if (off < best) { best = off; elapsed = a.ElapsedMinutes + f * (b.ElapsedMinutes - a.ElapsedMinutes); }
        }
        return best <= MaxOffRouteNm ? elapsed : null;
    }

    private const double EarthNm = 3440.065;

    private static double Nm(double lat1, double lon1, double lat2, double lon2)
    {
        double r = Math.PI / 180, dLat = (lat2 - lat1) * r, dLon = (lon2 - lon1) * r;
        double h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(lat1 * r) * Math.Cos(lat2 * r) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * EarthNm * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    private static double Bearing(double lat1, double lon1, double lat2, double lon2)
    {
        double r = Math.PI / 180, dLon = (lon2 - lon1) * r;
        double y = Math.Sin(dLon) * Math.Cos(lat2 * r), x = Math.Cos(lat1 * r) * Math.Sin(lat2 * r) - Math.Sin(lat1 * r) * Math.Cos(lat2 * r) * Math.Cos(dLon);
        return (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
    }
}

/// <summary>
/// The cruise ground speed averaged over the last 10 minutes, for the en-route schedule estimate: an instant ground
/// speed swings with every gust and step, and with thousands of miles to go that moves the expected landing by tens of
/// minutes. Null until at least 5 minutes of samples are in (the first minutes of cruise still carry the
/// acceleration); a missing sample is skipped, never counted as zero. Pure apart from its own list.
/// </summary>
public sealed class FsaAveragedSpeed
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10), Needed = TimeSpan.FromMinutes(5);
    private readonly List<(DateTime at, double kts)> _samples = new();

    /// <summary>Adds a sample (none when <paramref name="kts"/> is null) and returns the average, or null.</summary>
    public double? Add(DateTime utc, double? kts)
    {
        if (kts is double k && k > 0 && !double.IsNaN(k)) _samples.Add((utc, k));
        _samples.RemoveAll(x => utc - x.at > Window || x.at > utc);
        if (_samples.Count < 2 || utc - _samples[0].at < Needed) return null;
        return _samples.Average(x => x.kts);
    }

    public void Clear() => _samples.Clear();
}

/// <summary>How close together the en-route schedule updates may come (Settings, in real minutes; 0 is off).</summary>
public static class FsaScheduleSpacing
{
    public static bool MayAnnounce(DateTime? lastSpokenUtc, DateTime nowUtc, int minutes) =>
        minutes > 0 && (lastSpokenUtc is not { } last || nowUtc - last >= TimeSpan.FromMinutes(minutes));
}
