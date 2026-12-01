using System.Text.Json;
using FsaCompanion.Infrastructure;
using FsaCompanion.Sim;

namespace FsaCompanion.Services;

/// <summary>
/// ACARS (<see cref="FsaAcars"/>): the flight's company messages, kept in acars.json for the whole flight (a restart
/// carries on, and messages read back are never announced again) and until the next flight starts.
/// <para>
/// What is spoken and what is a message: anything that needs acting on now is spoken in full (poor weather at the
/// destination, a hard landing, a penalty, the airline's policy). Anything worth knowing that is easy to miss is a
/// message: the chime (Sounds\acars.wav) and its type ("ACARS: arrival stand allocation."), queued behind whatever
/// is being said; the pilot reads it in the In flight view's ACARS list. A batch (the departure package, the
/// arrival package) chimes and is announced once, and the chime never sounds twice within 5 seconds.
/// </para>
/// </summary>
public sealed partial class FsAirlinesService
{
    private FsaAcarsLog? _acars;
    private SimBriefPlan? _acarsPlan;
    private bool _acarsArrivalBusy, _acarsPlanFetching;
    private DateTime _acarsPlanTriedUtc = DateTime.MinValue;
    private readonly FsaCruiseDetector _cruise = new();
    private (string icao, double lat, double lon)? _acarsDestPos;
    private static string AcarsFile => Path.Combine(AppPaths.DataFolder, "acars.json");

    /// <summary>The flight's ACARS messages, newest first (empty without a flight).</summary>
    public IReadOnlyList<FsaAcarsMessage> AcarsMessages => _acars?.Messages ?? new List<FsaAcarsMessage>();

    /// <summary>The delay reason the pilot gave this flight, or null.</summary>
    public string? AcarsDelayReason => _acars?.DelayReason;

    /// <summary>A new flight (Fly!): a fresh log, then the departure package.</summary>
    private void StartAcars()
    {
        _acars = Booked is { } b ? FsaAcarsLog.For(FlightKey(b), b.Dep, b.Arr) : null;
        _acarsPlan = null;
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
        if (_acars.Messages.All(m => m.Kind != "loadsheet") && _onTime?.Off == null) _ = UplinkDepartureAsync(_acars);
        return _acars;
    }

    /// <summary>Adds a message (once per kind unless <paramref name="repeat"/>) and saves; with
    /// <paramref name="announce"/>, the chime and "ACARS: {announce}." True when added.</summary>
    private bool Acars(FsaAcarsMessage? m, string? announce, bool repeat = false)
    {
        if (m == null || EnsureAcars() is not { } log) return false;
        if (!log.Add(m, once: !repeat)) return false;
        SaveAcars();
        Log.Info("acars", $"{m.Title} ({m.Lines.Count} lines)");
        if (announce != null) AcarsNotify(announce);
        StateChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>The chime and the spoken type, each as the settings say.</summary>
    private void AcarsNotify(string what)
    {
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
        if (_acarsPlan == null && S.SimBriefUsername.Trim().Length > 0) _acarsPlan = (await SimBriefPlans.FetchAsync(S.SimBriefUsername)).plan;
        return _acarsPlan != null && Same(_acarsPlan.Origin, dep) && Same(_acarsPlan.Destination, arr) ? _acarsPlan : null;
    }

    /// <summary>The departure package, once per flight: the final load sheet, the takeoff data, the departure weather
    /// with the ATIS, the flight plan and the departure NOTAMs.</summary>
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
            var atis = await VatsimAtis.ForAsync(b.Dep);
            if (!ReferenceEquals(log, _acars) || log.Messages.Any(m => m.Kind == "loadsheet")) return;   // another flight, or already sent
            var now = DateTime.UtcNow;
            string aircraft = b.Aircraft is { } ac ? $"{TypeName(ac)}, {ac.Registration}" : "";
            AcarsBatch(new()
            {
                (FsaAcars.LoadSheet(briefing, plan, b, aircraft, AcarsAirportName, now), "final load sheet"),
                (FsaAcars.TakeoffData(plan?.Tlr, metar, AcarsAirportName, now), "takeoff data"),
                (FsaAcars.Weather("dep-wx", "Departure weather", AcarsAirportName(b.Dep), metar, taf, now, atis.Where(a => a.Kind != "arrival").ToList()), "departure weather"),
                (FsaAcars.FlightPlan(plan?.Summary, b.Dep, b.Arr, AcarsAirportName, now), "flight plan"),
                (plan == null ? null : FsaAcars.Notams("dep-notam", "Departure NOTAMs", plan.Notams,
                    new[] { (b.Dep, AcarsAirportName(b.Dep), (string?)plan.Summary?.DepRunway, NotamUse.Departure) }, now, now.AddHours(1), now), "departure NOTAMs"),
            });
        }
        catch (Exception ex) { Log.Warn("acars", $"departure package: {ex.Message}"); }
    }

    /// <summary>Where the arrival package and the arrival stand come: before the top of descent. 200 nm out, or the
    /// plan's top of descent plus 30 nm when that is further; at once when the client already shows the descent.</summary>
    public double AcarsArrivalPointNm()
    {
        // the app's own judgement, not the client's phases (which flip between Climb, Cruise and Descent when level)
        if (_cruise.Descending) return double.MaxValue;
        // never in the climb-out: a flight under 200 nm is inside the arrival point the moment it lifts off, and the
        // take-off and early climb are the busiest minutes of the flight. From 10,000 feet, or once in cruise
        if (!_cruise.CruiseReached && LastFrame is { } f && f.PressureAltitudeFt < 10_000) return -1;
        return Math.Max(StandAdvisor.ArrivalPickNm, (_acarsPlan?.TodToGoNm ?? 0) + 30);
    }

    /// <summary>The SimBrief plan's initial cruise altitude for this flight, feet; null without a plan for it.</summary>
    private int? PlannedCruiseFt() =>
        _acarsPlan is { CruiseAltitudeFt: > 0 } p && Booked is { } b && Same(p.Origin, b.Dep) && Same(p.Destination, b.Arr) ? p.CruiseAltitudeFt : null;

    /// <summary>Every frame in flight: the app's own cruise check, which fetches the plan once if a restart lost it.</summary>
    private void StepCruise(SimConnectManager.FsaGuardData f)
    {
        // at most every 3 minutes: a pilot with no plan for this flight must not cost a SimBrief request a frame
        if (PlannedCruiseFt() == null && !_cruise.CruiseReached && !_acarsPlanFetching && (DateTime.UtcNow - _acarsPlanTriedUtc).TotalMinutes >= 3
            && Booked is { } b && S.SimBriefUsername.Trim().Length > 0)
        {
            _acarsPlanTriedUtc = DateTime.UtcNow;
            _acarsPlanFetching = true;
            _ = FetchCruisePlanAsync(b);
        }
        if (_cruise.Step(DateTime.UtcNow, f.PressureAltitudeFt, f.OnGround > 0.5, PlannedCruiseFt())) OnCruiseReached();
    }

    private async Task FetchCruisePlanAsync(FsaBookedFlight b)
    {
        try
        {
            if (PlannedCruiseFt() == null) _acarsPlan = null;   // a plan for another flight, or none yet: look again
            await AcarsPlanAsync(b.Dep, b.Arr);
        }
        catch (Exception ex) { Log.Info("acars", $"plan for the cruise check: {ex.Message}"); }
        finally { _acarsPlanFetching = false; }
    }

    /// <summary>Every frame in flight: the arrival package once the aircraft reaches the arrival point.</summary>
    private void CheckAcarsArrival(SimConnectManager.FsaGuardData f, string dest)
    {
        if (_acarsArrivalBusy || f.OnGround > 0.5 || _acars is not { } log || log.Messages.Any(m => m.Kind is "arr-wx" or "landing-data")) return;
        if (_acarsDestPos is not { } pos || pos.icao != dest)
        {
            if (_airports()?.GetAirport(dest) is not { } apt) return;
            _acarsDestPos = pos = (dest, apt.Latitude, apt.Longitude);
        }
        if (FsaPenaltyGuard.DistanceNm(f.Latitude, f.Longitude, pos.lat, pos.lon) > AcarsArrivalPointNm()) return;
        _ = UplinkArrivalAsync(dest);
    }

    /// <summary>The arrival package: the landing data, the arrival weather with the ATIS, the alternates' weather and
    /// the NOTAMs for the destination and alternates.</summary>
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
            var atis = await VatsimAtis.ForAsync(dest);
            var alternates = new List<(string, string?, string?, int)>();
            var altIcaos = plan != null && !diverting ? plan.Alternates.Take(3).ToList() : new List<string>();
            foreach (var a in altIcaos)
                alternates.Add((AcarsAirportName(a), await PublicMetar.GetAsync(a), await PublicMetar.GetTafAsync(a),
                    plan!.Summary?.Alternates.FirstOrDefault(x => x.Icao == a).DistanceNm ?? 0));
            if (!ReferenceEquals(log, _acars) || log.Messages.Any(m => m.Kind == "arr-wx")) return;
            log.ArrivalMetar = metar;
            var now = DateTime.UtcNow;
            var notamAirports = new List<(string, string, string?, NotamUse)> { (dest, AcarsAirportName(dest), diverting ? null : plan?.Summary?.ArrRunway, NotamUse.Arrival) };
            notamAirports.AddRange(altIcaos.Select(a => (a, AcarsAirportName(a), (string?)null, NotamUse.Alternate)));
            AcarsBatch(new()
            {
                (diverting ? null : FsaAcars.LandingData(plan?.Tlr, metar, AcarsAirportName, now), "landing data"),
                (FsaAcars.Weather("arr-wx", "Arrival weather", AcarsAirportName(dest), metar, taf, now, atis.Where(a => a.Kind != "departure").ToList()), "arrival weather"),
                (alternates.Count == 0 ? null : FsaAcars.AlternateWeather(alternates, now), "alternate weather"),
                (plan == null || diverting ? null : FsaAcars.Notams("arr-notam", "Arrival NOTAMs", plan.Notams, notamAirports, now, now.AddHours(2), now), "arrival NOTAMs"),
            });
        }
        catch (Exception ex) { Log.Warn("acars", $"arrival package: {ex.Message}"); }
        finally { _acarsArrivalBusy = false; }
    }

    /// <summary>The destination's weather looked at again (80 nm): a new report since the arrival weather is an
    /// update, with what has improved first. Poor weather is spoken by the weather check itself and only kept here.</summary>
    private async Task<bool> AcarsWeatherUpdateAsync(string dest, string? metar, string? improved)
    {
        if (_acars is not { } log || string.IsNullOrWhiteSpace(metar) || log.Messages.All(m => m.Kind != "arr-wx") || metar == log.ArrivalMetar) return false;
        log.ArrivalMetar = metar;
        string taf = await PublicMetar.GetTafAsync(dest) ?? "";
        var atis = await VatsimAtis.ForAsync(dest);
        return Acars(FsaAcars.Weather("arr-wx-update", "Arrival weather update", AcarsAirportName(dest), metar, taf, DateTime.UtcNow,
            atis.Where(a => a.Kind != "departure").ToList(), improved), "arrival weather update", repeat: true);
    }

    /// <summary>A weather warning that has been spoken, kept as a message to read again.</summary>
    private void AcarsKeepWarning(string text) =>
        Acars(FsaAcars.Report("wx-warning", "Weather warning", SplitSentences(text), DateTime.UtcNow), null, repeat: true);

    /// <summary>An arrival stand event as a message; spoken when there is no flight log to put it in.</summary>
    private void AcarsStand(string title, string text)
    {
        if (!Guard.FlightActive || !Acars(FsaAcars.Report("stand", title, SplitSentences(text), DateTime.UtcNow), title.ToLowerInvariant().Replace(":", ""), repeat: true))
            SayAfterListsSettle(text);
    }

    /// <summary>Another pilot's report during a flight: a message rather than a long speech. False when no flight.</summary>
    private bool AcarsNews(string line) =>
        Guard.FlightActive && Acars(FsaAcars.Report("news", "Airline news", SplitSentences(line), DateTime.UtcNow), "airline news", repeat: true);

    /// <summary>The fuel on board from the simulator, for the reports; empty without a fresh frame.</summary>
    private string AcarsFuelLine() =>
        LastFrame is { } f && (DateTime.UtcNow - _lastFrameUtc).TotalSeconds <= 10 && f.FuelLbs > 0
            ? $"Fuel on board: {FsaWeight.Text(Math.Round(f.FuelLbs * 0.45359237))}." : "";

    /// <summary>The pilot asks for an airport's weather (a weather request, as on a real ACARS): its latest report,
    /// forecast and VATSIM ATIS as a message. The result says what happened, for the window to say.</summary>
    public async Task<string> RequestAcarsWeatherAsync(string icao)
    {
        icao = icao.Trim().ToUpperInvariant();
        if (icao.Length != 4 || !icao.All(char.IsLetterOrDigit)) return "Type the airport's four-letter ICAO code first, for example EKCH.";
        if (EnsureAcars() == null) return "ACARS works during a flight.";
        string? metar = await PublicMetar.GetAsync(icao);
        string? taf = await PublicMetar.GetTafAsync(icao);
        var atis = await VatsimAtis.ForAsync(icao);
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
        m.Lines.Add($"Your answer, sent {DateTime.UtcNow:HH:mm} UTC: {reason}.");
        _acars.DelayReason = reason;
        SaveAcars();
        Log.Info("acars", $"delay reason: {reason}");
        StateChanged?.Invoke(this, EventArgs.Empty);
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
            File.WriteAllText(AcarsFile, JsonSerializer.Serialize(_acars));
        }
        catch (Exception ex) { Log.Info("acars", $"acars.json: {ex.Message}"); }
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
