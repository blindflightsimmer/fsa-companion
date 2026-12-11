using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>
/// The briefing room after SimBrief: the plan read back against what dispatch suggested and against the wind
/// forecast on its own route (the ready list), and in the air the arrival traffic checked again once VATSIM's
/// traffic can be counted. No FS Airlines calls.
/// </summary>
public sealed partial class FsAirlinesService
{
    /// <summary>
    /// The ready list's lines about the plan against the briefing: whether the extra fuel planned is what the
    /// airline's dispatchers signed off, and the winds on the plan's own route where the forecast now differs from
    /// what the plan was worked with. Empty when there is no briefing for this booking or nothing to say.
    /// </summary>
    public async Task<List<string>> BriefingSecondPassAsync(FsaBookedFlight b, SimBriefPlan? plan)
    {
        var lines = new List<string>();
        if (plan == null || !Same(plan.Origin, b.Dep) || !Same(plan.Destination, b.Arr)) return lines;
        string icao = b.Aircraft?.Icao ?? plan.AircraftIcao;
        if (Briefings.KeptBriefingFor(b) is { } kept && plan.Summary is { } sum && plan.GeneratedUtc is { } made && made >= kept.MadeUtc.AddMinutes(-1)
            && FsaDispatch.PlanLine(kept.SuggestedFuelMinutes, sum.ExtraKg, FsaHoldingBurn.KgPerMinute(icao) ?? PlanHoldingKgPerMinute(plan)) is { } dispatch)
            lines.Add(dispatch);
        try
        {
            if (DestPosition(plan.Destination) is { } pos && plan.Navlog.Count >= 2)
            {
                var planned = FsaRouteWinds.FromNavlog(plan.Navlog, pos.lat, pos.lon);
                if (planned.Count >= 2)
                {
                    DateTime off = plan.Times?.OffUtc is { } o && o > DateTime.UtcNow.AddMinutes(-30) ? o : DateTime.UtcNow.AddMinutes(20);
                    var winds = await OpenMeteoWinds.AloftAsync(FsaRouteWinds.TimedPoints(planned, off), plan.CruiseAltitudeFt);
                    if (winds is { Count: > 0 })
                    {
                        double mach = planned.Where(p => p.Mach > 0).Select(p => p.Mach).DefaultIfEmpty(FsaCruiseGuess.DefaultMach).Average();
                        var against = FsaRouteWinds.AgainstPlan(planned, winds, FsaRouteWinds.TasKts(mach, winds.Average(w => w.TempC)));
                        if (against is { Matters: true })
                            lines.Add("Winds on your plan's route, from the forecast now. " + against.Line +
                                      (against.ExtraFuelKg >= 100 ? $" About {FsaWeight.Text(Math.Round(against.ExtraFuelKg / 10) * 10)} more fuel than planned." : ""));
                    }
                }
            }
        }
        catch (Exception ex) { Log.Info("briefing", $"second pass winds: {ex.Message}"); }
        return lines;
    }

    /// <summary>A holding burn for a type not in the table: 60 percent of the plan's cruise flow.</summary>
    private static double? PlanHoldingKgPerMinute(SimBriefPlan plan) =>
        PlanCruiseFlow(plan) is > 0 and var flow ? flow * FsaBriefingFuel.HoldingShareOfCruise / 60 : null;

    private object? _trafficCheckFor;
    private bool _trafficCheckBusy;

    /// <summary>Minutes to landing between which the arrival traffic is checked again, once a flight.</summary>
    private const int TrafficCheckFromMinutes = 120, TrafficCheckUntilMinutes = 40;

    /// <summary>In the air on VATSIM, about two hours out: the traffic and any event at the landing time, what
    /// holding that calls for, and whether the plan's extra fuel covers it. Said only when it calls for fuel.</summary>
    private void StepArrivalTrafficCheck(FsaAcarsLog log, FsaBookedFlight b, string dest, double toGo, double gs, bool airborne)
    {
        if (_trafficCheckBusy || ReferenceEquals(_trafficCheckFor, log) || !airborne || gs < 150 || !Same(dest, b.Arr)) return;
        double minutes = toGo / gs * 60 + 10;
        if (minutes > TrafficCheckFromMinutes || minutes < TrafficCheckUntilMinutes) return;
        if (log.Messages.Any(m => m.Kind == "arrival-traffic-check")) { _trafficCheckFor = log; return; }
        _trafficCheckFor = log;
        _ = ArrivalTrafficCheckAsync(log, b, DateTime.UtcNow.AddMinutes(minutes));
    }

    private async Task ArrivalTrafficCheckAsync(FsaAcarsLog log, FsaBookedFlight b, DateTime landingUtc)
    {
        _trafficCheckBusy = true;
        try
        {
            if (await AcarsNetworkAsync() != FsaAtcNetwork.Vatsim) return;
            var now = DateTime.UtcNow;
            var check = await Briefings.ArrivalTrafficAsync(b, landingUtc, now);
            if (check == null || !ReferenceEquals(log, _acars)) return;
            var plan = _acarsPlan is { } p && Same(p.Origin, b.Dep) && Same(p.Destination, b.Arr) ? p : null;
            string icao = b.Aircraft?.Icao ?? "";
            double? perMinute = FsaHoldingBurn.KgPerMinute(icao) ?? (plan != null ? PlanHoldingKgPerMinute(plan) : null);
            var lines = FsaDispatch.TrafficCheckLines(check.Value.traffic, check.Value.eventWords, check.Value.minutes, perMinute, plan?.Summary?.ExtraKg);
            Log.Info("briefing", $"arrival traffic check {b.Arr} for {landingUtc:HH:mm}Z: {check.Value.minutes} min ({check.Value.traffic})");
            if (lines == null) return;
            Acars(FsaAcars.Report("arrival-traffic-check", "Arrival traffic check", lines, now), "arrival traffic check");
        }
        catch (Exception ex) { Log.Info("briefing", $"arrival traffic check: {ex.Message}"); }
        finally { _trafficCheckBusy = false; }
    }
}

public sealed partial class FsaBriefingGatherer
{
    /// <summary>VATSIM's traffic and any event at the arrival for a landing time: the words for each and the holding
    /// minutes the larger calls for. Null when VATSIM could not be read.</summary>
    public async Task<(string? traffic, string? eventWords, int minutes)?> ArrivalTrafficAsync(FsaBookedFlight b, DateTime landingUtc, DateTime nowUtc)
    {
        var v = await BriefingVatsimReadAsync(fresh: false);
        if (v == null) return null;
        string? traffic = null, eventWords = null;
        int minutes = 0;
        if (v.Events != null)
        {
            var hit = VatsimEventImpact.Affecting(v.Events, b.Dep, b.Arr, null, landingUtc.AddHours(-1), landingUtc, null, Vatsim.AirportAt,
                    icao => AirportName(_airports(), icao), EventBookingCount(v))
                .Where(h => h.Where is VatsimEventWhere.Arrival or VatsimEventWhere.NearArrival).OrderByDescending(ArrivalEventMinutes).FirstOrDefault();
            if (hit != null)
            {
                var (sized, measured) = Measured(v, hit, b.Arr, nowUtc);
                eventWords = hit.Words + measured;
                minutes = ArrivalEventMinutes(sized);
            }
        }
        if (v.Feed is { } feed && Vatsim.AirportAt is { } at && VatsimArrivalForecast.Forecast(feed, b.Arr, landingUtc, at, nowUtc) is { } outlook
            && outlook.Level != VatsimTrafficLevel.Unknown)
        {
            traffic = $"VATSIM traffic at {AirportName(_airports(), b.Arr)}. {outlook.Words}";
            minutes = Math.Max(minutes, TrafficMinutes(outlook.Level));
        }
        return (traffic, eventWords, minutes);
    }
}
