using System.Net.Http;
using FsaCompanion.Infrastructure;
using FsaCompanion.NavData;

namespace FsaCompanion.Services;

/// <summary>
/// Keeps the airline's flights on FS Airlines' public Flight Monitor up to date — the website's own pages, never
/// the API, so it costs none of the key's allowance. One small page (the airline's map, a few kilobytes) every two
/// minutes in the background, every minute while someone is looking (the Live flights tab, or the pilot's own
/// flight); the bigger table page (every airline's flights, for the phase and times) only while the Live flights
/// tab is shown. The network and the database work run off the UI thread; <see cref="Updated"/> is raised on it.
/// </summary>
public sealed class FsaLiveTracker : IDisposable
{
    public static readonly TimeSpan BackgroundEvery = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan WatchedEvery = TimeSpan.FromMinutes(1);
    /// <summary>A Refresh press reads again only when the last read is older than this.</summary>
    public static readonly TimeSpan RefreshNoSoonerThan = TimeSpan.FromSeconds(15);
    /// <summary>The table's phases are shown only while younger than this: the table is read only while the Live
    /// flights tab is shown, so an older copy is a phase from before the tab was last closed (a flight "Taxi" in the
    /// cruise). No phase is better than a wrong one.</summary>
    public static readonly TimeSpan PhasesFreshFor = TimeSpan.FromMinutes(3);
    /// <summary>The table is read again once older than this (while the tab is shown).</summary>
    private static readonly TimeSpan TableEvery = TimeSpan.FromSeconds(50);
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
    private List<FsaLiveRow>? _rows;
    private DateTime _rowsAt = DateTime.MinValue;
    private DateTime _airlinePageAt = DateTime.MinValue;
    /// <summary>The airline's page (last flights, pilots) is read at most this often, and only while the tab is shown.</summary>
    public static readonly TimeSpan AirlinePageEvery = TimeSpan.FromMinutes(5);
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

    /// <summary>The airline's booked flights that have not started ("in the hangar"); null until the tab first reads them.</summary>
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
    private readonly Dictionary<int, (FsaProfileBooking? booking, DateTime at)> _profiles = new();
    private HashSet<int> _bookedPilots = new();
    private DateTime _bookedPilotsChangedAt = DateTime.MinValue;
    private Dictionary<int, string> _pilotNames = new();
    /// <summary>A profile whose booking matches no hangar flight is read again no sooner than this.</summary>
    private static readonly TimeSpan ProfileAgainAfter = TimeSpan.FromSeconds(60);
    /// <summary>A hangar flight nobody could be matched to reads the airline page again, but no sooner than this.</summary>
    private static readonly TimeSpan PilotListAgainAfter = TimeSpan.FromSeconds(60);
    /// <summary>The airline's name ("BVI virtual"), from a flight or the airline's page; null until known.</summary>
    public string? AirlineName { get; private set; }

    /// <summary>The Live flights tab is shown: read every minute, with the table for phases and times.</summary>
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
        // the tab opened on an old table (it is read only while the tab is shown): read now, or its phases are stale
        bool tableStale = TabShown && DateTime.UtcNow - _rowsAt >= TableEvery;
        if (!force && !tableStale && DateTime.UtcNow - _lastRead < RefreshNoSoonerThan && (!TabShown || Booked != null)) return Task.CompletedTask;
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
            bool wantTable = TabShown && DateTime.UtcNow - _rowsAt >= TableEvery;
            string? myName = _myName(), booked = _myBookedNumber();
            var db = _airports();
            var result = await Task.Run(async () =>
            {
                var flights = FsaLiveFlights.ParseMap(await _http.GetStringAsync(FsaLiveFlights.MapUrl(va)).ConfigureAwait(false));
                List<FsaLiveRow>? rows = null;
                List<FsaBookedLive>? booked = null;
                if (flights != null && wantTable)
                {
                    // one page carries both the phases of the flights in the air and the booked flights
                    try
                    {
                        string table = await _http.GetStringAsync(FsaLiveFlights.TableUrl(va)).ConfigureAwait(false);
                        rows = FsaLiveFlights.ParseTable(table);
                        booked = FsaLiveFlights.ParseBooked(table, va);
                    }
                    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { Log.Info("live", $"table: {ex.Message}"); }
                }
                return (flights, rows, booked);
            }).ConfigureAwait(true);

            if (result.flights == null) { Fail("the Flight Monitor page did not have the expected map"); return; }
            if (result.rows != null) { _rows = result.rows; _rowsAt = DateTime.UtcNow; }
            if (result.booked != null) Booked = result.booked;
            // a hangar flight nobody is matched to yet (just booked): the pilot list is read again sooner, so its
            // "Flight booked" mark can say who
            bool unmatched = ProfilePage != null && Booked is { Count: > 0 } bk && bk.Any(r => !BookedBy.ContainsKey(FsaBookedPilots.Key(r)));
            bool wantAirline = TabShown && (DateTime.UtcNow - _airlinePageAt >= AirlinePageEvery
                                            || (unmatched && DateTime.UtcNow - _airlinePageAt >= PilotListAgainAfter));
            if (wantAirline)
            {
                _airlinePageAt = DateTime.UtcNow;
                try
                {
                    if (await Task.Run(_airlinePage).ConfigureAwait(true) is { } page)
                    {
                        if (FsaLiveFlights.ParseRecent(page) is { } recent) Recent = recent;
                        if (FsaLiveFlights.ParseAirlineName(page, va) is { } name) AirlineName = name;
                        if (await Task.Run(() => FsaBookedPilots.ParsePilotList(page)).ConfigureAwait(true) is { } pilots) TakePilotList(pilots);
                    }
                    else _airlinePageAt = DateTime.MinValue;   // not signed in yet: try again on the next read
                }
                catch (Exception ex) { Log.Info("live", $"airline page: {ex.Message}"); }
            }
            var merged = FsaLiveFlights.WithTable(result.flights, DateTime.UtcNow - _rowsAt <= PhasesFreshFor ? _rows : null);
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
            // "back in the hangar" is said only from a booked list read now, never from an older one
            IReadOnlyList<FsaBookedLive>? bookedNow = result.booked;
            // a flight gone far from its destination: one look at the booked list says whether it is back in the hangar
            if (ended.Any(f => !(f.ArrLat is double a && f.ArrLon is double b && FsaLiveFlights.DistanceNm(f.Lat, f.Lon, a, b) <= FsaLiveFlights.LandedWithinNm))
                && result.booked == null)
            {
                try
                {
                    string table = await Task.Run(() => _http.GetStringAsync(FsaLiveFlights.TableUrl(va))).ConfigureAwait(true);
                    // (not read: an old list may still hold the flight from before it started, so none is used)
                    if (FsaLiveFlights.ParseBooked(table, va) is { } again) Booked = bookedNow = again;
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { Log.Info("live", $"booked check: {ex.Message}"); }
            }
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
            // who booked the hangar flights: after the flights are shown, so the live list never waits for the
            // profile pages (a first look reads one per booked pilot, a few seconds; later ones only what changed)
            if (TabShown && result.booked != null && !_disposed)
            {
                try { await UpdateBookedByAsync().ConfigureAwait(true); }
                catch (Exception ex) { Log.Info("live", $"booked by: {ex.Message}"); }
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
    /// Works out who booked each hangar flight: reads the profile of every "Flight booked" pilot not yet read, or whose
    /// booking matched no hangar flight a minute or more ago (it may have changed), four at a time, off the UI thread;
    /// then the aircraft from the fleet (website export, read again when a pilot booked since it was read). Website
    /// pages only, never the API, and only while the Live flights tab is shown.
    /// </summary>
    private async Task UpdateBookedByAsync()
    {
        if (ProfilePage is not { } read || Booked is not { } rows) return;
        if (rows.Count == 0) { BookedBy = new Dictionary<string, FsaBookedBy>(); return; }
        var now = DateTime.UtcNow;
        var toRead = _bookedPilots.Where(id => !_profiles.TryGetValue(id, out var p)
                                               || (now - p.at >= ProfileAgainAfter && (p.booking is not { } b || !rows.Any(r => FsaBookedPilots.Matches(r, b)))))
            .Take(12).ToList();
        if (toRead.Count > 0)
        {
            using var gate = new SemaphoreSlim(4);
            var read1 = await Task.Run(() => Task.WhenAll(toRead.Select(async id =>
            {
                await gate.WaitAsync().ConfigureAwait(false);
                try { return (id, booking: FsaBookedPilots.ParseProfileBooking(id, await read(id).ConfigureAwait(false)), ok: true); }
                catch (Exception ex) { Log.Info("live", $"profile {id}: {ex.Message}"); return (id, booking: (FsaProfileBooking?)null, ok: false); }
                finally { gate.Release(); }
            }))).ConfigureAwait(true);
            foreach (var r in read1.Where(r => r.ok)) _profiles[r.id] = (r.booking, DateTime.UtcNow);
            Log.Info("live", $"booked pilots: read {read1.Count(r => r.ok)} profiles, {read1.Count(r => r.booking != null)} with a booked flight");
        }
        var bookings = _profiles.Values.Select(p => p.booking).OfType<FsaProfileBooking>().ToList();
        IReadOnlyList<FsaAircraft>? fleet = null;
        if (Fleet is { } f && bookings.Count > 0)
            try { fleet = await f(_bookedPilotsChangedAt).ConfigureAwait(true); }
            catch (Exception ex) { Log.Info("live", $"fleet for bookings: {ex.Message}"); }
        var own = Own?.Invoke() ?? (0, 0, "");
        var names = _pilotNames;
        BookedBy = await Task.Run(() => FsaBookedPilots.Match(rows, bookings, names, fleet, own.pilotId, own.aircraftId, own.registration)).ConfigureAwait(true);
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
