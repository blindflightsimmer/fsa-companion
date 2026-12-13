using FsaCompanion.Infrastructure;
using FsaCompanion.Sim;

namespace FsaCompanion.Services;

/// <summary>The flight's suggestions: how to arrive sooner when it runs late, and which level keeps clear of
/// turbulence ahead (<see cref="FsaLevelAdvice"/>). Worked out from the plan and the warnings already read; nothing is
/// asked of any service for them.</summary>
public sealed partial class FsAirlinesService
{
    /// <summary>The SIGMETs as last read (every 20 minutes in the air); null until they have been.</summary>
    private List<FsaSigmet>? _lastSigmets;
    private DateTime _acarsAheadCheckedUtc = DateTime.MinValue, _acarsAdviceCheckedUtc = DateTime.MinValue;

    /// <summary>A turbulence or icing warning is told again when this close, in minutes.</summary>
    private const double AheadMinutes = 20, AheadTooLateMinutes = 3;

    /// <summary>What the suggestions need, when this flight has a plan they can be worked out from.</summary>
    private (FsaLevelAdvice advice, SimBriefPlan plan, SimConnectManager.FsaGuardData f, double toGo, double spareKg)? AdviceNow()
    {
        if (Booked is not { } b || LastFrame is not { } f || (DateTime.UtcNow - _lastFrameUtc).TotalSeconds > 10) return null;
        if (f.OnGround > 0.5 || !_cruise.InCruise || _hold.Holding || SimFrozenInAir) return null;
        string dest = CurrentDestination(b);
        if (PlanInForce(b, dest) is not { Summary: { } sum } plan || DestPosition(dest) is not { } pos) return null;
        if (FsaLevelAdvice.For(plan, pos.lat, pos.lon) is not { } advice) return null;
        double toGo = FsaFuelCheck.Nm(f.Latitude, f.Longitude, pos.lat, pos.lon);
        var fuel = _acarsFuel ??= new FsaFuelCheck(plan.Navlog, pos.lat, pos.lon, sum.LandingKg, sum.AlternateKg, sum.ReserveKg);
        return (advice, plan, f, toGo, fuel.Usable && f.FuelLbs > 0 ? fuel.SpareKg(f.FuelLbs * 0.45359237, toGo) : 0);
    }

    /// <summary>How late the flight is running and what would save time; null when not late enough or nothing is known.</summary>
    private (int late, List<FsaTimeSaver> savers, FsaLevelAdvice advice)? TimeSavers()
    {
        if (_onTime is not { PlanLooksStale: false } t || AdviceNow() is not { } a) return null;
        var (dist, gs) = OnTimeDistanceAndSpeed(t);
        if (t.LateMinutes(OnTimeNow(), dist, gs) is not int late || late < FsaLevelAdvice.AdviseFromMinutes) return null;
        var planned = AheadHits(a.plan, a.f, a.toGo, null).Select(h => h.Sigmet.Key).ToHashSet();
        // a level that meets a warning the plan's own levels keep clear of is never suggested
        bool Worse(int ft) => AheadHits(a.plan, a.f, a.toGo, ft).Any(h => !planned.Contains(h.Sigmet.Key));
        var savers = a.advice.Savers(a.f.Latitude, a.f.Longitude, a.f.PressureAltitudeFt, a.spareKg, Worse);
        Log.Info("advice", $"{late} minutes late, {a.spareKg:0} kg to spare: " + (savers.Count == 0 ? "nothing saves time" : string.Join(" | ", savers.Select(s => s.Text))));
        return (late, savers, a.advice);
    }

    /// <summary>The lines for the schedule report and updates of a late flight; empty otherwise.</summary>
    private List<string> LateAdviceLines()
    {
        try
        {
            if (TimeSavers() is not { } s) return new();
            AdviceGiven(s.late, s.savers);
            return s.advice.LateLines(s.late, s.savers, _acarsNetwork != null);
        }
        catch (Exception ex) { Log.Warn("advice", ex.Message); return new(); }
    }

    /// <summary>Keeps what dispatch last recommended, so the same thing is not said again.</summary>
    private void AdviceGiven(int late, IReadOnlyList<FsaTimeSaver> savers)
    {
        if (_acars is not { } log) return;
        log.LateAdvice = FsaLevelAdvice.Recommended(late, savers)?.Key ?? "none";
        log.LateAdviceUtc = DateTime.UtcNow;
    }

    /// <summary>Every five minutes in cruise: the flight is too late to count as on time and dispatch has something new
    /// to recommend (the winds ahead changed the answer, the fuel now allows it, or the plan came late), a message of
    /// its own. No closer to the last schedule news than the pilot's setting for schedule updates, and never when they
    /// are off.</summary>
    private void StepDispatchAdvice()
    {
        if (_acars is not { } log || _onTime is not { CruiseSummarySaid: true } || S.ScheduleUpdateMinutes <= 0) return;
        if (!FsaScheduleSpacing.MayAnnounce(_scheduleSpokenReal, DateTime.UtcNow, S.ScheduleUpdateMinutes)) return;
        if (log.LateAdviceUtc is { } last && DateTime.UtcNow - last < TimeSpan.FromMinutes(S.ScheduleUpdateMinutes)) return;
        if (TimeSavers() is not { } s || FsaLevelAdvice.Recommended(s.late, s.savers) is not { } pick || pick.Key == log.LateAdvice) return;
        var lines = new List<string> { $"Hello from dispatch. We see you running about {FsaOnTime.Span(s.late)} behind schedule." };
        lines.AddRange(s.advice.LateLines(s.late, s.savers, _acarsNetwork != null));
        AdviceGiven(s.late, s.savers);
        if (Acars(FsaAcars.Report("dispatch", "Message from dispatch", lines, DateTime.UtcNow), "message from dispatch, time-saving advice", repeat: true, routine: true))
            _scheduleSpokenReal = DateTime.UtcNow;
    }

    /// <summary>Before a step climb on a late flight: staying at this level, when the climb would cost time.</summary>
    private (int late, FsaTimeSaver stay)? StayInstead()
    {
        try { return TimeSavers() is { } s && s.savers.FirstOrDefault(x => x.Stay) is { } stay ? (s.late, stay) : null; }
        catch (Exception ex) { Log.Warn("advice", ex.Message); return null; }
    }

    /// <summary>The warnings the route still to fly goes through, at the plan's levels or with the cruise at one level.</summary>
    private List<FsaSigmetHit> AheadHits(SimBriefPlan plan, SimConnectManager.FsaGuardData f, double toGo, int? cruiseFt)
    {
        if (_lastSigmets is not { Count: > 0 } sigmets || DestPosition(plan.Destination) is not { } pos) return new();
        IReadOnlyList<FsaNavFix> navlog = cruiseFt is int ft ? plan.Navlog.Select(x => x.Stage == "CRZ" ? x with { AltitudeFt = ft } : x).ToList() : plan.Navlog;
        double speed = f.GroundSpeedKts >= 150 ? f.GroundSpeedKts : 420;
        return FsaSigmets.Affecting(sigmets, FsaSigmets.Route(navlog, pos.lat, pos.lon), toGo, p => DateTime.UtcNow.AddHours(Math.Max(0, toGo - p.ToGoNm) / speed));
    }

    /// <summary>The levels that keep clear of a warning, for its message; empty when there is nothing to say.</summary>
    private List<string> AvoidLines(FsaSigmet s)
    {
        try
        {
            return AdviceNow() is { } a
                ? a.advice.AvoidLines(s, a.f.Latitude, a.f.Longitude, a.f.PressureAltitudeFt, a.spareKg, _acarsNetwork != null) : new();
        }
        catch (Exception ex) { Log.Warn("advice", ex.Message); return new(); }
    }

    /// <summary>Once a minute in cruise: a turbulence or icing warning about 20 minutes ahead is told again, with the
    /// level that keeps clear of it, while there is still time to ask for one. Once for each.</summary>
    private void StepTurbulenceAhead(SimConnectManager.FsaGuardData f, double toGo)
    {
        if (_acars is not { } log || !_cruise.InCruise || AdviceNow() is not { } a) return;
        foreach (var hit in AheadHits(a.plan, f, toGo, null))
        {
            double minutes = (hit.AtUtc - DateTime.UtcNow).TotalMinutes;
            if (minutes > AheadMinutes || log.SigmetReminded.Contains(hit.Sigmet.Key) || FsaSigmets.IsReissue(hit.Sigmet, log.SigmetReminded)) continue;
            var avoid = AvoidLines(hit.Sigmet);
            if (avoid.Count == 0) continue;
            log.SigmetReminded.Add(hit.Sigmet.Key);
            log.SigmetReminded.Add(FsaSigmets.Warned(hit.Sigmet));
            if (minutes < AheadTooLateMinutes) { SaveAcars(); continue; }   // in it already, or a restart: too late to plan for
            string what = hit.Sigmet.Hazard.Contains("TURB", StringComparison.OrdinalIgnoreCase) ? "Turbulence" : "Icing";
            var lines = new List<string> { $"Hello from dispatch. You have a warning about {minutes:0} minutes ahead, near {hit.At.NearIdent}." };
            lines.AddRange(FsaSigmets.Lines(new[] { hit }).Where(x => !x.StartsWith("As issued", StringComparison.Ordinal) && !x.StartsWith("Your route", StringComparison.Ordinal)));
            lines.AddRange(avoid);
            Acars(FsaAcars.Report("wx-ahead", $"Message from dispatch: {what.ToLowerInvariant()} ahead", lines, DateTime.UtcNow), $"message from dispatch, {what.ToLowerInvariant()} ahead in about {minutes:0} minutes", repeat: true);
        }
    }

    /// <summary>Once a minute in cruise: the plan's winds suggest bumps about 20 minutes ahead, with the level that looks
    /// smoother. Once for each stretch, and not where an official turbulence warning already says it.</summary>
    private void StepBumpsAhead(SimConnectManager.FsaGuardData f, double toGo)
    {
        try
        {
            if (_acars is not { } log || AdviceNow() is not { } a) return;
            var planned = AheadHits(a.plan, f, toGo, null);
            var known = planned.Select(h => h.Sigmet.Key).ToHashSet();
            bool Worse(int ft) => AheadHits(a.plan, f, toGo, ft).Any(h => !known.Contains(h.Sigmet.Key));
            if (a.advice.BumpsAhead(f.Latitude, f.Longitude, f.PressureAltitudeFt, a.spareKg, _acarsNetwork != null, Worse) is not { } b) return;
            if (b.Minutes > AheadMinutes || b.Fixes.Any(log.BumpsSaid.Contains)) return;
            log.BumpsSaid.AddRange(b.Fixes);
            if (planned.Any(h => h.Sigmet.Area && h.Sigmet.Hazard.Contains("TURB", StringComparison.OrdinalIgnoreCase) && FsaSigmets.Inside(h.Sigmet.Coords, b.Lat, b.Lon)))
            {
                SaveAcars();
                return;
            }
            var lines = new List<string> { "Hello from dispatch." };
            lines.AddRange(b.Lines);
            Log.Info("advice", $"bumps in {b.Minutes:0} minutes, shear {b.Shear:0.0}, {string.Join(" ", b.Fixes)}, level {b.ToFt}");
            Acars(FsaAcars.Report("bumps", "Message from dispatch: bumpy ride ahead", lines, DateTime.UtcNow),
                b.Minutes < 3 ? "message from dispatch, the ride may be bumpy from here" : $"message from dispatch, a bumpy ride possible in about {b.Minutes:0} minutes", repeat: true);
        }
        catch (Exception ex) { Log.Warn("advice", ex.Message); }
    }
}
