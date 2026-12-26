using System.Text.Json;
using FsaCompanion.Infrastructure;
using FsaCompanion.Sim;

namespace FsaCompanion.Services;

/// <summary>
/// ACARS (<see cref="FsaAcars"/>): the flight's company messages, kept in acars.json for the whole flight (a restart
/// carries on, and messages read back are never announced again) and until the next flight starts.
/// <para>
/// What is spoken and what is a message: anything that needs acting on now is spoken in full (poor weather at the
/// destination, a fuel warning, a hard landing, a penalty, the airline's policy). Everything else is a message, and
/// every message is announced: the chime (Sounds\acars.wav) and what it is ("ACARS: VATSIM arrival ATIS, information
/// Foxtrot."), queued behind whatever is being said, so a pilot in another window knows to go and read it. A batch
/// chimes and is announced once, and the chime never sounds twice within 5 seconds.
/// </para>
/// <para>
/// Take-off and landing (on the runway above 40 knots, the climb-out below 2,500 feet above the ground, the last
/// 1,500 feet of the approach) are no time for it: what arrives then is announced as soon as they are over, never
/// dropped. Over 5 minutes of it is low-level flying, not a take-off or landing, and announces as normal.
/// </para>
/// </summary>
public sealed partial class FsAirlinesService
{
    private FsaAcarsLog? _acars;
    private SimBriefPlan? _acarsPlan;
    /// <summary>The plan in use is the saved one (<see cref="SimBriefKeptPlan"/>), so a newer one is still looked for.</summary>
    private bool _acarsPlanKept;
    private bool _acarsArrivalBusy, _acarsPlanFetching, _acarsAtisBusy, _acarsSigmetBusy, _acarsPivotal, _acarsRunwayBusy, _acarsOceanicBusy;
    private DateTime _acarsOceanicCheckedUtc = DateTime.MinValue;
    private (SimBriefPlan plan, FsaOceanicLeg? leg)? _acarsOceanic;
    private DateTime _acarsRunwayCheckedUtc = DateTime.MinValue;
    private string? _acarsRunwaySeen;   // the change last seen, not yet sent: a change is sent once seen twice in a row
    /// <summary>The runway watch looks from this far from the destination (in cruise or descending) down to 20 miles.</summary>
    public const double RunwayWatchNm = 400, RunwayWatchEndNm = 20;
    private DateTime _acarsPlanTriedUtc = DateTime.MinValue, _acarsAtisCheckedUtc = DateTime.MinValue, _acarsSigmetCheckedUtc = DateTime.MinValue,
                     _acarsVatsimCheckedUtc = DateTime.MinValue, _acarsFuelCheckedUtc = DateTime.MinValue;
    private DateTime? _acarsPivotalSince;
    /// <summary>When the take-off-or-landing state was last worked out (each guard frame of an active flight).</summary>
    private DateTime _acarsPivotalSeenUtc = DateTime.MinValue;
    /// <summary>When the airborne report was filed, while its announcement waits for 10,000 feet; null otherwise.</summary>
    private DateTime? _acarsAirborneUnsaid;

    /// <summary>Taking off or landing NOW: the latch, but only while the flight is active and frames still come.
    /// An abort on the take-off roll or a simulator lost on the approach leaves the latch set with nothing to clear
    /// it, and every announcement and crew-centre message was then held until the next flight.</summary>
    private bool AcarsPivotalNow =>
        _acarsPivotal && Guard.FlightActive && DateTime.UtcNow - _acarsPivotalSeenUtc < TimeSpan.FromSeconds(10);
    private DateTime _acarsArrivalTriedUtc = DateTime.MinValue;
    private bool _acarsOnVatsim, _acarsVatsimSeenLastLook, _acarsSiWasRunning;
    private int _acarsVatsimMisses;
    private string? _acarsNetwork;
    private readonly List<string> _acarsPending = new();
    private readonly VatsimStandData _acarsVatsim = new();
    private readonly FsaCruiseDetector _cruise = new();
    private FsaAcarsLog? _cruiseRestoredFor;
    private (string icao, double lat, double lon)? _acarsDestPos;
    private FsaFuelCheck? _acarsFuel;
    private readonly FsaHoldDetector _hold = new();
    private FsaHoldFuel? _holdFuel;
    private bool _holdTold, _holdWarnedFive, _holdWarnedMinimum, _holdBusy;
    private DateTime _holdLowUtc = DateTime.MinValue, _acarsStepCheckedUtc = DateTime.MinValue;
    private (SimBriefPlan plan, List<FsaStepClimbPoint> points)? _stepClimbs;
    private static string AcarsFile => Path.Combine(AppPaths.DataFolder, "acars.json");

    /// <summary>The flight's ACARS messages, newest first, without those the pilot deleted (empty without a flight).</summary>
    public IReadOnlyList<FsaAcarsMessage> AcarsMessages => _acars?.Messages.Where(m => !m.Hidden).ToList() ?? new List<FsaAcarsMessage>();

    /// <summary>The delay reason the pilot gave this flight, or null.</summary>
    public string? AcarsDelayReason => _acars?.DelayReason;

    /// <summary>A new flight (Fly!): a fresh log, then the departure package.</summary>
    private void StartAcars()
    {
        _acars = Booked is { } b ? FsaAcarsLog.For(FlightKey(b), b.Dep, b.Arr) : null;
        _acarsPlan = null;
        _acarsFuel = null;
        _acarsPending.Clear();
        _acarsPivotal = false;
        _acarsPivotalSince = null; _acarsAirborneUnsaid = null;
        _acarsOnVatsim = false;
        _acarsVatsimSeenLastLook = false;
        _acarsNetwork = null;
        _acarsRunwaySeen = null;
        _acarsVatsimMisses = 0;
        _acarsVatsimCheckedUtc = DateTime.MinValue;
        _acarsDepWxTries = 0;
        _acarsFuelTodSkipped = false;
        ResetHold();
        _stepClimbs = null;
        _lastSigmets = null;
        SaveAcars();
        if (_acars != null) _ = UplinkDepartureAsync(_acars);
    }

    /// <summary>The log for the booked flight: kept, read back after a restart, or new (and then the departure
    /// package, unless the aircraft is already airborne).</summary>
    private FsaAcarsLog? EnsureAcars()
    {
        if (!Guard.FlightActive || Booked is not { } b) return _acars;
        if (_acars != null && _acars.IsFor(FlightKey(b), b.Dep, b.Arr)) return _acars;
        var kept = LoadAcars();
        _acars = kept != null && kept.IsFor(FlightKey(b), b.Dep, b.Arr) ? kept : FsaAcarsLog.For(FlightKey(b), b.Dep, b.Arr);
        // a restart before take-off still gets the departure package; takeoff data in the air is no use to anyone
        bool onGround = LastFrame is not { } lf || lf.OnGround > 0.5;
        if (_acars.Messages.All(m => m.Kind != "loadsheet") && _onTime?.Off == null && onGround) _ = UplinkDepartureAsync(_acars);
        return _acars;
    }

    /// <summary>Adds a message (once per kind unless <paramref name="repeat"/>) and saves; with
    /// <paramref name="announce"/>, the chime and "ACARS: {announce}." True when added.</summary>
    /// <param name="routine">News that can wait: on a quiet approach its announcement is held until after the landing.</param>
    private bool Acars(FsaAcarsMessage? m, string? announce, bool repeat = false, bool routine = false)
    {
        if (m == null || EnsureAcars() is not { } log) return false;
        if (!log.Add(m, once: !repeat)) return false;
        SaveAcars();
        Log.Info("acars", $"{m.Title} ({m.Lines.Count} lines)");
        if (announce != null) AcarsNotify(announce, routine);
        StateChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>The chime and the spoken type, each as the settings say; held while taking off or landing.</summary>
    private void AcarsNotify(string what, bool routine = false)
    {
        if (routine && QuietNow)
        {
            _quietHeld.Add($"ACARS: {what}");
            Log.Info("quiet", $"held until after the landing: ACARS: {what}");
            return;
        }
        if (_acarsPivotal && !AcarsPivotalNow)
        {
            // the latch outlived the flight or its frames: stop holding, and say what was held first
            _acarsPivotal = false;
            _acarsPivotalSince = null;
            if (_acarsPending.Count > 0)
            {
                var held = _acarsPending.Distinct().ToList();
                _acarsPending.Clear();
                held.Add(what);
                what = held.Count == 1 ? held[0] : $"{held.Count} messages: {string.Join("; ", held.Distinct())}";
            }
        }
        if (_acarsPivotal) { _acarsPending.Add(what); Log.Info("acars", $"held until after the take-off or landing: {what}"); return; }
        if (S.AcarsSound) AcarsChime.Play();
        if (S.SpeakAcars) Say($"ACARS: {what}.");
    }

    /// <summary>Several messages at once, the first given ending at the top of the list; one chime and one
    /// announcement naming what came ("final load sheet, takeoff data and departure weather received").</summary>
    private void AcarsBatch(List<(FsaAcarsMessage? m, string name)> batch)
    {
        var said = new List<string>();
        for (int i = batch.Count - 1; i >= 0; i--)
            if (Acars(batch[i].m, null)) said.Insert(0, batch[i].name);
        if (said.Count > 0) AcarsNotify($"{FsaCompetition.Names(said)} received");
    }

    private string AcarsAirportName(string icao) => AirportName(_airports(), icao);

    private async Task<SimBriefPlan?> AcarsPlanAsync(string dep, string arr)
    {
        if ((_acarsPlan == null || _acarsPlanKept && !_cruise.CruiseReached && Booked != null) && S.SimBriefUsername.Trim().Length > 0)
        {
            var read = await SimBriefKeptPlan.Shared.ReadAsync(S.SimBriefUsername, Booked);
            _acarsPlan = read.Plan;
            _acarsPlanKept = read.FromKept;
        }
        return _acarsPlan != null && Same(_acarsPlan.Origin, dep) && Same(_acarsPlan.Destination, arr) ? _acarsPlan : null;
    }

    /// <summary>The departure package, once per flight: the final load sheet, the takeoff data, the departure weather,
    /// the departure ATIS on the pilot's network, the flight plan (with whether any SIGMET affects the route), the
    /// departure NOTAMs, and an en-route weather warning when a SIGMET does.</summary>
    private async Task UplinkDepartureAsync(FsaAcarsLog log)
    {
        try
        {
            var b = Booked;
            if (b == null) return;
            var (briefing, _) = await GetBriefingAsync();
            _acarsPlan = null;
            var plan = await AcarsPlanAsync(b.Dep, b.Arr);
            string metar = await PublicMetar.GetAsync(b.Dep) ?? "";
            string taf = await PublicMetar.GetTafAsync(b.Dep) ?? "";
            var atis = await AcarsAtisAsync(b.Dep, "departure");
            var hits = plan != null ? await SigmetHitsAsync(plan, beforeDeparture: true) : null;
            var ocean = plan != null ? OceanicLeg(plan) : null;
            string? network = ocean != null ? await AcarsNetworkAsync() : null;
            if (!ReferenceEquals(log, _acars) || log.Messages.Any(m => m.Kind == "loadsheet")) return;   // another flight, or already sent
            var now = DateTime.UtcNow;
            string aircraft = b.Aircraft is { } ac ? $"{TypeName(ac)}, {ac.Registration}" : "";
            var flightPlan = FsaAcars.FlightPlan(plan?.Summary, b.Dep, b.Arr, AcarsAirportName, now);
            if (flightPlan != null && hits != null)
                flightPlan.Lines.Add(hits.Count == 0 ? "En-route SIGMETs: none that affect your route at the planned levels and times."
                                                     : $"En-route SIGMETs: {hits.Count} {(hits.Count == 1 ? "affects" : "affect")} your route; see the en-route weather warning.");
            if (atis != null) { log.AtisSent[FsaAcarsLog.AtisKey("departure", b.Dep)] = atis.Identity; log.AtisNetwork[FsaAcarsLog.AtisKey("departure", b.Dep)] = atis.Network; }
            if (hits != null) { log.SigmetKeys.AddRange(hits.Select(h => h.Sigmet.Key)); log.SigmetWarned.AddRange(hits.Select(h => FsaSigmets.Warned(h.Sigmet))); }
            AcarsBatch(new()
            {
                (FsaAcars.LoadSheet(briefing, plan, b, aircraft, AcarsAirportName, now), "final load sheet"),
                (FsaAcars.TakeoffData(plan?.Tlr, metar, AcarsAirportName, now), "takeoff data"),
                (atis == null ? null : FsaAcars.Atis("dep-atis", "Departure", AcarsAirportName(b.Dep), atis, false, now), $"{atis?.Network} departure ATIS"),
                (FsaAcars.Weather("dep-wx", "Departure weather", AcarsAirportName(b.Dep), metar, taf, now), "departure weather"),
                (hits is { Count: > 0 } ? FsaAcars.Report("enroute-wx", "En-route weather warning", FsaSigmets.Lines(hits), now) : null, "an en-route weather warning"),
                (flightPlan, "flight plan"),
                (ocean == null ? null : FsaAcars.Report("oceanic-plan", "Oceanic crossing", FsaOceanic.PlanLines(ocean, network,
                    plan!.Times?.OffUtc is { } off ? off.AddMinutes(ocean.Entry.ElapsedMinutes) : null, OceanicCallsign(plan, b), now), now), "the oceanic crossing"),
                (plan == null ? null : FsaAcars.Notams("dep-notam", "Departure NOTAMs", plan.Notams,
                    new[] { (b.Dep, AcarsAirportName(b.Dep), (string?)plan.Summary?.DepRunway, NotamUse.Departure) }, now, now.AddHours(1), now), "departure NOTAMs"),
            });
        }
        catch (Exception ex) { Log.Warn("acars", $"departure package: {ex.Message}"); }
    }

    /// <summary>Where the arrival package and the arrival stand come: before the top of descent. 200 nm out, or the
    /// plan's top of descent plus 30 nm when that is further; at once once the descent has begun.</summary>
    public double AcarsArrivalPointNm()
    {
        // the app's own judgement, not the client's phases (which flip between Climb, Cruise and Descent when level)
        if (_cruise.Descending) return double.MaxValue;
        // never in the climb-out: a flight under 200 nm is inside the arrival point the moment it lifts off, and the
        // take-off and early climb are the busiest minutes of the flight. From 10,000 feet, or once in cruise
        if (!_cruise.CruiseReached && LastFrame is { } f && f.PressureAltitudeFt < 10_000) return -1;
        var b = Booked;
        double tod = _acarsPlan is { } p && b != null && Same(p.Origin, b.Dep) && Same(p.Destination, b.Arr) ? p.TodToGoNm ?? 0 : 0;
        return Math.Max(StandAdvisor.ArrivalPickNm, tod + 30);
    }

    /// <summary>The SimBrief plan's initial cruise altitude for this flight, feet; null without a plan for it.</summary>
    private int? PlannedCruiseFt() =>
        _acarsPlan is { CruiseAltitudeFt: > 0 } p && Booked is { } b && Same(p.Origin, b.Dep) && Same(p.Destination, b.Arr) ? p.CruiseAltitudeFt : null;

    /// <summary>Every frame in flight: the take-off and landing hold on announcements, the cruise check, the arrival
    /// package, the fuel checks, and (every half minute) the ATIS watch and (every 20 minutes) the SIGMET watch.</summary>
    private void StepAcars(SimConnectManager.FsaGuardData f, FsaBookedFlight b, string dest)
    {
        // take-off and landing: on the runway above 40 knots, the climb-out below 2,500 feet, or the last 1,500 feet
        // of the approach (vectoring at 2,000 feet is not the landing); over 5 minutes of it is low flying, not that
        StepQuiet(f);
        bool critical = FsaAcars.TakeoffOrLanding(f.OnGround > 0.5, f.GroundSpeedKts, f.AglFt, f.VerticalSpeedFpm);
        _acarsPivotalSince = critical ? _acarsPivotalSince ?? DateTime.UtcNow : null;
        bool was = _acarsPivotal;
        _acarsPivotalSeenUtc = DateTime.UtcNow;
        _acarsPivotal = critical && DateTime.UtcNow - _acarsPivotalSince < TimeSpan.FromMinutes(5);
        // the airborne report alone waits for 10,000 feet: it is not needed in the climb and distracts there (the
        // pilot, 2026-12-07). Everything else (stand changes, holding, warnings) keeps the take-off rule above.
        // Announced at 10,000 feet, at cruise, on the way down or 15 minutes after take-off, whichever comes first
        if (_acarsAirborneUnsaid is { } since && (f.PressureAltitudeFt >= 10_000 || _cruise.CruiseReached || _cruise.Descending
            || f.OnGround > 0.5 || DateTime.UtcNow - since >= TimeSpan.FromMinutes(15)))
        {
            _acarsAirborneUnsaid = null;
            AcarsNotify("airborne report");
        }
        if (was && !_acarsPivotal && _acarsPending.Count > 0)
        {
            var held = _acarsPending.Distinct().ToList();
            _acarsPending.Clear();
            Log.Info("acars", $"take-off or landing over: announcing {held.Count} held");
            AcarsNotify(held.Count == 1 ? held[0] : $"{held.Count} messages: {string.Join("; ", held)}");
        }

        // the plan, at most every 3 minutes until one for this flight comes (a restart lost it, or it was made late)
        if ((PlannedCruiseFt() == null || _acarsPlanKept) && !_cruise.CruiseReached && !_acarsPlanFetching && (DateTime.UtcNow - _acarsPlanTriedUtc).TotalMinutes >= 3
            && S.SimBriefUsername.Trim().Length > 0)
        {
            _acarsPlanTriedUtc = DateTime.UtcNow;
            _acarsPlanFetching = true;
            _ = FetchAcarsPlanAsync(b);
        }
        // after a restart the log read back from acars.json says how far the flight had got: the detector carries on
        // from there (once per log), and what it finds from now on is kept with the log
        if (EnsureAcars() is { } kept && !ReferenceEquals(kept, _cruiseRestoredFor))
        {
            _cruiseRestoredFor = kept;
            _cruise.Restore(kept.CruiseReached, kept.CruiseDescending, kept.CruiseFt, kept.CruiseMaxFt, DateTime.UtcNow);
        }
        if (_cruise.Step(DateTime.UtcNow, f.PressureAltitudeFt, f.OnGround > 0.5, PlannedCruiseFt())) OnCruiseReached();

        if (EnsureAcars() is not { } log) return;   // after a restart, reads acars.json back
        var cs = _cruise.State;
        if (cs.Reached != log.CruiseReached || cs.Descending != log.CruiseDescending)
        {
            (log.CruiseReached, log.CruiseDescending, log.CruiseFt, log.CruiseMaxFt) = cs;
            SaveAcars();
        }
        // the departure weather the package could not get (the weather service did not answer): asked for again
        // every 3 minutes, at most 3 times, while still on the ground before take-off
        if (!_acarsDepWxBusy && _acarsDepWxTries < 3 && f.OnGround > 0.5 && _onTime?.Off == null && !_acarsPivotal
            && log.Messages.Any(m => m.Kind == "loadsheet") && log.Messages.All(m => m.Kind != "dep-wx")
            && (DateTime.UtcNow - log.Messages.First(m => m.Kind == "loadsheet").Utc).TotalMinutes >= 3 * (_acarsDepWxTries + 1))
        {
            _acarsDepWxTries++;
            _ = RetryDepartureWeatherAsync(log, b.Dep);
        }
        if (DestPosition(dest) is not { } pos) return;
        double toGo = FsaPenaltyGuard.DistanceNm(f.Latitude, f.Longitude, pos.lat, pos.lon);

        // about two hours out on VATSIM: the arrival traffic and events checked against the extra fuel carried
        StepArrivalTrafficCheck(log, b, dest, toGo, f.GroundSpeedKts, f.OnGround < 0.5);

        // the arrival package, once
        // the arrival package, once (a failed attempt tries again after 5 minutes, never every frame)
        if (!_acarsArrivalBusy && !log.ArrivalSent && f.OnGround < 0.5 && toGo <= AcarsArrivalPointNm() && (DateTime.UtcNow - _acarsArrivalTriedUtc).TotalMinutes >= 5)
        {
            _acarsArrivalTriedUtc = DateTime.UtcNow;
            _ = UplinkArrivalAsync(dest);
        }

        StepHold(f, b, dest, toGo);
        if ((DateTime.UtcNow - _acarsStepCheckedUtc).TotalSeconds >= 20) { _acarsStepCheckedUtc = DateTime.UtcNow; StepStepClimb(f, b, dest, toGo); }
        if ((DateTime.UtcNow - _acarsAheadCheckedUtc).TotalSeconds >= 60) { _acarsAheadCheckedUtc = DateTime.UtcNow; StepTurbulenceAhead(f, toGo); StepBumpsAhead(f, toGo); }
        if ((DateTime.UtcNow - _acarsAdviceCheckedUtc).TotalMinutes >= 5) { _acarsAdviceCheckedUtc = DateTime.UtcNow; StepDispatchAdvice(); }
        if ((DateTime.UtcNow - _acarsFuelCheckedUtc).TotalSeconds >= 10) { _acarsFuelCheckedUtc = DateTime.UtcNow; StepFuelChecks(f, b, dest, toGo); }
        if (!_acarsAtisBusy && (DateTime.UtcNow - _acarsAtisCheckedUtc).TotalSeconds >= 30) { _acarsAtisCheckedUtc = DateTime.UtcNow; _ = WatchAtisAsync(f, b, dest); }
        if (!_acarsRunwayBusy && f.OnGround < 0.5 && (_cruise.CruiseReached || _cruise.Descending) && toGo <= RunwayWatchNm && toGo >= RunwayWatchEndNm
            && (DateTime.UtcNow - _acarsRunwayCheckedUtc).TotalSeconds >= 30)
        {
            _acarsRunwayCheckedUtc = DateTime.UtcNow;
            _ = WatchArrivalRunwayAsync(b, dest);
        }
        if (!_acarsOceanicBusy && f.OnGround < 0.5 && Same(dest, b.Arr) && (DateTime.UtcNow - _acarsOceanicCheckedUtc).TotalSeconds >= 30)
        {
            _acarsOceanicCheckedUtc = DateTime.UtcNow;
            _ = StepOceanicAsync(f, b);
        }
        if (!_acarsSigmetBusy && f.OnGround < 0.5 && !_cruise.Descending && (DateTime.UtcNow - _acarsSigmetCheckedUtc).TotalMinutes >= 20)
        {
            _acarsSigmetCheckedUtc = DateTime.UtcNow;
            _ = WatchSigmetsAsync(toGo, f.GroundSpeedKts);
        }
    }

    private bool _acarsDepWxBusy;
    private int _acarsDepWxTries;

    private async Task RetryDepartureWeatherAsync(FsaAcarsLog log, string dep)
    {
        _acarsDepWxBusy = true;
        try
        {
            string metar = await PublicMetar.GetAsync(dep) ?? "";
            string taf = await PublicMetar.GetTafAsync(dep) ?? "";
            if (!ReferenceEquals(log, _acars) || log.Messages.Any(m => m.Kind == "dep-wx")) return;
            bool got = Acars(FsaAcars.Weather("dep-wx", "Departure weather", AcarsAirportName(dep), metar, taf, DateTime.UtcNow), "departure weather");
            Log.Info("acars", $"departure weather, try {_acarsDepWxTries} after the package: {(got ? "received" : "still none")}");
        }
        catch (Exception ex) { Log.Info("acars", $"departure weather retry: {ex.Message}"); }
        finally { _acarsDepWxBusy = false; }
    }

    private async Task FetchAcarsPlanAsync(FsaBookedFlight b)
    {
        try
        {
            if (PlannedCruiseFt() == null) _acarsPlan = null;   // a plan for another flight, or none yet: look again
            await AcarsPlanAsync(b.Dep, b.Arr);
            _acarsFuel = null;
        }
        catch (Exception ex) { Log.Info("acars", $"plan: {ex.Message}"); }
        finally { _acarsPlanFetching = false; }
    }

    private (double lat, double lon)? DestPosition(string dest)
    {
        if (_acarsDestPos is { } p && p.icao == dest) return (p.lat, p.lon);
        if (_airports()?.GetAirport(dest) is not { } apt) return null;
        _acarsDestPos = (dest, apt.Latitude, apt.Longitude);
        return (apt.Latitude, apt.Longitude);
    }

    /// <summary>The arrival package: the landing data, the arrival weather, the arrival ATIS on the pilot's network,
    /// the alternates' weather and the NOTAMs for the destination and alternates.</summary>
    private async Task UplinkArrivalAsync(string dest)
    {
        _acarsArrivalBusy = true;
        try
        {
            if (EnsureAcars() is not { } log || Booked is not { } b) return;
            var plan = await AcarsPlanAsync(b.Dep, b.Arr);
            bool diverting = !Same(dest, b.Arr);
            string metar = await PublicMetar.GetAsync(dest) ?? "";
            string taf = await PublicMetar.GetTafAsync(dest) ?? "";
            var atis = await AcarsAtisAsync(dest, "arrival");
            // the VATSIM traffic heading there, when the pilot flies on VATSIM (SayIntentions' traffic is its own)
            FsaAcarsMessage? traffic = null;
            if (await AcarsNetworkAsync() == FsaAtcNetwork.Vatsim && await _acarsVatsim.PilotsAsync() is { } pilots && DestPosition(dest) is { } dp)
            {
                string? own = LastFrame is { } lf ? StandPicker.OwnCallsign(pilots, lf.Latitude, lf.Longitude, lf.IndicatedAltitudeFt, lf.OnGround > 0.5,
                    Math.Max(1852, lf.GroundSpeedKts * 0.514444 * 30)) : null;
                traffic = FsaAcars.ArrivalTraffic(pilots, dest, AcarsAirportName(dest), dp.lat, dp.lon, own, DateTime.UtcNow);
            }
            var alternates = new List<(string, string?, string?, int)>();
            var altIcaos = plan != null && !diverting ? plan.Alternates.Take(3).ToList() : new List<string>();
            foreach (var a in altIcaos)
                alternates.Add((AcarsAirportName(a), await PublicMetar.GetAsync(a), await PublicMetar.GetTafAsync(a),
                    plan!.Summary?.Alternates.FirstOrDefault(x => x.Icao == a).DistanceNm ?? 0));
            if (!ReferenceEquals(log, _acars) || log.ArrivalSent) return;
            log.ArrivalSent = true;
            log.ArrivalMetar = metar;
            if (atis != null) { log.AtisSent[FsaAcarsLog.AtisKey("arrival", dest)] = atis.Identity; log.AtisNetwork[FsaAcarsLog.AtisKey("arrival", dest)] = atis.Network; }
            var now = DateTime.UtcNow;
            // the runway ATC has in use, once a runway change was sent for it, outranks the plan's: the NOTAMs that
            // come first are those about the runway the pilot will land on (EGLL: planned 09L, 27L in use)
            string? atcRunway = Same(log.ArrivalRunwayAirport ?? "", dest) && !log.ArrivalRunwayFromPlan && log.ArrivalRunwayTold is { Length: > 0 } told ? told : null;
            var notamAirports = new List<(string, string, string?, NotamUse)> { (dest, AcarsAirportName(dest), diverting ? null : atcRunway ?? plan?.Summary?.ArrRunway, NotamUse.Arrival) };
            notamAirports.AddRange(altIcaos.Select(a => (a, AcarsAirportName(a), (string?)null, NotamUse.Alternate)));
            AcarsBatch(new()
            {
                (diverting ? null : FsaAcars.LandingData(plan?.Tlr, metar, AcarsAirportName, now,
                    Same(log.ArrivalRunwayAirport ?? "", dest) ? log.ArrivalRunwayTold : null, plan?.AircraftIcao), "landing data"),
                (atis == null ? null : FsaAcars.Atis("arr-atis", "Arrival", AcarsAirportName(dest), atis, false, now), $"{atis?.Network} arrival ATIS"),
                (traffic, "arrival traffic"),
                (FsaAcars.Weather("arr-wx", "Arrival weather", AcarsAirportName(dest), metar, taf, now), "arrival weather"),
                (alternates.Count == 0 ? null : FsaAcars.AlternateWeather(alternates, now), "alternate weather"),
                (plan == null || diverting ? null : FsaAcars.Notams("arr-notam", "Arrival NOTAMs", plan.Notams, notamAirports, now, now.AddHours(2), now, atcRunway != null ? dest : null), "arrival NOTAMs"),
            });
        }
        catch (Exception ex) { Log.Warn("acars", $"arrival package: {ex.Message}"); }
        finally { _acarsArrivalBusy = false; }
    }

    // ---------------- ATIS ----------------

    /// <summary>
    /// The ATC network the pilot flies on now (<see cref="FsaAtcNetwork"/>): SayIntentions, VATSIM or none. When
    /// SayIntentions starts or stops, VATSIM is looked at again at once rather than up to five minutes later, so a
    /// switch between the two mid-flight is seen within a minute. A change is logged.
    /// </summary>
    private async Task<string?> AcarsNetworkAsync()
    {
        bool si = SayIntentionsStand.Running();
        if (si != _acarsSiWasRunning) { _acarsSiWasRunning = si; _acarsVatsimCheckedUtc = DateTime.MinValue; }
        bool held = await OnVatsimAsync();
        string? now = FsaAtcNetwork.Choose(si, _acarsVatsimSeenLastLook, held, _acarsNetwork);
        if (now != _acarsNetwork)
        {
            Log.Info("acars", $"ATC network: {_acarsNetwork ?? "none"} -> {now ?? "none (offline)"}");
            _acarsNetwork = now;
        }
        return now;
    }

    /// <summary>The ATIS for an airport on the network the pilot flies on now (<see cref="AcarsNetworkAsync"/>):
    /// SayIntentions' when it has that airport in its flight, VATSIM's when connected to it, else none.</summary>
    private async Task<FsaAtis?> AcarsAtisAsync(string icao, string role)
    {
        string? network = await AcarsNetworkAsync();
        if (network == FsaAtcNetwork.SayIntentions) return SayIntentionsAtis.Read(icao);
        if (network != FsaAtcNetwork.Vatsim) return null;
        var list = await VatsimAtis.ForAsync(icao);
        // an airport with separate arrival and departure ATIS: the one for this end of the flight
        var pick = list.FirstOrDefault(a => a.Kind == role) ?? list.FirstOrDefault(a => a.Kind == "");
        return pick?.ToAtis();
    }

    /// <summary>
    /// Whether the pilot is connected to VATSIM: an aircraft in the network's pilots where the pilot's aircraft is
    /// (by position, never by callsign: the one on VATSIM may differ from the booking's). VATSIM's positions are up to
    /// about 15 seconds old, so in the air the match allows for 30 seconds of flight at the aircraft's speed. Once seen
    /// it holds for the flight until three looks in a row miss it (a lag or a crowded spot is not a disconnect).
    /// Looked at every 5 minutes; the stand suggestions already read the same feed.
    /// </summary>
    private async Task<bool> OnVatsimAsync()
    {
        if ((DateTime.UtcNow - _acarsVatsimCheckedUtc).TotalMinutes < 5) return _acarsOnVatsim;
        _acarsVatsimCheckedUtc = DateTime.UtcNow;
        if (LastFrame is not { } f) return _acarsOnVatsim;
        var pilots = await _acarsVatsim.PilotsAsync();
        if (pilots == null) return _acarsOnVatsim;   // VATSIM unreachable: keep the last answer
        double airborneMetres = Math.Max(1852, f.GroundSpeedKts * 0.514444 * 30);
        bool seen = StandPicker.OwnCallsign(pilots, f.Latitude, f.Longitude, f.IndicatedAltitudeFt, f.OnGround > 0.5, airborneMetres) != null;
        _acarsVatsimSeenLastLook = seen;
        _acarsVatsimMisses = seen ? 0 : _acarsVatsimMisses + 1;
        _acarsOnVatsim = seen || _acarsOnVatsim && _acarsVatsimMisses < 3;
        return _acarsOnVatsim;
    }

    /// <summary>Every half minute: the departure ATIS until take-off, the arrival ATIS from the arrival package until
    /// touchdown. A new letter (or new text where there is no letter) is a message at once; so is the first ATIS when
    /// a controller comes online after the package went out.</summary>
    private async Task WatchAtisAsync(SimConnectManager.FsaGuardData f, FsaBookedFlight b, string dest)
    {
        _acarsAtisBusy = true;
        try
        {
            if (_acars is not { } log) return;
            string? role = null, icao = null;
            if (_onTime?.Off == null && f.OnGround > 0.5 && log.Messages.Any(m => m.Kind == "loadsheet")) (role, icao) = ("departure", b.Dep);
            // until touchdown: a new ATIS letter while taxiing in is no use to anyone
            else if (log.ArrivalSent && _onTime?.On == null && _onTime?.In == null) (role, icao) = ("arrival", dest);
            if (role == null || icao == null) return;
            var atis = await AcarsAtisAsync(icao, role);
            if (atis == null || !ReferenceEquals(log, _acars)) return;
            // an ATIS from the other network (the pilot moved from VATSIM to SayIntentions, say) is a first one, not an
            // update; so is one for another airport (a diversion: the old destination's letter means nothing here)
            string key = FsaAcarsLog.AtisKey(role, icao);
            bool sameNetwork = !log.AtisNetwork.TryGetValue(key, out var net) || net == atis.Network;
            bool before = log.AtisSent.TryGetValue(key, out var sent) && sameNetwork;
            if (before && sent == atis.Identity) return;
            log.AtisSent[key] = atis.Identity;
            log.AtisNetwork[key] = atis.Network;
            string Role = role == "departure" ? "Departure" : "Arrival";
            string letter = atis.Letter.Length > 0 ? $", information {FsaAcars.Phonetic(atis.Letter)}" : "";
            Acars(FsaAcars.Atis(role == "departure" ? "dep-atis" : "arr-atis", Role, AcarsAirportName(icao), atis, before, DateTime.UtcNow),
                before ? $"{atis.Network} {role} ATIS updated{letter}" : $"{atis.Network} {role} ATIS{letter}", repeat: true);
        }
        catch (Exception ex) { Log.Info("acars", $"ATIS watch: {ex.Message}"); }
        finally { _acarsAtisBusy = false; }
    }

    // ---------------- oceanic ----------------

    /// <summary>The plan's oceanic leg (worked out once per plan), or null when it crosses no ocean.</summary>
    private FsaOceanicLeg? OceanicLeg(SimBriefPlan plan)
    {
        if (_acarsOceanic is { } k && ReferenceEquals(k.plan, plan)) return k.leg;
        var leg = FsaOceanic.Find(plan.Navlog, plan.Route);
        _acarsOceanic = (plan, leg);
        if (leg != null) Log.Info("acars", $"oceanic: {string.Join(" then ", leg.UnitsInOrder)}, {leg.Entry.Ident} to {leg.Exit.Ident}, {(leg.Track != null ? "track " + leg.Track : "random route")}, {leg.Points.Count} points");
        return leg;
    }

    private static string OceanicCallsign(SimBriefPlan? plan, FsaBookedFlight b) =>
        plan?.Callsign is { Length: > 0 } c ? c : b.Number.Trim();

    /// <summary>
    /// Every half minute in the air, for a plan that crosses the ocean (<see cref="FsaOceanic"/>): the reminder to
    /// send the oceanic request about 75 minutes before the entry point, the entry reminder 10 minutes before it, a
    /// position report ready to read as each oceanic waypoint is passed, and the exit reminder 5 minutes before the
    /// exit. Times come from the distance to the point at the ground speed. Each reminder once; after a restart, waypoints
    /// passed meanwhile are skipped to the latest, never sent in a burst. Not after a diversion.
    /// </summary>
    private async Task StepOceanicAsync(SimConnectManager.FsaGuardData f, FsaBookedFlight b)
    {
        _acarsOceanicBusy = true;
        try
        {
            if (_acars is not { } log || _acarsPlan is not { } plan || !Same(plan.Origin, b.Dep) || !Same(plan.Destination, b.Arr)) return;
            if (OceanicLeg(plan) is not { } leg || f.GroundSpeedKts < 150) return;
            var now = DateTime.UtcNow;
            string callsign = OceanicCallsign(plan, b);
            double Nm(FsaNavFix x) => FsaFuelCheck.Nm(f.Latitude, f.Longitude, x.Lat, x.Lon);
            int Minutes(FsaNavFix x) => (int)Math.Round(Nm(x) / f.GroundSpeedKts * 60);
            var pts = leg.Points;
            // which waypoints are behind: past the line through each, square to the route there
            int passed = -1;
            for (int i = 0; i < pts.Count; i++) if (FsaOceanicPass.IsPast(pts, i, f.Latitude, f.Longitude)) passed = i; else break;
            bool entered = passed >= 0;
            var sends = new List<(FsaAcarsMessage m, string what)>();
            string? network = null;
            async Task<string?> Net() => network ??= await AcarsNetworkAsync();
            if (!entered)
            {
                int toEntry = Minutes(leg.Entry);
                if (leg.NeedsRcl && !log.OceanicSent.Contains("rcl") && toEntry <= FsaOceanic.RclRemindMinutes && toEntry > FsaOceanic.EntryRemindMinutes)
                {
                    log.OceanicSent.Add("rcl");
                    var lines = FsaOceanic.RclLines(leg, await Net(), toEntry, now.AddMinutes(toEntry), callsign, now);
                    if (lines.Count > 1) sends.Add((FsaAcars.Report("oceanic-rcl", "Oceanic request reminder", lines, now), "oceanic request reminder"));
                }
                if (!log.OceanicSent.Contains("entry") && toEntry <= FsaOceanic.EntryRemindMinutes)
                {
                    log.OceanicSent.Add("entry");
                    log.OceanicSent.Add("rcl");
                    sends.Add((FsaAcars.Report("oceanic-entry", "Oceanic entry", FsaOceanic.EntryLines(leg, await Net()), now), "oceanic entry in 10 minutes"));
                }
            }
            if (entered && passed >= log.OceanicNextPoint)
            {
                // a restart, or two points in one look: only the latest is reported
                var at = pts[passed];
                var next = passed + 1 < pts.Count ? pts[passed + 1] : null;
                var after = passed + 2 < pts.Count ? pts[passed + 2] : null;
                DateTime atUtc = now.AddMinutes(-Nm(at) / f.GroundSpeedKts * 60);
                DateTime? nextUtc = next != null ? now.AddMinutes(Minutes(next)) : null;
                log.OceanicNextPoint = passed + 1;
                if (Nm(at) <= 150)
                    sends.Add((FsaAcars.Report("oceanic-pos", "Position report", FsaOceanic.PositionReport(leg.UnitAt(passed), callsign, at, atUtc, f.PressureAltitudeFt, next, nextUtc, after), now),
                        $"position report for {FsaOceanic.Name(at)}"));
            }
            if (entered && passed < pts.Count - 1 && !log.OceanicSent.Contains("exit") && Minutes(leg.Exit) <= FsaOceanic.ExitRemindMinutes)
            {
                log.OceanicSent.Add("exit");
                sends.Add((FsaAcars.Report("oceanic-exit", "Oceanic exit", FsaOceanic.ExitLines(leg, await Net()), now), "oceanic exit in 5 minutes"));
            }
            if (sends.Count == 0 || !ReferenceEquals(log, _acars)) return;
            SaveAcars();
            foreach (var (m, what) in sends) Acars(m, what, repeat: true);
        }
        catch (Exception ex) { Log.Info("acars", $"oceanic: {ex.Message}"); }
        finally { _acarsOceanicBusy = false; }
    }

    // ---------------- runway change ----------------

    /// <summary>The arrival runways ATC gives at the airport on the network the pilot flies on: SayIntentions when it
    /// is running with that airport, else VATSIM's arrival (or combined) ATIS when the pilot is connected to VATSIM.</summary>
    private async Task<(List<string> named, string source)> AcarsArrivalRunwaysAsync(string icao)
    {
        string? network = await AcarsNetworkAsync();
        if (network == FsaAtcNetwork.SayIntentions) return (FsaAtcRunways.ReadSayIntentions(icao), "SayIntentions ATIS");
        if (network != FsaAtcNetwork.Vatsim) return (new(), "");
        var list = await VatsimAtis.ForAsync(icao);
        foreach (var atis in list.OrderBy(a => a.Kind == "arrival" ? 0 : a.Kind == "" ? 1 : 2))
            if (FsaAtcRunways.FromAtisText(atis.Text, atis.Kind) is { Count: > 0 } named) return (named, "VATSIM ATIS");
        return (new(), "");
    }

    /// <summary>
    /// Every half minute from 400 miles out (in cruise or descending) to 20 miles: when the ATIS stops naming the
    /// landing runway the pilot was given (the plan's, or the last change's), a runway change message with the figures
    /// for the runway ATC now gives. Seen on two looks in a row first (an ATIS changing over is not a runway change),
    /// and only runways the airport really has count. With nothing given yet (no plan, a diversion), the ATIS runway is
    /// noted quietly: there is nothing to change from.
    /// </summary>
    private async Task WatchArrivalRunwayAsync(FsaBookedFlight b, string dest)
    {
        _acarsRunwayBusy = true;
        try
        {
            if (_acars is not { } log) return;
            var (named, source) = await AcarsArrivalRunwaysAsync(dest);
            if (named.Count == 0 || !ReferenceEquals(log, _acars)) return;
            var runways = _airports()?.GetRunways(dest) ?? new List<NavData.Runway>();
            if (runways.Count > 0)
            {
                var have = FsaAtcRunways.Match(runways, named).Select(r => FsaAtcRunways.Clean(r.RunwayID)).ToHashSet();
                named = named.Where(have.Contains).ToList();
                if (named.Count == 0) return;
            }
            var plan = _acarsPlan is { } p && Same(p.Origin, b.Dep) && Same(p.Destination, b.Arr) && Same(dest, b.Arr) ? p : null;
            string? planned = plan?.Tlr?.LandingConditions.PlannedRunway is { Length: > 0 } pr ? pr : plan?.Summary?.ArrRunway;
            var metar = await PublicMetar.GetAsync(dest);
            var matched = FsaAtcRunways.Match(runways, named);
            var pick = matched.Count > 0 && FsaRunwayPicker.Pick(matched, FsaRunwayPicker.WindFromMetar(metar)) is { } pk ? pk.runway : null;
            string chosen = pick != null ? FsaAtcRunways.Clean(pick.RunwayID) : named[0];
            if (!ReferenceEquals(log, _acars)) return;
            var before = new RunwayWatchState(log.ArrivalRunwayTold, log.ArrivalRunwayAirport, log.ArrivalRunwayFromPlan, _acarsRunwaySeen);
            var r = FsaRunwayWatch.Step(before, dest, planned, named, chosen);
            _acarsRunwaySeen = r.State.Seen;
            if (r.State.Seen != null && before.Seen != r.State.Seen) Log.Info("acars", $"runway change seen once at {dest}: [{string.Join(",", named)}] ({source})");
            bool changed = r.State.Told != log.ArrivalRunwayTold || r.State.Airport != log.ArrivalRunwayAirport || r.State.ToldFromPlan != log.ArrivalRunwayFromPlan;
            (log.ArrivalRunwayTold, log.ArrivalRunwayAirport, log.ArrivalRunwayFromPlan) = (r.State.Told, r.State.Airport, r.State.ToldFromPlan);
            if (r.Send)
            {
                var tlr = plan?.Tlr is { } t && Same(t.LandingConditions.Icao, dest) ? t : null;
                var msg = FsaAcars.RunwayChange(AcarsAirportName(dest), source, r.From, r.FromPlan, named, chosen, tlr, pick, metar, DateTime.UtcNow);
                Log.Info("acars", $"runway change at {dest}: {r.From} -> {chosen} ({source})");
                Acars(msg, $"runway change at {AcarsAirportName(dest)}, now runway {chosen}", repeat: true);
            }
            if (changed || r.Send) SaveAcars();
        }
        catch (Exception ex) { Log.Info("acars", $"runway watch: {ex.Message}"); }
        finally { _acarsRunwayBusy = false; }
    }

    // ---------------- fuel ----------------

    /// <summary>A fuel check of this kind now, as a message not yet added, with its warning; null when it cannot be
    /// made (no plan for this flight with fuel figures, a diversion, no fresh frame, or already made).</summary>
    private (FsaAcarsMessage message, string? warning)? FuelCheckNow(string kind, string where)
    {
        if (_acars is not { } log || log.Messages.Any(m => m.Kind == kind) || Booked is not { } b) return null;
        if (LastFrame is not { } f || (DateTime.UtcNow - _lastFrameUtc).TotalSeconds > 10 || f.OnGround > 0.5 || f.FuelLbs <= 0) return null;
        string dest = CurrentDestination(b);
        var plan = _acarsPlan;
        if (!Same(dest, b.Arr) || plan == null || !Same(plan.Origin, b.Dep) || !Same(plan.Destination, b.Arr) || plan.Summary is not { } sum || plan.Navlog.Count < 2) return null;
        if (DestPosition(dest) is not { } pos) return null;
        _acarsFuel ??= new FsaFuelCheck(plan.Navlog, pos.lat, pos.lon, sum.LandingKg, sum.AlternateKg, sum.ReserveKg);
        if (!_acarsFuel.Usable) return null;
        double toGoNm = FsaFuelCheck.Nm(f.Latitude, f.Longitude, pos.lat, pos.lon);
        var (lines, warning) = _acarsFuel.Check(where, f.FuelLbs * 0.45359237, toGoNm);
        // the wind against the plan's forecast: the track from the sim, its heading when the track is not given
        double track = f.GroundTrackTrueDeg != 0 ? f.GroundTrackTrueDeg : f.HeadingTrueDeg;
        double cruiseLeft = _cruise.Descending ? 0 : Math.Max(0, toGoNm - (plan.TodToGoNm ?? 0));
        lines.AddRange(FsaWindCheck.Lines(plan.Navlog, pos.lat, pos.lon, toGoNm, f.PressureAltitudeFt, f.AmbientWindDirDeg, f.AmbientWindKts, track, cruiseLeft));
        return (FsaAcars.Report(kind, "Fuel check", lines, DateTime.UtcNow), warning);
    }

    /// <summary>The fuel checks halfway and at the top of descent (the one on reaching cruise comes with the schedule
    /// report, or here when the plan came too late for it). A shortfall that needs acting on is spoken in full.</summary>
    private void StepFuelChecks(SimConnectManager.FsaGuardData f, FsaBookedFlight b, string dest, double toGo)
    {
        if (_acars is not { } log || !_cruise.CruiseReached || _acarsPlan is not { Navlog.Count: >= 2 } plan || DestPosition(dest) is not { } pos) return;
        double total = FsaFuelCheck.Nm(plan.Navlog[0].Lat, plan.Navlog[0].Lon, pos.lat, pos.lon);
        string? kind = null, where = null;
        // a fuel check made in the last quarter of an hour already says it: on a short flight cruise is often reached
        // past halfway, and the halfway check came ten seconds after the cruise one with nothing new in it
        bool recent = log.Messages.Any(m => m.Kind.StartsWith("fuel-", StringComparison.Ordinal) && DateTime.UtcNow - m.Utc < FuelCheckGap);
        if (log.Messages.All(m => m.Kind != "fuel-cruise") && !_cruise.Descending && DateTime.UtcNow - _cruise.CruiseReachedUtc > TimeSpan.FromSeconds(30))
            (kind, where) = ("fuel-cruise", "in cruise");
        else if (!_cruise.Descending && toGo <= total / 2 && log.Messages.All(m => m.Kind != "fuel-mid") && !recent) (kind, where) = ("fuel-mid", "halfway");
        else if (_cruise.Descending && log.Messages.All(m => m.Kind != "fuel-tod") && !_acarsFuelTodSkipped)
        {
            if (recent) { _acarsFuelTodSkipped = true; Log.Info("acars", "top of descent fuel check skipped: one was made in the last 15 minutes"); return; }
            (kind, where) = ("fuel-tod", "at the top of descent");
        }
        if (kind == null || FuelCheckNow(kind, where!) is not { } fuel || !Acars(fuel.message, null)) return;
        if (fuel.warning != null) Say(fuel.warning);   // acted on now: spoken in full, and kept
        else AcarsNotify("fuel check");
    }

    /// <summary>The least time between two fuel checks (the one on reaching cruise always goes).</summary>
    private static readonly TimeSpan FuelCheckGap = TimeSpan.FromMinutes(15);
    /// <summary>This flight's top of descent check was left out because another had just been made.</summary>
    private bool _acarsFuelTodSkipped;

    // ---------------- step climbs ----------------

    /// <summary>The SimBrief plan when it is for this flight and the flight still goes where it was planned to.</summary>
    private SimBriefPlan? PlanInForce(FsaBookedFlight b, string dest) =>
        _acarsPlan is { } p && Same(dest, b.Arr) && Same(p.Origin, b.Dep) && Same(p.Destination, b.Arr) ? p : null;

    /// <summary>
    /// In cruise, every 20 seconds: a step climb of the plan that is coming up, as a message with the level. Only the
    /// climbs <see cref="FsaStepClimb"/> takes for real ones (higher than the flight has been, and held), once each,
    /// never in a hold, never after a diversion, and not when the aircraft is already at that level.
    /// </summary>
    private void StepStepClimb(SimConnectManager.FsaGuardData f, FsaBookedFlight b, string dest, double toGo)
    {
        if (_acars is not { } log || !_cruise.InCruise || f.OnGround > 0.5 || _hold.Holding) return;
        if (PlanInForce(b, dest) is not { Navlog.Count: >= 2 } plan || DestPosition(dest) is not { } pos) return;
        if (_stepClimbs is not { } kept || !ReferenceEquals(kept.plan, plan))
        {
            var found = FsaStepClimb.Find(plan.Navlog, pos.lat, pos.lon);
            _stepClimbs = kept = (plan, found);
            Log.Info("acars", found.Count == 0 ? "step climbs: none in the plan worth a message"
                : "step climbs: " + string.Join(", ", found.Select(x => $"{x.Key} at {x.ToGoNm:0} nm to go")));
        }
        var due = FsaStepClimb.Due(kept.points, log.StepClimbsDone, toGo, f.PressureAltitudeFt);
        if (due.Point is not { } p) return;
        log.StepClimbsDone.Add(p.Key);
        SaveAcars();
        if (!due.Send) { Log.Info("acars", $"step climb {p.Key}: nothing said (already at the level, or well past the waypoint)"); return; }
        // ahead of the aircraft, or (negative) how far behind: a message that comes late says so
        double ahead = toGo > p.ToGoNm ? FsaFuelCheck.Nm(f.Latitude, f.Longitude, p.Lat, p.Lon) : -(p.ToGoNm - toGo);
        var lines = FsaStepClimb.Lines(p, ahead, f.PressureAltitudeFt, _acarsNetwork != null);
        string said = ahead <= -5 ? $"step climb due, {FsaStepClimb.Level(p.ToFt)}" : $"step climb ahead, {FsaStepClimb.Level(p.ToFt)}";
        // running late, and the wind up there is worse: say that the climb can wait
        if (StayInstead() is { } s)
        {
            lines.Insert(1, $"You are about {FsaOnTime.Span(s.late)} behind schedule, and this climb would cost time. Dispatch advises: {s.stay.Text}");
            said += $", but dispatch advises staying level to save about {Math.Round(s.stay.SavesMinutes):0} minutes";
        }
        Acars(FsaAcars.Report("step-climb", "Step climb", lines, DateTime.UtcNow), said, repeat: true);
    }

    // ---------------- holding ----------------

    /// <summary>The fuel warnings in a hold are spoken only while the aircraft was over its own track this recently.</summary>
    public const double HoldWarnOffTrackSeconds = 90;

    private void ResetHold()
    {
        _hold.Reset();
        _holdFuel = null;
        _holdTold = _holdWarnedFive = _holdWarnedMinimum = false;
        _holdLowUtc = DateTime.MinValue;
    }

    /// <summary>
    /// Every frame in flight: the holding pattern watch (<see cref="FsaHoldDetector"/>). Nothing is looked for on
    /// the ground, below 2,500 feet above it, in the 10 minutes after being that low (the departure, and the circuit
    /// after a go-around), under 120 knots, or during the take-off and landing hold on announcements. When a hold is
    /// found: the holding fuel message. While in it: a spoken warning 5 minutes before the least fuel to leave with,
    /// and at it.
    /// </summary>
    private void StepHold(SimConnectManager.FsaGuardData f, FsaBookedFlight b, string dest, double toGo)
    {
        var now = DateTime.UtcNow;
        bool air = f.OnGround < 0.5;
        // a hold already found is kept through a dip (a ridge under one lap, a slow turn): ended only below 1,500
        // feet or 100 knots. Dropping it on one low frame lost the promised fuel warnings for a quarter of an hour
        bool holding = _hold.Holding;
        if (!air || f.AglFt < (holding ? 1500 : 2500)) _holdLowUtc = now;
        bool eligible = holding
            ? air && f.AglFt >= 1500 && f.GroundSpeedKts >= 100 && !_acarsPivotal
            : air && f.AglFt >= 2500 && f.GroundSpeedKts >= 120 && !_acarsPivotal && (now - _holdLowUtc).TotalMinutes >= 10;
        // the simulator's own clock when it gives one: a pause is then no time, and a faster sim rate is still right
        double clock = f.SimAbsoluteSeconds > 0 ? f.SimAbsoluteSeconds : (now - DateTime.UnixEpoch).TotalSeconds;
        double track = f.GroundTrackTrueDeg != 0 ? f.GroundTrackTrueDeg : f.HeadingTrueDeg;
        double fuelKg = f.FuelLbs * 0.45359237;
        switch (_hold.Step(clock, f.Latitude, f.Longitude, track, f.GroundSpeedKts, fuelKg, eligible))
        {
            case FsaHoldEvent.Entered:
                Log.Info("acars", $"hold: found {toGo:0} nm from {dest}, first lap {_hold.HeldSeconds:0} s");
                if (!_holdBusy) _ = HoldFoundAsync(f, b, dest, toGo);
                break;
            case FsaHoldEvent.Left:
                HoldLeft();
                break;
        }
        if (!_hold.Holding || _holdFuel is not { SpareKg: > 0 } hf || fuelKg <= 0) return;
        // off its own track for a minute and a half: the aircraft is flying away (the hold is called over only 12
        // miles out), and "leave the hold" then is a warning about a hold already left
        if (_hold.SecondsOffTrack > HoldWarnOffTrackSeconds) return;
        if (!_holdWarnedMinimum && fuelKg <= hf.MinimumKg)
        {
            _holdWarnedMinimum = _holdWarnedFive = true;
            string name = AcarsAirportName(dest);
            string text = $"Holding fuel used: {FsaWeight.Text(Math.Round(fuelKg / 10) * 10)} on board, the least for {FsaHoldFuelSums.NeededFor(hf, name)}. Leave the hold for {name} now{(hf.AlternateKg > 0 ? ", or divert" : "")}.";
            Say(text);
            Acars(FsaAcars.Report("hold-min", "Holding fuel used", SplitSentences(text), now), null, repeat: true);
        }
        else if (!_holdWarnedFive && hf.FlowKgH is double flow && flow > 0 && hf.Minutes is >= 10 && fuelKg <= hf.MinimumKg + flow * 5 / 60)
        {
            _holdWarnedFive = true;
            Say($"About 5 minutes of holding fuel left. Leave the hold with no less than {FsaWeight.Text(hf.MinimumKg)} on board.");
        }
    }

    /// <summary>The largest fuel flow the plan has in cruise, kg an hour (a hold burns no more than that); 0 when
    /// the plan gives none.</summary>
    private static double PlanCruiseFlow(SimBriefPlan plan) =>
        plan.Navlog.Where(x => x.Stage == "CRZ" && x.FuelFlowKgH > 0).Select(x => x.FuelFlowKgH).DefaultIfEmpty(0).Max();

    /// <summary>A hold was found: the holding fuel message, with the weather at the destination and the alternates.</summary>
    private async Task HoldFoundAsync(SimConnectManager.FsaGuardData f, FsaBookedFlight b, string dest, double toGo)
    {
        _holdBusy = true;
        try
        {
            if (EnsureAcars() is not { } log) return;
            var now = DateTime.UtcNow;
            string destName = AcarsAirportName(dest);
            int held = (int)Math.Round(_hold.HeldSeconds / 60);
            double fuelKg = f.FuelLbs * 0.45359237;
            var plan = PlanInForce(b, dest);
            double? measured = _hold.BurnKgPerHour();
            double? flow = FsaHoldFuelSums.Flow(measured, plan != null ? PlanCruiseFlow(plan) : 0);
            FsaHoldFuel? sums = null;
            if (plan is { Summary: { } sum, Navlog.Count: >= 2 } && DestPosition(dest) is { } pos)
            {
                _acarsFuel ??= new FsaFuelCheck(plan.Navlog, pos.lat, pos.lon, sum.LandingKg, sum.AlternateKg, sum.ReserveKg);
                double planToDest = _acarsFuel.Usable ? Math.Max(0, _acarsFuel.PlannedAt(toGo).planKg - sum.LandingKg) : 0;
                sums = FsaHoldFuelSums.Work(fuelKg, planToDest, toGo, f.GroundSpeedKts, sum.AlternateKg, sum.ReserveKg, flow);
            }
            // the weather: the destination's and the plan's alternates', in one request
            var alternates = plan?.Alternates.Take(2).ToList() ?? new List<string>();
            var weather = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            try { weather = new Dictionary<string, string?>(await PublicMetar.GetManyAsync(alternates.Prepend(dest)), StringComparer.OrdinalIgnoreCase); }
            catch (Exception ex) { Log.Info("acars", $"hold weather: {ex.Message}"); }
            if (!ReferenceEquals(log, _acars) || !_hold.Holding) return;   // another flight, or the hold is already over

            List<string> lines;
            string? altName = alternates.Count > 0 ? AcarsAirportName(alternates[0]) : null;
            if (sums != null) lines = FsaHoldFuelSums.Lines(sums, destName, altName, held, toGo, now);
            else
                lines = FsaHoldFuelSums.NoPlanLines(destName, held, toGo, fuelKg, flow,
                    !Same(dest, b.Arr) ? "You are diverting, so the plan's fuel figures no longer apply"
                                       : "There is no SimBrief plan with fuel figures for this flight");
            string Wx(string icao) => weather.TryGetValue(icao, out var m) && FsaWeatherCheck.Assess(m) is { } v
                ? v.Summary + (v.Poor ? ". That is poor weather" : "") : "no weather report";
            lines.Add($"Weather now at {destName}: {Wx(dest)}.");
            foreach (var a in alternates)
            {
                string from = _airports()?.GetAirport(a) is { } ap
                    ? $", {FsaFuelCheck.Nm(f.Latitude, f.Longitude, ap.Latitude, ap.Longitude):0} nautical miles from you" : "";
                lines.Add($"Alternate {AcarsAirportName(a)}, {a}{from}: {Wx(a)}.");
            }
            if (alternates.Count > 0) lines.Add("For an airport's full weather, use Weather request under the ACARS list.");

            _holdFuel = sums;
            _holdTold = true;
            _holdWarnedFive = _holdWarnedMinimum = false;
            Log.Info("acars", sums == null ? "hold: no fuel sums (no plan in force)"
                : $"hold: on board {sums.FuelOnBoardKg:0} kg, to destination {sums.ToDestinationKg:0}, alternate {sums.AlternateKg:0}, reserve {sums.ReserveKg:0}, minimum {sums.MinimumKg:0}, spare {sums.SpareKg:0}, flow {sums.FlowKgH:0} (measured {measured:0}), minutes {sums.Minutes}");
            var msg = FsaAcars.Report("hold", "Holding fuel", lines, now);
            if (sums != null && FsaHoldFuelSums.Urgent(sums))
            {
                // acted on now: spoken in full, and kept
                _holdWarnedFive = true;
                if (sums.SpareKg <= 0) _holdWarnedMinimum = true;
                Acars(msg, null, repeat: true);
                Say(sums.SpareKg <= 0 ? FsaHoldFuelSums.Warning(sums, destName) : FsaHoldFuelSums.ShortWarning(sums, destName));
            }
            else
                Acars(msg, sums?.Minutes is int m ? $"holding fuel, about {m} minutes to spare" : sums != null ? "holding fuel" : "holding pattern detected", repeat: true);
        }
        catch (Exception ex) { Log.Warn("acars", $"hold: {ex.Message}"); }
        finally { _holdBusy = false; }
    }

    private void HoldLeft()
    {
        int minutes = (int)Math.Round(_hold.LastHoldSeconds / 60);
        Log.Info("acars", $"hold: left after about {minutes} minutes");
        bool told = _holdTold;
        _holdFuel = null;
        _holdTold = _holdWarnedFive = _holdWarnedMinimum = false;
        if (_acars is not { } log || minutes < 1) return;
        log.HoldMinutes += minutes;
        SaveAcars();
        // a quiet note in the list, only when the pilot was told about the hold
        if (told)
            Acars(FsaAcars.Report("hold-left", "Hold left", new[] { $"You left the hold after about {minutes} minute{(minutes == 1 ? "" : "s")}." +
                (log.HoldMinutes > minutes ? $" That makes about {log.HoldMinutes} minutes of holding on this flight." : "") }, DateTime.UtcNow), null, repeat: true);
    }

    /// <summary>Minutes spent in holding patterns this flight, for the reports and the debrief.</summary>
    public int AcarsHoldMinutes => _acars?.HoldMinutes ?? 0;

    // ---------------- SIGMETs ----------------

    /// <summary>The SIGMETs the route still to fly goes through; null when the service cannot be reached or the plan
    /// has no route.</summary>
    private async Task<List<FsaSigmetHit>?> SigmetHitsAsync(SimBriefPlan plan, bool beforeDeparture, double? toGo = null, double gs = 0)
    {
        if (plan.Navlog.Count < 2 || DestPosition(plan.Destination) is not { } pos) return null;
        var sigmets = await PublicMetar.GetSigmetsAsync();
        if (sigmets == null) return null;
        _lastSigmets = sigmets;
        var route = FsaSigmets.Route(plan.Navlog, pos.lat, pos.lon);
        if (route.Count == 0) return null;
        DateTime off = plan.Times?.OffUtc is { } o && o > DateTime.UtcNow.AddMinutes(-30) ? o : DateTime.UtcNow.AddMinutes(20);
        double speed = gs >= 150 ? gs : 420;
        double here = toGo ?? route[0].ToGoNm;
        Func<FsaRoutePoint, DateTime> timeAt = beforeDeparture
            ? p => off.AddMinutes(p.ElapsedMinutes)
            : p => DateTime.UtcNow.AddHours(Math.Max(0, here - p.ToGoNm) / speed);
        return FsaSigmets.Affecting(sigmets, route, here, timeAt);
    }

    /// <summary>Every 20 minutes in the air until the descent: a SIGMET newly affecting the route ahead is a warning.</summary>
    private async Task WatchSigmetsAsync(double toGo, double gs)
    {
        _acarsSigmetBusy = true;
        try
        {
            if (_acars is not { } log || _acarsPlan is not { } plan || Booked is not { } b || !Same(plan.Origin, b.Dep) || !Same(plan.Destination, b.Arr)) return;
            var hits = await SigmetHitsAsync(plan, beforeDeparture: false, toGo, gs);
            var fresh = hits?.Where(h => !log.SigmetKeys.Contains(h.Sigmet.Key)).ToList();
            if (fresh is not { Count: > 0 } || !ReferenceEquals(log, _acars)) return;
            log.SigmetKeys.AddRange(fresh.Select(h => h.Sigmet.Key));
            // a reissue of one already warned about (same hazard and area, the old one still in force) is kept quietly
            var reissued = fresh.Where(h => FsaSigmets.IsReissue(h.Sigmet, log.SigmetWarned)).ToList();
            if (reissued.Count > 0) Log.Info("acars", $"SIGMET reissue, not warned again: {string.Join(", ", reissued.Select(h => h.Sigmet.Key))}");
            log.SigmetWarned.AddRange(fresh.Select(h => FsaSigmets.Warned(h.Sigmet)));
            fresh = fresh.Except(reissued).ToList();
            if (fresh.Count == 0) { SaveAcars(); return; }
            var lines = FsaSigmets.Lines(fresh);
            foreach (var h in fresh)
            {
                if (AvoidLines(h.Sigmet) is not { Count: > 0 } avoid) continue;
                if (fresh.Count > 1) lines.Add($"For the one over {h.Sigmet.Region}, near {h.At.NearIdent}:");
                lines.AddRange(avoid);
                // close enough that this is the reminder as well
                if ((h.AtUtc - DateTime.UtcNow).TotalMinutes <= AheadMinutes + 10) { log.SigmetReminded.Add(h.Sigmet.Key); log.SigmetReminded.Add(FsaSigmets.Warned(h.Sigmet)); }
            }
            Acars(FsaAcars.Report("enroute-wx", "En-route weather warning", lines, DateTime.UtcNow), "en-route weather warning", repeat: true);
        }
        catch (Exception ex) { Log.Info("acars", $"SIGMET watch: {ex.Message}"); }
        finally { _acarsSigmetBusy = false; }
    }

    // ---------------- weather and the rest ----------------

    /// <summary>The destination's weather looked at again (80 nm): a new report since the arrival weather is an
    /// update, with what has improved first. Poor weather is spoken by the weather check itself and only kept here.</summary>
    private async Task<bool> AcarsWeatherUpdateAsync(string dest, string? metar, string? improved)
    {
        if (_acars is not { } log || string.IsNullOrWhiteSpace(metar) || !log.ArrivalSent || metar == log.ArrivalMetar) return false;
        log.ArrivalMetar = metar;
        string taf = await PublicMetar.GetTafAsync(dest) ?? "";
        return Acars(FsaAcars.Weather("arr-wx-update", "Arrival weather update", AcarsAirportName(dest), metar, taf, DateTime.UtcNow, null, improved),
            "arrival weather update", repeat: true);
    }

    /// <summary>A weather warning that has been spoken, kept as a message to read again (the spoken warning was its
    /// announcement).</summary>
    private void AcarsKeepWarning(string text) =>
        Acars(FsaAcars.Report("wx-warning", "Weather warning", SplitSentences(text), DateTime.UtcNow), null, repeat: true);

    /// <summary>An arrival stand event as a message; spoken when there is no flight log to put it in.</summary>
    private void AcarsStand(string title, string text)
    {
        if (!Guard.FlightActive || !Acars(FsaAcars.Report("stand", title, SplitSentences(text), DateTime.UtcNow), title.ToLowerInvariant().Replace(":", ""), repeat: true))
            SayAfterListsSettle(text);
    }

    /// <summary>Another pilot's report during a flight: a message rather than a long speech. False when no flight.</summary>
    private bool AcarsNews(string line, string? challenge = null) =>
        Guard.FlightActive && Acars(FsaAcars.Report("news", challenge != null ? "Airline news: challenge completed" : "Airline news", SplitSentences(line), DateTime.UtcNow),
            challenge != null ? $"company message. {challenge.TrimEnd('.')}" : "company message, airline news", repeat: true, routine: true);

    /// <summary>The fuel on board now, kilograms; null without a fresh frame.</summary>
    private double? AcarsFuelKg() =>
        LastFrame is { } f && (DateTime.UtcNow - _lastFrameUtc).TotalSeconds <= 10 && f.FuelLbs > 0 ? Math.Round(f.FuelLbs * 0.45359237) : null;

    /// <summary>Keeps the fuel on board at a milestone for the arrival report ("out", "off", "on").</summary>
    private void AcarsKeepFuel(string at)
    {
        if (EnsureAcars() is not { } log || AcarsFuelKg() is not double kg) return;
        switch (at) { case "out": log.FuelOutKg ??= kg; break; case "off": log.FuelOffKg ??= kg; break; case "on": log.FuelOnKg ??= kg; break; }
        SaveAcars();
    }

    /// <summary>The arrival report's fuel lines (trip and landing fuel against the plan, gate to gate).</summary>
    private List<string> AcarsArrivalFuel() =>
        FsaAcars.FuelReport(_acars?.FuelOutKg, _acars?.FuelOffKg, _acars?.FuelOnKg, AcarsFuelKg(), AcarsPlanSummary());

    /// <summary>The airborne report's fuel against the plan (take-off, taxi, the landing fuel it gives).</summary>
    private List<string> AcarsAirborneFuel() => FsaAcars.AirborneFuel(_acars?.FuelOutKg, _acars?.FuelOffKg, AcarsPlanSummary());

    /// <summary>The SimBrief plan's fuel summary when the plan is for the booked flight; null otherwise.</summary>
    private FsaOfpSummary? AcarsPlanSummary()
    {
        var b = Booked;
        return _acarsPlan != null && b != null && Same(_acarsPlan.Origin, b.Dep) && Same(_acarsPlan.Destination, b.Arr) ? _acarsPlan.Summary : null;
    }

    /// <summary>The fuel on board from the simulator, for the reports; empty without a fresh frame.</summary>
    private string AcarsFuelLine() =>
        LastFrame is { } f && (DateTime.UtcNow - _lastFrameUtc).TotalSeconds <= 10 && f.FuelLbs > 0
            ? $"Fuel on board: {FsaWeight.Text(Math.Round(f.FuelLbs * 0.45359237))}." : "";

    /// <summary>The pilot asks for an airport's weather (a weather request, as on a real ACARS): its latest report,
    /// forecast and ATIS as a message. The result says what happened, for the window to say.</summary>
    public async Task<string> RequestAcarsWeatherAsync(string icao)
    {
        icao = icao.Trim().ToUpperInvariant();
        if (icao.Length != 4 || !icao.All(char.IsLetterOrDigit)) return "Type the airport's four-letter ICAO code first, for example EKCH.";
        if (EnsureAcars() == null) return "ACARS works during a flight.";
        string? metar = await PublicMetar.GetAsync(icao);
        string? taf = await PublicMetar.GetTafAsync(icao);
        var atis = new List<FsaAtis>();
        if (SayIntentionsAtis.Read(icao) is { } si) atis.Add(si);
        else atis.AddRange((await VatsimAtis.ForAsync(icao)).Select(a => a.ToAtis()));
        string name = AcarsAirportName(icao);
        var m = FsaAcars.Weather("wx-req", $"Weather for {icao}", name, metar, taf, DateTime.UtcNow, atis);
        if (m == null) return $"No weather report or forecast for {icao}.";
        Acars(m, null, repeat: true);
        return $"Weather for {name} received. It is at the top of the ACARS list.";
    }

    /// <summary>The pilot's answer to the delay question: kept with the flight, shown in the debrief and the record.</summary>
    public void SendDelayReason(string messageId, string reason)
    {
        if (_acars?.Messages.FirstOrDefault(m => m.Id == messageId) is not { } m || m.Reply != null) return;
        m.Reply = reason;
        m.Lines.Add($"Your answer, sent {DateTime.UtcNow.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)} UTC: {reason}.");
        _acars.DelayReason = reason;
        SaveAcars();
        Log.Info("acars", $"delay reason: {reason}");
        WriteFlightDataComment();   // into the client's report comment, filed with the report
        // answered after the report was filed (the question came at End flight): the debrief's lines and the on-time
        // record were made without it, so it is added to both now
        if (!Guard.FlightActive && FiledOnTime.Count > 0 && !FiledOnTime.Any(x => x.StartsWith("Delay reason you gave", StringComparison.Ordinal)))
        {
            FiledOnTime = FiledOnTime.Append($"Delay reason you gave: {reason}.").ToList();
            try
            {
                var record = FsaOnTimeRecord.Load(RecordFile);
                if (record.Count > 0 && record[0].Reason == null && string.Equals(record[0].Dep, _acars.Dep, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(record[0].Arr, _acars.Arr, StringComparison.OrdinalIgnoreCase))
                {
                    record[0] = record[0] with { Reason = reason };
                    FsaOnTimeRecord.Save(RecordFile, record);
                }
            }
            catch (Exception ex) { Log.Info("ontime", $"delay reason into the record: {ex.Message}"); }
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private (string? id, DateTime at) _acarsReadCursor;

    /// <summary>
    /// The ACARS hotkey (Ctrl+Alt+Shift+R by default), from any program: the oldest message not yet read, in full, and
    /// how many more are new; with none new, the newest, and each press within <see cref="FsaAcars.ReadStepSeconds"/>
    /// seconds the one before it. What is read is marked read.
    /// </summary>
    public string ReadAcarsAloud(DateTime nowUtc)
    {
        var msgs = AcarsMessages;
        bool stepping = _acarsReadCursor.id != null && (nowUtc - _acarsReadCursor.at).TotalSeconds <= FsaAcars.ReadStepSeconds;
        var (m, said) = FsaAcars.ReadNext(msgs, stepping ? _acarsReadCursor.id : null, _acars == null);
        _acarsReadCursor = (m?.Id, nowUtc);
        if (m is { Read: false })
        {
            m.Read = true;
            SaveAcars();
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        return said;
    }

    /// <summary>Deletes a message from the list (the Delete key). It stays in the log, hidden, so nothing already sent is
    /// sent again.</summary>
    public void DeleteAcars(string messageId)
    {
        if (_acars?.Messages.FirstOrDefault(m => m.Id == messageId) is not { Hidden: false } m) return;
        m.Hidden = true;
        m.Read = true;
        SaveAcars();
        Log.Info("acars", $"deleted: {m.Kind} {m.Title}");
    }

    /// <summary>Marks a message read (the pilot opened it).</summary>
    public void MarkAcarsRead(string messageId)
    {
        if (_acars?.Messages.FirstOrDefault(m => m.Id == messageId) is { Read: false } m) { m.Read = true; SaveAcars(); }
    }

    private FsaAcarsLog? LoadAcars()
    {
        try { return File.Exists(AcarsFile) ? JsonSerializer.Deserialize<FsaAcarsLog>(File.ReadAllText(AcarsFile)) : null; }
        catch (Exception ex) { Log.Info("acars", $"acars.json: {ex.Message}"); return null; }
    }

    private void SaveAcars()
    {
        try
        {
            if (_acars == null) { if (File.Exists(AcarsFile)) File.Delete(AcarsFile); return; }
            // a temporary file moved over the old one: a crash mid-write can never leave half a log (which would
            // start a fresh one and announce everything again)
            AtomicFile.Write(AcarsFile, JsonSerializer.Serialize(_acars));
        }
        catch (Exception ex) { Log.Info("acars", $"acars.json: {ex.Message}"); }
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
