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
    public FsaPlanTimes Shifted(TimeSpan by) => new(OutUtc + by, OffUtc + by, OnUtc + by, InUtc + by);
}

/// <summary>
/// The flight's own clock: real time until the flight starts, then advanced by the SIMULATOR's clock, so a raised sim
/// rate (FS Airlines allows up to 16 times) does not make every flight hours early and a paused sim does not make it
/// late. A sim clock that jumps (a flight reloaded, the time of day changed) counts real time for that step instead.
/// </summary>
public sealed class FsaFlightClock
{
    public DateTime? LastReal { get; set; }
    public double? LastSim { get; set; }
    public DateTime? Now { get; set; }

    public DateTime Step(DateTime realUtc, double? simSeconds, double simRate)
    {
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
/// Pure: how the flight is keeping to its SimBrief plan. The milestones come from the FS Airlines client's own
/// phases (Taxi from Boarding = off blocks, Take-off, the touchdown, On blocks), timed by <see cref="Clock"/>. Says
/// how each milestone went against the plan, says en route when the expected landing drifts 15 minutes (or another
/// 15) behind or ahead, and gives the debrief its "On time" section. Arrival within 15 minutes of the plan counts as
/// on time, the airline industry's usual measure. Serialised as is, so a restart mid-flight keeps it.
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
    /// <summary>The delay band last spoken en route: 1 = 15 minutes behind, -1 = 15 ahead, 0 = on schedule.</summary>
    public int SpokenBand { get; set; }
    public int? CandidateBand { get; set; }

    public static FsaOnTime For(string flight, string dep, string arr) => new() { Flight = flight, Dep = dep, Arr = arr };

    public bool IsFor(string flight, string dep, string arr) =>
        Same(Flight, flight) && Same(Dep, dep) && Same(Arr, arr);

    /// <summary>
    /// Takes the plan when it is for this flight's airports. Its date is moved by whole days to the one nearest the
    /// flight (a plan made yesterday for the same departure time is today's plan), never by hours. True when taken.
    /// </summary>
    public bool AttachPlan(FsaPlanTimes? times, string planDep, string planArr, DateTime nowUtc)
    {
        if (times == null || !Same(planDep, Dep) || !Same(planArr, Arr)) return false;
        DateTime reference = Out ?? Off ?? nowUtc;
        DateTime planned = Out != null ? times.OutUtc : Off != null ? times.OffUtc : times.OutUtc;
        double days = (reference - planned).TotalDays;
        Plan = Math.Abs(days) > 0.5 ? times.Shifted(TimeSpan.FromDays(Math.Round(days))) : times;
        return true;
    }

    // ---------------- milestones: each returns what to say, or null ----------------

    public string? OffBlocks(DateTime now)
    {
        if (Out != null || Off != null) return null;
        Out = now;
        if (Plan == null) return null;
        int late = Minutes(now - Plan.OutUtc);
        return $"Off blocks {Delay(late)}.";
    }

    public string? Airborne(DateTime now)
    {
        if (Off != null) return null;
        Off = now;
        if (Plan == null) return null;
        int late = Minutes(now - Plan.OffUtc);
        // after off blocks it is said only when the taxi changed the picture by 5 minutes or more
        if (Out is { } o && Math.Abs(late - Minutes(o - Plan.OutUtc)) < 5) return null;
        return $"Airborne {Delay(late)}.";
    }

    public void Landed(DateTime now) { if (On == null && Off != null) On = now; }

    public string? OnBlocks(DateTime now)
    {
        if (In != null || (Off == null && On == null)) return null;
        In = now;
        if (Plan == null) return null;
        int late = Minutes(now - Plan.InUtc);
        string s = $"On blocks {Delay(late)}. {ArrivalVerdict(late)}";
        if (Out is { } o && Minutes(o - Plan.OutUtc) - late >= 5)
            s += $" You made up {Span(Minutes(o - Plan.OutUtc) - late)} after a late start.";
        return s;
    }

    /// <summary>
    /// En route, about once a minute: the expected landing (distance to go at the present ground speed) against the
    /// plan's. Speaks when it moves into another 15-minute band and stays there for two checks running; back within
    /// 10 minutes is "back on schedule". Silent below 100 knots, inside 30 miles (the approach slows the aircraft), on
    /// a diversion (the caller passes no distance) and before take-off.
    /// </summary>
    public string? Progress(DateTime now, double? distanceNm, double? groundSpeedKts)
    {
        if (Plan == null || Off == null || On != null || distanceNm is not double d || groundSpeedKts is not double gs) return null;
        if (gs < 100 || d < 30) return null;
        var expectedOn = now.AddHours(d / gs);
        int late = Minutes(expectedOn - Plan.OnUtc);
        int band = BandOf(late, SpokenBand);
        if (band == SpokenBand) { CandidateBand = null; return null; }
        if (CandidateBand != band) { CandidateBand = band; return null; }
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
            var expectedOn = now.AddHours(d / gs);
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
            l.Add($"On blocks {Clock24(in2)}, planned {Clock24(p.InUtc)}: {Delay(Minutes(in2 - p.InUtc))}.{block}");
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
    internal static string Delay(int lateMinutes) => Math.Abs(lateMinutes) <= 2 ? "right on time"
        : $"{Span(Math.Abs(lateMinutes))} {(lateMinutes > 0 ? "late" : "early")}";

    private static string Standing(int lateMinutes) => Math.Abs(lateMinutes) <= 2 ? "on schedule"
        : $"about {Span(Math.Abs(lateMinutes))} {(lateMinutes > 0 ? "behind" : "ahead")}";

    internal static string Span(int minutes)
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
