using System.Net.Http;
using FsaCompanion.Infrastructure;
using FsaCompanion.NavData;

namespace FsaCompanion.Services;

/// <summary>
/// Keeps the airline's flights on FS Airlines' public Flight Monitor up to date — the website's own pages, never
/// the API, so it costs none of the key's allowance. One small page (the airline's map, a few kilobytes) every two
/// minutes in the background, every minute while someone is looking (the Live flights tab, or the pilot's own
/// flight); the bigger Flightradar feed (every airline's flights, for the phase) and the airline's crew-centre page (the
/// booked flights) only while the Live flights tab is shown. The network and the database work run off the UI thread; <see cref="Updated"/> is raised on it.
/// </summary>
public sealed class FsaLiveTracker : IDisposable
{
    public static readonly TimeSpan BackgroundEvery = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan WatchedEvery = TimeSpan.FromMinutes(1);
    /// <summary>A Refresh press reads again only when the last read is older than this.</summary>
    public static readonly TimeSpan RefreshNoSoonerThan = TimeSpan.FromSeconds(15);
    /// <summary>The feed's phases are shown only while younger than this: the feed is read only while the Live
    /// flights tab is shown, so an older copy is a phase from before the tab was last closed (a flight "Taxi" in the
    /// cruise). No phase is better than a wrong one.</summary>
    public static readonly TimeSpan PhasesFreshFor = TimeSpan.FromMinutes(3);
    /// <summary>The phases and the airline page are read again once older than this (while the tab is shown).</summary>
    private static readonly TimeSpan TabReadsEvery = TimeSpan.FromSeconds(50);
    /// <summary>A sizeable airport, the kind a listener knows: what positions are told from.</summary>
    public const int LandmarkRunwayFt = 5000;

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 5000 };
    private readonly Func<int> _vaId;
    private readonly Func<IAirportDataProvider?> _airports;
    private readonly Func<string?> _myName;
    private readonly Func<string?> _myBookedNumber;
    private readonly Action<string> _say;
    /// <summary>Other pilots' flights that have just left the Flight Monitor (never the pilot's own).</summary>
    public event Action<IReadOnlyList<FsaLiveFlight>>? OtherFlightsEnded;

    private readonly Func<bool> _speakNotices;
    private readonly Func<Task<string?>> _airlinePage;
    private readonly FsaLiveChanges _changes = new();
    private readonly FsaStartsSaid _startsSaid = new();
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    private readonly Dictionary<(int, int), Airport?> _airportAt = new();
    private List<FsaLivePhase>? _phases;
    private DateTime _phasesAt = DateTime.MinValue;
    private DateTime _airlinePageAt = DateTime.MinValue;
    private DateTime _lastRead = DateTime.MinValue;
    private bool _busy;
    private bool _disposed;

    /// <summary>The flights as last read, each with where it is; null until the first read succeeds.</summary>
    public IReadOnlyList<FsaLiveFlights.Placed>? Flights { get; private set; }
    /// <summary>When <see cref="Flights"/> was read (UTC).</summary>
    public DateTime FlightsAtUtc { get; private set; }
    /// <summary>Why the last read failed; null after a good read.</summary>
    public string? LastError { get; private set; }
    /// <summary>The pilot's own flight on the map, or null. Worked out when asked, from the pilot's name and booking
    /// as they are NOW: a read made at start-up, before the sign-in and the booking were known, would otherwise
    /// leave the pilot listed among the others ("Also flying: Declan Webster") until the next read, a minute or two on.</summary>
    public FsaLiveFlights.Placed? Mine => Flights is { } all ? FsaLiveFlights.MinePlaced(all, _myName(), _myBookedNumber()) : null;

    /// <summary>The airline's booked flights that have not started ("in the hangar"); null until the tab first
    /// reads them, and without a sign-in (they are on the crew centre's pages only).</summary>
    public IReadOnlyList<FsaBookedLive>? Booked { get; private set; }
    /// <summary>The airline's last flights (its crew-centre page, signed in); null until read or without a sign-in.</summary>
    public IReadOnlyList<FsaRecentFlight>? Recent { get; private set; }
    /// <summary>Who booked each hangar flight and with what, by <see cref="FsaBookedPilots.Key"/> (the airline page's
    /// "Flight booked" pilots and their profiles); empty until read, and a flight is missing when it could not be told.</summary>
    public IReadOnlyDictionary<string, FsaBookedBy> BookedBy { get; private set; } = new Dictionary<string, FsaBookedBy>();
    /// <summary>Reads one pilot's profile page (website, signed in); set by the service. Null: who booked is not looked up.</summary>
    public Func<int, Task<string?>>? ProfilePage { get; set; }
    /// <summary>The airline's aircraft for telling which one a pilot booked, without the API (the website export, read
    /// again when older than the given time, else the kept list); set by the service.</summary>
    public Func<DateTime, Task<IReadOnlyList<FsaAircraft>?>>? Fleet { get; set; }
    /// <summary>This pilot's own id and booked aircraft's registration (their own booking is named "you").</summary>
    public Func<(int pilotId, int aircraftId, string registration)>? Own { get; set; }
    /// <summary>A flight's scheduled departure and arrival from the airline's schedule already held (flight number, both
    /// airports); set by the service. Never a request.</summary>
    public Func<string, string, string, (string dep, string arr)?>? Schedule { get; set; }
    private readonly Dictionary<int, (FsaProfileBooking? booking, DateTime at)> _profiles = new();
    private HashSet<int> _bookedPilots = new();
    private DateTime _bookedPilotsChangedAt = DateTime.MinValue;
    private Dictionary<int, string> _pilotNames = new();
    /// <summary>A booked pilot's profile is read again once older than this (they may have booked something else)...</summary>
    private static readonly TimeSpan ProfileAgainAfter = TimeSpan.FromMinutes(5);
    /// <summary>...and this soon when it showed no booking yet, though the pilot list said there is one.</summary>
    private static readonly TimeSpan EmptyProfileAgainAfter = TimeSpan.FromSeconds(50);
    /// <summary>The airline's name ("BVI virtual"), from a flight or the airline's page; null until known.</summary>
    public string? AirlineName { get; private set; }

    /// <summary>The Live flights tab is shown: read every minute, with the phases and the booked flights.</summary>
    public bool TabShown { get; set; }
    /// <summary>The pilot is flying: read every minute so the In flight list's live-map line keeps up.</summary>
    public bool OwnFlightWatched { get; set; }
    /// <summary>The phase the pilot's FS Airlines client is reporting now (its log), or null: shown for their own
    /// flight in place of the website's, which lags.</summary>
    public Func<string?>? MyLivePhase { get; set; }

    /// <summary>Another pilot's landing is said by its report, read out a minute later (the owner's competition news):
    /// the landed notice is then left out.</summary>
    public Func<bool>? ReportFollows { get; set; }

    public event Action? Updated;

    /// <summary>An airline flight started or ended (true when one ended): aircraft have moved, and an ended flight
    /// files a report. Never raised for the first read, which only sets the baseline.</summary>
    public event Action<bool>? FlightsChanged;

    /// <summary>Since when every read has succeeded (UTC); null after a failed read, until the next good one.</summary>
    public DateTime? CoverageSince { get; private set; }

    /// <summary>Two good reads further apart than this are not one unbroken watch (the PC slept, the timer stalled).</summary>
    public static readonly TimeSpan CoverageGap = TimeSpan.FromMinutes(6);

    /// <summary>The airline's flights are being watched now: reads succeeding, the last no more than a few minutes old.
    /// Changes are seen within two reads (a flight missing from one read is not yet called ended).</summary>
    public bool Watching => CoverageSince != null && DateTime.UtcNow - FlightsAtUtc <= CoverageGap;

    /// <summary>
    /// Pure: <see cref="CoverageSince"/> after a good read at <paramref name="now"/>. Unbroken coverage carries on; it
    /// starts again from this read when there was none, or when the previous good read is more than
    /// <see cref="CoverageGap"/> old: time passed with no read at all (the PC asleep) is not watched time, and a
    /// flight may have started or ended unseen in it.
    /// </summary>
    public static DateTime CoverageAfterGoodRead(DateTime? since, DateTime? previousGoodRead, DateTime now) =>
        since is DateTime s && previousGoodRead is DateTime prev && now - prev <= CoverageGap ? s : now;

    public FsaLiveTracker(Func<int> vaId, Func<IAirportDataProvider?> airports, Func<string?> myName, Func<string?> myBookedNumber,
        Action<string> say, Func<bool> speakNotices, Func<Task<string?>> airlinePage)
    {
        _vaId = vaId;
        _airports = airports;
        _myName = myName;
        _myBookedNumber = myBookedNumber;
        _say = say;
        _speakNotices = speakNotices;
        _airlinePage = airlinePage;
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("FSACompanion");
        _timer.Tick += async (_, _) => await TickAsync();
    }

    public void Start()
    {
        _timer.Start();
        _ = ReadAsync();   // the first read only sets the baseline for notices
    }

    private async Task TickAsync()
    {
        var every = TabShown || OwnFlightWatched ? WatchedEvery : BackgroundEvery;
        if (DateTime.UtcNow - _lastRead >= every) await ReadAsync();
    }

    /// <summary>Reads now (the Refresh button, F5, or the tab being opened on stale data); returns at once when a
    /// read is under way or the last one is only seconds old.</summary>
    public Task RefreshAsync(bool force = false)
    {
        // the tab opened on old phases (they are read only while the tab is shown): read now, or they are stale
        bool phasesStale = TabShown && Flights is { Count: > 0 } && DateTime.UtcNow - _phasesAt >= TabReadsEvery;
        if (force) { _airlinePageAt = DateTime.MinValue; _profiles.Clear(); }   // Refresh: the bookings too, not only the flights
        if (!force && !phasesStale && DateTime.UtcNow - _lastRead < RefreshNoSoonerThan && (!TabShown || Booked != null)) return Task.CompletedTask;
        return ReadAsync();
    }

    private async Task ReadAsync()
    {
        if (_busy || _disposed) return;
        int va = _vaId();
        if (va <= 0) return;
        _busy = true;
        _lastRead = DateTime.UtcNow;
        try
        {
            bool wantPhases = TabShown && DateTime.UtcNow - _phasesAt >= TabReadsEvery;
            string? myName = _myName(), booked = _myBookedNumber();
            var db = _airports();
            var result = await Task.Run(async () =>
            {
                var flights = FsaLiveFlights.ParseMap(await _http.GetStringAsync(FsaLiveFlights.MapUrl(va)).ConfigureAwait(false));
                List<FsaLivePhase>? phases = null;
                if (flights is { Count: > 0 } && wantPhases)
                {
                    try { phases = FsaLiveFlights.ParsePhases(await _http.GetStringAsync(FsaLiveFlights.PhasesUrl).ConfigureAwait(false)); }
                    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { Log.Info("live", $"phases: {ex.Message}"); }
                }
                return (flights, phases);
            }).ConfigureAwait(true);

            if (result.flights == null) { Fail("the Flight Monitor page did not have the expected map"); return; }
            if (result.phases != null) { _phases = result.phases; _phasesAt = DateTime.UtcNow; }
            bool pilotsRead = false;
            bool wantAirline = TabShown && DateTime.UtcNow - _airlinePageAt >= TabReadsEvery;
            if (wantAirline)
            {
                _airlinePageAt = DateTime.UtcNow;
                try
                {
                    if (await Task.Run(_airlinePage).ConfigureAwait(true) is { } page)
                    {
                        if (FsaLiveFlights.ParseRecent(page) is { } recent) Recent = recent;
                        if (FsaLiveFlights.ParseAirlineName(page, va) is { } name) AirlineName = name;
                        if (await Task.Run(() => FsaBookedPilots.ParsePilotList(page)).ConfigureAwait(true) is { } pilots) { TakePilotList(pilots); pilotsRead = true; }
                        else Log.Warn("live", "the airline page has no pilot list: the booked flights cannot be read");
                    }
                    else _airlinePageAt = DateTime.MinValue;   // not signed in yet: try again on the next read
                }
                catch (Exception ex) { Log.Info("live", $"airline page: {ex.Message}"); }
            }
            var merged = FsaLiveFlights.WithPhases(result.flights, DateTime.UtcNow - _phasesAt <= PhasesFreshFor ? _phases : null, Schedule);
            merged = FsaLiveFlights.WithOwnPhase(merged, myName, booked, MyLivePhase?.Invoke());
            // positions are worked out off the UI thread: a few database look-ups per flight
            bool haveDb = db is { DatabaseExists: true };
            var placed = await Task.Run(() =>
            {
                // the world map (cities, countries, seas) is loaded once, here off the UI thread; an airport within
                // 5 miles (a flight still on the ground) is named from the navigation database
                var world = WorldPlaces.Default;
                Func<double, double, string>? where = world != null
                    ? (lat, lon) => world.Describe(lat, lon, haveDb ? db!.NearestAirport(lat, lon, 5, LandmarkRunwayFt) : null)
                    : haveDb ? (lat, lon) => FsaLiveFlights.WhereFromAirports(lat, lon, (a, o, r) => db!.NearestAirport(a, o, r, LandmarkRunwayFt))
                    : null;
                return merged.Select(f => FsaLiveFlights.Place(f, where,
                    (lat, lon) => AirportAt(db, lat, lon))).ToList();
            }).ConfigureAwait(true);

            bool IsMine(FsaLiveFlight f) => ReferenceEquals(FsaLiveFlights.Mine(new[] { f }, myName, booked), f);
            var (started, ended) = _changes.Step(result.flights);
            // "back in the hangar" is said only from bookings read now, never from older ones: a flight gone far from its
            // destination has its pilot's profile looked at once
            var stopped = ended.Where(f => !(f.ArrLat is double a && f.ArrLon is double b && FsaLiveFlights.DistanceNm(f.Lat, f.Lon, a, b) <= FsaLiveFlights.LandedWithinNm)).ToList();
            IReadOnlyList<FsaBookedLive>? bookedNow = stopped.Count > 0 ? await BookedAgainAsync(stopped).ConfigureAwait(true) : null;
            foreach (var f in result.flights) if (f.Airline.Length > 0) AirlineName = f.Airline;
            // a flight that drops off the map and comes back (its tracker froze, a read missed it) is the same flight:
            // "has started" is said once, not at every return (2026-11-30: four times for one flight)
            var newlyStarted = started.Where(f => IsMine(f) || _startsSaid.FirstSaid(f, DateTime.UtcNow)).ToList();
            if (newlyStarted.Count < started.Count) Log.Info("live", $"back on the map, not announced again: {started.Count - newlyStarted.Count}");
            foreach (var f in ended)
                if (f.ArrLat is double la && f.ArrLon is double lo && FsaLiveFlights.DistanceNm(f.Lat, f.Lon, la, lo) <= FsaLiveFlights.LandedWithinNm)
                    _startsSaid.Landed(f);
            if (_speakNotices())
                foreach (var line in FsaLiveFlights.Notices(newlyStarted, ended, IsMine, ShortTypeName, f => FsaLiveFlights.IsBookedAgain(f, bookedNow), ReportFollows?.Invoke() == true))
                {
                    Log.Info("live", "said: " + line);
                    _say(line);
                }

            // (before FlightsAtUtc moves on: it is still the previous good read here)
            CoverageSince = CoverageAfterGoodRead(CoverageSince, Flights != null ? FlightsAtUtc : null, DateTime.UtcNow);
            Flights = placed;
            FlightsAtUtc = DateTime.UtcNow;
            LastError = null;
            var othersEnded = ended.Where(f => !IsMine(f)).ToList();
            // "ended" for the airline's log means ANOTHER pilot's flight: this pilot's own report already made the
            // log be read again when it was filed, and forgetting it twice more cost a read each for nothing
            if (started.Count + ended.Count > 0) FlightsChanged?.Invoke(othersEnded.Count > 0);
            if (started.Count + ended.Count > 0) Log.Info("live", $"started {started.Count}, ended {ended.Count}, flying {placed.Count}");
            if (othersEnded.Count > 0) OtherFlightsEnded?.Invoke(othersEnded);
            Raise();
            // the booked flights: after the flights are shown, so the live list never waits for the profile pages (a
            // first look reads one per booked pilot, a few seconds; later ones only what changed)
            if (TabShown && pilotsRead && !_disposed)
            {
                try { await UpdateBookedAsync().ConfigureAwait(true); }
                catch (Exception ex) { Log.Info("live", $"booked flights: {ex.Message}"); }
                Raise();
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Fail("FS Airlines' website did not answer");
            Log.Info("live", $"read: {ex.Message}");
        }
        catch (Exception ex)
        {
            Fail("the Flight Monitor could not be read");
            Log.Warn("live", $"read: {ex.Message}");
        }
        finally { _busy = false; }
    }

    /// <summary>The pilot list just read: who has a flight booked now. A pilot no longer booked is forgotten.</summary>
    private void TakePilotList(List<FsaPilotState> pilots)
    {
        _pilotNames = pilots.GroupBy(p => p.PilotId).ToDictionary(g => g.Key, g => g.First().Name);
        var booked = pilots.Where(p => p.HasBooked).Select(p => p.PilotId).ToHashSet();
        if (!booked.SetEquals(_bookedPilots)) _bookedPilotsChangedAt = DateTime.UtcNow;
        _bookedPilots = booked;
        foreach (int id in _profiles.Keys.Where(id => !booked.Contains(id)).ToList()) _profiles.Remove(id);
    }

    /// <summary>
    /// The airline's booked flights and who booked each: reads the profile of every "Flight booked" pilot not yet read,
    /// or read some minutes ago (the booking may have changed), four at a time, off the UI thread; then the aircraft from
    /// the fleet (website export, read again when a pilot booked since it was read). Website pages only, never the API,
    /// and only while the Live flights tab is shown.
    /// </summary>
    private async Task UpdateBookedAsync()
    {
        if (ProfilePage is not { } read) return;
        if (_bookedPilots.Count == 0) { Booked = Array.Empty<FsaBookedLive>(); BookedBy = new Dictionary<string, FsaBookedBy>(); return; }
        var now = DateTime.UtcNow;
        var toRead = _bookedPilots.Where(id => !_profiles.TryGetValue(id, out var p) || now - p.at >= (p.booking == null ? EmptyProfileAgainAfter : ProfileAgainAfter))
            .Take(12).ToList();
        if (toRead.Count > 0)
        {
            using var gate = new SemaphoreSlim(4);
            var read1 = await Task.Run(() => Task.WhenAll(toRead.Select(async id =>
            {
                await gate.WaitAsync().ConfigureAwait(false);
                try
                {
                    string? page = await read(id).ConfigureAwait(false);
                    return (id, booking: FsaBookedPilots.ParseProfileBooking(id, page), ok: page != null);
                }
                catch (Exception ex) { Log.Info("live", $"profile {id}: {ex.Message}"); return (id, booking: (FsaProfileBooking?)null, ok: false); }
                finally { gate.Release(); }
            }))).ConfigureAwait(true);
            foreach (var r in read1.Where(r => r.ok)) _profiles[r.id] = (r.booking, DateTime.UtcNow);
            Log.Info("live", $"booked pilots: read {read1.Count(r => r.ok)} of {toRead.Count} profiles, {read1.Count(r => r.booking != null)} with a booked flight");
        }
        var bookings = _profiles.Values.Select(p => p.booking).OfType<FsaProfileBooking>().ToList();
        // pilots have flights booked but none could be read: not known, never "no flights booked"
        if (bookings.Count == 0) { Booked = null; BookedBy = new Dictionary<string, FsaBookedBy>(); return; }
        var rows = FsaBookedPilots.Rows(bookings);
        IReadOnlyList<FsaAircraft>? fleet = null;
        if (Fleet is { } f)
            try { fleet = await f(_bookedPilotsChangedAt).ConfigureAwait(true); }
            catch (Exception ex) { Log.Info("live", $"fleet for bookings: {ex.Message}"); }
        var own = Own?.Invoke() ?? (0, 0, "");
        var names = _pilotNames;
        var by = await Task.Run(() => FsaBookedPilots.Match(rows, bookings, names, fleet, own.pilotId, own.aircraftId, own.registration)).ConfigureAwait(true);
        Booked = rows;
        BookedBy = by;
    }

    /// <summary>The bookings, read now, of the pilots whose flights just left the map far from their destination; null
    /// when they could not be read (not signed in, no answer).</summary>
    private async Task<IReadOnlyList<FsaBookedLive>?> BookedAgainAsync(IReadOnlyList<FsaLiveFlight> stopped)
    {
        if (ProfilePage is not { } read) return null;
        try
        {
            return await Task.Run(async () =>
            {
                if (FsaBookedPilots.ParsePilotList(await _airlinePage().ConfigureAwait(false)) is not { } pilots) return null;
                var bookings = new List<FsaProfileBooking>();
                foreach (var p in pilots.Where(p => p.HasBooked && stopped.Any(f => string.Equals(f.Pilot.Trim(), p.Name.Trim(), StringComparison.OrdinalIgnoreCase))))
                    if (FsaBookedPilots.ParseProfileBooking(p.PilotId, await read(p.PilotId).ConfigureAwait(false)) is { } b) bookings.Add(b);
                return (IReadOnlyList<FsaBookedLive>?)FsaBookedPilots.Rows(bookings);
            }).ConfigureAwait(true);
        }
        catch (Exception ex) { Log.Info("live", $"booked check: {ex.Message}"); return null; }
    }

    private void Fail(string why)
    {
        LastError = why;
        CoverageSince = null;   // a change may go unseen until reads succeed again
        Raise();
    }

    private void Raise()
    {
        if (_disposed) return;
        if (_ui != null && SynchronizationContext.Current is not WindowsFormsSynchronizationContext) _ui.Post(_ => { if (!_disposed) Updated?.Invoke(); }, null);
        else Updated?.Invoke();
    }

    /// <summary>The airport at a departure or arrival point, remembered (the points do not move).</summary>
    private Airport? AirportAt(IAirportDataProvider? db, double lat, double lon)
    {
        if (db == null) return null;
        var key = ((int)Math.Round(lat * 100), (int)Math.Round(lon * 100));
        lock (_airportAt)
            if (_airportAt.TryGetValue(key, out var known)) return known;
        var a = db.NearestAirport(lat, lon, 3, 0);
        lock (_airportAt) _airportAt[key] = a;
        return a;
    }

    /// <summary>"A350-900 (A359)"; a code that is its own name ("A320") is said once, not "A320 (A320)".</summary>
    public static string AircraftTypeName(string icao)
    {
        string name = Forms.AircraftTypes.Name(icao);
        return name.Equals($"{icao} ({icao})", StringComparison.OrdinalIgnoreCase) ? icao : name;
    }

    /// <summary>"A350-900" alone, for the lists and the spoken notices (one name, not name and code); an unknown
    /// code is said as it is.</summary>
    public static string ShortTypeName(string icao)
    {
        string name = Forms.AircraftTypes.Name(icao);
        string suffix = $" ({icao})";
        return name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? name[..^suffix.Length] : name;
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Stop();
        _timer.Dispose();
        _http.Dispose();
    }
}
