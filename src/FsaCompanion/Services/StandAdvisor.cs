using System.Text.Json;
using FsaCompanion.Infrastructure;
using FsaCompanion.NavData;
using FsaCompanion.Sim;

namespace FsaCompanion.Services;

/// <summary>
/// Suggests a stand at each end of the booked flight, checked against VATSIM (<see cref="StandPicker"/>,
/// <see cref="VatsimStandData"/>). It makes NO FS Airlines calls: the booking it works from is the one the app has
/// already read.
/// <para>
/// DEPARTURE: a line in the booked flight's details, there before the pilot loads in. It is saved per booking, so
/// the same stand comes back after a restart; each app start (and each refresh of the booking, at most once a
/// minute) checks VATSIM again, and only a stand that has been taken is replaced — and that is spoken. It is spoken
/// once when first suggested. Once the sim shows the aircraft parked on a stand at the departure airport there is
/// nothing to suggest: the line says where the aircraft is.
/// </para>
/// <para>
/// ARRIVAL: picked before the top of descent (200 nm out, or earlier when the plan's top of descent is further out;
/// the first moment of the descent at the latest), from a diversion's destination when the client shows one, and
/// checked again descending through 10,000 feet and once more on leaving the runway after landing
/// (<see cref="RunwayArea"/>). Each is an ACARS message (the arrival stand allocation, and a change only when the
/// stand was taken), through the arrival-message callback; with no ACARS log it is spoken.
/// Where VATSIM UK has assigned the pilot's callsign a stand at the destination, that is the stand. It leads the
/// In flight list; once parked, the line says which stand the aircraft is on.
/// </para>
/// <para>
/// SAYINTENTIONS: while SI is running (its flight.json fresh) with the same destination, the arrival stand is the
/// gate SI assigned, and VATSIM is not asked. SI publishes one before departure, so it is held until the same point
/// as any other arrival stand (<see cref="ArrivalStandDue"/>); once said, a change by SI is said at once.
/// </para>
/// </summary>
public sealed class StandAdvisor
{
    public const double ArrivalPickNm = 200;
    public const double ArrivalRecheckFt = 10_000;
    private static readonly TimeSpan DepartureRecheck = TimeSpan.FromSeconds(60);

    private readonly Func<IAirportDataProvider?> _airports;
    private readonly SimConnectManager _sim;
    private readonly Action<string> _say;
    private readonly Action<string, string> _arrMsg;
    private readonly Func<double> _arrivalPickNm;
    private readonly Func<SayIntentionsArrival?> _readSi;
    private readonly Func<(SimConnectManager.FsaGuardData frame, bool fresh)> _frame;
    private readonly Action _changed;
    private readonly VatsimStandData _vatsim = new();
    private readonly string _stateFile = Path.Combine(AppPaths.DataFolder, "stands.json");
    private SavedStands _saved;

    /// <param name="say">Speaks the departure stand.</param>
    /// <param name="arrivalMessage">Delivers an arrival stand event (title, text) as an ACARS message.</param>
    /// <param name="arrivalPickNm">How far out, nautical miles, the arrival stand is picked: before the top of descent.</param>
    /// <param name="sayIntentions">Reads SayIntentions' arrival plan (null: its flight.json); the tests give their own.</param>
    public StandAdvisor(Func<IAirportDataProvider?> airports, SimConnectManager sim, Action<string> say,
        Func<(SimConnectManager.FsaGuardData frame, bool fresh)> frame, Action changed,
        Action<string, string>? arrivalMessage = null, Func<double>? arrivalPickNm = null,
        Func<SayIntentionsArrival?>? sayIntentions = null)
    {
        _readSi = sayIntentions ?? SayIntentionsStand.ReadActive;
        _airports = airports;
        _sim = sim;
        _say = say;
        _arrMsg = arrivalMessage ?? ((_, text) => say(text));
        _arrivalPickNm = arrivalPickNm ?? (() => ArrivalPickNm);
        _frame = frame;
        _changed = changed;
        _saved = Load();
    }

    private static UserSettings S => SettingsManager.Current;

    // ---------------- departure ----------------

    private string? _depLine;
    private string? _depKey;
    private DateTime _depAt = DateTime.MinValue;
    private bool _depBusy;

    /// <summary>The booked flight's departure-stand line, checking VATSIM again when it is a minute old (or the
    /// booking changed). Null when stand suggestions are off or there is no navigation database.</summary>
    public async Task<string?> DepartureLineAsync(FsaBookedFlight b)
    {
        if (!S.SuggestStands) return null;
        string key = BookingKey(b);
        if (key == _depKey && _depLine != null && (DateTime.UtcNow - _depAt < DepartureRecheck || _depBusy)) return _depLine;
        // a check under way is for the booking it began with: its line is never handed out for another booking
        if (_depBusy) return key == _depKey ? _depLine : null;
        _depBusy = true;
        try
        {
            // another booking: the old booking's line (another airport's stand) goes at once, not when the answer comes
            if (key != _depKey) { _depLine = null; _depKey = key; _depNoneSaid = null; }
            string? line = await ComputeDepartureAsync(b, key);
            _depLine = line;
            _depAt = DateTime.UtcNow;
            return line;
        }
        catch (Exception ex)
        {
            Log.Warn("stands", $"departure: {ex.Message}");
            return _depLine;
        }
        finally { _depBusy = false; }
    }

    /// <summary>The last departure line worked out, without checking again (for Brief me). It belongs to the booking
    /// last given to <see cref="DepartureLineAsync"/>; a caller that knows the booking uses <see cref="DepartureLineFor"/>.</summary>
    public string? DepartureLine => S.SuggestStands ? _depLine : null;

    /// <summary>The last departure line worked out, only when it is for this booking: a line worked out for the
    /// booking before (another airport's stand) is never read out for the new one.</summary>
    public string? DepartureLineFor(FsaBookedFlight b) => S.SuggestStands && BookingKey(b) == _depKey ? _depLine : null;

    /// <summary>The "taken, and no other free" words last spoken (booking, stand and reason), so they are said once
    /// per change and not at every recheck.</summary>
    private string? _depNoneSaid;

    private async Task<string?> ComputeDepartureAsync(FsaBookedFlight b, string key)
    {
        var db = _airports();
        if (db == null) return null;
        var airport = db.GetAirport(b.Dep);
        var stands = db.GetStands(b.Dep);
        if (airport == null || stands.Count == 0) return $"Departure stand: the navigation database has no stands for {b.Dep}.";

        // loaded in and parked on a stand at the departure airport: nothing to suggest
        var (f, fresh) = _frame();
        if (fresh && f.OnGround > 0.5 && f.GroundSpeedKts < 2
            && StandPicker.Metres(f.Latitude, f.Longitude, airport.Latitude, airport.Longitude) <= StandPicker.AirportRadiusNm * 1852
            && StandPicker.StandAt(stands, f.Latitude, f.Longitude) is { } here)
            return $"Departure stand: you are parked at {here.Identity} at {b.Dep}.";

        var check = await CheckAsync(b, b.Dep, airport, stands, fresh ? f : null);
        _saved.Departure.TryGetValue(key, out string? savedId);
        var keep = savedId == null ? null : stands.FirstOrDefault(s => s.Identity == savedId);
        var pick = StandPicker.Pick(stands, check.SpanM, IsCargo(b), b.Number + b.Dep, check.Blocked, check.UkStands, keep);
        Log.Info("stands", $"departure check {b.Dep}: {(pick == null ? "none free" : pick.Stand.Identity)}" +
                           (savedId == null ? " (first pick)" : savedId == pick?.Stand.Identity ? " (kept)" : $" (was {savedId})") +
                           $" ({check.Blocked.Count} taken, vatsim {check.Vatsim})");
        if (pick == null)
        {
            // the stand already given is gone and nothing replaces it: the pilot is told, once per change, and not
            // left believing the saved stand is still theirs
            if (savedId != null)
            {
                string gone = DepartureGoneWords(savedId, b.Dep, ReasonWords(keep, check));
                string saidKey = $"{key}|{savedId}|{gone}";
                if (_depNoneSaid != saidKey) { _depNoneSaid = saidKey; _say(gone); }
                return $"Departure stand: {gone}";
            }
            return $"Departure stand: {NoStandWords(b.Dep, check.SpanM, check.Vatsim)}";
        }
        _depNoneSaid = null;

        // the airport's code is in the line: it is read out on its own (Brief me), away from the booking it is for
        string line = $"Departure stand: {b.Dep}, {Describe(pick, check)}";
        if (savedId == null)
            _say($"Suggested departure stand at {AirportWords(db, b.Dep)}: {Speak(pick, check)}");
        else if (savedId != pick.Stand.Identity)
            _say($"Your departure stand {savedId} at {b.Dep} is {ReasonWords(keep, check)}. New departure stand: {Speak(pick, check)}");
        if (savedId != pick.Stand.Identity)
        {
            _saved.Departure.Clear();   // one booking at a time
            _saved.Departure[key] = pick.Stand.Identity;
            Save();
        }
        return line;
    }

    // ---------------- arrival ----------------

    private string? _arrKey;
    private string? _arrDest;
    private StandPick? _arrPick;
    private string? _arrLine;
    private bool _arrRechecked;
    private bool _arrPickedAbove10k;
    private bool _arrBusy;
    /// <summary>The first look found no stand (none fits, or the airport has none in the database): said once, not
    /// asked again every second for the rest of the flight; the look at 10,000 ft may still find one.</summary>
    private bool _arrNone;
    /// <summary>When the first look last began: one that failed (no answer) is tried again after a minute.</summary>
    private DateTime _arrTriedUtc = DateTime.MinValue;
    private NavStand? _parkedOn;
    /// <summary>The arrival line before the aircraft stopped on a stand, put back if it moves on.</summary>
    private string? _lineBeforeParked;
    /// <summary>The arrival stand was assigned (SayIntentions or VATSIM UK), not suggested by FSA Companion.</summary>
    private bool _arrAssigned;
    /// <summary>The last sim frame for a flight under way: an arrival check that finishes long after it is for a flight that has ended.</summary>
    private DateTime _lastFrameUtc = DateTime.MinValue;
    private DateTime _slowSince = DateTime.MaxValue;
    /// <summary>The aircraft has been airborne on the way to this destination: the next time on the ground is the landing.</summary>
    private bool _arrAirborneSeen;
    /// <summary>After landing, the aircraft has been seen on a runway (so leaving it can be told).</summary>
    private bool _arrOnRunwaySeen;
    /// <summary>When the aircraft was first clear of every runway (or, with no runways known, slow) after landing.</summary>
    private DateTime _arrClearSince = DateTime.MaxValue;
    /// <summary>The check on leaving the runway is done (once per landing at this destination).</summary>
    private bool _arrVacateChecked;
    /// <summary>A recheck that could not read VATSIM is owed another try at this time (it does not count as done).</summary>
    private DateTime _arrRetryAtUtc = DateTime.MaxValue;
    /// <summary>Tries of the recheck under way that could not read VATSIM.</summary>
    private int _arrRecheckFails;
    /// <summary>The "VATSIM UK assigned you X, but Y is parked on it" words last sent, so they are sent once per change.</summary>
    private string? _arrAssignedTakenSaid;

    /// <summary>A recheck that could not read VATSIM is tried again this long after, at most this many times; then
    /// the pilot is told once that the stand could not be rechecked.</summary>
    private static readonly TimeSpan RecheckRetryAfter = TimeSpan.FromSeconds(45);
    private const int RecheckMaxRetries = 3;

    /// <summary>The In flight list's first line, or null before there is a stand to say.</summary>
    public string? ArrivalLine => S.SuggestStands ? _arrLine : null;

    /// <summary>Each 1 Hz sim frame while a flight is under way (<paramref name="b"/>: the booking; <paramref name="dest"/>:
    /// where the flight is going, a diversion's airport once the client shows one).</summary>
    public void OnFrame(SimConnectManager.FsaGuardData f, FsaBookedFlight b, string dest)
    {
        _lastFrameUtc = DateTime.UtcNow;
        if (!S.SuggestStands || _arrBusy) return;
        string key = BookingKey(b);
        if (key != _arrKey) ResetArrival(key);
        var db = _airports();
        var airport = db?.GetAirport(dest);
        if (db == null || airport == null) return;
        // the same booking flown again (after an abort, or an air return): back on the ground at the departure after
        // a flight has been seen, so the last attempt's arrival stand, rechecks and parked stand mean nothing now
        if (f.OnGround > 0.5 && (_arrAirborneSeen || _parkedOn != null) && !string.Equals(dest, b.Dep, StringComparison.OrdinalIgnoreCase)
            && db.GetAirport(b.Dep) is { } depAirport
            && StandPicker.Metres(f.Latitude, f.Longitude, depAirport.Latitude, depAirport.Longitude) <= StandPicker.AirportRadiusNm * 1852)
        {
            bool hadLine = _arrLine != null;
            ResetArrival(key);
            if (hadLine) _changed();
        }
        if (!string.Equals(_arrDest, dest, StringComparison.OrdinalIgnoreCase) && _arrDest != null)
        {
            // a diversion: the stand at the old destination means nothing now
            bool hadLine = _arrLine != null;
            _arrPick = null; _arrLine = null; _arrRechecked = false; _parkedOn = null; _lineBeforeParked = null;
            _arrNone = false; _arrTriedUtc = DateTime.MinValue;
            _arrRetryAtUtc = DateTime.MaxValue; _arrRecheckFails = 0; _arrAssignedTakenSaid = null;
            _arrVacateChecked = false; _arrOnRunwaySeen = false; _arrClearSince = DateTime.MaxValue;
            _siApplied = null; _siAnnounced = null; _arrAssigned = false;
            if (hadLine) _changed();
        }
        _arrDest = dest;
        bool onGround = f.OnGround > 0.5;
        if (!onGround) { _arrAirborneSeen = true; _arrOnRunwaySeen = false; _arrClearSince = DateTime.MaxValue; }
        double nm = StandPicker.Metres(f.Latitude, f.Longitude, airport.Latitude, airport.Longitude) / 1852.0;

        if (onGround && nm <= StandPicker.AirportRadiusNm) { WatchParking(f, db, dest); if (_parkedOn != null) return; }
        else _slowSince = DateTime.MaxValue;

        // SayIntentions running with this destination: its assigned gate IS the stand, and VATSIM (a different
        // network) says nothing about who is parked where in it
        if (DateTime.UtcNow - _siReadUtc >= SiReadEvery)
        {
            _siReadUtc = DateTime.UtcNow;
            var read = _readSi();
            if (read != null) { _si = read; _siMisses = 0; }
            // one failed read (the file caught half-written) must not drop the stand SI assigned: only several in a
            // row, or SI no longer running, does
            else if (!SayIntentionsStand.StillAssigned(++_siMisses, SayIntentionsStand.Running())) _si = null;
        }
        if (_si is { } si && si.Destination.Equals(dest, StringComparison.OrdinalIgnoreCase))
        {
            // a stand not said yet waits for the arrival; one already said is followed, whatever the distance
            bool held = string.IsNullOrEmpty(_siApplied) && !ArrivalStandDue(onGround, nm, f.GroundSpeedKts, _arrivalPickNm(), _arrAirborneSeen);
            SayIntentionsArrival(held ? si with { Gate = "" } : si, db, dest);
            return;
        }
        if (_siApplied != null)
        {
            // SI stopped (or changed destination): back to the VATSIM pick from scratch
            bool hadLine = _arrLine != null;
            _siApplied = null; _arrAssigned = false;
            _arrPick = null; _arrLine = null; _arrRechecked = false; _arrNone = false; _arrTriedUtc = DateTime.MinValue;
            _arrRetryAtUtc = DateTime.MaxValue; _arrRecheckFails = 0;
            if (hadLine) _changed();
        }

        if (_arrPick == null && !_arrNone && (DateTime.UtcNow - _arrTriedUtc).TotalSeconds >= 60 && (!onGround ? nm <= _arrivalPickNm() : nm <= StandPicker.AirportRadiusNm && f.GroundSpeedKts > 3))
        {
            _arrPickedAbove10k = !onGround && f.IndicatedAltitudeFt > ArrivalRecheckFt;
            _arrTriedUtc = DateTime.UtcNow;
            _ = ArrivalCheckAsync(b, dest, f, first: true);
        }
        else if ((_arrPick != null || _arrNone) && !_arrRechecked && _arrPickedAbove10k && !onGround && f.IndicatedAltitudeFt <= ArrivalRecheckFt)
        {
            _arrRechecked = true;
            _arrRecheckFails = 0; _arrRetryAtUtc = DateTime.MaxValue;
            _ = ArrivalCheckAsync(b, dest, f, first: false);
        }
        else if ((_arrPick != null || _arrNone) && !_arrVacateChecked && _arrAirborneSeen && onGround && nm <= StandPicker.AirportRadiusNm
                 && LeftRunway(f, RunwaysAt(db, dest)))
        {
            // the last look: a stand taken during the approach is caught before the taxi in, not at the stand
            _arrVacateChecked = true;
            _arrRechecked = true;
            _arrRecheckFails = 0; _arrRetryAtUtc = DateTime.MaxValue;
            _ = ArrivalCheckAsync(b, dest, f, first: false);
        }
        else if ((_arrPick != null || _arrNone) && DateTime.UtcNow >= _arrRetryAtUtc)
        {
            // the last recheck could not read VATSIM: it was not a check, so it is made again
            _arrRetryAtUtc = DateTime.MaxValue;
            _ = ArrivalCheckAsync(b, dest, f, first: false);
        }
    }

    private string? _runwaysIcao;
    private List<Runway> _runways = new();

    /// <summary>The destination's runways, read once per airport (the vacate check looks every second after landing).</summary>
    private List<Runway> RunwaysAt(IAirportDataProvider db, string icao)
    {
        if (!string.Equals(_runwaysIcao, icao, StringComparison.OrdinalIgnoreCase)) { _runways = db.GetRunways(icao); _runwaysIcao = icao; }
        return _runways;
    }

    /// <summary>Seconds clear of every runway (or, with none known, below <see cref="VacateSlowKts"/>) before the
    /// aircraft counts as having left the runway.</summary>
    private const double VacateHoldSeconds = 3, VacateSlowKts = 25;

    /// <summary>After landing: true once the aircraft, having been on a runway, has been clear of every runway
    /// (<see cref="RunwayArea.Clear"/>) for a few seconds. With no runways in the database, once it has been slow
    /// for a few seconds instead.</summary>
    private bool LeftRunway(SimConnectManager.FsaGuardData f, List<Runway> runways)
    {
        bool clear;
        if (runways.Count == 0) clear = f.GroundSpeedKts < VacateSlowKts;
        else
        {
            if (RunwayArea.On(runways, f.Latitude, f.Longitude)) _arrOnRunwaySeen = true;
            clear = _arrOnRunwaySeen && RunwayArea.Clear(runways, f.Latitude, f.Longitude);
        }
        if (!clear) { _arrClearSince = DateTime.MaxValue; return false; }
        if (_arrClearSince == DateTime.MaxValue) _arrClearSince = DateTime.UtcNow;
        return (DateTime.UtcNow - _arrClearSince).TotalSeconds >= VacateHoldSeconds;
    }

    /// <summary>
    /// Whether SayIntentions' arrival stand may be said yet. In the air, within <paramref name="pickNm"/> of the
    /// destination (the point the arrival package and a VATSIM stand come at: before the top of descent). On the
    /// ground, only at the destination after flying, or taxiing there when the app was started after the landing.
    /// SayIntentions names a gate while the aircraft is still at its departure stand (CYVR's Gate 53 was said at
    /// Paris, 4,300 miles and nine hours early, 2026-12-24). Pure.
    /// </summary>
    internal static bool ArrivalStandDue(bool onGround, double nm, double groundSpeedKts, double pickNm, bool flown) =>
        onGround ? nm <= StandPicker.AirportRadiusNm && (flown || groundSpeedKts > 3) : nm <= pickNm;

    /// <summary>How often SI's flight.json is read (the tests read it at every frame).</summary>
    internal TimeSpan SiReadEvery { get; init; } = TimeSpan.FromSeconds(30);

    private SayIntentionsArrival? _si;
    private DateTime _siReadUtc = DateTime.MinValue;
    /// <summary>Failed reads of SI's flight.json in a row (<see cref="SayIntentionsStand.StillAssigned"/>).</summary>
    private int _siMisses;
    /// <summary>The SI gate text the arrival line was last built from ("" = SI running, none assigned yet).</summary>
    private string? _siApplied;
    /// <summary>The stand last announced as SayIntentions' (kept while SI comes and goes), so it is never posted twice.</summary>
    private NavStand? _siAnnounced;

    private void SayIntentionsArrival(SayIntentionsArrival si, IAirportDataProvider db, string dest)
    {
        if (si.Gate.Length == 0)
        {
            // nothing to say until SayIntentions has assigned a stand and the arrival has come: no line, no message
            if (_siApplied == null)
            {
                bool hadLine = _arrLine != null;
                _siApplied = ""; _arrPick = null; _arrLine = null; _arrAssigned = false;
                if (hadLine) _changed();
            }
            return;
        }
        if (si.Gate == _siApplied) return;
        var old = _arrPick;
        var stand = SayIntentionsStand.Resolve(si, db.GetStands(dest), out bool byName);
        string where = AirportWords(db, dest);
        // SI rewrote the gate's text ("J1", then "Terminal 3 Gate J1") but it is the stand already said: no message
        bool known = stand != null && (old?.Stand == stand || old == null && stand == _siAnnounced);
        if (stand == null)
        {
            _arrPick = null;
            _arrLine = $"Arrival stand at {dest}: SayIntentions assigned {si.Gate}, which is not in the navigation database's stand list.";
            _arrMsg("Arrival stand allocation", $"SayIntentions assigned {si.Gate} at {where}. That stand is not in the navigation database, so it cannot be described.");
        }
        else
        {
            _arrPick = new StandPick(stand, null);
            string how = byName ? "" : $" (SayIntentions calls it {si.Gate}; this is the stand at its position)";
            _arrLine = $"Arrival stand at {dest}: {stand.Describe()}, assigned by SayIntentions{how}.";
            if (!known)
            {
                bool changed = old != null && old.Stand != stand;
                _arrMsg(changed ? "Arrival stand changed" : "Arrival stand allocation", (changed ? "SayIntentions changed your stand. " : "")
                     + $"SayIntentions has assigned you {stand.Identity} at {where}" + (byName ? "." : $", which it calls {si.Gate}.") + $" {KindWords(stand)}.");
            }
            _siAnnounced = stand;
        }
        _arrAssigned = stand != null;
        _arrNone = stand == null;
        _arrRechecked = true;
        _arrRetryAtUtc = DateTime.MaxValue; _arrRecheckFails = 0;
        _siApplied = si.Gate;
        Log.Info("stands", $"arrival from SayIntentions {dest}: {si.Gate} -> {stand?.Identity ?? "not found"} ({(byName ? "name" : "position")}){(known ? " (already said)" : "")}");
        _changed();
    }

    private void WatchParking(SimConnectManager.FsaGuardData f, IAirportDataProvider db, string dest)
    {
        if (f.GroundSpeedKts > 3 && _parkedOn != null)
        {
            // it moved on: that stop was not the parking (a hold on an apron taxilane), so the line goes back
            _parkedOn = null;
            _arrLine = _lineBeforeParked;
            _lineBeforeParked = null;
            _changed();
        }
        if (f.GroundSpeedKts >= 1 || f.ParkingBrake < 0.5) { _slowSince = DateTime.MaxValue; return; }
        if (_slowSince == DateTime.MaxValue) _slowSince = DateTime.UtcNow;
        if ((DateTime.UtcNow - _slowSince).TotalSeconds < 5) return;
        var stand = StandPicker.StandAt(db.GetStands(dest), f.Latitude, f.Longitude);
        if (stand == null || stand == _parkedOn) return;
        if (_parkedOn == null) _lineBeforeParked = _arrLine;
        _parkedOn = stand;
        _arrLine = ParkedLine(stand, _arrPick?.Stand, _arrAssigned || _arrPick?.UkIdentifier != null);
        _changed();
    }

    private async Task ArrivalCheckAsync(FsaBookedFlight b, string dest, SimConnectManager.FsaGuardData f, bool first)
    {
        _arrBusy = true;
        try
        {
            var db = _airports();
            var airport = db?.GetAirport(dest);
            if (db == null || airport == null) return;
            var stands = db.GetStands(dest);
            if (stands.Count == 0)
            {
                if (first) { _arrPick = null; _arrLine = $"Arrival stand: the navigation database has no stands for {dest}."; _changed(); }
                _arrNone = true;
                _arrRechecked = true;
                return;
            }
            var check = await CheckAsync(b, dest, airport, stands, f);
            // the answer came back for a flight that has ended, another booking, or the destination before a diversion
            if (BookingKey(b) != _arrKey || !string.Equals(dest, _arrDest, StringComparison.OrdinalIgnoreCase)
                || DateTime.UtcNow - _lastFrameUtc > FlightGoneAfter || !S.SuggestStands)
            {
                Log.Info("stands", $"arrival {(first ? "pick" : "recheck")} {dest}: answer dropped, the flight or destination changed");
                return;
            }
            var old = _arrPick;

            // a recheck that could not read VATSIM has checked nothing: the stand is not kept "confirmed" on it.
            // It is tried again shortly, a few times; after the last the pilot is told once.
            bool feedFailed = S.CheckVatsimStands && !check.Vatsim;
            bool gaveUp = false;
            if (!first && (feedFailed || check.UkFailed))
            {
                if (++_arrRecheckFails <= RecheckMaxRetries)
                {
                    _arrRetryAtUtc = DateTime.UtcNow + RecheckRetryAfter;
                    Log.Info("stands", $"arrival recheck {dest}: {(feedFailed ? "VATSIM" : "VATSIM UK")} could not be read, try {_arrRecheckFails}; again in {RecheckRetryAfter.TotalSeconds:0} s");
                    // with no traffic at all there is nothing to go on. With the traffic but not VATSIM UK's list,
                    // the traffic is still used below: a stand someone has parked on is changed now, not later.
                    if (feedFailed) return;
                }
                else gaveUp = true;
            }
            else if (!first) _arrRecheckFails = 0;

            // VATSIM UK's assignment for our callsign at this airport wins, unless somebody else is on that stand
            StandPick? pick = null;
            bool assigned = false;
            string takenWords = "";
            if (check.Assignment is { } a && a.Airfield.Equals(dest, StringComparison.OrdinalIgnoreCase)
                && check.UkStands?.FirstOrDefault(u => u.Identifier.Equals(a.Identifier, StringComparison.OrdinalIgnoreCase)) is { } u)
            {
                var nav = stands.Where(s => s.IsParkable)
                    .OrderBy(s => StandPicker.Metres(u.Latitude, u.Longitude, s.Latitude, s.Longitude)).FirstOrDefault();
                if (nav != null && StandPicker.Metres(u.Latitude, u.Longitude, nav.Latitude, nav.Longitude) <= 25)
                {
                    // our own callsign is never in the taken list, so anything there is another aircraft (or the
                    // stand is closed): an assignment does not move whoever is parked on it
                    if (check.Blocked.TryGetValue(nav, out var block))
                        takenWords = AssignedTakenWords(a.Identifier, block);
                    else
                    {
                        pick = new StandPick(nav, a.Identifier);
                        assigned = true;
                    }
                }
            }
            // said once per change (the same stand taken by the same aircraft is not repeated at every recheck)
            string takenSay = takenWords.Length > 0 && takenWords != _arrAssignedTakenSaid ? takenWords + " " : "";
            if (takenWords.Length == 0) _arrAssignedTakenSaid = null;
            pick ??= StandPicker.Pick(stands, check.SpanM, IsCargo(b), b.Number + dest, check.Blocked, check.UkStands, old?.Stand);
            string where = AirportWords(db, dest);
            string time = DateTime.UtcNow.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
            bool said = false;

            if (pick == null)
            {
                if (first || old != null || takenSay.Length > 0)
                {
                    _arrMsg(first ? "Arrival stand allocation" : "Arrival stand changed", takenSay + NoStandWords(where, check.SpanM, check.Vatsim));
                    said = true;
                }
                _arrPick = null;
                _arrNone = true;
                _arrAssigned = false;
                _arrLine = $"Arrival stand: {(takenWords.Length > 0 ? takenWords + " " : "")}{NoStandWords(dest, check.SpanM, check.Vatsim)}";
            }
            else
            {
                string? checkedNote = assigned ? $"assigned by VATSIM UK, checked {time} UTC"
                    : check.Vatsim ? (check.UkFailed ? $"no aircraft on it on VATSIM at {time} UTC, but VATSIM UK's stand list could not be checked" : $"free on VATSIM at {time} UTC")
                    : S.CheckVatsimStands ? "VATSIM could not be checked" : null;
                _arrLine = $"Arrival stand at {dest}: {pick.Stand.Describe()}{UkName(pick)}{(checkedNote == null ? "" : ", " + checkedNote)}."
                           + (takenWords.Length > 0 ? " " + takenWords : "");
                string ukText = $"VATSIM UK has assigned you stand {pick.UkIdentifier} at {where}{(SameName(pick) ? "" : $", {pick.Stand.Identity} in the stand list")}. {KindWords(pick.Stand)}.";
                if (first)
                {
                    _arrMsg("Arrival stand allocation", assigned ? ukText : $"{takenSay}Arrival stand at {where}: {Speak(pick, check)}");
                    said = true;
                }
                else if (old != null && old.Stand != pick.Stand)
                {
                    _arrMsg("Arrival stand changed", assigned ? ukText
                        : takenSay.Length > 0 ? $"{takenSay}New arrival stand: {Speak(pick, check)}"
                        : $"Your arrival stand {old.Stand.Identity} is {ReasonWords(old.Stand, check)}. New arrival stand: {Speak(pick, check)}");
                    said = true;
                }
                else if (old == null)   // none was free at the first look; one is now
                {
                    _arrMsg("Arrival stand allocation", assigned ? ukText : $"{takenSay}Arrival stand at {where}: {Speak(pick, check)}");
                    said = true;
                }
                else if (takenSay.Length > 0)   // the stand stays, but VATSIM UK has since given out one that is taken
                {
                    _arrMsg("Arrival stand", $"{takenSay}Your arrival stand stays {pick.Stand.Identity}.");
                    said = true;
                }
                _arrPick = pick;
                _arrNone = false;
                _arrAssigned = assigned;
            }
            if (takenSay.Length > 0 && said) _arrAssignedTakenSaid = takenWords;
            // the last try failed too: one line, so a stand that was never rechecked is not taken for a checked one
            if (gaveUp && pick != null)
                _arrMsg("Arrival stand", RecheckFailedWords(pick.Stand.Identity, feedFailed));
            Log.Info("stands", $"arrival {(first ? "pick" : "recheck")} {dest}: {pick?.Stand.Identity ?? "none"} (span {check.SpanM?.ToString("0.#") ?? "?"} m, {check.Blocked.Count} taken, vatsim {check.Vatsim}, assigned {assigned})");
            _changed();
        }
        catch (Exception ex) { Log.Warn("stands", $"arrival: {ex.Message}"); }
        finally { _arrBusy = false; }
    }

    private void ResetArrival(string key)
    {
        _arrKey = key;
        _arrDest = null;
        _arrPick = null;
        _arrLine = null;
        _arrRechecked = false;
        _arrNone = false;
        _arrTriedUtc = DateTime.MinValue;
        _arrAirborneSeen = false;
        _arrOnRunwaySeen = false;
        _arrClearSince = DateTime.MaxValue;
        _arrVacateChecked = false;
        _arrRetryAtUtc = DateTime.MaxValue;
        _arrRecheckFails = 0;
        _arrAssignedTakenSaid = null;
        _parkedOn = null;
        _lineBeforeParked = null;
        _slowSince = DateTime.MaxValue;
        _siApplied = null;
        _siAnnounced = null;
        _arrAssigned = false;
    }

    // ---------------- shared ----------------

    /// <param name="UkFailed">The airport is one VATSIM UK covers, and its stand list could not be read: stands it
    /// has assigned or closed are not known, so "free on VATSIM" is not claimed.</param>
    private sealed record Check(double? SpanM, string SpanSource, Dictionary<NavStand, StandBlock> Blocked, List<UkStand>? UkStands,
        bool Vatsim, string VatsimNote, UkAssignment? Assignment, bool UkFailed = false);

    private async Task<Check> CheckAsync(FsaBookedFlight b, string icao, Airport airport, List<NavStand> stands,
        SimConnectManager.FsaGuardData? frame)
    {
        var (span, source) = Span(b);
        List<VatsimPilot>? pilots = null;
        List<UkStand>? uk = null;
        UkAssignment? assignment = null;
        string? own = null;
        bool vatsim = false;
        bool ukFailed = false;
        string note = "";
        if (S.CheckVatsimStands)
        {
            pilots = await _vatsim.PilotsAsync();
            uk = await _vatsim.UkStandsAsync(icao);
            vatsim = pilots != null;
            ukFailed = uk == null && VatsimStandData.UkCovers(icao);
            if (!vatsim) note = " VATSIM could not be reached, so it may be taken.";
            else if (ukFailed) note = " VATSIM UK's stand list could not be checked, so it may be assigned to someone else.";
            if (frame is { } f && pilots != null)
            {
                own = StandPicker.OwnCallsign(pilots, f.Latitude, f.Longitude, f.IndicatedAltitudeFt, f.OnGround > 0.5,
                    out bool byLag, groundSpeedKts: f.GroundSpeedKts, destination: b.Arr);
                // found only by the feed-lag rule (a moving aircraft with our destination filed): a good guess, not
                // a certainty. A guess never frees a stand and never makes another pilot's assignment ours.
                if (own != null && byLag)
                {
                    Log.Info("stands", $"own callsign {own} found only by the feed-lag rule: not excluded, no VATSIM UK assignment taken");
                    own = null;
                }
                if (own != null && VatsimStandData.UkCovers(icao)) assignment = await _vatsim.UkAssignmentAsync(own);
            }
        }
        var blocked = StandPicker.Blocked(stands, airport, pilots, uk, own);
        return new Check(span, source, blocked, uk, vatsim, note, assignment, ukFailed);
    }

    /// <summary>The span in metres: the sim's own aircraft when it is the booked type, else the type table.</summary>
    private (double? span, string source) Span(FsaBookedFlight b)
    {
        string booked = b.Aircraft?.Icao ?? "";
        if (_sim.IsConnected && _sim.CurrentAircraftWingspanFt > 0
            && (booked.Length == 0 || booked.Equals(_sim.CurrentAircraftIcaoType, StringComparison.OrdinalIgnoreCase)))
            return (_sim.CurrentAircraftWingspanFt * 0.3048, "sim");
        return AircraftSizes.WingspanM(booked) is double m ? (m, booked) : (null, "");
    }

    private static bool IsCargo(FsaBookedFlight b) => b.Passengers == 0 && b.CargoKg > 0;

    private static string BookingKey(FsaBookedFlight b) => $"{b.Number}|{b.Dep}|{b.Arr}|{b.AircraftId}";

    private static string Describe(StandPick p, Check c) =>
        $"{p.Stand.Describe()}{UkName(p)}" + (c.Vatsim ? (c.UkFailed ? ", no aircraft on it on VATSIM, but VATSIM UK's stand list could not be checked." : ", free on VATSIM.")
            : S.CheckVatsimStands ? ", VATSIM could not be checked." : ".")
        + (c.SpanM == null ? " The aircraft's size is not known, so the stand was not checked for size." : "");

    /// <summary>No stand can be offered at <paramref name="where"/>. With the size known it is size (or size and
    /// VATSIM traffic); with the size unknown every stand fits, so none free means every one is taken on VATSIM. Pure.</summary>
    internal static string NoStandWords(string where, double? spanM, bool vatsimChecked) => spanM is double m
        ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"No free stand at {where} fits a {m:0.#} metre wingspan.")
        : vatsimChecked ? $"No free stand at {where}: every stand is taken on VATSIM."
        : $"No stand at {where} in the navigation database can take an airliner.";

    /// <summary>The stand's kind after its name has just been said: "Gate Medium with jetway". Pure.</summary>
    internal static string KindWords(NavStand s) => $"{s.TypeName}{(s.HasJetway ? " with jetway" : "")}";

    /// <summary>The line once parked: on the stand, and which stand it was meant to be when that was another. Pure.</summary>
    internal static string ParkedLine(NavStand at, NavStand? meant, bool assigned) =>
        meant == null || meant == at
            ? $"At stand {at.Identity}."
            : $"At stand {at.Identity}. The {(assigned ? "assigned" : "suggested")} stand was {meant.Identity}.";

    /// <summary>No sim frame for this long: the flight has ended, and an arrival answer arriving now is dropped.</summary>
    private static readonly TimeSpan FlightGoneAfter = TimeSpan.FromSeconds(10);

    private static string Speak(StandPick p, Check c) =>
        $"{p.Stand.Describe()}{UkName(p)}" + (c.Vatsim && !c.UkFailed ? ", free on VATSIM." : ".") + c.VatsimNote;

    /// <summary>The saved departure stand has been taken and there is no other to offer. Pure.</summary>
    internal static string DepartureGoneWords(string standId, string icao, string reason) =>
        $"Your departure stand {standId} at {icao} is {reason}, and no other free stand fits.";

    /// <summary>VATSIM UK assigned a stand that is not free for us. Pure.</summary>
    internal static string AssignedTakenWords(string ukIdentifier, StandBlock block) =>
        $"VATSIM UK has assigned you stand {ukIdentifier}, but " + block.Reason switch
        {
            "occupied" => block.Callsign is { Length: > 0 } cs ? $"{cs} is parked on it." : "another aircraft is parked on it.",
            "assigned" => block.Callsign is { Length: > 0 } cs ? $"it is also assigned to {cs}." : "it is also assigned to someone else.",
            "unavailable" => "it is blocked by an aircraft next to it.",
            "closed" => "it is closed.",
            _ => "it is not free.",
        };

    /// <summary>Every try of a recheck failed. Pure.</summary>
    internal static string RecheckFailedWords(string standId, bool feedFailed) => feedFailed
        ? $"Your arrival stand {standId} could not be rechecked on VATSIM, so it may be taken."
        : $"Your arrival stand {standId} could not be rechecked against VATSIM UK's stand list, so it may be assigned to someone else.";

    private static string UkName(StandPick p) => p.UkIdentifier == null || SameName(p) ? "" : $" (VATSIM UK stand {p.UkIdentifier})";

    /// <summary>Whether the VATSIM UK identifier is already what the stand is called ("Gate 5" and "5").</summary>
    private static bool SameName(StandPick p) =>
        p.UkIdentifier != null && p.Stand.Identity.EndsWith(" " + p.UkIdentifier, StringComparison.OrdinalIgnoreCase)
        || string.Equals(p.Stand.Identity, p.UkIdentifier, StringComparison.OrdinalIgnoreCase);

    private static string ReasonWords(NavStand? s, Check c) =>
        s != null && c.Blocked.TryGetValue(s, out var why)
            ? why.Reason switch
            {
                "occupied" => why.Callsign != null ? $"now occupied by {why.Callsign}" : "now occupied",
                "assigned" => why.Callsign != null ? $"now assigned to {why.Callsign}" : "now assigned to someone else",
                "unavailable" => "now blocked by an aircraft next to it",
                "closed" => "closed",
                UkStand.UnknownStatus => "not confirmed free by VATSIM UK",
                _ => "taken",
            }
            : "no longer usable";

    private static string AirportWords(IAirportDataProvider db, string icao) =>
        db.GetAirport(icao) is { Name.Length: > 0 } a ? $"{a.Name}, {icao}" : icao;

    // ---------------- saved departure picks ----------------

    private sealed class SavedStands
    {
        public Dictionary<string, string> Departure { get; set; } = new();
    }

    private SavedStands Load()
    {
        try
        {
            if (File.Exists(_stateFile))
                return JsonSerializer.Deserialize<SavedStands>(File.ReadAllText(_stateFile)) ?? new SavedStands();
        }
        catch (Exception ex) { Log.Info("stands", $"stands.json: {ex.Message}"); }
        return new SavedStands();
    }

    private void Save()
    {
        try { File.WriteAllText(_stateFile, JsonSerializer.Serialize(_saved)); }
        catch (Exception ex) { Log.Info("stands", $"stands.json: {ex.Message}"); }
    }
}
