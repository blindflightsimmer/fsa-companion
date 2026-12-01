using System.Text.Json;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>
/// ACARS (<see cref="FsaAcars"/>): the flight's company messages, kept in acars.json for the whole flight (a restart
/// carries on) and until the next flight starts. A new message is announced by its type only ("ACARS: landing data"),
/// queued behind whatever is being said; the pilot reads it in the In flight view's ACARS list. Safety warnings
/// (weather, hard landings, penalties) and the stand announcements keep their own words.
/// </summary>
public sealed partial class FsAirlinesService
{
    private FsaAcarsLog? _acars;
    private SimBriefPlan? _acarsPlan;
    private string? _acarsStandLine;
    private static string AcarsFile => Path.Combine(AppPaths.DataFolder, "acars.json");

    /// <summary>The flight's ACARS messages, newest first (empty without a flight).</summary>
    public IReadOnlyList<FsaAcarsMessage> AcarsMessages => _acars?.Messages ?? new List<FsaAcarsMessage>();

    /// <summary>The delay reason the pilot gave this flight, or null.</summary>
    public string? AcarsDelayReason => _acars?.DelayReason;

    /// <summary>A new flight (Fly!): a fresh log, then the departure uplink (load sheet, takeoff data, weather).</summary>
    private void StartAcars()
    {
        _acars = Booked is { } b ? FsaAcarsLog.For(FlightKey(b), b.Dep, b.Arr) : null;
        _acarsPlan = null;
        _acarsStandLine = null;
        SaveAcars();
        if (_acars != null) _ = UplinkDepartureAsync(_acars);
    }

    /// <summary>The log for the booked flight: kept, read back after a restart, or new (and then the uplink).</summary>
    private FsaAcarsLog? EnsureAcars()
    {
        if (!Guard.FlightActive || Booked is not { } b) return _acars;
        if (_acars != null && _acars.IsFor(FlightKey(b), b.Dep, b.Arr)) return _acars;
        var kept = LoadAcars();
        _acars = kept != null && kept.IsFor(FlightKey(b), b.Dep, b.Arr) ? kept : FsaAcarsLog.For(FlightKey(b), b.Dep, b.Arr);
        // a restart before take-off still gets the departure uplink; takeoff data in the air is no use to anyone
        if (_acars.Messages.All(m => m.Kind != "loadsheet") && _onTime?.Off == null) _ = UplinkDepartureAsync(_acars);
        return _acars;
    }

    /// <summary>Adds a message (once per kind unless <paramref name="repeat"/>), saves, and announces its type when
    /// <paramref name="announce"/> is given. True when added.</summary>
    private bool Acars(FsaAcarsMessage? m, string? announce, bool repeat = false)
    {
        if (m == null || EnsureAcars() is not { } log) return false;
        if (!log.Add(m, once: !repeat)) return false;
        SaveAcars();
        Log.Info("acars", $"{m.Title} ({m.Lines.Count} lines)");
        if (announce != null && S.SpeakAcars) Say($"ACARS: {announce}.");
        StateChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>The departure uplink, once per flight: the final load sheet, the takeoff data and the departure weather,
    /// announced together.</summary>
    private async Task UplinkDepartureAsync(FsaAcarsLog log)
    {
        try
        {
            var b = Booked;
            if (b == null) return;
            var (briefing, _) = await GetBriefingAsync();
            _acarsPlan = S.SimBriefUsername.Trim().Length > 0 ? (await SimBriefPlans.FetchAsync(S.SimBriefUsername)).plan : null;
            var plan = _acarsPlan != null && Same(_acarsPlan.Origin, b.Dep) && Same(_acarsPlan.Destination, b.Arr) ? _acarsPlan : null;
            string metar = await PublicMetar.GetAsync(b.Dep) ?? "";
            string taf = await PublicMetar.GetTafAsync(b.Dep) ?? "";
            if (!ReferenceEquals(log, _acars)) return;   // another flight started meanwhile
            var db = _airports();
            string Name(string icao) => AirportName(db, icao);
            var now = DateTime.UtcNow;
            string aircraft = b.Aircraft is { } ac ? $"{TypeName(ac)}, {ac.Registration}" : "";
            var said = new List<string>();
            if (Acars(FsaAcars.LoadSheet(briefing, plan, b, aircraft, Name, now), null)) said.Add("final load sheet");
            if (Acars(FsaAcars.TakeoffData(plan?.Tlr, metar, Name, now), null)) said.Add("takeoff data");
            if (Acars(FsaAcars.Weather("dep-wx", "Departure weather", Name(b.Dep), metar, taf, now), null)) said.Add("departure weather");
            if (said.Count > 0 && S.SpeakAcars) Say($"ACARS: {FsaCompetition.Names(said)} received.");
        }
        catch (Exception ex) { Log.Warn("acars", $"departure uplink: {ex.Message}"); }
    }

    /// <summary>About 200 miles out (the destination weather check): the arrival weather and the landing data.</summary>
    private async Task UplinkArrivalAsync(string dest, string? metar)
    {
        try
        {
            if (EnsureAcars() is not { } log || log.Messages.Any(m => m.Kind == "arr-wx")) return;
            string taf = await PublicMetar.GetTafAsync(dest) ?? "";
            var b = Booked;
            if (_acarsPlan == null && S.SimBriefUsername.Trim().Length > 0) _acarsPlan = (await SimBriefPlans.FetchAsync(S.SimBriefUsername)).plan;
            var plan = b != null && _acarsPlan != null && Same(_acarsPlan.Origin, b.Dep) && Same(_acarsPlan.Destination, dest) ? _acarsPlan : null;
            var db = _airports();
            string Name(string icao) => AirportName(db, icao);
            var now = DateTime.UtcNow;
            var said = new List<string>();
            if (Acars(FsaAcars.Weather("arr-wx", "Arrival weather", Name(dest), metar, taf, now), null)) said.Add("arrival weather");
            if (Acars(FsaAcars.LandingData(plan?.Tlr, metar, Name, now), null)) said.Add("landing data");
            if (said.Count > 0 && S.SpeakAcars) Say($"ACARS: {FsaCompetition.Names(said)} received.");
        }
        catch (Exception ex) { Log.Warn("acars", $"arrival uplink: {ex.Message}"); }
    }

    /// <summary>The arrival stand allocation, quietly: the stand picker already says it in its own words.</summary>
    private void AcarsStand()
    {
        if (!Guard.FlightActive || Stands.ArrivalLine is not { Length: > 0 } line || line == _acarsStandLine) return;
        bool first = _acarsStandLine == null;
        _acarsStandLine = line;
        Acars(FsaAcars.Report(first ? "stand" : "stand-change", first ? "Arrival stand allocation" : "Arrival stand changed", new[] { line }, DateTime.UtcNow),
            null, repeat: !first);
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
