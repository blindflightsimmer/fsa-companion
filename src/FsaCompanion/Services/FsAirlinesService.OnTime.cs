using System.Text.Json;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>
/// On time (<see cref="FsaOnTime"/>): the booked flight against the pilot's SimBrief plan. Started when the flight
/// starts, its plan read from SimBrief (again every few minutes until airborne, so a plan made after Fly! counts),
/// its milestones taken from the client's phases, its clock stepped every tick, kept in ontime.json so a restart
/// mid-flight carries on, and handed to the debrief when the report is uploaded.
/// </summary>
public sealed partial class FsAirlinesService
{
    private FsaOnTime? _onTime;
    private DateTime _onTimePlanTried = DateTime.MinValue, _onTimeChecked = DateTime.MinValue, _onTimeSaved = DateTime.MinValue;
    /// <summary>When (real time) the last schedule report or update went out: the spacing counts from it.</summary>
    private DateTime? _scheduleSpokenReal;
    private readonly FsaAveragedSpeed _cruiseSpeeds = new();
    private bool _onTimePlanFetching;
    /// <summary>The times in use are the saved plan's (<see cref="SimBriefKeptPlan"/>): a newer plan for the flight,
    /// made before take-off, still replaces them.</summary>
    private bool _onTimePlanKept;
    private static string OnTimeFile => Path.Combine(AppPaths.DataFolder, "ontime.json");

    /// <summary>The flight under way against its plan, or null (no booking, or no plan for these airports).</summary>
    public FsaOnTime? OnTime => _onTime?.Plan != null ? _onTime : null;

    /// <summary>The last filed flight's "On time" lines, for the debrief (empty when it had no plan).</summary>
    public IReadOnlyList<string> FiledOnTime { get; private set; } = Array.Empty<string>();
    /// <summary>How late the filed flight was on blocks against its plan (negative early); null without a plan.</summary>
    public int? FiledLateMinutes { get; private set; }

    private static string FlightKey(FsaBookedFlight b) => b.IsCharter ? "charter" : b.Number;

    /// <summary>A new flight (Fly!): a fresh record, never the last flight's.</summary>
    private void StartOnTime()
    {
        _cruise.Reset();
        _onTime = Booked is { } b ? FsaOnTime.For(FlightKey(b), b.Dep, b.Arr) : null;
        _onTime?.Clock.Step(DateTime.UtcNow, SimSeconds(), LastFrame?.SimRate ?? 1);
        _onTimePlanTried = DateTime.MinValue;
        _onTimePlanKept = false;
        if (_onTime != null) SaveOnTime(force: true);
        else try { File.Delete(OnTimeFile); } catch (Exception ex) { Log.Info("ontime", ex.Message); }   // never an earlier attempt's
    }

    /// <summary>The record for the booked flight: kept, read back from ontime.json after a restart, or new.</summary>
    private FsaOnTime? EnsureOnTime()
    {
        if (!Guard.FlightActive || Booked is not { } b) return _onTime;
        if (_onTime != null && _onTime.IsFor(FlightKey(b), b.Dep, b.Arr)) return _onTime;
        _onTime = LoadOnTime() is { } kept && kept.IsFor(FlightKey(b), b.Dep, b.Arr) && kept.In == null
            ? kept : FsaOnTime.For(FlightKey(b), b.Dep, b.Arr);
        _onTimePlanTried = DateTime.MinValue;
        _onTimePlanKept = false;
        return _onTime;
    }

    /// <summary>The flight's own clock now (see <see cref="FsaFlightClock"/>).</summary>
    private DateTime OnTimeNow() => _onTime?.Clock.Step(DateTime.UtcNow, SimSeconds(), LastFrame?.SimRate ?? 1, SimFrozenInAir) ?? DateTime.UtcNow;

    private double? SimSeconds() =>
        LastFrame is { SimAbsoluteSeconds: > 0 } f && (DateTime.UtcNow - _lastFrameUtc).TotalSeconds <= 10 ? f.SimAbsoluteSeconds : null;

    /// <summary>When, by the flight's clock, the aircraft last stopped with the parking brake set after landing; null while moving.</summary>
    private DateTime? _onTimeParkedSince;

    /// <summary>The client said "On blocks" with an engine still running: the client says it at ANY stop with the
    /// parking brake set after landing, a hold on the taxiway included, so the arrival report waits until the aircraft
    /// is parked with every engine shut down (or the report goes up).</summary>
    private bool _onBlocksWaiting;

    /// <summary>Any engine burning fuel, on a frame under 10 s old; false when nothing is known.</summary>
    private bool EnginesRunningNow => LastFrame is { } f && (DateTime.UtcNow - _lastFrameUtc).TotalSeconds <= 10
        && FsaOnBlocks.AnyEngineRunning(f.Eng1Combustion, f.Eng2Combustion, f.Eng3Combustion, f.Eng4Combustion);

    /// <summary>A client phase, after the phase itself was handled.</summary>
    private void OnTimePhase(string phase, bool force = false)
    {
        if (EnsureOnTime() is not { } t) return;
        var now = OnTimeNow();
        // each milestone is an ACARS report (OOOI: out, off, on, in) with the fuel on board, as an airline's are, and
        // each is announced; the airborne and landing ones arrive during the take-off and landing, so their
        // announcement waits until those are over (see AcarsNotify)
        switch (phase)
        {
            case "Taxi" when t.Off == null && t.Out == null:
                string? outSaid = t.OffBlocks(now);
                AcarsKeepFuel("out");
                Acars(FsaAcars.Report("out", "Off blocks report", Oooi(t, "Off blocks", t.Out, outSaid).Append(AcarsFuelLine()), DateTime.UtcNow), "off blocks report");
                break;
            case "Take-off" when t.Off == null:
                t.Airborne(now);
                AcarsKeepFuel("off");
                // filed now, announced from 10,000 feet (see StepAcars)
                if (Acars(FsaAcars.Report("off", "Airborne report", Oooi(t, "Airborne", t.Off, null).Append(AcarsFuelLine()).Concat(AcarsAirborneFuel()), DateTime.UtcNow), null))
                    _acarsAirborneUnsaid = DateTime.UtcNow;
                break;
            // the client's On Block is End flight itself: on blocks is when the aircraft stopped with the brake set
            case "On blocks" when t.In == null && !force && EnginesRunningNow:
                if (!_onBlocksWaiting) Log.Info("ontime", "on blocks: the client says On blocks with an engine running; waiting for the engines to be shut down");
                _onBlocksWaiting = true;
                break;
            case "On blocks" when t.In == null:
                _onBlocksWaiting = false;
                string? inSaid = t.OnBlocks(now, _onTimeParkedSince);
                int? lateIn = t.Plan is { } p && t.In is { } inn ? (int)Math.Round((inn - p.InUtc).TotalMinutes, MidpointRounding.AwayFromZero) : null;
                bool askIn = FsaOnTime.AsksForReason(lateIn) && !t.PlanLooksStale && _acars is { DelayAsked: false };
                Acars(FsaAcars.Report("in", "Arrival report", Oooi(t, "On blocks", t.In, inSaid).Append(AcarsFuelLine()).Concat(AcarsArrivalFuel()), DateTime.UtcNow), askIn ? null : "arrival report");
                if (askIn && _acars != null)
                {
                    _acars.DelayAsked = true;
                    _acars.DelayLateMinutes = lateIn;
                    // asked at End flight: the report is going up, so the answer cannot reach its comment any more
                    Acars(FsaAcars.DelayRequest(lateIn!.Value, DateTime.UtcNow, intoComment: false), "arrival report. The company asks the reason for the delay");
                }
                break;
        }
        if (phase is "Taxi" or "Take-off" or "On blocks") SaveOnTime(force: true);
    }

    /// <summary>The report is filed and the client never gave its On Block phase after a landing: the on-blocks
    /// milestone is made now, timed from when the aircraft stopped with the parking brake set (when that was seen).</summary>
    private void OnTimeBlocksFallback()
    {
        if (_onTime is not { On: not null, In: null }) return;
        Log.Info("ontime", $"on blocks: the client gave no On Block phase; taken from the report being filed (parked since {_onTimeParkedSince?.ToString("HH:mm:ss") ?? "not seen"})");
        OnTimePhase("On blocks", force: true);
    }

    /// <summary>The app's own cruise check (<see cref="FsaCruiseDetector"/>) found cruise: the schedule report, and the
    /// delay question when running 15 minutes or more late. Not the client's "Cruise", which an early level-off sets.</summary>
    private void OnCruiseReached()
    {
        if (EnsureOnTime() is not { } t) return;
        var now = OnTimeNow();
        var (dist, gs) = OnTimeDistanceAndSpeed(t);
        Log.Info("ontime", $"cruise reached at {LastFrame?.PressureAltitudeFt:0} ft (planned {PlannedCruiseFt()?.ToString() ?? "unknown"})");
        // the schedule report, the first fuel check and (running late) the delay question arrive together: one
        // announcement for all of them
        var said = new List<string>();
        bool asked = false;
        var sooner = LateAdviceLines();
        if (t.CruiseSummary(now, dist, gs) is { } summary
            && Acars(FsaAcars.Report("schedule", "Schedule report", SplitSentences(summary).Concat(sooner), DateTime.UtcNow), null))
        {
            said.Add(sooner.Count > 0 ? "schedule report with time-saving advice" : "schedule report");
            _scheduleSpokenReal = DateTime.UtcNow;
            int? late = t.LateMinutes(now, dist, gs);
            if (FsaOnTime.AsksForReason(late) && !t.PlanLooksStale && _acars is { DelayAsked: false } log)
            {
                log.DelayAsked = true;
                log.DelayLateMinutes = late;
                asked = Acars(FsaAcars.DelayRequest(late!.Value, DateTime.UtcNow), null);
            }
        }
        if (FuelCheckNow("fuel-cruise", "on reaching cruise") is { } fuel && Acars(fuel.message, null))
        {
            if (fuel.warning != null) Say(fuel.warning);   // acted on now: spoken in full
            else said.Add("fuel check");
        }
        if (said.Count > 0)
            AcarsNotify($"{FsaCompetition.Names(said)} received" + (asked ? ". The company asks the reason for the delay" : ""));
        SaveOnTime(force: true);
    }

    /// <summary>An OOOI report's lines: the time; with a plan, the milestone against it ("Off blocks 16:52, planned
    /// 16:40: 12 minutes late." and the taxi, flight or block time) and the verdict's further sentences.</summary>
    private static List<string> Oooi(FsaOnTime t, string what, DateTime? at, string? said)
    {
        var l = new List<string>();
        // with a plan the report's own line says the time, the plan's and the taxi, flight or block time
        var mine = t.Plan == null ? new List<string>() : t.Report().Where(x => x.StartsWith(what + " ", StringComparison.Ordinal)).ToList();
        // "UTC" with the report's own time, not a filler line of its own
        if (mine.Count > 0) l.AddRange(mine.Select(UtcAfterFirstTime));
        else if (at is { } a) l.Add($"{what} at {a.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)} UTC.");
        if (t.Plan == null)
        {
            // said once, in the first report: with no plan there is nothing to compare with, and four reports a
            // flight saying so told the pilot nothing new (a plan for another date is worth hearing once: it can be fixed)
            if (what == "Off blocks" && t.WrongDatePlanOut != null)
                l.Add("Your SimBrief plan was for another date, so there is nothing to compare with.");
            return l;
        }
        // the verdict's sentences after its first ("On blocks 4 minutes late."), which the lines above already say
        if (said != null) l.AddRange(SplitSentences(said).Skip(1));
        return l;
    }

    /// <summary>"Off blocks 16:52, planned 16:40: …" becomes "Off blocks 16:52 UTC, planned 16:40: …".</summary>
    internal static string UtcAfterFirstTime(string line) =>
        new System.Text.RegularExpressions.Regex(@"\b(\d{1,2}:\d{2})\b(?! UTC)").Replace(line, "$1 UTC", 1);

    private static List<string> SplitSentences(string s) =>
        System.Text.RegularExpressions.Regex.Split(s.Trim(), @"(?<=[.!?])\s+").Where(x => x.Length > 0).ToList();

    private void OnTimeTouchdown()
    {
        if (EnsureOnTime() is not { } t) return;
        bool first = t.On == null;
        t.Landed(OnTimeNow());
        if (first) AcarsKeepFuel("on");
        SaveOnTime(force: true);
        if (!first) return;
        // the landing report: the time against the plan, FS Airlines' touchdown rate and what it recorded so far
        var l = Oooi(t, "Landed", t.On, null);
        if (_touchdownFpm is int fpm) l.Add($"Touchdown: {Math.Abs(fpm)} feet per minute, as FS Airlines recorded it" + (Math.Abs(fpm) > 600 ? ", a hard landing." : "."));
        string? gates = FlightDebrief.GatesLine(Recorder.Samples);
        if (gates != null) l.Add(gates + " The debrief has the whole approach and landing.");
        if (AcarsHoldMinutes >= 1) l.Add($"Holding: about {AcarsHoldMinutes} minute{(AcarsHoldMinutes == 1 ? "" : "s")} in holding patterns on this flight.");
        l.Add(_logPenalties.Count == 0 ? "Penalties so far: none." : "Penalties so far: " + string.Join(", ", _logPenalties) + ".");
        l.Add(AcarsFuelLine());
        var report = FsaAcars.Report("on", "Landing report", l, DateTime.UtcNow);
        // landed late and not yet asked why: asked now, while the client's report comment can still take the answer
        // (at on blocks, which is End flight itself, the report is filed before the pilot can answer)
        int? lateOn = t.Plan is { } p && t.On is { } on ? (int)Math.Round((on - p.OnUtc).TotalMinutes, MidpointRounding.AwayFromZero) : null;
        bool askOn = FsaOnTime.AsksForReason(lateOn) && !t.PlanLooksStale && _acars is { DelayAsked: false };
        Acars(report, askOn ? null : "landing report");
        if (askOn && _acars != null)
        {
            _acars.DelayAsked = true;
            _acars.DelayLateMinutes = lateOn;
            Acars(FsaAcars.DelayRequest(lateOn!.Value, DateTime.UtcNow), "landing report. The company asks the reason for the delay");
        }
        // the client can log the touchdown a moment before the sim's first frame on the ground is recorded: the
        // approach line is added to the report once that frame is in
        if (gates == null && report != null) _ = AddGatesLineAsync(report);
    }

    private async Task AddGatesLineAsync(FsaAcarsMessage report)
    {
        await Task.Delay(4000);
        if (FlightDebrief.GatesLine(Recorder.Samples) is not { } gates || _acars?.Messages.Contains(report) != true) return;
        int at = report.Lines.FindIndex(x => x.StartsWith("Penalties so far", StringComparison.Ordinal));
        report.Lines.Insert(at >= 0 ? at : report.Lines.Count, gates + " The debrief has the whole approach and landing.");
        SaveAcars();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Every tick while a flight is under way: the clock, the plan when still missing, the en-route check.</summary>
    private void StepOnTime()
    {
        if (!Guard.FlightActive || EnsureOnTime() is not { } t) return;
        var now = OnTimeNow();
        // the plan: at once, then every 3 minutes until airborne
        if ((t.Plan == null || _onTimePlanKept) && t.Off == null && !_onTimePlanFetching && S.SimBriefUsername.Trim().Length > 0
            && (DateTime.UtcNow - _onTimePlanTried).TotalMinutes >= 3)
            _ = AttachOnTimePlanAsync(t);
        // after landing: when the aircraft stops with the parking brake set (moving again forgets it)
        if (t.On != null && t.In == null)
        {
            bool parked = LastFrame is { } f && (DateTime.UtcNow - _lastFrameUtc).TotalSeconds <= 10
                          && f.OnGround > 0.5 && f.ParkingBrake > 0.5 && f.GroundSpeedKts < 1;
            _onTimeParkedSince = parked ? _onTimeParkedSince ?? now : null;
            if (_onBlocksWaiting && parked && !EnginesRunningNow)
            {
                Log.Info("ontime", "on blocks: parked with the engines shut down");
                OnTimePhase("On blocks", force: true);
            }
        }
        else _onTimeParkedSince = null;
        // the en-route word only in cruise, once the cruise summary has set its starting point; on an averaged ground
        // speed, and no closer together than the pilot's setting (real minutes; 0 is off)
        // paused: the frozen ground speed must not enter the average, and the check waits for the aircraft to move
        if (!_cruise.InCruise || SimFrozenInAir) _cruiseSpeeds.Clear();
        if ((DateTime.UtcNow - _onTimeChecked).TotalSeconds >= 60 && _cruise.InCruise && !SimFrozenInAir && t.CruiseSummarySaid && S.ScheduleUpdateMinutes > 0)
        {
            _onTimeChecked = DateTime.UtcNow;
            var (dist, gs) = OnTimeDistanceAndSpeed(t);
            double? avg = _cruiseSpeeds.Add(DateTime.UtcNow, gs);
            bool may = FsaScheduleSpacing.MayAnnounce(_scheduleSpokenReal, DateTime.UtcNow, S.ScheduleUpdateMinutes);
            if (avg != null && t.Progress(now, dist, avg, may) is { } update)
            {
                var sooner = t.SpokenBand > 0 ? LateAdviceLines() : new List<string>();
                if (Acars(FsaAcars.Report("schedule-update", "Schedule update", SplitSentences(update).Concat(sooner), DateTime.UtcNow),
                        sooner.Count > 0 ? "schedule update with time-saving advice" : "schedule update", repeat: true, routine: true))
                    _scheduleSpokenReal = DateTime.UtcNow;
            }
        }
        SaveOnTime(force: false);
    }

    private async Task AttachOnTimePlanAsync(FsaOnTime t)
    {
        _onTimePlanFetching = true;
        _onTimePlanTried = DateTime.UtcNow;
        try
        {
            var read = await SimBriefKeptPlan.Shared.ReadAsync(S.SimBriefUsername, Booked);
            if (read.Plan is not { } plan) { Log.Info("ontime", $"no SimBrief plan: {read.Error}"); return; }
            if (!ReferenceEquals(t, _onTime) || t.Off != null && t.Plan != null) return;
            if (t.Plan != null && (!_onTimePlanKept || read.FromKept)) return;   // nothing newer than what is in use
            if (t.AttachPlan(plan.Times, plan.Origin, plan.Destination, t.Clock.Now ?? DateTime.UtcNow))
            {
                _onTimePlanKept = read.FromKept;
                Log.Info("ontime", $"{t.Flight} {t.Dep}-{t.Arr}: {(read.FromKept ? "saved " : "")}plan off blocks {t.Plan!.OutUtc:HH:mm}, on blocks {t.Plan.InUtc:HH:mm} UTC");
                SaveOnTime(force: true);
                StateChanged?.Invoke(this, EventArgs.Empty);
            }
            else if (t.WrongDatePlanOut is { } wrong)
            {
                Log.Info("ontime", $"{t.Flight} {t.Dep}-{t.Arr}: the SimBrief plan's off blocks {wrong:yyyy-MM-dd HH:mm} UTC is too far from the flight to time it");
                SaveOnTime(force: true);
                StateChanged?.Invoke(this, EventArgs.Empty);
            }
            else Log.Info("ontime", $"the latest SimBrief plan ({plan.Origin}-{plan.Destination}) is not for {t.Dep}-{t.Arr}");
        }
        catch (Exception ex) { Log.Warn("ontime", ex.Message); }
        finally { _onTimePlanFetching = false; }
    }

    /// <summary>Distance to the planned destination and the ground speed, from a fresh frame; none on a diversion.</summary>
    private (double? dist, double? gs) OnTimeDistanceAndSpeed(FsaOnTime t)
    {
        if (LastFrame is not { } f || (DateTime.UtcNow - _lastFrameUtc).TotalSeconds > 10 || (f.Latitude == 0 && f.Longitude == 0)) return (null, null);
        if (Booked is { } b && !string.Equals(CurrentDestination(b), t.Arr, StringComparison.OrdinalIgnoreCase)) return (null, null);
        if (DestPosition(t.Arr) is not { } apt) return (null, null);   // cached: this runs on every poll in the air
        double dist = FsaPenaltyGuard.DistanceNm(f.Latitude, f.Longitude, apt.lat, apt.lon);
        t.MinutesToGo = PlanMinutesToGo(t, f.Latitude, f.Longitude, dist);
        return (dist, SimFrozenInAir ? null : f.GroundSpeedKts);   // paused: no speed to time the rest by
    }

    /// <summary>The plan's minutes still to fly from here (<see cref="FsaEta"/>), or null without a plan for this
    /// flight, its times, or the departure's position; the read-outs then fall back to distance at ground speed.</summary>
    private double? PlanMinutesToGo(FsaOnTime t, double lat, double lon, double distToDestNm)
    {
        if (t.Plan is not { } times || t.Off is not { } off) return null;
        if (_acarsPlan is not { } plan || !Same(plan.Origin, t.Dep) || !Same(plan.Destination, t.Arr)) return null;
        if (_airports()?.GetAirport(t.Dep) is not { } dep || DestPosition(t.Arr) is not { } arr) return null;
        double straight = FsaPenaltyGuard.DistanceNm(dep.Latitude, dep.Longitude, arr.lat, arr.lon);
        double? airborne = ((t.Clock.Now ?? DateTime.UtcNow) - off).TotalMinutes;
        return FsaEta.MinutesToGo(plan.Navlog, lat, lon, distToDestNm, straight, plan.DistanceNm, (times.OnUtc - times.OffUtc).TotalMinutes, airborne);
    }

    /// <summary>The In flight list's schedule line, or null.</summary>
    public string? OnTimeLine()
    {
        if (OnTime is not { } t) return null;
        var (dist, gs) = OnTimeDistanceAndSpeed(t);
        return t.StatusLine(t.Clock.Now ?? DateTime.UtcNow, dist, gs);
    }

    /// <summary>A few words on how the flight under way keeps to its plan ("12 minutes behind schedule"), or null.</summary>
    public string? OnTimeBrief()
    {
        if (OnTime is not { } t) return null;
        var (dist, gs) = OnTimeDistanceAndSpeed(t);
        return t.Brief(t.Clock.Now ?? DateTime.UtcNow, dist, gs);
    }

    /// <summary>
    /// The Live flights tab's Timings list: the flight under way against its plan, or why there is none, or after the
    /// report the last flight's times until the next flight starts.
    /// </summary>
    public List<string> TimingsLines()
    {
        if (OnTime is { } t)
        {
            var (dist, gs) = OnTimeDistanceAndSpeed(t);
            return t.TimingLines(t.Clock.Now ?? DateTime.UtcNow, dist, gs);
        }
        if (_onTime != null)
            return new List<string>
            {
                S.SimBriefUsername.Trim().Length == 0
                    ? "No timings: enter your SimBrief username on the FS Airlines tab of Settings."
                    : _onTime.Off == null && _onTime.WrongDatePlanOut is { } wrong
                        ? FsaOnTime.WrongDateLine(wrong, _onTime.Clock.Now ?? DateTime.UtcNow) + " FSA Companion looks again every 3 minutes until take-off."
                    : _onTime.Off == null
                        ? $"No SimBrief plan for {_onTime.Dep} to {_onTime.Arr} yet. FSA Companion looks again every 3 minutes until take-off."
                        : _onTime.WrongDatePlanOut != null
                            ? $"No timings for this flight: the SimBrief plan for {_onTime.Dep} to {_onTime.Arr} was for another date."
                            : $"No timings for this flight: there was no SimBrief plan for {_onTime.Dep} to {_onTime.Arr} before take-off.",
            };
        if (FiledOnTime.Count > 0) return new[] { "Your last flight:" }.Concat(FiledOnTime).ToList();
        return new List<string> { "No flight under way. Your timings appear here once you press Fly! with a SimBrief plan for the booked flight." };
    }

    private static string RecordFile => Path.Combine(AppPaths.DataFolder, "ontime-record.json");
    private static string FlightTimesFile => Path.Combine(AppPaths.DataFolder, "flight-times.json");

    /// <summary>The pilot's own on-time record, newest first (FsaOnTimeRecord; kept on this computer).</summary>
    public List<FsaOnTimeEntry> OnTimeRecord() => FsaOnTimeRecord.Load(RecordFile);

    /// <summary>The report is uploaded: the debrief gets the lines, the arrival joins the record, and the flight's
    /// own record is done with.</summary>
    private void FileOnTime()
    {
        LastReportFiledUtc = DateTime.UtcNow;
        FiledOnTime = _onTime?.Report() ?? new List<string>();
        FiledLateMinutes = _onTime is { In: not null } ot ? ot.LateMinutes(DateTime.UtcNow, null, null) : null;
        if (_acars?.DelayReason is { } reason && FiledOnTime.Count > 0) FiledOnTime = FiledOnTime.Append($"Delay reason you gave: {reason}.").ToList();
        if (_onTime is { Plan: { } plan, In: { } inn } t)
        {
            int late = (int)Math.Round((inn - plan.InUtc).TotalMinutes, MidpointRounding.AwayFromZero);
            var record = FsaOnTimeRecord.Add(FsaOnTimeRecord.Load(RecordFile), new FsaOnTimeEntry(DateTime.UtcNow, t.Flight, t.Dep, t.Arr, late) { Reason = _acars?.DelayReason });
            FsaOnTimeRecord.Save(RecordFile, record);
            if (FsaOnTimeRecord.AfterFlight(record) is { } said) FiledOnTime = FiledOnTime.Append(said).ToList();
        }
        // the block time by the flight's own clock, which a paused or jumping simulator clock does not stretch: shown
        // in place of FS Airlines' hours for this flight (FsaFlightTimes), with or without a SimBrief plan
        if (_onTime is { Out: { } bOut, In: { } bIn } bt && bIn > bOut)
        {
            int block = (int)Math.Round((bIn - bOut).TotalMinutes, MidpointRounding.AwayFromZero);
            FsaFlightTimes.Save(FlightTimesFile, FsaFlightTimes.Add(FsaFlightTimes.Load(FlightTimesFile),
                new FsaFlightTimeEntry(DateTime.UtcNow, bt.Flight, bt.Dep, bt.Arr, block)));
            Log.Info("ontime", $"block time {block} min by the flight clock recorded for {bt.Flight} {bt.Dep}-{bt.Arr}");
        }
        _onTime = null;
        try { File.Delete(OnTimeFile); } catch (Exception ex) { Log.Info("ontime", ex.Message); }
    }

    private FsaOnTime? LoadOnTime()
    {
        try { return File.Exists(OnTimeFile) ? JsonSerializer.Deserialize<FsaOnTime>(File.ReadAllText(OnTimeFile)) : null; }
        catch (Exception ex) { Log.Info("ontime", $"ontime.json: {ex.Message}"); return null; }
    }

    private void SaveOnTime(bool force)
    {
        if (_onTime == null || (!force && (DateTime.UtcNow - _onTimeSaved).TotalSeconds < 60)) return;
        _onTimeSaved = DateTime.UtcNow;
        try { AtomicFile.Write(OnTimeFile, JsonSerializer.Serialize(_onTime)); }
        catch (Exception ex) { Log.Info("ontime", $"ontime.json: {ex.Message}"); }
    }

    /// <summary>The flight ended without a report (aborted, or the client went back to its start): its times go.</summary>
    private void ClearOnTime()
    {
        _onTime = null;
        _onTimeParkedSince = null;
        _onBlocksWaiting = false;
        try { if (File.Exists(OnTimeFile)) File.Delete(OnTimeFile); } catch (Exception ex) { Log.Info("ontime", ex.Message); }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}
