using System.Globalization;
using FsaCompanion.Accessibility;
using FsaCompanion.NavData;
using FsaCompanion.Infrastructure;
using FsaCompanion.Sim;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>
/// BA's FS Airlines support, switched on in Settings (off by default). While the FSAirlines client runs it:
/// follows the client's log and speaks the flight's events; reads the client's Flying page for new penalties;
/// runs the <see cref="FsaPenaltyGuard"/> on its own 1 Hz sim frame; corrects the client's accessibility labels;
/// and gives the FS Airlines window the website (API) data. Everything spoken is QUEUED, never interrupting —
/// taxi and landing guidance outrank it. Runs on the UI thread (a WinForms timer); API calls are awaited from it.
/// </summary>
public sealed partial class FsAirlinesService : IDisposable
{
    private readonly ScreenReaderAnnouncer _announcer;
    private readonly SimConnectManager _sim;
    private readonly Func<IAirportDataProvider?> _airports;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private readonly FsaLogWatcher _log = new();
    public FsaPenaltyGuard Guard { get; } = new();
    public FsaApiClient Api { get; }
    public FsaOcr Ocr { get; } = new();
    public FsaWebsite Web { get; } = new();

    private IntPtr _client;
    private bool _guardRunning;
    private string? _lastPhase;
    /// <summary>The flight ended without a report (an abort, or the client resetting): the client may go on logging
    /// "Boarding" uploads afterwards (2026-10-30), which must not start a flight again. Cleared by "Flight started!"
    /// or an airborne phase (Continue Flight).</summary>
    private bool _endedWithoutReport;
    /// <summary>The report failed to upload this flight: a reset after it is the pilot saving or leaving the report,
    /// not a lost flight.</summary>
    private bool _reportUploadFailed;
    private readonly FsaPhaseSpeech _phaseSpeech = new();

    /// <summary>The flight debrief's black box: the sim's figures once a second during a flight (FlightRecorder).</summary>
    public FlightRecorder Recorder { get; } = new();

    /// <summary>The flight just filed, as the client's log told it: its touchdown rate and penalties (for the debrief;
    /// the live fields are cleared when the next flight starts).</summary>
    public int? FiledTouchdownFpm { get; private set; }
    public IReadOnlyList<string> FiledPenalties { get; private set; } = Array.Empty<string>();
    private HashSet<int> _lastControlIds = new();
    private readonly HashSet<string> _penaltiesSpoken = new(StringComparer.OrdinalIgnoreCase);
    // this flight, for the Flight tab's In flight view (reset when a flight starts)
    private readonly List<string> _logPenalties = new();
    private readonly List<(DateTime Utc, string Text)> _warnings = new();
    private int? _touchdownFpm;
    private FsaPage? _flyingPage;
    private bool _divertPageSeen;
    private DateTime _lastPenaltyScan = DateTime.MinValue;
    private DateTime _lastServerWarning = DateTime.MinValue;
    private bool _readingPage;
    private int _tick;
    private readonly FsaHangWatch _hangWatch = new();
    private readonly FsaEndFlight _endFlight = new();

    /// <summary>The client is sending the report now: pressing its buttons again does nothing but queue up.</summary>
    public bool ReportSending => _endFlight.Sending;
    private readonly FsaCapturePolicy _capture = new();

    /// <summary>In flight the client's window is captured only with a reason (see <see cref="FsaCapturePolicy"/>).</summary>
    /// Only on the client's Flying page, where every line has another source (the sim, the client's log): any
    /// other page shown during a flight (Divert, the end-of-flight pages) is read as freely as before.
    /// Also when the text reader cannot read at all (no English reading pack, or its helper failing): a picture
    /// nothing can read is not taken every poll for the whole flight.
    public bool CapturesNeedReason => Guard.FlightActive
        && (_lastOcrPage?.Title.StartsWith("Fly", StringComparison.OrdinalIgnoreCase) == true || OcrCannotRead);

    private bool OcrCannotRead => _lastOcrPage == null && Ocr.Problem is FsaOcr.OcrProblem.NoLanguage or FsaOcr.OcrProblem.HelperFailed;
    /// <summary>In flight: a reason to read the client's page again is open (or the safety net is due).</summary>
    public bool PageReadDue => _capture.Due(DateTime.UtcNow);
    public void WantPageRead() => _capture.Want(DateTime.UtcNow);
    private bool _tickBusy;
    private FsaClientWindow.FsaDialog? _dialog;
    private FsaPage? _lastOcrPage;
    private string _lastRelabelKey = "";

    /// <summary>The client's open message box ("Abort flight?"), shown and answered on the Flight tab.</summary>
    public FsaClientWindow.FsaDialog? CurrentDialog => _dialog;

    private FsaPage? _lastPage;
    private DateTime _lastPageUtc = DateTime.MinValue;

    // ---------------- website session + caches ----------------
    public FsaPilot? Pilot { get; private set; }
    private List<FsaRoute>? _routes;
    private List<FsaAircraft>? _aircraft;
    private List<FsaFleet>? _fleets;
    private DateTime _routesAt, _aircraftAt;
    public FsaBookedFlight? Booked { get; private set; }

    /// <summary>The booking the last uploaded report was for (set as the report is uploaded, before
    /// <see cref="Booked"/> is cleared), for whatever moves on after the flight (the roster).</summary>
    public FsaBookedFlight? LastFlownBooking { get; private set; }

    public event EventHandler? StateChanged;

    /// <summary>Raised (UI thread) when the client has uploaded a flight's report: the flight is over.</summary>
    public event Action? FlightReportUploaded;

    /// <summary>Raised (UI thread) once a started FS Airlines flight's destination is known — MainForm sets BA's
    /// destination runway from it automatically.</summary>
    public event Action<string>? FlightDestinationKnown;
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;

    public FsAirlinesService(ScreenReaderAnnouncer announcer, SimConnectManager sim, Func<IAirportDataProvider?> airports)
    {
        _announcer = announcer;
        _sim = sim;
        _airports = airports;
        FsaOldLandingWeights.Remove();
        Api = new FsaApiClient(Credentials, Path.Combine(AppPaths.DataFolder, "apicache"));
        Api.BookingChanged += () => _lastFleetChangeUtc = DateTime.UtcNow;
        Api.Gate.Forgotten += OnGateForgotten;
        // what the gate forgets (the pilot booked, flew, filed a report), the parsed copies here forget too
        Api.Gate.Forgotten += functions =>
        {
            bool All(string f) => functions == null || functions.Contains(f);
            if (All("getRouteList")) _routesAt = DateTime.MinValue;
            if (All("getAircraftList")) _aircraftAt = DateTime.MinValue;
            if (All("getFlightReports")) _myFlightsAt = DateTime.MinValue;
            if (All("getBookedFlights")) { _noBookingAfterReport = false; _briefingRead = null; }   // the pilot booked or cancelled: read for real
        };
        // the shared key's allowance ran out: say once what still works; the gate answers from what it kept meanwhile
        Api.Gate.Blocked += until =>
        {
            Log.Warn("fsairlines", $"rate limit: holding back until {until:HH:mm} UTC");
            if (_rateLimitSaid) return;
            _rateLimitSaid = true;
            Post(() => Say("FS Airlines has used up FSA Companion's shared allowance for now. The airline's lists show what was " +
                           "last fetched, and FSA Companion tries again by itself. Booking, flight tracking and the penalty guard still work."));
        };
        _timer.Tick += (_, _) => Tick();
        _sim.FsaGuardDataReceived += OnGuardFrame;
        FsaClientWindow.Driven = WantPageRead;
        Vatsim.AirportAt = icao => _airports()?.GetAirport(icao) is { } a ? (a.Latitude, a.Longitude) : null;
        Vatsim.IsAirport = icao => _airports() is { } db ? db.GetAirport(icao) != null : icao.Length == 4;
        Live = new FsaLiveTracker(() => Credentials().vaId, airports,
            () => Pilot is { } p ? $"{p.Name} {p.Surname}".Trim() : null,
            () => Booked is { IsCharter: false } b ? b.Number : null,
            SayRoutine, () => Enabled && S.SpeakLiveFlightNotices,
            // the airline's own page (signed in, never the API); only once the pilot is known, since the page needs their id
            async () => HasLogin && Pilot is { } p ? (await Web.GetAirlinePageAsync(Credentials().vaId, p.PilotId, WebSignIn)).html : null);
        // the fleet and the airline's log change only when a flight starts or ends, which the Flight Monitor sees for
        // free: forget them then, and trust them otherwise (FsaCallGate.WatchedTtl)
        Api.Gate.WatchedSince = () => Live.Watching ? Live.CoverageSince : null;
        Api.AirlineLogStillCurrent = AirlineLogStillCurrentAsync;
        Api.AdjustFlights = flights => FsaFlightTimes.Apply(FsaFlightTimes.ApplyShared(flights, SharedCorrections()), Pilot?.PilotId ?? 0, FsaFlightTimes.Load(FlightTimesFile));
        _ = RefreshSharedCorrectionsAsync();
        Live.MyLivePhase = () => Guard.FlightActive ? _lastPhase : null;
        // a landing whose report will be read out (OnOtherFlightsEnded) is said by that report, not twice
        Live.ReportFollows = () => Enabled && S.SpeakCompetitionNews && HasLogin;
        // who booked the hangar flights: the pilots' profile pages and the aircraft export, website only (never the API)
        Live.ProfilePage = async id => HasLogin && Pilot != null ? (await Web.GetProfilePageAsync(Credentials().vaId, id, WebSignIn)).html : null;
        Live.Fleet = async since => (await FleetFromWebsiteAsync(refresh: _fleetCsvAt < since).ConfigureAwait(true)) ?? Api.ParseKeptAircraftList();
        Live.Own = () => (Pilot?.PilotId ?? 0, Booked?.AircraftId ?? 0, Booked?.Aircraft?.Registration ?? "");
        // the new website's feed has no times: the schedule already held gives them (a route added since it was read has
        // none until it is read again)
        Live.Schedule = (number, dep, arr) =>
            _routes?.FirstOrDefault(r => string.Equals(r.Number.Trim(), number.Trim(), StringComparison.OrdinalIgnoreCase)
                                         && string.Equals(r.Dep, dep, StringComparison.OrdinalIgnoreCase) && string.Equals(r.Arr, arr, StringComparison.OrdinalIgnoreCase))
                is { TimesEstimated: false, DepTime: >= 0, ArrTime: >= 0 } t ? (t.DepTime.ToString("0000", CultureInfo.InvariantCulture), t.ArrTime.ToString("0000", CultureInfo.InvariantCulture)) : null;
        StartMessageWatch();
        Live.FlightsChanged += OnAirlineFlightsChanged;
        Live.OtherFlightsEnded += OnOtherFlightsEnded;
        Stands = new StandAdvisor(airports, sim, SayAfterListsSettle,
            () => (LastFrame ?? default, LastFrame is { } && (DateTime.UtcNow - _lastFrameUtc).TotalSeconds <= 10),
            () => StateChanged?.Invoke(this, EventArgs.Empty),
            AcarsStand, AcarsArrivalPointNm);
    }

    /// <summary>
    /// The website check behind <see cref="FsaApiClient.AirlineLogStillCurrent"/>: the airline's crew-centre page
    /// (signed in, never the API) lists its last flights; when they are the kept log's newest, nothing has been filed
    /// since. Given at most four seconds, so it never holds anything up; no answer, or any doubt, is false.
    /// </summary>
    private async Task<bool> AirlineLogStillCurrentAsync(string keptJson)
    {
        if (!HasLogin || Pilot is not { } p) return false;
        var read = Web.GetAirlinePageAsync(Credentials().vaId, p.PilotId, WebSignIn);
        if (await Task.WhenAny(read, Task.Delay(4000)).ConfigureAwait(false) != read) return false;
        var (html, _) = await read.ConfigureAwait(false);
        var recent = html == null ? null : FsaLiveFlights.ParseRecent(html);
        return await Task.Run(() => FsaLiveFlights.RecentMatchesLog(recent, keptJson)).ConfigureAwait(false);
    }

    private DateTime _lastFleetChangeUtc = DateTime.MinValue;
    private System.Windows.Forms.Timer? _reportFiledTimer;

    /// <summary>
    /// An airline flight started or ended on the Flight Monitor: aircraft have moved, so the kept fleet is forgotten;
    /// an ended flight files a report, so the airline's log is forgotten now and once more ten minutes later (the
    /// flight can leave the map a little before its report is on FS Airlines). Nothing is read here: whatever needs
    /// the fleet or the log next reads it then.
    /// </summary>
    private void OnAirlineFlightsChanged(bool ended)
    {
        _lastFleetChangeUtc = DateTime.UtcNow;
        Api.Gate.Forget("getAircraftList");
        if (!ended) return;
        Api.Gate.ExpireKey("getFlightReports", FsaApiClient.AirlineLogArgs);
        _reportFiledTimer?.Dispose();
        _reportFiledTimer = new System.Windows.Forms.Timer { Interval = 10 * 60 * 1000 };
        _reportFiledTimer.Tick += (_, _) =>
        {
            _reportFiledTimer?.Dispose();
            _reportFiledTimer = null;
            Api.Gate.ExpireKey("getFlightReports", FsaApiClient.AirlineLogArgs);
        };
        _reportFiledTimer.Start();
    }

    // ---------------- other pilots' reports ----------------

    private readonly List<(FsaLiveFlight flight, DateTime endedUtc)> _awaitedReports = new();
    private System.Windows.Forms.Timer? _otherReportTimer;
    private bool _checkingOtherReports;

    /// <summary>Report checks after an end: one minute (the report is usually filed before the flight leaves the
    /// map; Robin's BVI3480 was filed 3 minutes before), then once more at eleven minutes; then it is let go.</summary>
    private static readonly TimeSpan OtherReportFirstCheck = TimeSpan.FromMinutes(1), OtherReportLastCheck = TimeSpan.FromMinutes(11);

    /// <summary>
    /// Another pilot's flight left the live map: its report is looked for in the airline's log a minute later and
    /// said ("Robin Kipp's flight to Hong Kong is in: rating 100, landed at 85 feet per minute, earned the airline
    /// 10,360,850 v$. A butter landing!"). One airline-log read per finished flight (two if it is filed late); the
    /// Airline tab and the competition use that same read. Friendly competition news setting.
    /// </summary>
    private void OnOtherFlightsEnded(IReadOnlyList<FsaLiveFlight> ended)
    {
        if (!Enabled || !S.SpeakCompetitionNews || !HasLogin) return;
        foreach (var f in ended) _awaitedReports.Add((f, DateTime.UtcNow));
        ScheduleOtherReportCheck(OtherReportFirstCheck);
    }

    private readonly HashSet<string> _saidOtherReports = new(StringComparer.OrdinalIgnoreCase);
    private static string OtherReportKey(FsaAirlineFlight r) => $"{r.Pilot.Trim()}|{r.Number.Trim()}|{r.When:O}";

    private void ScheduleOtherReportCheck(TimeSpan after)
    {
        _otherReportTimer?.Dispose();
        _otherReportTimer = new System.Windows.Forms.Timer { Interval = (int)Math.Max(1000, after.TotalMilliseconds) };
        _otherReportTimer.Tick += async (_, _) =>
        {
            _otherReportTimer?.Dispose();
            _otherReportTimer = null;
            await CheckOtherReportsAsync();
        };
        _otherReportTimer.Start();
    }

    private async Task CheckOtherReportsAsync()
    {
        if (_checkingOtherReports || _awaitedReports.Count == 0) return;
        _checkingOtherReports = true;
        try
        {
            var now = DateTime.UtcNow;
            var late = OtherReportLastCheck - TimeSpan.FromSeconds(30);
            // a late check reads afresh: the first check's answer (without this flight in it) would otherwise be kept
            // (ANY late flight: another flight ending in between must not leave this one judged on the older copy)
            if (_awaitedReports.Any(a => now - a.endedUtc >= late))
                Api.Gate.ExpireKey("getFlightReports", FsaApiClient.AirlineLogArgs);
            var log = await Api.GetAirlineFlightsAsync(FsaApiClient.AirlineLogCount);
            if (!log.Ok || log.Data == null)
            {
                Log.Info("fsairlines", $"other pilots' reports: {log.Explain()}");
                // a flight past its last check is let go here too: left waiting, this method re-ran every 30 seconds
                // for as long as the read kept failing, each run a real call on the airline's shared key
                int gone = _awaitedReports.RemoveAll(a => now - a.endedUtc >= late);
                if (gone > 0) Log.Info("fsairlines", $"other pilots' reports: {gone} flight(s) given up on, the airline log could not be read");
                return;
            }
            foreach (var a in _awaitedReports.ToList())
            {
                // never a report already said: every charter shares one flight number, so a pilot's earlier
                // report would otherwise be read out again as this flight's
                var report = log.Data.FirstOrDefault(r => FsaCompetition.IsReportOf(r, a.flight.Pilot, a.flight.Number, a.endedUtc, IcaoOrNull(a.flight.From), FsaLiveFlights.Landed(a.flight) ? IcaoOrNull(a.flight.To) : null)
                                                          && !_saidOtherReports.Contains(OtherReportKey(r)));
                if (report != null)
                {
                    _saidOtherReports.Add(OtherReportKey(report));
                    _awaitedReports.Remove(a);
                    string line = FsaCompetition.OtherPilotReport(log.Data, report, a.flight.To, now, FsaLiveFlights.Landed(a.flight));
                    Log.Info("fsairlines", "other pilot's report: " + line);
                    string? challenge = await ChallengeNewsAsync(log.Data, report);
                    if (challenge != null) Log.Info("challenges", challenge);
                    // a tour flight is part of the same news: which leg it was, or the tour finished
                    if (await TourNewsAsync(log.Data, report) is { } tour)
                    {
                        Log.Info("tours", $"{report.Pilot}: {tour}");
                        line = $"{line} {tour}";
                    }
                    // in flight a message (the chime and "airline news"), not a long speech over the flying; a
                    // completed challenge is said in its own words either way
                    if (Enabled && S.SpeakCompetitionNews)
                    {
                        if (!AcarsNews(challenge == null ? line : $"{line} {challenge}", challenge)) SayRoutine(challenge == null ? line : $"{line} {challenge}");
                    }
                }
                else if (now - a.endedUtc >= late)
                {
                    _awaitedReports.Remove(a);
                    Log.Info("fsairlines", $"other pilot's report: none filed for {a.flight.Pilot} {a.flight.Number}");
                }
            }
        }
        catch (Exception ex) { Log.Warn("fsairlines", $"other pilots' reports: {ex.Message}"); }
        finally
        {
            _checkingOtherReports = false;
            if (_awaitedReports.Count > 0)
            {
                var due = _awaitedReports.Min(a => a.endedUtc) + OtherReportLastCheck - DateTime.UtcNow;
                ScheduleOtherReportCheck(due > TimeSpan.Zero ? due : TimeSpan.FromSeconds(30));
            }
        }
    }

    /// <summary>Whether an aircraft may have moved since <paramref name="sinceUtc"/>: an airline flight started or
    /// ended since then, or the Flight Monitor was not being watched all that time (so nobody can say).</summary>
    public bool FleetMayHaveChanged(DateTime sinceUtc) =>
        !Live.Watching || Live.CoverageSince > sinceUtc || _lastFleetChangeUtc > sinceUtc;

    /// <summary>Stand suggestions at both ends of the booked flight, checked against VATSIM (no FS Airlines calls).</summary>
    public StandAdvisor Stands { get; }

    /// <summary>The airline's flights on FS Airlines' public Flight Monitor (the website, never the API).</summary>
    public FsaLiveTracker Live { get; }

    private static UserSettings S => SettingsManager.Current;
    public static bool Enabled => S.FsAirlinesEnabled;
    public bool ClientRunning => FsaClientWindow.IsAlive(_client);

    /// <summary>
    /// The client aborted the flight (its Exit answered Yes, or one of its own rules), or shows its aborted-flight
    /// page. FS Airlines keeps such a flight IN PROGRESS until the client is started again and its Continue Flight
    /// or Delete Flight is pressed (seen 2026-11-29: BVI0948 still listed "Boarding" on the website and the live
    /// map minutes after the abort), so the booking's in-progress state is not believed while this is set. Cleared
    /// by a new flight, a filed report, the client's Flying page, or a booking read with nothing in progress.
    /// </summary>
    public bool AbortedPending { get; private set; }

    /// <summary>The client's aborted-flight page is showing (Continue Flight / Delete Flight): an abort is pending,
    /// also when FSA Companion was not running when it happened.</summary>
    /// <summary>After the client reset mid-flight: what FS Airlines now says about the booking (one read).</summary>
    /// <summary>The client lost the simulator: said a few seconds later, unless the client aborts the flight for it
    /// meanwhile (its abort line says the same, "aborted the flight: the client lost the simulator").</summary>
    private async Task SaySimLostUnlessAbortedAsync()
    {
        try
        {
            await Task.Delay(5000);
            if (Guard.FlightActive) Say("The FS Airlines client lost the simulator.");
        }
        catch (Exception ex) { Log.Info("fsairlines", $"sim lost: {ex.Message}"); }
    }

    private async Task RefreshBookingAfterResetAsync()
    {
        try
        {
            await Task.Delay(5000);
            StateChanged?.Invoke(this, EventArgs.Empty);   // the window re-reads the booking (the gate forgot it)
        }
        catch (Exception ex) { Log.Info("fsairlines", $"booking after reset: {ex.Message}"); }
    }

    public void MarkAborted()
    {
        if (AbortedPending) return;
        AbortedPending = true;
        _abortedAtUtc = DateTime.UtcNow;
        Log.Info("fsairlines", "aborted flight pending");
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The aborted flight is over (continued, deleted, or no longer in progress on FS Airlines).</summary>
    private DateTime _abortedAtUtc;
    /// <summary>The client's "Flight Aborted" box has been spoken: its later abort log line is not.</summary>
    private bool _abortBoxSpoken;

    /// <summary>The client's Flying page is showing: the flight is under way again — unless the abort was only a
    /// moment ago, when the client can still be painting the page it is about to leave.</summary>
    public void ClearAbortedFromFlyingPage()
    {
        if ((DateTime.UtcNow - _abortedAtUtc).TotalSeconds >= 20) ClearAborted();
    }

    public void ClearAborted()
    {
        _abortBoxSpoken = false;
        if (!AbortedPending) return;
        AbortedPending = false;
        Log.Info("fsairlines", "aborted flight cleared");
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
    public IntPtr ClientWindow => _client;

    /// <summary>The client is tracking a flight right now (closing FSA Companion would leave it without wake-ups).</summary>
    public bool TrackingFlight => Guard.FlightActive && ClientRunning;

    public static (int vaId, string key) Credentials()
    {
        int va = S.FsAirlinesVaId > 0 ? S.FsAirlinesVaId : FsaDefaults.VaId;
        string key = string.IsNullOrWhiteSpace(S.FsAirlinesApiKey) ? FsaDefaults.ApiKey : S.FsAirlinesApiKey.Trim();
        return (va, key);
    }

    public void Start()
    {
        _timer.Start();
        Live.Start();
    }

    /// <summary>Call after Settings change, and on a sim reconnect (the guard request must be re-issued).</summary>
    public void Refresh()
    {
        if (!Enabled) Detach(silent: true);
        else if (ClientRunning && _guardRunning) _sim.StartFsaGuardMonitoring();
    }

    private void Say(string text) => _announcer.AnnounceWithQueue(text);

    /// <summary>The text when it is an ICAO code (four letters or digits), else null: the live map's airports are only
    /// compared with a report's when they are codes, not names.</summary>
    private static string? IcaoOrNull(string? s) => s is { Length: 4 } && s.All(char.IsLetterOrDigit) ? s : null;

    /// <summary>How long stand news waits before it is spoken (<see cref="SayAfterListsSettle"/>).</summary>
    public const int StandSpeechDelayMs = 2500;

    /// <summary>
    /// Stand news goes into the Flight tab's lists (the arrival stand leads the In flight list) at the moment it is
    /// spoken. Inserting that line moves every line below it, so a pilot sitting in the list has their own line
    /// re-read by the screen reader, which cut the announcement off (2026-11-29, EKCH: shown, never heard). The
    /// news is spoken once the list has taken the line: the window's poll updates it within about a second.
    /// A one-shot window timer, not Post + Task.Delay: the advisor speaks from the window's thread (its frames arrive
    /// there and its awaits resume there), and the timer ticks on the thread that started it, which the speech
    /// queue's own timer needs. <see cref="_ui"/> may be null here, since this service is built before the window.
    /// </summary>
    private void SayAfterListsSettle(string text)
    {
        var timer = new System.Windows.Forms.Timer { Interval = StandSpeechDelayMs };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            timer.Dispose();
            Say(text);
        };
        timer.Start();
    }

    private bool _rateLimitSaid;

    private void Post(Action a)
    {
        if (_ui != null) _ui.Post(_ => a(), null);
        else a();
    }

    // ---------------- the 1 s loop ----------------

    /// <summary>
    /// Once a second. Everything that talks to the client's window (finding it, listing its controls, its message
    /// box) and reads its log runs on a WORKER thread — those calls wait on the client, and a busy client must
    /// never freeze BA (or NVDA with it). Only the results come back to the UI thread.
    /// </summary>
    private async void Tick()
    {
        if (!Enabled) return;
        // before the busy check: while the client is frozen sending the report, the look at its window below is slow
        SayEndFlight();
        if (_tickBusy) return;
        _tickBusy = true;
        try
        {
            _tick++;
            if (_phaseSpeech.Tick(DateTime.UtcNow) is { } settled && S.FsAirlinesSpeakEvents) Say($"FS Airlines: {settled}.");
            // the departure stand: checked against VATSIM every two minutes while a flight is booked and not started,
            // whether or not the window is open (the Booked flight list used to be the only thing that rechecked it,
            // so with FSA Companion in the tray a stand someone parked on was never noticed)
            if (_tick % 120 == 0 && Booked is { InProgressState: null } dep && !Guard.FlightActive) _ = Stands.DepartureLineAsync(dep);
            IntPtr known = _client;
            bool look = known != IntPtr.Zero || _tick % 3 == 0;   // look for a closed client every 3 s
            if (!look) return;
            var snap = await Task.Run(() =>
            {
                IntPtr w = FsaClientWindow.IsAlive(known) ? known : FsaClientWindow.Find();
                // the client writes its last lines ("Aborting flight in progress!") as it closes: read them once more,
                // or the abort is never seen and the flight stays "under way" here
                if (w == IntPtr.Zero)
                    return (w, (HashSet<int>?)null, (FsaClientWindow.FsaDialog?)null, known != IntPtr.Zero ? _log.ReadNewLines() : null, (int?)null, "");
                var controls = FsaClientWindow.Controls(w);
                var ids = controls.Select(c => c.Id).ToHashSet();
                int? exitId = controls.FirstOrDefault(c => c.Kind == FsaControlKind.Button && c.Text.Trim().Equals("Exit", StringComparison.OrdinalIgnoreCase))?.Id;
                var dlg = FsaClientWindow.FindDialog(w);
                var lines = w == known ? _log.ReadNewLines() : null;
                // what sends the report from its comment page: End flight again when it shows, else Next
                string send = controls.Where(c => c.Kind == FsaControlKind.Button && c.Enabled && c.Id is 9 or 10 && c.Text.Trim().Length > 0)
                    .OrderBy(c => c.Id).FirstOrDefault()?.Text.Trim() ?? "";
                return (w, ids, dlg, lines, exitId, send);
            });
            if (!Enabled) return;
            if (snap.w == IntPtr.Zero)
            {
                if (_client != IntPtr.Zero)
                {
                    if (snap.Item4 != null) foreach (var line in snap.Item4) OnLogEvent(FsaLogParser.Parse(line));
                    bool ours = StepPolicyExit(clientAlive: false, exitId: null);   // the client closed: was it our Exit?
                    Detach(silent: ours || PolicyExit.Current == FsaPolicyExit.Stage.Closed);
                }
                StepPolicyHold(clientAlive: false, ids: null);   // after a never-submit exit: the client is started again
                return;
            }
            if (snap.w != _client) Attach(snap.w, snap.Item2!);
            if (snap.Item4 != null)
                foreach (var line in snap.Item4)
                {
                    var e = FsaLogParser.Parse(line);
                    if (FsaCapturePolicy.IsReason(e, line, _lastPhase)) WantPageRead();   // before the event moves _lastPhase on
                    OnLogEvent(e);
                }
            // once a second: ends the client's wait for a window message, during which it tracks nothing
            FsaClientWindow.KeepTracking(snap.w);
            // the client going silent mid-flight (the 2-28 minute freezes): record what it and the network are doing
            _hangWatch.Step(snap.w, Guard.FlightActive, snap.Item4 is { Count: > 0 },
                () => _sim.IsConnected && _lastFrameUtc != default ? (DateTime.UtcNow - _lastFrameUtc).TotalSeconds : null);
            SayClientFreeze();
            WatchControls(snap.Item2!);
            _endFlight.OnPage(snap.Item2!.Contains(FsaClientCommentId), snap.Item6, DateTime.UtcNow);
            SayEndFlight();
            WatchLoginWhileHidden(snap.Item2!);
            KeepHidden();
            WatchDialog(snap.Item3);
            StepPolicyExit(clientAlive: true, exitId: snap.Item5);
            StepPolicyHold(clientAlive: true, ids: snap.Item2!);
            HoldClientButtons(snap.w);
            if (Guard.FlightActive && (DateTime.UtcNow - _lastPenaltyScan).TotalSeconds >= 15) _ = ScanPenaltiesAsync();
            StepOnTime();
            // the report comment is kept up from here as well as from the sim frames: with the simulator paused or
            // its link down there are no frames, and the lines must still be in the box at End flight
            if (Guard.FlightActive && (DateTime.UtcNow - _flightDataCheckedUtc).TotalSeconds >= 30) WriteFlightDataComment();
        }
        catch (Exception ex) { Log.Warn("fsairlines", $"tick: {ex.Message}"); }
        finally { _tickBusy = false; }
    }

    private void Attach(IntPtr window, HashSet<int> ids)
    {
        _client = window;
        FsaClientWindow.KeepTrackingContinuously(window);   // from now on, whatever this window is busy with
        _log.Attach();
        WantPageRead();
        _lastControlIds = ids;
        _dialog = null;
        _guardRunning = true;
        _sim.StartFsaGuardMonitoring();
        if (S.FsAirlinesFixClientLabels) _ = Task.Run(RelabelStatic);
        _ = Ocr.WarmAsync();
        _loginShownSince = null;
        // hidden in the tray when the setting says so (on by default, so it is not announced); left off the desktop
        // by a run that did not close cleanly while hiding is now off, it is put back
        if (!(S.FsAirlinesHideClient && HideClient()) && FsaClientWindow.IsOffDesktop(window))
            FsaClientWindow.ShowOnDesktop(window, null, activate: false);
        Say("FS Airlines client connected.");
        Log.Info("fsairlines", "client attached");
        FsaClientWindow.KeepFromBeingThrottled(window);   // shown or hidden, behind the simulator it looks like a background program
        // already running with its autosave on (FSA Companion sets it to None only when it starts the client): say so once
        if (S.FsAirlinesClientAutosaveOff && !_autosaveNoticeGiven
            && FsaClientWindow.Controls(window, visibleOnly: false).FirstOrDefault(c => c.Id == 303) is { SelectedIndex: > 0 } autosave)
        {
            _autosaveNoticeGiven = true;
            string mode = autosave.SelectedIndex < autosave.Items.Count ? autosave.Items[autosave.SelectedIndex] : "on";
            Log.Info("fsairlines", $"client autosave is {mode}");
            Say($"The FS Airlines client's autosave is set to {mode}. FSA Companion sets it to None when it starts the client, as a precaution against the client freezing. Close the client and FSA Companion starts it again with autosave off, or change Enable autosave in the client's Options.");
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
        _ = RestoreFlightFromLogAsync();
    }

    /// <summary>
    /// FSA Companion started, or found the client, in the middle of a flight: the log already written is read back
    /// so the touchdown rate FS Airlines recorded, the phase and the penalties are not lost (the touchdown matters
    /// most, and the client's own window can drop it after the parking brake is set). Silent: all of it was spoken
    /// when it happened. Trusted only when the website says this pilot has a flight in progress, so an old flight
    /// the log never finished (a client closed mid-flight) is not mistaken for this one, and never over a flight
    /// the live log has started since.
    /// </summary>
    private async Task RestoreFlightFromLogAsync()
    {
        try
        {
            var (path, offset) = _log.AttachedAt;
            if (path == null || offset <= 0) return;
            // what the live log adds while this waits on FS Airlines is kept, not overwritten by the read-back
            var penaltiesBefore = _logPenalties.ToList();
            int? touchdownBefore = _touchdownFpm;
            var soFar = FsaLogParser.FlightSoFar(await Task.Run(() => FsaLogWatcher.ReadHistory(path, offset)));
            if (soFar == null)
            {
                // the log's last flight is over (report, abort or reset) and none has started since: the client's
                // later "Boarding" lines must not start one here either (the flag lives in memory only, and a
                // restart of FSA Companion after an abort used to forget it and start a flight that did not exist)
                if (!Guard.FlightActive) _endedWithoutReport = true;
                return;
            }
            if (!HasLogin) return;
            // a kept answer made after Fly! already says the flight is in progress, and costs nothing (a restart
            // mid-flight, an update, used to read it again every time); only one that says otherwise, possibly kept
            // from before Fly!, is checked with FS Airlines
            var booked = await LoadBookedFlightAsync();
            if (!booked.Ok || booked.Data?.InProgressState == null)
                using (FsaCallGate.Fresh()) booked = await LoadBookedFlightAsync();
            if (!booked.Ok || booked.Data?.InProgressState == null) return;
            if (_client == IntPtr.Zero) return;   // the client went
            // the client restarted after a crash or a kill sits on Continue Flight / Delete Flight: FS Airlines still
            // has the flight in progress, but nothing is being tracked until the pilot continues it
            if (_lastControlIds.Contains(31)) { MarkAborted(); return; }
            var livePenalties = _logPenalties.Where(p => !penaltiesBefore.Contains(p, StringComparer.OrdinalIgnoreCase)).ToList();
            int? liveTouchdown = _touchdownFpm != touchdownBefore ? _touchdownFpm : null;
            if (!Guard.FlightActive)
            {
                Guard.StartFlight();
                ResetFlightRecord();
                StartGuard();
                _lastPhase = soFar.Phase;
                _phaseSpeech.Seed(soFar.Phase);
                Recorder.Resume();
                foreach (var p in livePenalties) { _logPenalties.Add(p); _penaltiesSpoken.Add(p); }   // spoken when they happened
            }
            // (a live line that started the flight a moment earlier does not make the earlier log any less true)
            _touchdownFpm = liveTouchdown ?? _touchdownFpm ?? soFar.TouchdownFpm;
            // already landed: the guard did not see the landing itself, and its parking brake reminder needs it
            Guard.Resume(landed: _touchdownFpm != null);
            foreach (var p in soFar.Penalties)
            {
                if (!_logPenalties.Contains(p, StringComparer.OrdinalIgnoreCase)) _logPenalties.Add(p);
                _penaltiesSpoken.Add(p);
            }
            _overweightLanding |= soFar.OverweightLanding;
            // a flight against the policy still waiting to be submitted: the rule applies now (and says so)
            if (_touchdownFpm is int restored) ArmHardLandingIfOver(restored, speak: true);
            ApplyPolicyPenalties(_logPenalties.ToList());
            Log.Info("fsairlines", $"flight under way read back from the log: phase {soFar.Phase ?? "-"}, touchdown {soFar.TouchdownFpm?.ToString() ?? "-"}, {soFar.Penalties.Count} penalties");
            _ = LoadBookedFlightForGuardAsync();
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) { Log.Warn("fsairlines", $"log read-back: {ex.Message}"); }
    }

    private void Detach(bool silent)
    {
        if (_client == IntPtr.Zero && !_guardRunning) return;
        if (_endFlight.Sending && Guard.FlightActive) Say("The FS Airlines client closed before it confirmed the report. Check that the flight is in the Logbook.");
        _endFlight.Reset();
        _client = IntPtr.Zero;
        FsaClientWindow.KeepTrackingContinuously(IntPtr.Zero);
        _hangWatch.Reset();
        if (ClientHidden) { ClientHidden = false; _hiddenFrom = null; ClientVisibilityChanged?.Invoke(); }
        _dialog = null;
        _lastOcrPage = _lastPage = null;
        _flyingPage = null;
        Guard.EndFlight();
        StopGuard();
        _lastPhase = null;
        _phaseSpeech.Reset();
        if (!silent) Say("FS Airlines client closed.");
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The frame runs whenever the client is attached (it also feeds the Flying page); the guard itself
    /// only acts during a flight and only when its setting is on.</summary>
    private void StartGuard()
    {
        if (_guardRunning) return;
        _guardRunning = true;
        _sim.StartFsaGuardMonitoring();
    }

    private void StopGuard()
    {
        if (!_guardRunning) return;
        _guardRunning = false;
        _sim.StopFsaGuardMonitoring();
    }

    /// <summary>Speaks the step the client is at between End flight and the uploaded report (<see cref="FsaEndFlight"/>).
    /// Not while the airline's policy says this flight must not be submitted: that says what to do instead.</summary>
    private void SayEndFlight()
    {
        if (!Guard.FlightActive || SubmissionBlocked) { _endFlight.Reset(); return; }
        if (_endFlight.Due(DateTime.UtcNow, out bool important) is not { } line) return;
        Log.Info("fsairlines", $"end flight: {line}");
        if (important || S.FsAirlinesSpeakEvents) Say(line);
    }

    /// <summary>Speaks the buttons that appear by themselves and mean "act now".</summary>
    private void WatchControls(HashSet<int> ids)
    {
        if (ids.SetEquals(_lastControlIds)) return;
        // not while the hard-landing rule says this flight must not be ended
        if (ids.Contains(9) && !_lastControlIds.Contains(9) && !SubmissionBlocked) Say("End flight is available in the FS Airlines client.");
        if (ids.Contains(22) && !_lastControlIds.Contains(22)) Say("The FS Airlines report was not uploaded. Upload Report is available in the FS Airlines window.");
        // (after a never-submit exit the saved flight is deleted, not continued: the hold speaks for it)
        if (ids.Contains(31) && !_lastControlIds.Contains(31) && !Hold.Active) Say("FS Airlines has a saved flight to continue.");
        if (ids.Contains(19) && !_lastControlIds.Contains(19)) Say("An FS Airlines client update is available.");
        bool commentBoxNew = ids.Contains(FsaClientCommentId) && !_lastControlIds.Contains(FsaClientCommentId);
        _lastControlIds = ids;
        if (commentBoxNew) WriteFlightDataComment(boxNew: true);
        WantPageRead();   // another page
        if (S.FsAirlinesFixClientLabels) _ = Task.Run(RelabelStatic);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A message box the client opened is spoken once (its title, text and buttons); the Flight tab
    /// shows it and answers it. Until answered the client does nothing else.</summary>
    private IntPtr _answeredDialog;
    private DateTime _answeredAtUtc;

    private void WatchDialog(FsaClientWindow.FsaDialog? dlg)
    {
        // a question the pilot has just answered can still be in a snapshot taken before the click landed
        // (for a few seconds only: a click that never landed — the hidden client's box is not the active window —
        // must not hide the question for good while the client waits on it)
        if (dlg != null && dlg.Handle == _answeredDialog)
        {
            if ((DateTime.UtcNow - _answeredAtUtc).TotalSeconds < 4) return;
            _answeredDialog = IntPtr.Zero;
        }
        if (dlg == null) _answeredDialog = IntPtr.Zero;
        if (dlg?.Handle == _dialog?.Handle) { _dialog = dlg; RemindOfDialog(); return; }
        _dialog = dlg;
        _dialogSaidUtc = DateTime.UtcNow;
        _dialogReminders = 0;
        // logged: a box nobody answers holds the hidden client for as long as it stays up (two hours, 2026-11-30)
        Log.Info("fsairlines", dlg != null
            ? $"client message box: {dlg.Title}. {dlg.Text} [{string.Join(" / ", dlg.Buttons.Select(b => b.label))}]"
            : "client message box closed");
        WantPageRead();   // a question came or went
        if (dlg != null && PolicyExit.Current != FsaPolicyExit.Stage.ExitPressed)   // after our Exit, the question is ours to answer
        {
            string text = DialogText(dlg);
            string buttons = string.Join(" or ", dlg.Buttons.Select(b => b.label));
            // the client's own "Flight Aborted" box IS the abort: its log says nothing more until the box is answered
            // (2026-11-30: the box stood two hours while the flight still counted as under way here)
            if (IsAbortBox(dlg) && Guard.FlightActive)
            {
                Guard.EndFlight();
                Recorder.Stop();
                EndedWithoutReport();
                Api.Gate.Forget(FsaApiClient.BookingState);
                MarkAborted();
                PolicyExit.Reset();   // the client stopped the flight itself: nothing left to submit
                Log.Info("fsairlines", "flight aborted (the client's own message box)");
                _abortBoxSpoken = true;   // the log's abort line, written once the box is answered, is not said again
                // the box's title is "Flight Aborted": "aborted the flight: Flight Aborted" said it twice
                string why = dlg.Text.Trim().TrimEnd('.');
                Say($"FS Airlines aborted the flight{(why.Length > 0 ? ": " + why : "")}. {buttons}. Answer it on the Flight tab of FSA Companion.");
            }
            else Say($"FS Airlines client asks: {text}. {buttons}. Answer it on the Flight tab of FSA Companion.");
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private DateTime _dialogSaidUtc;
    private int _dialogReminders;

    /// <summary>A message box is repeated this often while nobody answers it.</summary>
    public const int DialogReminderSeconds = 180;
    /// <summary>A message box with a single button is answered by FSA Companion after this long (when the setting allows).</summary>
    public const int DialogAcknowledgeSeconds = 60;

    private static string DialogText(FsaClientWindow.FsaDialog dlg) =>
        string.Join(". ", new[] { dlg.Title, dlg.Text }.Where(t => t.Length > 0).Distinct());

    /// <summary>The client's box that ends a flight without a report ("Flight Aborted").</summary>
    public static bool IsAbortBox(FsaClientWindow.FsaDialog dlg) =>
        dlg.Title.Contains("Flight Aborted", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The same box is still up. While it is, the client does nothing at all (no tracking, no upload), and a hidden
    /// client's box is seen by nobody: it was spoken once and then stood for two hours (2026-11-30). A box with one
    /// button offers no choice, so after a minute FSA Companion presses it and says so; a real question is repeated
    /// every few minutes until it is answered.
    /// </summary>
    private void RemindOfDialog()
    {
        var dlg = _dialog;
        if (dlg == null || PolicyExit.Current == FsaPolicyExit.Stage.ExitPressed) return;
        double waited = (DateTime.UtcNow - _dialogSaidUtc).TotalSeconds;
        if (dlg.Buttons.Count == 1 && S.FsAirlinesAcknowledgeMessages)
        {
            if (waited < DialogAcknowledgeSeconds) return;
            Log.Info("fsairlines", $"client message box answered by FSA Companion after {waited:0} s: {dlg.Buttons[0].label}");
            if (AnswerDialog(0))
                Say($"Nobody answered the FS Airlines client's message, so FSA Companion pressed {dlg.Buttons[0].label}. The client does nothing while a message is up.");
            return;
        }
        if (waited < DialogReminderSeconds * (_dialogReminders + 1)) return;
        _dialogReminders++;
        Log.Info("fsairlines", $"client message box still unanswered after {waited:0} s");
        Say($"The FS Airlines client is still waiting for an answer: {DialogText(dlg)}. It does nothing else until it is answered. Answer it on the Flight tab of FSA Companion.");
    }

    /// <summary>Answers the client's message box with one of its buttons.</summary>
    public bool AnswerDialog(int buttonIndex)
    {
        var d = _dialog;
        if (d == null || buttonIndex < 0 || buttonIndex >= d.Buttons.Count) return false;
        bool ok = FsaClientWindow.PressDialogButton(d.Buttons[buttonIndex].handle);
        _answeredDialog = d.Handle;
        _answeredAtUtc = DateTime.UtcNow;
        _dialog = null;
        StateChanged?.Invoke(this, EventArgs.Empty);
        return ok;
    }

    // ---------------- log events ----------------

    private void OnLogEvent(FsaLogEvent e)
    {
        if (e.Kind == FsaLogEventKind.None) return;
        Log.Info("fsairlines", $"event {e.Kind} {e.Text} {e.Value}");
        bool speak = S.FsAirlinesSpeakEvents;
        // before the switch: it ends the flight, and a press queued up while the client was frozen comes after that
        if (Guard.FlightActive) _endFlight.OnLog(e.Kind, DateTime.UtcNow);
        switch (e.Kind)
        {
            case FsaLogEventKind.FuelSet:
                Guard.ResetFuelBaseline();   // the client loaded fuel itself (Fuel Up!): not a refuel
                break;
            case FsaLogEventKind.FlightStarted:
                ClearAborted();
                _endedWithoutReport = false;
                _reportUploadFailed = false;
                Guard.StartFlight();
                _penaltiesSpoken.Clear();
                ResetFlightRecord();
                _lastPhase = null;
                _phaseSpeech.Reset();
                Recorder.Start();
                StartGuard();
                StartOnTime();
                StartAcars();
                _briefingRead = null;
                if (speak) Say("FS Airlines flight started.");
                // pressing Fly! moves the booking to the active flights: the booking is already known, so it is
                // marked in progress here rather than read again (twice) from FS Airlines
                if (Booked != null) { Booked = Booked with { InProgressState = Booked.InProgressState ?? "in progress" }; StateChanged?.Invoke(this, EventArgs.Empty); }
                else Api.Gate.Forget(FsaApiClient.BookingState);
                _ = LoadBookedFlightForGuardAsync();
                // after a never-submit exit: Fly! is a new flight and ends the hold; the saved flight carried on is exited again
                if (Hold.FlightStarted()) RearmFromHold();
                break;
            case FsaLogEventKind.Phase:
                if (e.Text == _lastPhase) break;
                _lastPhase = e.Text;
                if (_endedWithoutReport)
                {
                    // after an abort or a reset only an airborne phase (Continue Flight) means a flight again
                    if (e.Text is not ("Take-off" or "Climb" or "Cruise" or "Descent")) break;
                    _endedWithoutReport = false;
                }
                if (!Guard.FlightActive && e.Text is not ("Landed" or "On blocks"))
                {
                    Guard.StartFlight();
                    _penaltiesSpoken.Clear();   // the last flight's: the same penalty on this one is said
                    ResetFlightRecord();
                    StartGuard();
                    Recorder.Resume();
                    _ = LoadBookedFlightForGuardAsync();   // StartFlight forgets the last flight's airports
                    // a flight under way again with no "Flight started!": the saved flight of a never-submit exit, continued
                    if (Hold.Active && Hold.SawSavedFlight) RearmFromHold();
                }
                // Climb/Cruise/Descent only once settled (FsaPhaseSpeech): the client flickers between them when level
                // the client says "On blocks" at any stop with the brake set after landing: while an engine still runs
                // it is not on blocks yet, so it is not said (the arrival report says it once the engines are shut down)
                bool notOnBlocksYet = e.Text == "On blocks" && EnginesRunningNow;
                if (_phaseSpeech.OnPhase(e.Text, DateTime.UtcNow) is { } said && speak && !notOnBlocksYet) Say($"FS Airlines: {said}.");
                OnTimePhase(e.Text);
                break;
            case FsaLogEventKind.Touchdown when e.Value is int vs:
            {
                _touchdownFpm = vs;
                OnTimeTouchdown();
                // the weight FS Airlines' overweight-landing check is about (the client logs the touchdown at once)
                if (LastFrame is { } tf && (DateTime.UtcNow - _lastFrameUtc).TotalSeconds <= 10 && tf.TotalWeightLbs > 0)
                    _touchdownKg = tf.TotalWeightLbs * 0.45359237;
                int rate = Math.Abs(vs);
                bool overLimit = ArmHardLandingIfOver(vs, speak: false);
                // over the airline's limit this is always spoken, events setting or not: the client is about to close
                if (speak || overLimit)
                {
                    // over the limit, the rule's sentence says how hard it was; the rate is not said a second time
                    string verdict = rate > 600 && !overLimit ? " That counts as a hard landing." : "";
                    string rule = overLimit ? " " + FsaPolicyExit.HardLandingRuleText(HardLandingLimitFpm, PolicyExit.LastArmAddedReason) : "";
                    Say($"FS Airlines touchdown rate {rate} feet per minute.{verdict}{rule}");
                }
                break;
            }
            case FsaLogEventKind.ReportUploaded:
                // the client does not always log its On Block phase (three flights in a row for one pilot, 2026-12):
                // without it there was no arrival report, no on-blocks time and nothing for the on-time record
                OnTimeBlocksFallback();
                ClearAborted();
                _reportUploadFailed = false;
                // a never-submit rule still waiting when the report went up anyway: it must not press Exit on the
                // idle client afterwards
                if (PolicyExit.Active)
                {
                    Log.Warn("fsairlines", $"policy exit: the report was uploaded while the rule was still waiting ({PolicyExit.Reason})");
                    // it cannot be taken back: the pilot is told, so the airline's staff can be
                    Say($"The FS Airlines report was uploaded although {PolicyExit.Reason}, so under the airline's policy this flight should not have been submitted. Tell the airline's staff.");
                    PolicyExit.Reset();
                }
                Hold.Clear();
                Guard.EndFlight();
                Recorder.Finish();
                FiledTouchdownFpm = _touchdownFpm;
                FiledPenalties = _logPenalties.ToList();
                FileOnTime();
                _briefingRead = null;
                // the flight is filed: the pilot's flights, the airline's log, the booking and the profile all changed
                _reportIdBeforeUpload = Pilot != null ? Api.KeptNewestReportId(Pilot.PilotId) : 0;
                _reportUploadedUtc = DateTime.UtcNow;
                Api.Gate.Forget(FsaApiClient.FlightState);
                // the airline's log is read again (the new flight is in it); the pilot's own history keeps, and
                // the new flight is added to it from the log (NewestReportAsync), not fetched whole again
                Api.Gate.ForgetKey("getFlightReports", FsaApiClient.AirlineLogArgs);
                // FS Airlines has moved the pilot to where the flight ended: known without asking (FsaPilotLocation)
                if (Pilot is { } me && FsaPilotLocation.AfterReport(Booked is { } flown ? CurrentDestination(flown) : null, SimGroundAirport(), me.Location) is { } at)
                {
                    Log.Info("fsairlines", $"pilot location after the report: {me.Location} -> {at}");
                    Pilot = me with { Location = at };
                    _locationLearnedUtc = DateTime.UtcNow;
                    KeepLogin(refreshTime: false);
                }
                // the booking was used up by the flight: known without asking (until any real read, or a booking)
                LastFlownBooking = Booked;   // the window's roster needs it after this (FlightReportUploaded)
                SimBriefKeptPlan.Shared.Drop();
                Booked = null;
                _noBookingAfterReport = true;
                if (speak) Say("FS Airlines report uploaded.");
                if (S.FsAirlinesSpeakReport) _ = SpeakLatestReportAsync();
                FlightReportUploaded?.Invoke();
                break;
            case FsaLogEventKind.ReportUploadFailed:
                _reportUploadFailed = true;
                Say("FS Airlines could not upload the report. Use Upload Report in the FS Airlines window.");
                break;
            case FsaLogEventKind.Penalty:
                if (!_logPenalties.Contains(e.Text, StringComparer.OrdinalIgnoreCase)) _logPenalties.Add(e.Text);
                if (_penaltiesSpoken.Add(e.Text)) Say($"FS Airlines penalty: {e.Text}.");
                ApplyPolicyPenalties(new[] { e.Text });
                break;
            case FsaLogEventKind.OverweightLanding:
                ApplyPolicyPenalties(new[] { "Exceeded maximum landing weight" });
                break;
            case FsaLogEventKind.FlightAborted:
                // the client can write two abort lines for one abort (its reason, then "Aborting flight in
                // progress"): the second finds no flight and is not said again
                if (_endedWithoutReport && !Guard.FlightActive) { _abortBoxSpoken = false; break; }
                Guard.EndFlight();
                Recorder.Stop();
                EndedWithoutReport();
                ClearOnTime();   // an aborted flight has no times worth keeping
                Api.Gate.Forget(FsaApiClient.BookingState);
                bool alreadyTold = _abortBoxSpoken;   // its message box said it (answered however much later)
                _abortBoxSpoken = false;
                MarkAborted();
                if (PolicyExit.Current == FsaPolicyExit.Stage.ExitPressed)
                {
                    // the abort our Exit asked for: done, whether or not the client also closes (it speaks for itself)
                    if (PolicyExit.MarkAborted()) PolicyExitDone();
                    break;
                }
                PolicyExit.Reset();   // the client stopped the flight itself: nothing left to submit
                if (!alreadyTold) Say(e.Text.Length > 0 ? $"FS Airlines aborted the flight: {e.Text}." : "FS Airlines aborted the flight.");
                break;
            case FsaLogEventKind.TrackingCaughtUp when e.Value is int missed && missed >= 60 && Guard.FlightActive:
                // only a real stall: the client logs small catch-ups too
                Say($"The FS Airlines client stopped tracking for about {FlightDebrief.Duration(missed)} and has just caught up. FS Airlines may count the jump against the flight.");
                Log.Warn("fsairlines", $"client tracking stalled {missed} s");
                break;
            case FsaLogEventKind.ClientReset when Guard.FlightActive && _reportUploadFailed:
                // the report could not be uploaded and the pilot moved on (saved or left it): the flight is over, not lost;
                // the client's later "Boarding" lines must not start a flight (and wipe this one's recording)
                Guard.EndFlight();
                Recorder.Stop();
                EndedWithoutReport();
                break;
            case FsaLogEventKind.ClientReset when Guard.FlightActive:
                // back at its start with no report since the flight began: the flight is no longer being tracked
                Guard.EndFlight();
                Recorder.Stop();
                EndedWithoutReport();
                ClearOnTime();
                Api.Gate.Forget(FsaApiClient.BookingState);
                MarkAborted();
                PolicyExit.Reset();
                Say("The FS Airlines client went back to its start without a report, so this flight is no longer being tracked.");
                _ = RefreshBookingAfterResetAsync();
                break;
            case FsaLogEventKind.SimConnectionLost:
                if (Guard.FlightActive) _ = SaySimLostUnlessAbortedAsync();
                break;
            case FsaLogEventKind.FlightContinued:
                if (Hold.Active) RearmFromHold();
                break;
            case FsaLogEventKind.FlightDeleted:
                if (Hold.Active) HoldSettled(deleted: true);
                break;
            case FsaLogEventKind.HighSpeedApproved:
                Guard.ApproveHighSpeed();   // pressed by the pilot (here or in the client): nothing to announce
                break;
            case FsaLogEventKind.InflightRefuel:
                if (!Guard.FuelWarned) Say("FS Airlines noticed fuel being added during the flight.");   // the guard said it first
                break;
            case FsaLogEventKind.ServerProblem:
                if ((DateTime.UtcNow - _lastServerWarning).TotalMinutes >= 10)
                {
                    _lastServerWarning = DateTime.UtcNow;
                    Say("The FS Airlines client is having trouble reaching its server.");
                }
                break;
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void EndedWithoutReport()
    {
        _endedWithoutReport = true;
        _phaseSpeech.Reset();   // a Climb/Cruise still settling must not be spoken after the flight ended
    }

    /// <summary>The latest 1 Hz sim frame (the Flying page's figures come from it, not from OCR).</summary>
    public SimConnectManager.FsaGuardData? LastFrame { get; private set; }

    /// <summary>The pilot's aircraft in the sim, when a recent frame has it (other flights are told from it).</summary>
    public (double lat, double lon)? MySimPosition() =>
        LastFrame is { } f && (DateTime.UtcNow - _lastFrameUtc).TotalSeconds <= 30 && (f.Latitude != 0 || f.Longitude != 0)
            ? (f.Latitude, f.Longitude) : null;
    private DateTime _lastFrameUtc = DateTime.MinValue;

    private void OnGuardFrame(object? sender, SimConnectManager.FsaGuardData d)
    {
        if (_ui != null && SynchronizationContext.Current is not WindowsFormsSynchronizationContext) { _ui.Post(_ => OnGuardFrame(sender, d), null); return; }
        bool moved = LastFrame is not { } was || was.Latitude != d.Latitude || was.Longitude != d.Longitude;
        if (moved) _lastMovedUtc = DateTime.UtcNow;
        LastFrame = d;
        StepUpsetGuard(d, moved);
        _lastFrameUtc = DateTime.UtcNow;
        if (Recorder.Recording) Recorder.Add(FlightSample.From(d, _lastFrameUtc));
        StepShare(d);
        if (Enabled && Guard.FlightActive && Booked is { } booked)
        {
            if (Guard.Departure != null) SyncGuardArrival(booked);   // once the guard has this flight's airports
            Stands.OnFrame(d, booked, CurrentDestination(booked));
            StepAcars(d, booked, CurrentDestination(booked));
            StepFlightData(d, booked);
            WatchDestinationWeather(d, booked);
        }
        if (!Enabled || !S.FsAirlinesPenaltyGuard) return;
        // paused: frames keep arriving with the frozen speed, and the speed and taxi warnings counted on by the wall
        // clock ("Slow below 260 knots now" in a paused descent). A speed with a position that has not moved for
        // 3 seconds is a frozen picture: the timers are held and start again when the aircraft moves.
        if (d.GroundSpeedKts > 5 && (DateTime.UtcNow - _lastMovedUtc).TotalSeconds > 3) { Guard.Hold(); return; }
        var sample = new FsaSample(DateTime.UtcNow, d.OnGround > 0.5, d.GroundSpeedKts, d.IasKts, d.IndicatedAltitudeFt, d.AglFt,
            d.ParkingBrake > 0.5, d.SimRate, d.Latitude, d.Longitude, d.FuelLbs * 0.45359237);
        foreach (var said in Guard.Process(sample))
        {
            _warnings.Add((DateTime.UtcNow, said));
            _announcer.Announce(said);
        }
    }

    // ---------------- reading the client's page ----------------

    /// <summary>
    /// The client's current page, read by OCR on a worker thread. Cached for <paramref name="maxAgeMs"/>.
    /// <paramref name="figuresOnly"/> re-uses the last OCR and only refreshes the Flying page's sim figures
    /// (cheap, no OCR) — the window calls it every poll while the page itself has not changed.
    /// </summary>
    public async Task<FsaPage?> ReadPageAsync(int maxAgeMs = 1500, bool figuresOnly = false, bool reason = false)
    {
        if (!ClientRunning) return null;
        if (reason) WantPageRead();
        if (figuresOnly && _lastOcrPage != null)
            return _lastPage = _lastOcrPage.Title == "Flying" ? WithSimFigures(_lastOcrPage) : _lastOcrPage;
        if (_lastPage != null && (DateTime.UtcNow - _lastPageUtc).TotalMilliseconds < maxAgeMs) return _lastPage;
        if (_readingPage) return _lastPage;
        // in flight the window is captured only with a reason: otherwise the page already read stands, with the
        // sim's own figures (nothing else on the Flying page changes without the client's log or controls saying so)
        if (!_capture.Allowed(DateTime.UtcNow, CapturesNeedReason))
            return _lastOcrPage == null ? null   // nothing was ever read (the text reader cannot): no picture for it either
                : _lastPage = _lastOcrPage.Title == "Flying" ? WithSimFigures(_lastOcrPage) : _lastOcrPage;
        _capture.Captured(DateTime.UtcNow);
        _readingPage = true;
        IntPtr w = _client;
        bool read = false;
        try
        {
            var page = await Task.Run(async () =>
            {
                using var bmp = FsaClientWindow.Capture(w);
                if (bmp == null) return null;
                var controls = FsaClientWindow.Controls(w);
                var masks = controls.Where(c => c.Bounds.X >= 190 || c.Kind != FsaControlKind.Button).Select(c => c.Bounds).ToList();
                var words = await Ocr.ReadAsync(bmp, FsaPageBuilder.OcrRegions, masks).ConfigureAwait(false);
                if (words == null) return null;
                // a pilot-panel value the page read missed (the budget, 2026-12-03) is read again on its own
                foreach (var line in FsaPageBuilder.MissingPilotValues(words))
                    if (await Ocr.ReadEnlargedAsync(bmp, line, a => FsaPageBuilder.PilotValueWords(a, line).Count > 0).ConfigureAwait(false) is { } again)
                        words.AddRange(FsaPageBuilder.PilotValueWords(again, line));
                return FsaPageBuilder.Build(words, controls);
            });
            read = page != null;
            if (page == null) return null;
            _lastOcrPage = page;
            if (page.Title == "Divert") _divertPageSeen = true;
            if (page.Title == "Flying") { _flyingPage = page; NoteMaxLanding(page); page = WithSimFigures(page); }
            _lastPage = page;
            _lastPageUtc = DateTime.UtcNow;
            string key = string.Join("|", page.Controls.Select(c => $"{c.Control.Id}:{c.Name}"));
            if (S.FsAirlinesFixClientLabels && key != _lastRelabelKey)
            {
                _lastRelabelKey = key;
                var labels = page.Controls.Select(p => (p.Control.Id, p.Name, p.Control.Kind == FsaControlKind.CheckBox, p.Control.Kind == FsaControlKind.Button)).ToList();
                _ = Task.Run(() => FsaClientWindow.Relabel(w, labels));
            }
            return page;
        }
        finally
        {
            _readingPage = false;
            if (!read) WantPageRead();   // not read (no picture, the text reader failed or threw): the reason stands
        }
    }

    /// <summary>
    /// What decides a full re-read: the visible controls (ids, captions, states), the title bar and the LABEL
    /// column's ink — but not the figures, which change every second on Confirm Flight and Flying and used to
    /// re-read (and rewrite the list under NVDA) constantly. Worker-thread safe.
    /// </summary>
    public static string PageStructure(IntPtr w, bool withInk = true)
    {
        var controls = FsaClientWindow.Controls(w);
        var sb = new System.Text.StringBuilder(string.Join("|", controls.Select(c => $"{c.Id}:{c.Text}:{c.Enabled}:{c.Checked}:{c.SelectedIndex}")));
        // in flight (withInk false) the controls alone say whether the page changed: no picture is taken for it
        using var bmp = withInk ? FsaClientWindow.Capture(w) : null;
        if (bmp != null)
        {
            sb.Append('#');
            void Sample(int x0, int x1, int y0, int y1, int dx, int dy)
            {
                for (int y = y0; y < Math.Min(bmp.Height, y1); y += dy)
                    for (int x = x0; x < Math.Min(bmp.Width, x1); x += dx)
                    {
                        var c = bmp.GetPixel(x, y);
                        sb.Append((c.R + c.G + c.B) < 450 ? '1' : '0');
                    }
            }
            Sample(195, 580, 88, 100, 6, 4);     // the title bar's text
            Sample(200, 300, 106, 366, 5, 3);    // the label column
        }
        return sb.ToString();
    }

    /// <summary>
    /// The Flying page's debug figures are in a small grey font Windows OCR misreads ("Distance 20.8" for 260.8),
    /// so every figure BA can know is taken from the simulator instead, and distance/bearing are worked out to the
    /// destination the page names. What BA cannot know (landing weight) stays as read, marked approximate.
    /// </summary>
    private FsaPage WithSimFigures(FsaPage page)
    {
        if (LastFrame is not { } f || (DateTime.UtcNow - _lastFrameUtc).TotalSeconds > 5) return page;
        string? dest = page.Lines.Select(l => System.Text.RegularExpressions.Regex.Match(l.Text, @"^Destination:\s*([A-Z0-9]{3,4})\b"))
            .FirstOrDefault(m => m.Success)?.Groups[1].Value;
        var destApt = dest != null ? _airports()?.GetAirport(dest) : null;
        string? Value(string label) => label switch
        {
            // the client's log names a new phase the moment it happens; the picture of the page follows
            "Flight State" when _lastPhase != null && Guard.FlightActive => _lastPhase,
            "Parking Brakes" => f.ParkingBrake > 0.5 ? "set" : "released",
            "Fuel" => FormattableString.Invariant($"{FsaWeight.Text(f.FuelLbs * 0.45359237)}"),
            "Current weight" => FormattableString.Invariant($"{FsaWeight.Text(f.TotalWeightLbs * 0.45359237)}"),
            "Speed (IAS)" => FormattableString.Invariant($"{f.IasKts:0} knots"),
            "Speed (GS)" => FormattableString.Invariant($"{f.GroundSpeedKts:0} knots"),
            "Altitude (above ground)" => FormattableString.Invariant($"{f.AglFt:0} ft"),
            "Altitude (std)" => FormattableString.Invariant($"{f.PressureAltitudeFt:0} ft"),
            "Sim Rate" => f.SimRate.ToString("0.##", CultureInfo.InvariantCulture),
            "Landing Gear" => f.GearHandle > 0.5 ? "Down" : "Up",
            "Distance" when destApt != null => FormattableString.Invariant($"{FsaPenaltyGuard.DistanceNm(f.Latitude, f.Longitude, destApt.Latitude, destApt.Longitude):0.0} nautical miles"),
            "Bearing" when destApt != null => FormattableString.Invariant($"{BearingTrue(f.Latitude, f.Longitude, destApt.Latitude, destApt.Longitude):000} degrees true"),
            _ => null,
        };
        var lines = page.Lines.Select(l =>
        {
            string? v = Value(l.Label);
            if (v != null) return l with { Text = $"{l.Label}: {v}" };
            if (l.Label == "Landing weight") return l with { Text = l.Text + " (read from the screen, may be misread)" };
            return l;
        }).ToList();
        return page with { Lines = lines };
    }

    private static double BearingTrue(double lat1, double lon1, double lat2, double lon2)
    {
        double p1 = lat1 * Math.PI / 180, p2 = lat2 * Math.PI / 180, dl = (lon2 - lon1) * Math.PI / 180;
        double y = Math.Sin(dl) * Math.Cos(p2), x = Math.Cos(p1) * Math.Sin(p2) - Math.Sin(p1) * Math.Cos(p2) * Math.Cos(dl);
        return (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
    }

    private async Task ScanPenaltiesAsync()
    {
        _lastPenaltyScan = DateTime.UtcNow;
        var page = await ReadPageAsync(5000);
        if (page == null || !page.Title.StartsWith("Fly", StringComparison.OrdinalIgnoreCase)) return;
        // with the client's log followed, penalties are spoken from the log (its own wording, once each); the page's
        // spelling differs (and OCR misreads it), so speaking both said one penalty twice. The page still feeds the
        // list and the policy check.
        bool fromLog = _log.AttachedAt.path != null;
        foreach (var p in FsaInFlight.PenaltiesFromPage(page))
            if (!fromLog && _penaltiesSpoken.Add(p))
            {
                // the words spoken are logged: without them a wrongly spoken line cannot be traced afterwards
                Log.Info("fsairlines", $"penalty read from the client's Flying page and spoken: \"{p}\"");
                Say($"FS Airlines penalty: {p}.");
            }
        ApplyPolicyPenalties(FsaInFlight.PenaltiesFromPage(page));
    }

    /// <summary>A new FS Airlines flight: forget the last one's penalties, warnings, touchdown and Flying page (so the
    /// last flight's penalties never show before the client's page is read again).</summary>
    private void ResetFlightRecord()
    {
        _flightData.Reset();
        PolicyExit.Reset();
        PolicyExitNote = null;
        _overweightLanding = false;
        _logPenalties.Clear();
        _warnings.Clear();
        _touchdownFpm = null;
        _touchdownKg = _pageMaxLandingKg = _flightMaxLandingKg = null;
        _flyingPage = null;
        _divertPageSeen = false;
        ResetDestinationWeather();
        if (_lastOcrPage?.Title == "Flying") _lastOcrPage = _lastPage = null;
    }

    // ---------------- the client's window: hidden in the tray, or shown ----------------

    /// <summary>FSA Companion has hidden the client (off the desktop, off the taskbar); the tray icon shows it again.</summary>
    public bool ClientHidden { get; private set; }

    /// <summary>Raised (UI thread) when the client is hidden or shown.</summary>
    public event Action? ClientVisibilityChanged;

    private FsaClientWindow.Placement? _hiddenFrom;
    private DateTime? _loginShownSince;

    /// <summary>Hides the client (see <see cref="FsaClientWindow.HideFromDesktop"/>). True when it is hidden.</summary>
    public bool HideClient()
    {
        if (_client == IntPtr.Zero) return false;
        if (ClientHidden) return true;
        var was = FsaClientWindow.HideFromDesktop(_client);
        if (was == null) return false;
        _hiddenFrom = was;   // ShowOnDesktop ignores a remembered place that is itself off the desktop
        ClientHidden = true;
        Log.Info("fsairlines", "client hidden");
        ClientVisibilityChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// The client can put its own window back (it restores its saved position when it changes page, after logging
    /// in, or when a flight starts), and a one-time hide never noticed. While FSA Companion means it to be hidden
    /// and it is back on the desktop, it is hidden again, every few seconds at most. Shown on purpose (the tray
    /// icon, the login page) clears ClientHidden, so this never fights the pilot.
    /// </summary>
    private void KeepHidden()
    {
        if (!ClientHidden || !S.FsAirlinesHideClient || _tick % 3 != 0 || FsaClientWindow.IsOffDesktop(_client)) return;
        ClientHidden = false;
        if (HideClient()) Log.Info("fsairlines", "client had come back on the desktop: hidden again");
    }

    /// <summary>Puts the client back on the desktop and taskbar; <paramref name="activate"/> brings it to the front.</summary>
    public void ShowClient(bool activate)
    {
        if (_client == IntPtr.Zero) return;
        FsaClientWindow.ShowOnDesktop(_client, _hiddenFrom, activate);
        if (!ClientHidden && !activate) return;
        ClientHidden = false;
        _hiddenFrom = null;
        Log.Info("fsairlines", "client shown");
        ClientVisibilityChanged?.Invoke();
    }

    /// <summary>
    /// While hidden, the client must not sit at its login page unseen (no saved login, or a wrong password): after
    /// 20 seconds there it is shown, and the pilot is told why. Its username and password boxes (101, 102) show
    /// only on that page.
    /// </summary>
    private void WatchLoginWhileHidden(HashSet<int> ids)
    {
        if (!ClientHidden || !(ids.Contains(101) && ids.Contains(102))) { _loginShownSince = null; return; }
        _loginShownSince ??= DateTime.UtcNow;
        if ((DateTime.UtcNow - _loginShownSince.Value).TotalSeconds < 20) return;
        _loginShownSince = null;
        ShowClient(activate: false);
        Say("The FS Airlines client is waiting for you to log in, so it is shown. Log in there with Automatic login at startup ticked, and FSA Companion will hide it next time.");
    }

    /// <summary>The airline's never-submit rule for this flight (see <see cref="FsaPolicyExit"/>).</summary>
    public FsaPolicyExit PolicyExit { get; } = new();

    /// <summary>After the rule exited the client: what happened, until the next flight starts (the Flight status leads with it).</summary>
    public string? PolicyExitNote { get; private set; }

    /// <summary>Raised (UI thread) once the rule has exited the client, with the sentence to show the pilot.</summary>
    public event Action<string>? PolicyExitClientClosed;

    private bool _overweightLanding;

    private double? _pageMaxLandingKg, _flightMaxLandingKg, _touchdownKg;

    /// <summary>The client's Flying page shows FS Airlines' maximum landing weight; it is read from the screen, so a
    /// figure is taken only when two reads in a row agree, and even then it is only a last resort
    /// (<see cref="FsaLandingWeight.Choose"/>): the website's type page wins, and the read is never kept past the flight.</summary>
    private void NoteMaxLanding(FsaPage page)
    {
        if (page.Lines.Select(l => FsaLandingWeight.MaxFromPage(l.Text)).FirstOrDefault(v => v != null) is not double kg) return;
        if (_pageMaxLandingKg is double prev && Math.Abs(prev - kg) < 1 && _flightMaxLandingKg != kg)
        {
            _flightMaxLandingKg = kg;
            Log.Info("fsairlines", FormattableString.Invariant($"the client's Flying page reads a maximum landing weight of {kg:0} kg (a screen read; the website's type page wins)"));
        }
        _pageMaxLandingKg = kg;
    }

    /// <summary>What to say for a reason just armed: the whole rule, or for a reason added to one already under way,
    /// only the new reason (the rule itself was said moments ago).</summary>
    private string ArmSpeech(string reason, bool immediate) =>
        PolicyExit.LastArmAddedReason ? FsaPolicyExit.AddedText(reason, immediate) : FsaPolicyExit.ArmedText(reason, immediate);

    /// <summary>Arms the rule when a touchdown is harder than the limit. True when it is over the limit.</summary>
    private bool ArmHardLandingIfOver(int touchdownFpm, bool speak)
    {
        int limit = HardLandingLimitFpm;
        if (!FsaPolicyExit.OverLimit(touchdownFpm, limit)) return false;
        string reason = FsaPolicy.HardLandingReason(touchdownFpm, limit);
        // at once, not after the landing roll: the client has been known to submit a report by itself
        if (PolicyExit.Arm(reason, DateTime.UtcNow, immediate: true))
        {
            Log.Info("fsairlines", $"policy: {reason}; the client will be exited at once");
            if (speak) Say(ArmSpeech(reason, true));
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        return true;
    }

    /// <summary>
    /// Penalties and events the client recorded, against the policy: a penalty that must never be submitted arms the
    /// rule (when its setting is on) and says why, once; an overweight landing is said once, as a warning.
    /// </summary>
    private void ApplyPolicyPenalties(IEnumerable<string> penalties)
    {
        foreach (var p in penalties)
        {
            if (FsaPolicy.IsOverweightLanding(p) && !_overweightLanding)
            {
                _overweightLanding = true;
                double? max = Booked is { } bk ? KnownMaxLandingKg(bk) : null;
                Log.Info("fsairlines", FormattableString.Invariant($"overweight landing: FS Airlines maximum {max?.ToString("0") ?? "unknown"} kg, simulator at touchdown {_touchdownKg?.ToString("0") ?? "unknown"} kg"));
                Say(FsaLandingWeight.Notice(max, _touchdownKg));
                StateChanged?.Invoke(this, EventArgs.Empty);
            }
            if (!ExitOnPolicyPenalty || FsaPolicy.NeverSubmitPenalty(p) is not { } name) continue;
            string reason = FsaPolicy.PenaltyReason(name);
            bool atOnce = FsaPolicy.ExitsAtOnce(name);
            if (!PolicyExit.Arm(reason, DateTime.UtcNow, atOnce)) continue;
            Log.Info("fsairlines", $"policy: {reason}; the client will be exited{(atOnce ? " at once" : "")}");
            Say(ArmSpeech(reason, atOnce));
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// One step of the never-submit rule, from the 1 s loop. Presses the client's Exit (posted, as a mouse click)
    /// and answers its question with the same posted press the Flight tab uses. Returns true when the client has
    /// just closed because of it, so the caller closes quietly (the rule speaks for it).
    /// </summary>
    /// <summary>At a standstill (under this speed for this long) the never-submit exit goes ahead even when the sim
    /// does not report the aircraft on the ground.</summary>
    public const double StoppedKts = 5;
    public const int StoppedSeconds = 20;
    private DateTime? _stoppedSinceUtc;

    private bool StepPolicyExit(bool clientAlive, int? exitId)
    {
        if (!PolicyExit.Active) return false;
        bool? slow = null;
        if (LastFrame is { } f && (DateTime.UtcNow - _lastFrameUtc).TotalSeconds <= 5)
        {
            // slowed on the ground, or at a standstill wherever the sim says it is: after a water landing or a crash
            // the aircraft is never "on the ground", and waiting for that would wait for ever
            if (f.GroundSpeedKts < StoppedKts) _stoppedSinceUtc ??= DateTime.UtcNow; else _stoppedSinceUtc = null;
            bool stopped = _stoppedSinceUtc is { } since && (DateTime.UtcNow - since).TotalSeconds >= StoppedSeconds;
            slow = (f.OnGround > 0.5 && f.GroundSpeedKts < FsaPolicyExit.SlowKts) || stopped;
        }
        var buttons = _dialog?.Buttons.Select(b => b.label).ToList();
        var (act, button) = PolicyExit.Step(DateTime.UtcNow, clientAlive, slow, exitId != null, buttons);
        switch (act)
        {
            case FsaPolicyExit.Act.PressExit:
                Log.Info("fsairlines", "policy exit: pressing the client's Exit");
                // by its caption, not its id: Exit is control 0, an id other controls can share
                if (!FsaClientWindow.ClickButtonByText(_client, "Exit")) Log.Warn("fsairlines", "policy exit: Exit press was not delivered");
                break;
            case FsaPolicyExit.Act.AnswerQuestion:
                Log.Info("fsairlines", $"policy exit: answering the client's question '{_dialog?.Title} {_dialog?.Text}' with {buttons![button]}");
                AnswerDialog(button);
                break;
            case FsaPolicyExit.Act.Closed:
                PolicyExitDone();
                return true;
            case FsaPolicyExit.Act.Failed:
                Log.Warn("fsairlines", $"policy exit: could not exit the client: {PolicyExit.FailReason}");
                Say(FsaPolicyExit.FailedText(PolicyExit.FailReason));
                StateChanged?.Invoke(this, EventArgs.Empty);
                break;
        }
        return false;
    }

    /// <summary>The rule's exit worked (the client closed, or aborted the flight): say so, keep the note, tell the window.</summary>
    private void PolicyExitDone()
    {
        string dep = Booked?.Dep ?? "";
        // from here until the flight can be flown again: the client back up, its saved flight deleted, never continued
        Hold.Begin(PolicyExit.Reason, dep, DateTime.UtcNow);
        string text = FsaPolicyExit.ClosedText(PolicyExit.Reason, dep, startsClient: S.FsAirlinesStartClient);
        PolicyExitNote = text;
        Log.Info("fsairlines", "policy exit: done, flight not submitted");
        // the window says it (a dialog when it is in front, else spoken); spoken here only with no window listening
        if (PolicyExitClientClosed is { } closed) closed(text); else Say(text);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>After a never-submit exit, until the flight can be flown again (see <see cref="FsaPolicyHold"/>).</summary>
    public FsaPolicyHold Hold { get; } = new();

    /// <summary>The hard-landing limit in force (BVI virtual's own for a BVI pilot; else the setting, 0 = off).</summary>
    public static int HardLandingLimitFpm => FsaPolicy.HardLandingLimit(S.FsAirlinesHardLandingLimitFpm, Credentials().vaId);
    private static bool ExitOnPolicyPenalty => FsaPolicy.ExitOnPenalty(S.FsAirlinesExitOnPolicyPenalty, Credentials().vaId);

    /// <summary>This flight must not be ended or continued: the never-submit rule is at work, failed, or has exited
    /// the client and the saved flight is not settled yet.</summary>
    public bool SubmissionBlocked => PolicyExit.BlocksEndFlight || Hold.Active;
    /// <summary>Why (<see cref="SubmissionBlocked"/>), as a clause.</summary>
    public string SubmissionBlockReason => PolicyExit.BlocksEndFlight ? PolicyExit.Reason : Hold.Reason;

    private bool _endFlightHeld, _continueHeld;

    /// <summary>
    /// The client's own End flight and Continue Flight buttons are greyed out in its window while they must not be
    /// pressed, so the rule cannot be walked around by using the client itself. Repeated every second (the client
    /// redraws its pages) and undone as soon as the reason has gone. Off the UI thread: it talks to the client's window.
    /// </summary>
    private void HoldClientButtons(IntPtr client)
    {
        // (the client keeps every button for its whole life and only shows or hides them, so one it greyed out stays
        // greyed out until it is restored: both are set whether or not they are showing)
        bool holdEnd = SubmissionBlocked, holdContinue = Hold.Active;
        bool end = holdEnd || _endFlightHeld, cont = holdContinue || _continueHeld;
        if (holdEnd != _endFlightHeld) Log.Info("fsairlines", $"policy: the client's End flight button {(holdEnd ? "greyed out" : "restored")}");
        if (holdContinue != _continueHeld) Log.Info("fsairlines", $"policy: the client's Continue Flight button {(holdContinue ? "greyed out" : "restored")}");
        _endFlightHeld = holdEnd;
        _continueHeld = holdContinue;
        if (!end && !cont) return;
        _ = Task.Run(() =>
        {
            try
            {
                if (end) FsaClientWindow.SetEnabled(client, 9, !holdEnd);
                if (cont) FsaClientWindow.SetEnabled(client, 31, !holdContinue);
            }
            catch (Exception ex) { Log.Info("fsairlines", $"policy buttons: {ex.Message}"); }
        });
    }

    /// <summary>One step of the hold that follows a never-submit exit, from the 1 s loop.</summary>
    private void StepPolicyHold(bool clientAlive, HashSet<int>? ids)
    {
        if (!Hold.Active || PolicyExit.Active) return;
        bool Has(int id) => ids != null && ids.Contains(id);
        var act = Hold.Step(DateTime.UtcNow, clientAlive, loginShowing: Has(101) && Has(102), savedFlightPage: Has(31),
            flightShowing: Has(9), canStartClient: S.FsAirlinesStartClient);
        switch (act)
        {
            case FsaPolicyHold.Act.StartClient:
            {
                var (started, note) = FsaClientLauncher.Start(S.FsAirlinesClientAutoLogin, S.FsAirlinesClientReadOnlyFuel, S.FsAirlinesClientAutosaveOff);
                Log.Info("fsairlines", $"policy hold: starting the client again ({(started ? "started" : note ?? "still closing")})");
                break;
            }
            case FsaPolicyHold.Act.PressDelete:
                Log.Info("fsairlines", "policy hold: pressing the client's Delete Flight");
                if (!FsaClientWindow.ClickButtonByText(_client, "Delete Flight")) Log.Warn("fsairlines", "policy hold: Delete Flight press was not delivered");
                break;
            case FsaPolicyHold.Act.Deleted:
                HoldSettled(deleted: true);
                break;
            case FsaPolicyHold.Act.Ready:
                HoldSettled(deleted: false);
                break;
            case FsaPolicyHold.Act.DeleteFailed:
                Log.Warn("fsairlines", "policy hold: Delete Flight could not be pressed");
                Say(FsaPolicyHold.DeleteFailedText);
                break;
            case FsaPolicyHold.Act.Rearm:
                RearmFromHold();
                break;
        }
        // the client's own "delete?" question after our Delete Flight press is ours to answer
        if (Hold.Active && _dialog is { } dlg && DialogText(dlg).Contains("delete", StringComparison.OrdinalIgnoreCase)
            && FsaPolicyExit.Affirmative(dlg.Buttons.Select(b => b.label).ToList()) is >= 0 and var yes)
        {
            Log.Info("fsairlines", $"policy hold: answering the client's question '{DialogText(dlg)}'");
            AnswerDialog(yes);
        }
    }

    /// <summary>The hold is over: the saved flight was deleted, or the client is back with nothing saved.</summary>
    private void HoldSettled(bool deleted)
    {
        string dep = Hold.Departure;
        Hold.Clear();
        Log.Info("fsairlines", deleted ? "policy hold: the saved flight was deleted" : "policy hold: the client is back with no saved flight");
        Say(deleted ? FsaPolicyHold.DeletedText(dep) : FsaPolicyHold.ReadyText);
        PolicyExitNote = null;   // settled: the Flight tab goes back to the booking
        Api.Gate.Forget(FsaApiClient.BookingState);
        _ = RefreshBookingAfterResetAsync();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The flight a never-submit exit stopped is under way again (Continue Flight): the reason still
    /// stands, so the client is exited again, at once.</summary>
    private void RearmFromHold()
    {
        string reason = Hold.Reason;
        Hold.Clear();
        PolicyExit.Reset();
        if (!PolicyExit.Arm(reason, DateTime.UtcNow, immediate: true)) return;
        Log.Warn("fsairlines", $"policy hold: the flight was continued ({reason}); the client will be exited again");
        Say(FsaPolicyHold.ContinuedText(reason));
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>What the never-submit rule is doing about this flight, for the In flight view, or null.</summary>
    private string? PolicyExitRuleNote() => PolicyExit.Current switch
    {
        FsaPolicyExit.Stage.WaitingToSlow or FsaPolicyExit.Stage.ExitPressed =>
            PolicyExit.Immediate
                ? $"Not to be submitted: {PolicyExit.Reason}. FSA Companion is exiting the FS Airlines client."
                : $"Not to be submitted: {PolicyExit.Reason}. FSA Companion will exit the FS Airlines client once you have slowed down.",
        FsaPolicyExit.Stage.Failed =>
            $"Not to be submitted: {PolicyExit.Reason}, and FSA Companion could not exit the client. Do not end the flight: press Exit in the client and answer OK.",
        _ => null,
    };

    /// <summary>The client's End flight button is showing.</summary>
    public bool EndFlightAvailable => _client != IntPtr.Zero && _lastControlIds.Contains(9);

    /// <summary>
    /// What the Flight tab's In flight view says. Penalties: the client's Flying page list when it has been read
    /// this flight and lists any (the client's own record, what reaches the report), else the client's log. The
    /// two word a penalty differently, so they are never merged (one penalty would be listed twice).
    /// </summary>
    /// <summary>A client silence counts as a freeze to tell the pilot about after this long (the client writes every
    /// few seconds in flight; 15 s is only logged).</summary>
    public const int FreezeNoticeSeconds = 20;

    private DateTime? _freezeSaidFor;
    private DateTime _lastMovedUtc;

    /// <summary>
    /// The simulator is paused (or frozen) in the air: the frames keep coming but the aircraft has not moved for 10
    /// seconds, which an airborne aircraft always does. Its speeds and attitude are then stale: nothing is estimated
    /// or judged from them (live 2026-12-07, an A350 paused for hours over the Atlantic: the schedule check took the
    /// frozen 212 knots as the cruise speed and said "30 minutes more behind schedule" every half hour).
    /// </summary>
    private bool SimFrozenInAir => LastFrame is { OnGround: < 0.5 } && (DateTime.UtcNow - _lastMovedUtc).TotalSeconds > 10;

    /// <summary>When the client stopped writing, once it has been silent <see cref="FreezeNoticeSeconds"/> in flight.</summary>
    public DateTime? FreezeSinceUtc => _hangWatch.StalledSinceUtc is { } since && Guard.FlightActive
                                       && (DateTime.UtcNow - since).TotalSeconds >= (LandedAndOnGround ? LandedFreezeNoticeSeconds : FreezeNoticeSeconds) ? since : null;

    /// <summary>
    /// After landing, on the ground, the client goes quiet for a minute or more while End flight sends the report: its
    /// window thread waits inside the button's click with no CPU used, then "Report uploaded successfully" comes the
    /// moment it writes again (a pilot's log, 2026-12-01: 72 s, told "stopped tracking" in the middle of it). The
    /// flown part is done by then, so only a silence this long is said, and in other words.
    /// </summary>
    private const int LandedFreezeNoticeSeconds = 180;

    private bool LandedAndOnGround => _touchdownFpm != null && LastFrame is { OnGround: > 0.5 } && (DateTime.UtcNow - _lastFrameUtc).TotalSeconds <= 30;

    /// <summary>
    /// Said once per freeze, twenty seconds in (with the wake-ups running, a silence that long in flight is not
    /// normal). What loses a flight is the client's check on waking: an altitude far from where it last looked reads
    /// as a jump, and it aborts. A freeze flown level survived (2026-11-29); every one flown through a climb or a
    /// descent did not. So the pilot is asked to hold the altitude, at once, while it can still help.
    /// </summary>
    private void SayClientFreeze()
    {
        // a freeze the pilot was told about has ended: say so (a long one is also announced by the client's own
        // catch-up line, with how long it missed)
        if (_freezeSaidFor is { } told && _hangWatch.StalledSinceUtc == null)
        {
            _freezeSaidFor = null;
            if ((DateTime.UtcNow - told).TotalSeconds < 60 && Guard.FlightActive) Say("The FS Airlines client is tracking again.");
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        if (FreezeSinceUtc is not { } since || _freezeSaidFor == since) return;
        if (_dialog != null) return;   // silent because its message box is up: that is said, and repeated, as a message
        bool airborne = LastFrame is { OnGround: < 0.5 } && (DateTime.UtcNow - _lastFrameUtc).TotalSeconds <= 30;
        // in the air but not moving: the simulator is paused, and a paused simulator is not a frozen client (it is
        // said once the aircraft moves again, if the client is still silent then)
        if (airborne && (DateTime.UtcNow - _lastMovedUtc).TotalSeconds > 5) return;
        _freezeSaidFor = since;
        if (!airborne && LandedAndOnGround)
        {
            if (_endFlight.Active) return;   // on the report's page or sending it: SayEndFlight has said so
            Say("The FS Airlines client has been silent for 3 minutes. If you pressed End flight, it may still be sending the report. "
                + "If nothing happens, press Upload Report in its window.");
            Log.Warn("fsairlines", "client silence after landing told to the pilot");
            StateChanged?.Invoke(this, EventArgs.Empty);
            return;
        }
        Say(airborne
            ? "The FS Airlines client has stopped tracking. Hold your altitude if you can: a climb or descent it does not see can make it abort the flight when it wakes. "
              + "FSA Companion is trying to wake it."
            : "The FS Airlines client has stopped tracking. Stay on the ground if you can until it is tracking again. FSA Companion is trying to wake it.");
        Log.Warn("fsairlines", $"client freeze told to the pilot ({(airborne ? "airborne" : "on the ground")})");
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public FsaInFlightInput InFlight(FsaBookedFlight b, string? screenProblem)
    {
        var page = _flyingPage;
        var screenPenalties = page != null ? FsaInFlight.PenaltiesFromPage(page) : new List<string>();
        var penalties = screenPenalties.Count > 0 ? screenPenalties : _logPenalties.ToList();
        // the touchdown from the log; the Flying page's "Landing VS" (a record, not a penalty) when the log has none
        int? touchdown = _touchdownFpm ?? (page != null ? FsaInFlight.LandingVsFromPage(page) : null);
        var db = _airports();
        string dest = CurrentDestination(b);
        var destApt = db?.GetAirport(dest);
        bool fresh = LastFrame is { } && (DateTime.UtcNow - _lastFrameUtc).TotalSeconds <= 5;
        var f = LastFrame ?? default;
        double? dist = null, brg = null;
        if (fresh && destApt != null && (f.Latitude != 0 || f.Longitude != 0))
        {
            dist = FsaPenaltyGuard.DistanceNm(f.Latitude, f.Longitude, destApt.Latitude, destApt.Longitude);
            brg = BearingTrue(f.Latitude, f.Longitude, destApt.Latitude, destApt.Longitude);
        }
        string? phase = _lastPhase ?? (page != null ? FsaInFlight.PhaseFromPage(page) : null) ?? b.InProgressState;
        // a frozen client's phase is where it froze ("Cruise" on the taxi in, Andreas 2026-11-30): say so
        if (FreezeSinceUtc is { } frozen)
            phase = $"{phase ?? "unknown"}, but the FS Airlines client has not tracked since {frozen.ToLocalTime():HH:mm}";
        var myLive = Live.Mine;   // worked out once: the live map line and the others list must agree on who is "you"
        return new FsaInFlightInput(
            b.IsCharter ? "charter" : b.Number, b.Dep, b.Arr, phase, penalties, _warnings.ToList(),
            dest, AirportName(db, dest), dist, brg,
            fresh ? f.FuelLbs * 0.45359237 : null, fresh ? f.SimRate : null, Guard.MaxSimRate,
            touchdown, EndFlightAvailable && !SubmissionBlocked, screenProblem, DateTime.UtcNow, PolicyExitRuleNote(),
            FsaPolicy.Check(touchdown, HardLandingLimitFpm, penalties, _overweightLanding),
            myLive is { } mine ? FsaLiveFlights.MineLine(mine) : null,
            Live.Flights is { } all ? FsaLiveFlights.OthersLines(all.Where(p => !ReferenceEquals(p, myLive)).ToList(), MySimPosition()) : null,
            Stands.ArrivalLine, Weather: DestinationWeatherLine, Schedule: OnTimeLine(), ScheduleBrief: OnTimeBrief(),
            LandingWeight: LandingWeightLine(b, fresh ? f.TotalWeightLbs * 0.45359237 : null));
    }

    private readonly Dictionary<string, double> _typePageMaxLandingKg = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _typePageMaxLandingAsked = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>FS Airlines' maximum landing weight for the booked type: the one on its aircraft type page (the
    /// website, text; no API call), else this flight's screen read of the client's Flying page when it agrees with the
    /// SimBrief airframe (<see cref="FsaLandingWeight.Choose"/>). Null when neither is usable.</summary>
    public async Task<double?> FsaMaxLandingKgAsync(FsaBookedFlight b, double? simBriefMaxKg = null)
    {
        string icao = b.Aircraft?.Icao ?? "";
        if (icao.Length == 0) return null;
        if (!_typePageMaxLandingKg.ContainsKey(icao))
        {
            try
            {
                if (await TypeSpecKgAsync(b.Aircraft?.TypeId ?? 0, "Max Landing Weight") is double page)
                {
                    _typePageMaxLandingKg[icao] = page;
                    Log.Info("fsairlines", FormattableString.Invariant($"FS Airlines' maximum landing weight for {icao} from its aircraft page: {page:0} kg"));
                }
            }
            catch (Exception ex) { Log.Info("fsairlines", $"maximum landing weight page: {ex.Message}"); }
        }
        return KnownMaxLandingKg(b, simBriefMaxKg);
    }

    /// <summary>What is known now, without reading anything: the type page's figure if read this session, else this
    /// flight's checked screen read (<see cref="FsaLandingWeight.Choose"/>), the SimBrief airframe's maximum from the
    /// given figure or this flight's plan.</summary>
    private double? KnownMaxLandingKg(FsaBookedFlight b, double? simBriefMaxKg = null)
    {
        string icao = b.Aircraft?.Icao ?? "";
        if (icao.Length == 0) return null;
        double? page = _typePageMaxLandingKg.TryGetValue(icao, out double kept) ? kept : null;
        simBriefMaxKg ??= FlightPlan(b)?.MaxLandingKg is double sb && sb > 0 ? sb : null;
        double? chosen = FsaLandingWeight.Choose(page, _flightMaxLandingKg, simBriefMaxKg);
        if (page == null && _flightMaxLandingKg is double read && chosen == null && _screenReadDropLogged != read)
        {
            _screenReadDropLogged = read;
            Log.Info("fsairlines", FormattableString.Invariant($"screen read of {read:0} kg not used: no type page figure, and it does not agree with the SimBrief airframe's {simBriefMaxKg?.ToString("0") ?? "unknown"} kg"));
        }
        return chosen;
    }
    private double? _screenReadDropLogged;

    /// <summary>The ACARS SimBrief plan when it is this flight's, in this type; else null.</summary>
    private SimBriefPlan? FlightPlan(FsaBookedFlight b) =>
        _acarsPlan is { } p && Same(p.Origin, b.Dep) && Same(p.Destination, b.Arr)
        && string.Equals(p.AircraftIcao.Trim(), (b.Aircraft?.Icao ?? "").Trim(), StringComparison.OrdinalIgnoreCase) ? p : null;

    /// <summary>The In flight list's landing weight line (<see cref="FsaLandingWeight.InFlightLine"/>): FS Airlines'
    /// maximum from its aircraft type page (<see cref="KnownMaxLandingKg"/>), the SimBrief plan's figures when the
    /// plan is this flight's in this type.</summary>
    private string? LandingWeightLine(FsaBookedFlight b, double? nowKg)
    {
        string icao = b.Aircraft?.Icao ?? "";
        // the type page is read once, in the background; the line has it on the next refresh
        if (icao.Length > 0 && !_typePageMaxLandingKg.ContainsKey(icao) && _typePageMaxLandingAsked.Add(icao)) _ = FsaMaxLandingKgAsync(b);
        var plan = FlightPlan(b);
        return FsaLandingWeight.InFlightLine(nowKg, KnownMaxLandingKg(b), plan?.MaxLandingKg, plan?.EstLandingKg);
    }

    // ---------------- destination weather (the diversion helper) ----------------

    /// <summary>How far out the destination's weather is first checked, and where it is checked once more.</summary>
    public const double WeatherCheckNm = 200, WeatherRecheckNm = 80;

    /// <summary>"Weather at Hong Kong: visibility 300 metres, ..." for the In flight list, once checked; else null.</summary>
    public string? DestinationWeatherLine { get; private set; }

    private string? _wxDest;
    private bool _wxFar, _wxNear, _wxBusy, _wxSaidPoor;
    /// <summary>The report the poor-weather warning was spoken from (the second look stays quiet on the same one).</summary>
    private string? _wxPoorMetar;
    private int _wxTries;
    private DateTime _wxNextTryUtc;

    private void ResetDestinationWeather()
    {
        _wxDest = null;
        _wxFar = _wxNear = _wxSaidPoor = false;
        _wxPoorMetar = null;
        _wxTries = 0;
        _wxNextTryUtc = default;
        DestinationWeatherLine = null;
    }

    /// <summary>
    /// The destination's METAR is read 200 miles out (when the arrival stand is picked) and once more at 80, from
    /// the public weather service (no FS Airlines call). Poor weather (FsaWeatherCheck's limits) is spoken with up
    /// to two airports near the destination whose weather is not poor and whose runway is long enough for this
    /// flight; better weather at the second look is said too. A diversion's new destination is checked the same way.
    /// </summary>
    private void WatchDestinationWeather(SimConnectManager.FsaGuardData d, FsaBookedFlight b)
    {
        if (!S.WarnDestinationWeather || _wxBusy || d.OnGround > 0.5 || DateTime.UtcNow < _wxNextTryUtc) return;
        var db = _airports();
        if (db == null) return;
        string dest = CurrentDestination(b);
        if (!string.Equals(dest, _wxDest, StringComparison.OrdinalIgnoreCase)) { ResetDestinationWeather(); _wxDest = dest; }
        if (_wxFar && _wxNear) return;
        var apt = db.GetAirport(dest);
        if (apt == null) return;
        double nm = FsaPenaltyGuard.DistanceNm(d.Latitude, d.Longitude, apt.Latitude, apt.Longitude);
        bool near = nm <= WeatherRecheckNm;
        if (nm > WeatherCheckNm || (_wxFar && !near)) return;
        _wxBusy = true;
        _ = CheckDestinationWeatherAsync(db, b, dest, apt, near);
    }

    private async Task CheckDestinationWeatherAsync(IAirportDataProvider db, FsaBookedFlight b, string dest, Airport apt, bool near)
    {
        try
        {
            string? metarText = await PublicMetar.GetAsync(dest);
            var weather = FsaWeatherCheck.Assess(metarText);
            if (!string.Equals(dest, _wxDest, StringComparison.OrdinalIgnoreCase)) return;   // diverted meanwhile
            if (weather == null)
            {
                // no report (a small field) or the service is down: three tries five minutes apart, then left
                if (++_wxTries >= 3) { _wxFar = true; _wxNear = near; _wxTries = 0; }
                _wxNextTryUtc = DateTime.UtcNow.AddMinutes(5);
                return;
            }
            _wxTries = 0;
            _wxFar = true;
            if (near) _wxNear = true;
            string name = AirportName(db, dest);
            DestinationWeatherLine = FsaDiversionAdvice.ListLine(name, weather);
            Log.Info("weather", $"{dest} at {(near ? WeatherRecheckNm : WeatherCheckNm):0} nm: {weather.Summary}{(weather.Poor ? " (poor)" : "")}");
            // the second look with the same report: the warning was spoken in full and kept as a message already
            if (weather.Poor && _wxSaidPoor && string.Equals(metarText?.Trim(), _wxPoorMetar, StringComparison.Ordinal))
            {
                StateChanged?.Invoke(this, EventArgs.Empty);
                return;
            }
            if (weather.Poor)
            {
                string? type = b.Aircraft?.Icao is { Length: > 0 } ti && FsaAirportFit.MinRunwayFt(ti) != null ? ti : null;
                var found = await AlternatesAsync(db, b.Dep, dest, apt, type);
                if (!string.Equals(dest, _wxDest, StringComparison.OrdinalIgnoreCase) || !Guard.FlightActive) return;
                var (alternates, outOfFuel) = WithDiversionFuel(found, dest, apt, b);
                _wxSaidPoor = true;
                _wxPoorMetar = metarText?.Trim();
                Log.Info("weather", $"alternates for {dest}: {(alternates.Count == 0 ? "none" : string.Join("; ", alternates.Select(a => a.Line + (a.LandingFuelKg is double k ? $", lands with {k:0} kg" : ""))))}"
                                    + (outOfFuel.Count > 0 ? $"; beyond the fuel: {string.Join(", ", outOfFuel)}" : ""));
                string warning = FsaDiversionAdvice.Spoken(name, weather, alternates, type != null ? TypeName(b.Aircraft!) : null, outOfFuel);
                Say(warning);                 // acted on now: spoken in full
                AcarsKeepWarning(warning);    // and kept, to read again
            }
            else if (_wxSaidPoor)
            {
                _wxSaidPoor = false;
                _wxPoorMetar = null;
                string better = $"The weather at {name} has improved: {weather.Summary}.";
                // the pilot was told they may need to divert: the all-clear is spoken, not left inside a message
                Say(better);
                await AcarsWeatherUpdateAsync(dest, metarText, better);
            }
            else if (near) await AcarsWeatherUpdateAsync(dest, metarText, null);   // a newer report than the arrival weather: an update
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) { Log.Info("weather", $"destination weather: {ex.Message}"); _wxNextTryUtc = DateTime.UtcNow.AddMinutes(5); }
        finally { _wxBusy = false; }
    }

    /// <summary>
    /// The alternates named in the weather warning: those the fuel on board reaches with the final reserve left
    /// (<see cref="FsaDiversionAdvice.LandingFuelKg"/>, from the SimBrief plan's burn), with what they would land with;
    /// and the names of those it does not. Without a plan for this flight or a fresh frame, nothing is said about fuel
    /// and every one stays. At most <see cref="FsaDiversionAdvice.AlternatesNamed"/> are named.
    /// </summary>
    private (List<FsaAlternate> named, List<string> outOfFuel) WithDiversionFuel(List<FsaAlternate> found, string dest, Airport destApt, FsaBookedFlight b)
    {
        var plan = _acarsPlan is { Summary: { } sum } p && Same(p.Origin, b.Dep) && Same(p.Destination, b.Arr) ? sum : null;
        var f = LastFrame;
        if (plan == null || f is not { } fr || (DateTime.UtcNow - _lastFrameUtc).TotalSeconds > 30 || fr.FuelLbs <= 0)
            return (found.Take(FsaDiversionAdvice.AlternatesNamed).ToList(), new());
        double fob = fr.FuelLbs * 0.45359237;
        double toDest = FsaPenaltyGuard.DistanceNm(fr.Latitude, fr.Longitude, destApt.Latitude, destApt.Longitude);
        int altNm = plan.Alternates.Count > 0 ? plan.Alternates[0].DistanceNm : 0;
        var named = new List<FsaAlternate>();
        var beyond = new List<string>();
        foreach (var a in found)
        {
            double? left = FsaDiversionAdvice.LandingFuelKg(fob, toDest, a.DistanceNm, plan.TripKg, plan.DistanceNm, plan.AlternateKg, altNm);
            if (left is double kg && plan.ReserveKg > 0 && kg < plan.ReserveKg) { beyond.Add(a.Name); continue; }
            if (named.Count < FsaDiversionAdvice.AlternatesNamed) named.Add(a with { LandingFuelKg = left });
        }
        // the beyond-fuel ones are worth saying only when they are nearer than, or instead of, those named
        if (named.Count == FsaDiversionAdvice.AlternatesNamed) beyond.Clear();
        return (named, beyond.Take(2).ToList());
    }

    /// <summary>Airports near the destination with a long enough runway and weather that is not poor, best first
    /// (clearly good weather, then nearest); up to <see cref="FsaDiversionAdvice.CandidatesChecked"/>. With the
    /// aircraft type known (<paramref name="aircraftIcao"/>), the runway is judged for that type
    /// (<see cref="FsaAirportFit"/>: length, a hard surface, an A380's width); otherwise by the two airports the flight
    /// was planned between.</summary>
    public static async Task<List<FsaAlternate>> AlternatesAsync(IAirportDataProvider db, string dep, string dest, Airport destApt, string? aircraftIcao = null)
    {
        var candidates = await Task.Run(() =>
        {
            double Longest(string icao) { var r = db.GetRunways(icao); return r.Count > 0 ? r.Max(x => x.Length) : 0; }
            var info = aircraftIcao != null ? db.LongestRunways() : null;
            double need = aircraftIcao != null && FsaAirportFit.MinRunwayFt(aircraftIcao) is int typeNeed ? typeNeed
                : FsaDiversionAdvice.RunwayNeededFt(Longest(dep), Longest(dest));
            var near = new List<(string icao, string name, double dist)>();
            foreach (var icao in db.GetNearbyAirportICAOs(destApt.Latitude, destApt.Longitude, FsaDiversionAdvice.AlternateRadiusNm)
                         .Where(i => i.Length == 4 && !i.Equals(dest, StringComparison.OrdinalIgnoreCase)).Distinct())
            {
                var a = db.GetAirport(icao);
                if (a == null) continue;
                double dist = FsaPenaltyGuard.DistanceNm(destApt.Latitude, destApt.Longitude, a.Latitude, a.Longitude);
                if (dist <= FsaDiversionAdvice.AlternateRadiusNm) near.Add((icao, a.Name, dist));
            }
            // runways are read nearest first and only until enough airports qualify (most fields nearby are small)
            var list = new List<(string icao, string name, double dist, double longest)>();
            foreach (var n in near.OrderBy(x => x.dist))
            {
                double longest = Longest(n.icao);
                bool fits = longest >= need && (aircraftIcao == null || FsaAirportFit.Suits(aircraftIcao, info?.GetValueOrDefault(n.icao)));
                if (fits) list.Add((n.icao, n.name, n.dist, longest));
                if (list.Count >= FsaDiversionAdvice.CandidatesChecked) break;
            }
            return list;
        });
        // the nearest few with a long enough runway, their weather in one request
        var nearest = candidates.Take(FsaDiversionAdvice.CandidatesChecked).ToList();
        var metars = await PublicMetar.GetManyAsync(nearest.Select(c => c.icao));
        // an airport with no weather report is not offered: its weather is unknown, not good. Clearly good weather
        // comes before weather that is merely not poor (a field at 800 metres and 200 feet is no refuge), then nearest.
        return nearest
            .Select(c => (c, wx: FsaWeatherCheck.Assess(metars.GetValueOrDefault(c.icao))))
            .Where(x => x.wx is { Poor: false })
            .OrderByDescending(x => FsaDiversionAdvice.ClearlyGood(x.wx!))
            .ThenBy(x => x.c.dist)
            .Select(x => new FsaAlternate(x.c.icao, x.c.name, x.c.dist, x.c.longest, x.wx!))
            .ToList();
    }

    /// <summary>The divert page's nearby list with each of the first few airports' weather added (public service).</summary>
    public async Task<List<(string icao, string line)>> WithWeatherAsync(List<(string icao, string line)> nearby, int howMany = 6)
    {
        var result = new List<(string icao, string line)>(nearby.Count);
        var metars = await PublicMetar.GetManyAsync(nearby.Take(howMany).Select(n => n.icao));
        for (int i = 0; i < nearby.Count; i++)
        {
            var (icao, line) = nearby[i];
            if (i < howMany && FsaWeatherCheck.Assess(metars.GetValueOrDefault(icao)) is { } wx)
                line += (wx.Poor ? ". POOR weather: " : ". Weather: ") + wx.Summary;
            result.Add((icao, line));
        }
        return result;
    }

    /// <summary>
    /// Where the flight is going: the booked destination, or the client's Flying page destination once its Divert
    /// page was open this flight. That one is read off the screen, and one misread letter is another real airport
    /// (LFPG, LFPC), so it replaces the booked one only after the Divert page, and only when the nav database (if
    /// there is one) knows it.
    /// </summary>
    /// <summary>The airport the sim has the aircraft on the ground at (within 3 nm, a recent frame), or null.</summary>
    private string? SimGroundAirport() =>
        LastFrame is { } f && f.OnGround > 0.5 && (DateTime.UtcNow - _lastFrameUtc).TotalSeconds <= 30
            ? _airports()?.NearestAirport(f.Latitude, f.Longitude, 3, 0)?.ICAO : null;

    public string CurrentDestination(FsaBookedFlight b)
    {
        var page = _flyingPage;
        var db = _airports();
        if (_divertPageSeen && page != null && FsaInFlight.DestinationFromPage(page) is { } shown
            && (db == null || db.GetAirport(shown) != null))
            return shown;
        return b.Arr;
    }

    private void RelabelStatic()
    {
        IntPtr w = _client;
        var controls = FsaClientWindow.Controls(w, visibleOnly: false);
        var labels = controls.Where(c => c.Kind != FsaControlKind.Other && c.Id is not (2 or 12 or 13))
            .Select(c => FsaPageBuilder.Present(c, "", c.Bounds.X >= 190))
            .Where(p => !p.Name.StartsWith("Field ", StringComparison.Ordinal) && !p.Name.StartsWith("Button ", StringComparison.Ordinal)
                        && !(p.Control.Kind == FsaControlKind.Button && p.Control.Text is "Change" or "+" or "-"))
            .Select(p => (p.Control.Id, p.Name, p.Control.Kind == FsaControlKind.CheckBox, p.Control.Kind == FsaControlKind.Button));
        FsaClientWindow.Relabel(w, labels);
    }

    // ---------------- website ----------------

    public bool HasLogin => !string.IsNullOrWhiteSpace(S.FsAirlinesUsername) && !string.IsNullOrEmpty(S.FsAirlinesPasswordProtected);

    /// <summary>Signs in with the saved username and password (once per session, again when the token is refused).</summary>
    public async Task<FsaResult<FsaPilot>> EnsureLoginAsync(bool force = false)
    {
        if (Pilot != null && !force) return new("SUCCESS", Pilot);
        if (!HasLogin) return new("LOGIN", null, "Sign in to FS Airlines in Settings, FS Airlines tab, first");
        // a refused sign-in is the answer for a while: every part of the window asking again cost a call each (a
        // pilot not yet accepted by the airline, 2026-11-30: refused 20 times in 4 minutes); Settings clears it
        if (_refused is { } no && no.For == LoginIdentity() && DateTime.UtcNow < no.Until) return no.Answer;
        // start-up asks from several places at once (window, welcome, reminder, competition): one sign-in serves them
        if (!force && _loginInFlight is { } pending) return await pending;
        var task = LoginCoreAsync(allowKept: !force);
        if (!force) _loginInFlight = task;
        try { return await task; }
        finally { if (_loginInFlight == task) _loginInFlight = null; }
    }

    private Task<FsaResult<FsaPilot>>? _loginInFlight;

    /// <summary>The sign-in kept across restarts for this long (an update restarts the app, and each sign-in is a
    /// call): a move or a booking signs in afresh anyway, and a refused token signs in again (PilotCallAsync).</summary>
    private static readonly TimeSpan KeptLoginFor = TimeSpan.FromHours(1);
    private static string KeptLoginFile => Path.Combine(AppPaths.DataFolder, "pilot.json");

    private async Task<FsaResult<FsaPilot>> LoginCoreAsync(bool allowKept = true)
    {
        if (allowKept && KeptLogin() is { } kept)
        {
            Pilot = kept; PilotIsKept = true; FsaWeight.AccountPounds = FsaWeight.IsPounds(kept.WeightUnit);
            Log.Info("fsairlines", "pilotLogin: SUCCESS (kept)");
            StateChanged?.Invoke(this, EventArgs.Empty);
            return new("SUCCESS", kept);
        }
        var r = await Api.LoginAsync(S.FsAirlinesUsername.Trim(), FsaSecret.Unprotect(S.FsAirlinesPasswordProtected));
        // a pilot of another airline (or one whose application to this airline is not accepted yet) is not this airline's pilot
        if (r.Ok && r.Data!.VaId > 0 && r.Data.VaId != Credentials().vaId)
            return Refused(new("NOT MEMBER", null, NotMember));
        if (r.Ok) { _signedInUtc = _locationLearnedUtc = DateTime.UtcNow; }
        if (r.Ok) { Pilot = r.Data; PilotIsKept = false; FsaWeight.AccountPounds = FsaWeight.IsPounds(r.Data!.WeightUnit); KeepLogin(); _refused = null; }
        else if (r.Status is "INVALID" or "NOT FOUND" or "LOGIN" or "NOT VA MEMBER") return Refused(r with { Error = SignInRefused });
        StateChanged?.Invoke(this, EventArgs.Empty);
        return r;
    }

    /// <summary>How long a refused sign-in stands before it is tried again (or until the sign-in in Settings changes).</summary>
    private static readonly TimeSpan RefusedFor = TimeSpan.FromMinutes(10);
    private (string For, DateTime Until, FsaResult<FsaPilot> Answer)? _refused;

    private string LoginIdentity() => S.FsAirlinesUsername.Trim().ToLowerInvariant() + "|" + S.FsAirlinesPasswordProtected;

    private FsaResult<FsaPilot> Refused(FsaResult<FsaPilot> answer)
    {
        _refused = (LoginIdentity(), DateTime.UtcNow + RefusedFor, answer);
        Log.Info("fsairlines", $"sign-in refused ({answer.Status}): not asked again for {RefusedFor.TotalMinutes:0} minutes unless the sign-in changes");
        StateChanged?.Invoke(this, EventArgs.Empty);
        return answer;
    }

    /// <summary>What a refused sign-in may mean: a typing mistake, or not (yet) a pilot of the airline — a new
    /// application has to be accepted by a manager first, and until then FS Airlines does not know the pilot here.</summary>
    public const string SignInRefused = "FS Airlines did not accept the sign-in. Check your username and password, and that you are a pilot of BVI virtual: if you have just applied, a manager has to accept your application before you can sign in here";
    public const string NotMember = "You are signed in to FS Airlines, but not as a pilot of BVI virtual yet. Join BVI virtual on fsairlines.net; once a manager has accepted you, sign in here again";

    /// <summary>The pilot came from the sign-in kept across a restart: where they are may have changed since (a move
    /// or a flight while the app was closed).</summary>
    private string? _routeAskedAbout;

    public bool PilotIsKept { get; private set; }

    /// <summary>FS Airlines moved the pilot and the sign-in that would say so failed: the new airport is known anyway
    /// (left at the old one, the next move was priced from the wrong airport and a move to where the pilot already
    /// is was offered).</summary>
    public void PilotMovedTo(string icao)
    {
        if (Pilot is not { } me) return;
        Log.Info("fsairlines", $"pilot location now: {me.Location} -> {icao}");
        Pilot = me with { Location = icao.ToUpperInvariant() };
        _locationLearnedUtc = DateTime.UtcNow;
        KeepLogin(refreshTime: false);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The pilot as FS Airlines has them now, for anything that moves them or depends on where they are: a
    /// kept sign-in is replaced by a fresh one (one call, once).</summary>
    public Task<FsaResult<FsaPilot>> FreshPilotAsync() => PilotIsKept ? EnsureLoginAsync(force: true) : EnsureLoginAsync();

    // ---------------- where the pilot is and their budget, from answers already had ----------------
    // None of this asks FS Airlines: the shared key's daily allowance is small. It uses the sign-ins and the
    // getPilotData reads other features make anyway (the Logbook's career), and the FS Airlines client's own box.

    /// <summary>When this session's last fresh sign-in came (null: none, the sign-in was kept from before a restart).</summary>
    private DateTime? _signedInUtc;
    /// <summary>When something that changes the budget last happened (the gate forgot getPilotData for it).</summary>
    private DateTime _budgetChangedUtc = DateTime.MinValue;
    /// <summary>When the app last learned where the pilot is (a fresh sign-in, a move, a filed flight).</summary>
    private DateTime _locationLearnedUtc = DateTime.MinValue;
    private DateTime _reportUploadedUtc = DateTime.MinValue;

    private void OnGateForgotten(string[]? functions)
    {
        if (functions == null || functions.Contains("getPilotData")) _budgetChangedUtc = DateTime.UtcNow;
    }

    /// <summary>The budget for the Pilot list (<see cref="FsaPilotBox"/>): the newest of what is known, and only
    /// when nothing has changed it since; null when not known.</summary>
    public double? KnownBudget()
    {
        if (Pilot is not { } p) return null;
        var kept = Api.KeptPilotData(p.PilotId);
        return FsaPilotBox.ChooseBudget(kept is { } k ? (k.budget, k.at) : null,
            _signedInUtc is { } at ? (p.Budget, at) : null, _budgetChangedUtc);
    }

    /// <summary>
    /// A getPilotData answer another feature read that is newer than what the app knows of where the pilot is, and
    /// says somewhere else (a transfer made on the website): the app follows it.
    /// </summary>
    public void FollowKeptLocation()
    {
        if (Pilot is not { } p || Api.KeptPilotData(p.PilotId) is not { } k || k.at <= _locationLearnedUtc) return;
        if (FsaPilotBox.AdoptLocation(p.Location, k.location, DateTime.UtcNow - _reportUploadedUtc) is { } icao) PilotMovedTo(icao);
    }

    private FsaPilot? KeptLogin()
    {
        try
        {
            if (!File.Exists(KeptLoginFile)) return null;
            using var d = System.Text.Json.JsonDocument.Parse(File.ReadAllText(KeptLoginFile));
            var r = d.RootElement;
            if (!string.Equals(r.GetProperty("user").GetString(), S.FsAirlinesUsername.Trim(), StringComparison.OrdinalIgnoreCase)) return null;
            if (r.GetProperty("va").GetInt32() != Credentials().vaId) return null;
            var at = r.GetProperty("at").GetDateTime();
            if (DateTime.UtcNow - at > KeptLoginFor || at > DateTime.UtcNow.AddMinutes(5)) return null;   // old, or a clock moved
            var p = System.Text.Json.JsonSerializer.Deserialize<FsaPilot>(FsaSecret.Unprotect(r.GetProperty("pilot").GetString() ?? ""));
            return p is { PilotId: > 0 } ? p : null;
        }
        catch (Exception ex) { Log.Info("fsairlines", $"kept sign-in: {ex.Message}"); return null; }
    }

    /// <summary>Keeps the signed-in pilot (token protected for this Windows user) with the time it was signed in; a
    /// location learned since (a filed report) is written over it, keeping that time.</summary>
    private void KeepLogin(bool refreshTime = true)
    {
        try
        {
            if (Pilot == null) return;
            DateTime at = DateTime.UtcNow;
            if (!refreshTime)
            {
                // a location learned since: written over a kept sign-in only, keeping its time (never starting one)
                if (!File.Exists(KeptLoginFile)) return;
                using var d = System.Text.Json.JsonDocument.Parse(File.ReadAllText(KeptLoginFile));
                at = d.RootElement.GetProperty("at").GetDateTime();
            }
            string json = System.Text.Json.JsonSerializer.Serialize(new
            {
                user = S.FsAirlinesUsername.Trim(), va = Credentials().vaId, at,
                pilot = FsaSecret.Protect(System.Text.Json.JsonSerializer.Serialize(Pilot)),
            });
            File.WriteAllText(KeptLoginFile, json);
        }
        catch (Exception ex) { Log.Info("fsairlines", $"keep sign-in: {ex.Message}"); }
    }

    /// <summary>Signs out and forgets everything tied to the airline (a changed airline ID or key must not keep the
    /// previous airline's routes, fleet or type weights).</summary>
    public void SignOut()
    {
        try { File.Delete(KeptLoginFile); } catch { }
        Pilot = null; _signedInUtc = null; Booked = null; Web.SignOut(); _refused = null; _briefingRead = null;
        Api.Gate.ForgetAll();
        _routes = null; _aircraft = null; _fleets = null; _specsByType.Clear();
    }

    /// <summary>The server's words for a refused or expired pilot token.</summary>
    internal static bool IsTokenRefused(string status) =>
        status.Contains("TOKEN", StringComparison.OrdinalIgnoreCase) || status.Contains("LOGIN", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A pilot call (book, cancel, transfer, bookable routes or aircraft) with a fresh sign-in and ONE retry when the
    /// server refuses the token: the token is kept for the session, and it expires.
    /// </summary>
    public async Task<FsaResult<T>> PilotCallAsync<T>(Func<FsaPilot, Task<FsaResult<T>>> call)
    {
        var login = await EnsureLoginAsync();
        if (!login.Ok) return new(login.Status, default, login.Explain());
        var r = await call(login.Data!);
        if (r.Ok || !IsTokenRefused(r.Status)) return r;
        login = await EnsureLoginAsync(force: true);
        if (!login.Ok) return new(login.Status, default, login.Explain());
        return await call(login.Data!);
    }

    /// <summary>The booked or in-progress flight's briefing from the website (what the API lacks: estimated fuel,
    /// passengers by class, weights, destination frequencies and runways, FS Airlines' own SimBrief link).</summary>
    public async Task<(FsaBriefing? briefing, string? error)> GetBriefingAsync()
    {
        // one read serves an F5's booking check and the briefing list straight after it, and nothing else: only inside
        // the pilot's own F5, never across a booking change (the gate forgetting the booking drops it too)
        if (FsaCallGate.IsFresh && _briefingRead is { } kept && DateTime.UtcNow - kept.At < TimeSpan.FromSeconds(15)) return (kept.B, kept.Error);
        var login = await EnsureLoginAsync();
        if (!login.Ok) return (null, login.Explain());
        var (va, _) = Credentials();
        var r = await Web.GetBriefingAsync(va, Pilot!.PilotId,
            () => Web.SignInAsync(S.FsAirlinesUsername.Trim(), FsaSecret.Unprotect(S.FsAirlinesPasswordProtected)));
        _briefingRead = (r.briefing, r.error, DateTime.UtcNow);
        return r;
    }

    private (FsaBriefing? B, string? Error, DateTime At)? _briefingRead;

    /// <summary>The booking page read in the last few seconds, or null.</summary>
    public FsaBriefing? RecentBriefing => _briefingRead is { } k && DateTime.UtcNow - k.At < TimeSpan.FromSeconds(15) ? k.B : null;

    /// <summary>
    /// The airline's schedule (3,600 routes at BVI: the biggest answer there is). <paramref name="refresh"/> asks for
    /// a recent one: a copy FS Airlines gave within <paramref name="youngEnough"/> (10 minutes) is recent enough,
    /// so each step of a booking, the training check at every start and an update's restart do not each download it
    /// again (a pilot's log, 2026-11-30: five times in 13 minutes). The pilot's own Refresh or F5 always reads it.
    /// </summary>
    public async Task<List<FsaRoute>?> RoutesAsync(bool refresh = false, TimeSpan? youngEnough = null)
    {
        if (refresh && !FsaCallGate.IsFresh && Api.Gate.KeptAt("getRouteList", new Dictionary<string, string>()) is { } at
            && DateTime.UtcNow - at < (youngEnough ?? TimeSpan.FromMinutes(10)))
            refresh = false;
        if (_routes != null && !refresh && DateTime.UtcNow - _routesAt < TimeSpan.FromMinutes(30)) return _routes;
        using var fresh = refresh ? FsaCallGate.Fresh() : null;
        var r = await Api.GetRouteListAsync();
        // off the window's thread: thousands of routes (1.21.0 did this on it, one database scan per airport, and froze
        // the window for over a minute at every start)
        if (r.Ok && r.Data != null) { var data = r.Data; _routes = await Task.Run(() => WithSoundTimes(data)); _routesAt = DateTime.UtcNow; }
        return _routes;
    }

    /// <summary>
    /// The schedule with every time that cannot be right replaced by an estimate from the distance, marked as such
    /// (<see cref="FsaScheduleTimes"/>): every list, the length filter and the booked flight then say something
    /// sensible instead of "13:30 to 50:20, 36 hours 50 minutes". Without a navigation database only the ones that
    /// are not times at all can be found, and they are left as they are.
    /// </summary>
    private List<FsaRoute> WithSoundTimes(List<FsaRoute> routes)
    {
        // every airport's position in one query, never one lookup per route (each is a full scan of the database)
        var pos = _airports()?.AllPositions();
        int fixedCount = 0;
        var result = routes.Select(x =>
        {
            double? nm = pos != null && pos.TryGetValue(x.Dep, out var a) && pos.TryGetValue(x.Arr, out var b)
                ? FsaPenaltyGuard.DistanceNm(a.lat, a.lon, b.lat, b.lon) : null;
            if (FsaScheduleTimes.Corrected(x.DepTime, x.ArrTime, nm) is not { } t) return x;
            fixedCount++;
            return x with { DepTime = t.dep, ArrTime = t.arr, TimesEstimated = true, ScheduledArrTime = x.ArrTime };
        }).ToList();
        if (fixedCount > 0) Log.Info("fsairlines", $"schedule: {fixedCount} of {routes.Count} routes have times that cannot be right; estimated from the distance");
        return result;
    }

    public async Task<List<FsaAircraft>?> AircraftAsync(bool refresh = false)
    {
        if (_aircraft != null && !refresh && DateTime.UtcNow - _aircraftAt < TimeSpan.FromMinutes(10)) return _aircraft;
        using var fresh = refresh ? FsaCallGate.Fresh() : null;
        var r = await Api.GetAircraftListAsync();
        if (r.Ok && r.Data != null)
        {
            _aircraft = r.Data;
            _aircraftAt = DateTime.UtcNow;
            // a kept answer can be older than this moment: what matters is when FS Airlines said it
            AircraftReadAtUtc = Api.Gate.KeptAt("getAircraftList", new Dictionary<string, string>()) ?? DateTime.UtcNow;
        }
        return _aircraft;
    }

    /// <summary>When the fleet list held came from FS Airlines (UTC).</summary>
    public DateTime AircraftReadAtUtc { get; private set; } = DateTime.MinValue;

    /// <param name="refresh">An aircraft belongs to a fleet the kept list does not name: read it again now.</param>
    public async Task<List<FsaFleet>?> FleetsAsync(bool refresh = false)
    {
        if (_fleets != null && !refresh) return _fleets;
        using var fresh = refresh ? FsaCallGate.Fresh() : null;
        var r = await Api.GetFleetListAsync();
        if (r.Ok) _fleets = r.Data;
        return _fleets;
    }

    /// <summary>The signed-in pilot's booked flight, joined with its route and aircraft.</summary>
    public async Task<FsaResult<FsaBookedFlight>> LoadBookedFlightAsync()
    {
        // While a flight is under way it cannot change except through the client's own log (aborted, or the report
        // filed), and each of those forgets it: the flight already read stands, at no cost to the shared allowance.
        if (Guard.FlightActive && Booked?.InProgressState != null && !FsaCallGate.IsFresh) return new("SUCCESS", Booked);
        // straight after a filed report there is no booking, and that is known without asking (F5 still reads)
        if (_noBookingAfterReport && !FsaCallGate.IsFresh) { Booked = null; return new("NOT FOUND", null, "You have no FS Airlines flight booked or in progress"); }
        // the pilot's F5 with a booking held, before Fly!: the booking page on the website says whether it is still the
        // same (none of the shared allowance); only a missing or different booking there asks the API
        if (FsaCallGate.IsFresh && Booked is { InProgressState: null } held && !Guard.FlightActive)
        {
            var (page, _) = await GetBriefingAsync();
            if (FsaReadyCheck.BriefingShowsBooking(page, held))
            {
                Log.Info("fsairlines", $"booked flight {held.Number} confirmed on the website (no API call)");
                StateChanged?.Invoke(this, EventArgs.Empty);
                return new("SUCCESS", held);
            }
        }
        var login = await EnsureLoginAsync();
        if (!login.Ok) return new(login.Status, null, login.Explain());
        var r = await Api.GetBookedFlightsAsync();
        _noBookingAfterReport = false;   // a real read now says what is booked
        // "NOT FOUND" is how the API answers an EMPTY list (no bookings in the airline): carry on to the active flights
        if (!r.Ok && r.Status != "NOT FOUND") return new(r.Status, null, r.Explain());
        var mine = (r.Data ?? new()).FirstOrDefault(b => b.userId == Pilot!.PilotId);
        string? inProgress = null;
        if (mine.number == null)
        {
            // pressing Fly! moves the booking to the active flights (measured 2026-11-27)
            var active = await Api.GetActiveFlightsAsync();   // "NOT FOUND" (none) leaves Data null
            var a = active.Data?.FirstOrDefault(x => x.userId == Pilot!.PilotId) ?? default;
            if (a.number != null)
            {
                mine = (a.userId, a.number, a.dep, a.arr, a.pax, a.eco, a.bus, a.first, a.cargo, a.acId);
                inProgress = a.state.Length > 0 ? a.state : "in progress";
            }
        }
        if (mine.number == null) { Booked = null; ClearAborted(); return new("NOT FOUND", null, "You have no FS Airlines flight booked or in progress"); }
        if (inProgress == null) ClearAborted();   // back in the hangar: the aborted flight is over
        var routes = await RoutesAsync();
        bool charter = mine.number.Equals("CHARTER", StringComparison.OrdinalIgnoreCase);
        FsaRoute? Find(List<FsaRoute>? list) => charter ? null : list?.FirstOrDefault(x => x.Number == mine.number && x.Dep == mine.dep && x.Arr == mine.arr)
                    ?? list?.FirstOrDefault(x => x.Number == mine.number);
        var route = Find(routes);
        string routeKey = $"{mine.number}|{mine.dep}|{mine.arr}";
        if (route == null && !charter && routes != null && _routeAskedAbout != routeKey)
        {
            _routeAskedAbout = routeKey;   // once: a route deleted or renumbered since the booking is never found, however often asked
            // a flight added to the schedule since the copy held is read in now (a copy minutes old is enough)
            route = Find(routes = await RoutesAsync(refresh: true));
        }
        // nobody else can move or fly an aircraft this pilot has booked: the list already held describes it, and
        // so does the one kept on disk from before a restart, however old, as long as it lists this aircraft
        var ac = _aircraft?.FirstOrDefault(a => a.Id == mine.acId) ?? KeptAircraft(mine.acId)
                 ?? (await FleetListAsync())?.FirstOrDefault(a => a.Id == mine.acId);
        Booked = new FsaBookedFlight(mine.number, mine.dep, mine.arr, mine.pax, mine.eco, mine.bus, mine.first, mine.cargo, mine.acId, route, ac, inProgress);
        StateChanged?.Invoke(this, EventArgs.Empty);
        return new("SUCCESS", Booked);
    }

    /// <summary>The booked aircraft from the fleet list kept on disk, without asking FS Airlines; null when nothing
    /// kept lists it (a new booking on an aircraft not seen before is then read as usual).</summary>
    private FsaAircraft? KeptAircraft(int acId)
    {
        if (acId <= 0 || FsaCallGate.IsFresh) return null;
        try { return Api.ParseKeptAircraftList()?.FirstOrDefault(a => a.Id == acId); }
        catch (Exception ex) { Log.Debug("fsairlines", $"kept aircraft list: {ex.Message}"); return null; }
    }

    private async Task LoadBookedFlightForGuardAsync()
    {
        try
        {
            if (!HasLogin) return;
            var r = await LoadBookedFlightAsync();
            if (!r.Ok || r.Data is not { } b) return;
            var db = _airports();
            var dep = db?.GetAirport(b.Dep);
            Guard.Departure = dep != null ? (dep.Latitude, dep.Longitude) : null;
            _guardArrivalIcao = null;
            SyncGuardArrival(b);
            Guard.MaxSimRate = b.Route?.SimRate > 0 ? b.Route.SimRate : null;
            if (b.Arr.Length > 0) FlightDestinationKnown?.Invoke(b.Arr);
        }
        catch (Exception ex) { Log.Warn("fsairlines", $"booked flight for the guard: {ex.Message}"); }
    }

    private string? _guardArrivalIcao;

    /// <summary>The guard's arrival airport follows the flight's destination: on a diversion the alternate, so its
    /// short final is not "low altitude away from the airports".</summary>
    private void SyncGuardArrival(FsaBookedFlight b)
    {
        string dest = CurrentDestination(b);
        if (string.Equals(dest, _guardArrivalIcao, StringComparison.OrdinalIgnoreCase)) return;
        _guardArrivalIcao = dest;
        var arr = _airports()?.GetAirport(dest);
        Guard.Arrival = arr != null ? (arr.Latitude, arr.Longitude) : null;
    }

    /// <summary>An airport's METAR: the public weather service first (no allowance), FS Airlines only when it has none.</summary>
    public async Task<string?> MetarAsync(string icao)
    {
        if (await PublicMetar.GetAsync(icao) is { Length: > 0 } metar) return metar;
        var r = await Api.GetMetarAsync(icao);
        return r.Ok && r.Data?.Length > 0 ? r.Data : null;
    }

    /// <summary>
    /// The landing runway at <paramref name="icao"/>: first the runways ATC is landing on, from the SayIntentions
    /// ATIS (its flight.json) and then a VATSIM arrival ATIS, the METAR wind choosing between them when there are
    /// several; only with neither, the METAR wind alone (FsaRunwayPicker), which cannot tell parallels apart.
    /// </summary>
    public async Task<(NavData.Runway runway, NavData.Airport airport, string reason)?> PickDestinationRunwayAsync(string icao)
    {
        var db = _airports();
        var airport = db?.GetAirport(icao);
        if (db == null || airport == null) return null;
        var runways = db.GetRunways(icao);
        var wind = FsaRunwayPicker.WindFromMetar(await MetarAsync(icao));
        var (named, source) = await AtcArrivalRunwaysAsync(icao);
        var atc = FsaAtcRunways.Match(runways, named);
        if (atc.Count > 0 && FsaRunwayPicker.Pick(atc, wind) is { } a)
        {
            string reason = atc.Count == 1
                ? $"the arrival runway on the {source}"
                : $"the {source} gives {string.Join(" and ", atc.Select(r => r.RunwayID))} for arrivals; {a.reason}";
            Log.Info("runway", $"{icao}: {source} arrival runways [{string.Join(",", named)}], picked {a.runway.RunwayID}");
            return (a.runway, airport, reason);
        }
        if (named.Count > 0) Log.Info("runway", $"{icao}: {source} named [{string.Join(",", named)}], none in the navigation database; using the wind");
        var pick = FsaRunwayPicker.Pick(runways, wind);
        return pick is { } p ? (p.runway, airport, p.reason) : null;
    }

    private (DateTime at, FsaEarnings model)? _earnings;

    /// <summary>
    /// The earnings model (<see cref="FsaEarnings"/>), learned from the airline's log as it is kept (the standings and
    /// challenges read it anyway): no API call while a copy is kept, however old; only with none at all, and only when
    /// <paramref name="mayAsk"/> (the pilot pressed Estimate earnings), is it read once. Learned again only when the
    /// kept log changes. Null when there are too few flights to learn from.
    /// </summary>
    public async Task<FsaEarnings?> EarningsModelAsync(bool mayAsk)
    {
        var at = Api.Gate.KeptAt("getFlightReports", FsaApiClient.AirlineLogArgs);
        if (_earnings is { } k && at is { } a0 && k.at == a0) return k.model;
        var log = Api.ParseKeptAirlineLog();
        if (log == null)
        {
            if (!mayAsk) return null;
            var r = await Api.GetAirlineFlightsAsync(FsaApiClient.AirlineLogCount);
            if (!r.Ok || r.Data == null) return null;
            log = r.Data;
            at = Api.Gate.KeptAt("getFlightReports", FsaApiClient.AirlineLogArgs);
        }
        if (log.Count < 20) return null;
        var model = FsaEarnings.Learn(log);
        _earnings = (at ?? DateTime.UtcNow, model);
        Log.Info("earnings", $"learned from {log.Count} flights ({model.FlightsLearned} fares), multiplier {model.Multiplier}");
        return model;
    }

    /// <summary>The great-circle distance between two airports from the navigation database (FS Airlines' reports
    /// use the same), or null without one.</summary>
    public double? RouteDistanceNm(string dep, string arr)
    {
        var db = _airports();
        if (db?.GetAirport(dep) is not { } d || db.GetAirport(arr) is not { } a) return null;
        return FsaPenaltyGuard.DistanceNm(d.Latitude, d.Longitude, a.Latitude, a.Longitude);
    }

    /// <summary>The arrival runways ATC gives at the airport and where they came from: SayIntentions first (the pilot
    /// flying with it hears that ATIS), then VATSIM's arrival or combined ATIS; none when neither names any.</summary>
    private static async Task<(List<string> named, string source)> AtcArrivalRunwaysAsync(string icao)
    {
        var si = FsaAtcRunways.ReadSayIntentions(icao);
        if (si.Count > 0) return (si, "SayIntentions ATIS");
        try
        {
            foreach (var atis in await VatsimAtis.ForAsync(icao))
            {
                var list = FsaAtcRunways.FromAtisText(atis.Text, atis.Kind);
                if (list.Count > 0) return (list, "VATSIM ATIS");
            }
        }
        catch (Exception ex) { Log.Info("runway", $"VATSIM ATIS: {ex.Message}"); }
        return (new(), "");
    }

    private async Task SpeakLatestReportAsync()
    {
        try
        {
            if (!HasLogin) return;
            await Task.Delay(5000);
            if (await NewestReportAsync() is not { } newest) return;
            var detail = await Api.GetReportDetailAsync(newest.Id);
            if (!detail.Ok || detail.Data is not { } d) { Log.Info("fsairlines", $"the filed report could not be read: {detail.Explain()}"); return; }
            Say(DescribeReportBrief(d));
        }
        catch (Exception ex) { Log.Warn("fsairlines", $"the filed report could not be read: {ex.Message}"); }
    }

    private int _reportIdBeforeUpload;
    private bool _noBookingAfterReport;
    private Task<FsaReportSummary?>? _newestReport;

    /// <summary>
    /// The report of the flight just filed. FS Airlines lists it a few seconds after the client's upload, and kept
    /// answers are shared, so a list read before it arrived must not be taken for it: while the newest report is
    /// still the one listed before the upload, the list is read again (up to 4 times, 5 seconds apart). The spoken
    /// report and the Flight tab's Last flight share one wait. Null when it cannot be read.
    /// </summary>
    public Task<FsaReportSummary?> NewestReportAsync()
    {
        if (_newestReport is { IsCompleted: false } pending) return pending;
        return _newestReport = NewestReportCoreAsync();
    }

    /// <summary>The wait for the filed report already under way, if any; never starts one (so no request of its own).</summary>
    public Task ReportListedAsync() => _newestReport is { IsCompleted: false } pending ? pending : Task.CompletedTask;

    private async Task<FsaReportSummary?> NewestReportCoreAsync()
    {
        var login = await EnsureLoginAsync();
        if (!login.Ok) return null;
        int me = login.Data!.PilotId;
        // The airline's log (read after the flight for the competition anyway) carries the new flight: it is taken
        // from there, and added to the kept history, instead of reading the pilot's whole history again.
        for (int attempt = 0; ; attempt++)
        {
            var log = await Api.GetAirlineFlightsAsync(FsaApiClient.AirlineLogCount);
            if (!log.Ok || log.Data == null) return null;
            var mine = log.Data.FirstOrDefault(f => f.PilotId == me);
            if (mine != null && (mine.Id != _reportIdBeforeUpload || _reportIdBeforeUpload == 0))
            {
                Api.MergeNewPilotFlights(me);
                _myFlightsAt = DateTime.MinValue;
                return new FsaReportSummary(mine.Id, mine.Number, mine.Dep, mine.Arr, "", mine.When, mine.AircraftType,
                    mine.Rating, mine.Hours, mine.Passengers, mine.Distance);
            }
            if (attempt >= 3) return null;   // not listed yet: never present the previous flight as this one
            Api.Gate.ForgetKey("getFlightReports", FsaApiClient.AirlineLogArgs);
            await Task.Delay(5000);
        }
    }

    public static string DescribeReportBrief(FsaReportDetail d)
    {
        string rating = d.Rating.ToString("0.#", CultureInfo.InvariantCulture);
        string reasons = d.RatingReasons.Count == 0 ? "No penalties." : "Penalties and events: " + string.Join(". ", d.RatingReasons) + ".";
        return $"FS Airlines report, {d.Number} {d.Dep} to {d.Arr}. Rating {rating} percent. {reasons}";
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> AirportNames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>"Gatwick (EGKK)", remembered after the first look-up: lists of thousands of routes call this per
    /// line, and a database query each time made filtering the Book tab lag.</summary>
    public static string AirportName(IAirportDataProvider? db, string icao)
    {
        if (string.IsNullOrEmpty(icao)) return icao;
        if (AirportNames.TryGetValue(icao, out var known)) return known;
        string name;
        if (db?.AllNames() is { } names) name = names.TryGetValue(icao, out var n) && !string.IsNullOrWhiteSpace(n) ? $"{n} ({icao})" : icao;
        else
        {
            var a = db?.GetAirport(icao);
            name = a != null && !string.IsNullOrWhiteSpace(a.Name) ? $"{a.Name} ({icao})" : icao;
        }
        if (db != null) AirportNames[icao] = name;
        return name;
    }

    public IAirportDataProvider? Airports => _airports();

    // ---------------- charters ----------------

    private Task<bool> WebSignIn() => Web.SignInAsync(S.FsAirlinesUsername.Trim(), FsaSecret.Unprotect(S.FsAirlinesPasswordProtected));

    public async Task<(string? departure, List<FsaCharterAircraft>? aircraft, string? error)> CharterAircraftAsync()
    {
        var login = await EnsureLoginAsync();
        if (!login.Ok) return (null, null, login.Explain());
        var (va, _) = Credentials();
        return await Web.GetCharterAircraftAsync(va, Pilot!.PilotId, WebSignIn);
    }

    public async Task<FsaCharterResult> BookCharterAsync(int aircraftId, string arrival, int? paxLimit, int? cargoLimit)
    {
        var login = await EnsureLoginAsync();
        if (!login.Ok) return FsaCharterResult.Failed(login.Explain());
        var (va, _) = Credentials();
        var r = await Web.BookCharterAsync(va, Pilot!.PilotId, aircraftId, arrival, paxLimit, cargoLimit, WebSignIn);
        Log.Info("fsairlines", $"charter {arrival}: booked={r.Booked} confirm={(r.Confirm != null)}");
        if (r.Booked) { Booked = null; Api.ForgetAfterBooking(); }
        return r;
    }

    public async Task<FsaCharterResult> ConfirmCharterAsync(FsaPendingForm pending)
    {
        var r = await Web.ConfirmCharterAsync(pending);
        if (r.Booked) { Booked = null; Api.ForgetAfterBooking(); }
        return r;
    }

    // ---------------- the airline's bank (Finances, Transactions; probably managers only) ----------------

    private List<FsaTransaction>? _bank;
    private DateTime _bankSince = DateTime.MaxValue, _bankAt = DateTime.MinValue;

    /// <summary>The airline's transactions back to <paramref name="sinceUtc"/>, kept five minutes; null (with why)
    /// when the finances cannot be read or are not open to this pilot.</summary>
    public async Task<(List<FsaTransaction>? transactions, string? error)> BankAsync(DateTime sinceUtc, bool refresh = false)
    {
        if (!refresh && _bank != null && _bankSince <= sinceUtc && (DateTime.UtcNow - _bankAt).TotalMinutes < 5) return (_bank, null);
        var login = await EnsureLoginAsync();
        if (!login.Ok) return (null, login.Explain());
        var (tx, error) = await Web.GetTransactionsAsync(Credentials().vaId, Pilot!.PilotId, sinceUtc, WebSignIn);
        if (tx == null) return (null, error);
        _bank = tx;
        _bankSince = sinceUtc;
        _bankAt = DateTime.UtcNow;
        return (tx, null);
    }

    // ---------------- adding a route to the schedule (an airline admin page) ----------------

    private FsaRouteForm? _routeForm;
    private bool _routeFormChecked;

    /// <summary>
    /// The Insert Route form, or null when this pilot may not add routes. Known answers are kept for the session
    /// (<paramref name="refresh"/> reads the page again, for its next suggested flight number);
    /// <paramref name="error"/> is set when the page could not be read at all, so permission is still unknown.
    /// </summary>
    public async Task<(FsaRouteForm? form, string? error)> RouteFormAsync(bool refresh = false)
    {
        if (_routeFormChecked && !refresh) return (_routeForm, null);
        var login = await EnsureLoginAsync();
        if (!login.Ok) return (null, login.Explain());
        var (form, error) = await Web.GetRouteFormAsync(Credentials().vaId, Pilot!.PilotId, WebSignIn);
        if (error != null) return (null, error);
        _routeForm = form;
        _routeFormChecked = true;
        return (form, null);
    }

    /// <summary>Whether this pilot may add routes: true, false, or null while unknown (not checked, or the check failed).</summary>
    public bool? CanAddRoutes => _routeFormChecked ? _routeForm != null : null;

    public async Task<(bool added, string message)> InsertRouteAsync(FsaNewRoute route)
    {
        var login = await EnsureLoginAsync();
        if (!login.Ok) return (false, login.Explain());
        var r = await Web.InsertRouteAsync(Credentials().vaId, Pilot!.PilotId, route, WebSignIn);
        // the schedule and the next suggested number changed; also when FS Airlines never answered the second step
        // (the route may be there: the schedule is read again so the pilot can check before trying again)
        if (r.added || FsaRouteInsertParser.IsUncertain(r.message)) { _routesAt = DateTime.MinValue; _routeFormChecked = false; Api.Gate.Forget("getRouteList"); }
        Log.Info("fsairlines", $"route insert {route.Number} {route.Dep}-{route.Arr}: {(r.added ? "added" : r.message)}");
        return r;
    }

    /// <summary>
    /// After a scheduled flight is booked from a SimBrief plan for its two airports: when this pilot may edit the
    /// schedule and the route's route string or times differ from the plan's, replace them on the website (the Edit
    /// Route form, never the API) and say so once. Runs in the background; a pilot without schedule rights, a plan with
    /// nothing usable, or any failure changes nothing and is only logged. Never adds a route; days, aircraft, price and
    /// everything else stay as they are.
    /// </summary>
    public async Task UpdateScheduleRouteAsync(FsaRoute route, SimBriefPlan plan)
    {
        try
        {
            if (!S.UpdateScheduleRoutes || !HasLogin) return;
            var edit = FsaPlanEdit.FromPlan(plan.Route, plan.DepTimeUtc, plan.ArrTimeUtc);
            if (edit.IsEmpty) return;
            var (form, error) = await RouteFormAsync();          // kept for the session: who may edit the schedule
            if (form == null) { if (error != null) Log.Info("fsairlines", $"schedule route {route.Number}: rights unknown ({error})"); return; }
            var (va, _) = Credentials();
            var (outcome, detail) = await Web.UpdateFromPlanAsync(va, Pilot!.PilotId, route, edit, WebSignIn);
            Log.Info("fsairlines", $"schedule route {route.Number} {route.Dep}-{route.Arr} (id {route.Id}): {outcome} {detail}".TrimEnd());
            if (outcome is FsaRouteEditOutcome.Updated or FsaRouteEditOutcome.ChangedOthers)
            {
                _routesAt = DateTime.MinValue;               // the kept schedule still shows the old route and times
                Api.Gate.Forget("getRouteList");
            }
            if (outcome == FsaRouteEditOutcome.Updated)
                Say($"Updated {route.Number}'s {edit.What} in the airline schedule from your SimBrief plan.");
            else if (outcome == FsaRouteEditOutcome.ChangedOthers)
            {
                Log.Warn("fsairlines", $"schedule route {route.Number}: the edit changed other fields: {detail}");
                Say($"Updated {route.Number} in the airline schedule, but another of its settings changed too. Please check the route on the website.");
            }
        }
        catch (Exception ex) { Log.Warn("fsairlines", $"schedule route {route.Number}: {ex.Message}"); }
    }

    // ---------------- packages ----------------

    public async Task<FsaResult<List<FsaPackageDestination>>> PackageDestinationsAsync(string icao) => await Api.GetAirportPackageSummaryAsync(icao);

    public async Task<(FsaPackagePage? page, string? error)> PackagesAsync(string? toIcao, int maxSizeKg)
    {
        var login = await EnsureLoginAsync();
        if (!login.Ok) return (null, login.Explain());
        var (va, _) = Credentials();
        return await Web.GetPackagesAsync(va, Pilot!.PilotId, toIcao, maxSizeKg, WebSignIn);
    }

    /// <summary>What <see cref="PackageRoomAsync"/> found: the room (kg, negative when already over; null when it
    /// cannot be worked out), the type's maximum zero fuel weight and the booking's zero fuel weight, and a sentence.</summary>
    public sealed record PackageRoom(double? RoomKg, double? MzfwKg, double? ZfwKg, string Note)
    {
        /// <summary>Where the maximum came from ("SimBrief's A319"), for the pilot.</summary>
        public string Source { get; init; } = "";
        /// <summary>The booking is a charter, whose cargo the pilot chose when booking it.</summary>
        public bool Charter { get; init; }
    }

    /// <summary>
    /// The room the booked aircraft has for more packages before the booking's zero fuel weight passes the type's
    /// maximum (<see cref="FsaPayloadRoom"/>). The maximum comes from the pilot's SimBrief plan when it is for the
    /// booked type, else SimBrief's default for the type; the zero fuel weight from the booking's briefing (the website,
    /// none of the API allowance). For any aircraft but the booked one there is no booking to weigh: no limit, said so.
    /// </summary>
    public async Task<PackageRoom> PackageRoomAsync(int aircraftId)
    {
        if (Booked is not { } b || b.AircraftId != aircraftId)
            return new(null, null, null, "This aircraft has no booking of yours, so only FS Airlines' free payload limits the load; its maximum zero fuel weight is not checked.");
        string icao = b.Aircraft?.Icao?.Trim().ToUpperInvariant() ?? "";
        FsaAirframeWeights? w = null;
        if (icao.Length > 0 && S.SimBriefUsername.Trim().Length > 0)
        {
            try { w = FsaPayloadRoom.FromPlan((await SimBriefKeptPlan.Shared.ReadAsync(S.SimBriefUsername, b)).Plan, icao); }
            catch (Exception ex) { Log.Info("packages", $"SimBrief plan: {ex.Message}"); }
        }
        // the airframe the pilot chose (or planned with) for this type is the limit, whatever the latest plan is for
        w = SimBriefMyAirframes.Kept.WeightsFor(icao, b.Passengers == 0) ?? w ?? await SimBriefAirframes.GetAsync(icao);
        if (w == null)
            return new(null, null, null, icao.Length > 0
                ? $"The maximum zero fuel weight of a {icao} is not known (SimBrief has none), so only FS Airlines' free payload limits the load: check the zero fuel weight before you fly."
                : "The booked aircraft's type is not known, so its maximum zero fuel weight is not checked.");
        var (briefing, _) = await GetBriefingAsync();
        double? zfw = FsaReadyCheck.BriefingKg(briefing, "ZFW");
        double? room = FsaPayloadRoom.Room(w, zfw, b.Passengers, b.CargoKg);
        Log.Info("packages", FormattableString.Invariant($"room on {b.Number} ({icao}): MZFW {w.MzfwKg:0} kg ({w.Source}), booking ZFW {(zfw is double z ? z.ToString("0", CultureInfo.InvariantCulture) + " kg (briefing)" : "from SimBrief's weights")}, room {room?.ToString("0", CultureInfo.InvariantCulture) ?? "unknown"} kg"));
        if (room == null) return new(null, w.MzfwKg, zfw, "The booking's zero fuel weight could not be read, so its maximum is not checked.");
        string mz = FormattableString.Invariant($"the maximum zero fuel weight of {FsaWeight.Text(w.MzfwKg)} ({w.Source})");
        return new(room, w.MzfwKg, zfw, room <= 0
            ? FormattableString.Invariant($"The booking is already at or near {mz}") +
              (zfw is double zz && zz > w.MzfwKg ? FormattableString.Invariant($": its zero fuel weight is {FsaWeight.Text(zz)}, {FsaWeight.Text(zz - w.MzfwKg)} over") : "") + "."
            : FormattableString.Invariant($"That keeps the aircraft within {mz}.")) { Source = w.Source, Charter = b.IsCharter };
    }

    /// <summary>The Ready list's over-MZFW warning for the booking (<see cref="FsaPayloadRoom.OverLine"/>), from a
    /// briefing and plan already read; null when within the maximum or it is not known.</summary>
    public async Task<string?> OverMzfwLineAsync(FsaBookedFlight b, FsaBriefing? briefing, SimBriefPlan? plan)
    {
        string icao = b.Aircraft?.Icao?.Trim().ToUpperInvariant() ?? "";
        if (icao.Length == 0 || FsaReadyCheck.BriefingKg(briefing, "ZFW") is not double zfw) return null;
        var w = SimBriefMyAirframes.Kept.WeightsFor(icao, b.Passengers == 0) ?? FsaPayloadRoom.FromPlan(plan, icao) ?? await SimBriefAirframes.GetAsync(icao);
        return FsaPayloadRoom.OverLine(w, zfw, FsaReadyCheck.BriefingKg(briefing, "Packages"));
    }

    public async Task<(bool ok, string message)> LoadPackagesAsync(FsaPackageAircraft aircraft, IReadOnlyList<FsaPackage> packages)
    {
        var login = await EnsureLoginAsync();
        if (!login.Ok) return (false, login.Explain());
        var (va, _) = Credentials();
        var r = await Web.LoadPackagesAsync(va, Pilot!.PilotId, aircraft.Action, packages.Select(p => p.Id), WebSignIn);
        Log.Info("fsairlines", $"load {packages.Count} packages ({packages.Sum(p => p.SizeKg)} kg) onto {aircraft.AircraftId} ({aircraft.Label}, free {aircraft.AvailableKg} kg, max package {aircraft.MaxPackageKg} kg), action {aircraft.Action}: {r.ok}");
        // the website's own words, so a refused load can be explained from the log (2026-12-03: a pilot's 33 packages
        // were not loaded and nothing recorded why)
        Log.Info("fsairlines", $"load reply: {r.message}");
        Api.Gate.Forget(FsaApiClient.PackageState);
        // the website's answer is a page, not a verdict: count what the aircraft really carries now
        var onBoard = await Api.GetAircraftPackagesAsync(aircraft.AircraftId);
        Log.Info("fsairlines", onBoard.Ok && onBoard.Data != null
            ? $"load read-back: {onBoard.Data.Count} packages on board, {onBoard.Data.Count(p => packages.Any(x => x.Id == p.Id))} of the {packages.Count} asked for"
            : $"load read-back failed: {onBoard.Explain()}");
        if (onBoard.Ok && onBoard.Data != null)
        {
            int loaded = onBoard.Data.Count(p => packages.Any(x => x.Id == p.Id));
            return (loaded > 0, loaded == packages.Count
                ? FormattableString.Invariant($"Loaded {loaded} packages, {FsaWeight.Text(packages.Sum(p => p.SizeKg))}.")
                : $"Loaded {loaded} of {packages.Count} packages. FS Airlines said: {r.message}");
        }
        // what is on board could not be read back: the website answering at all is not proof it loaded anything
        return (false, $"FS Airlines was asked to load {packages.Count} packages, but what is on the aircraft now could not be checked ({onBoard.Explain()}). Refresh the Packages tab before loading again.");
    }

    /// <summary>The packages this pilot loaded onto the given aircraft (the Packages page's table for it, filtered to
    /// the pilot's own name), with what releasing them costs. Empty when the aircraft is not at the pilot's airport.</summary>
    public async Task<List<FsaLoadedOnAircraft>> MyLoadedPackagesAsync(FsaAircraft? aircraft)
    {
        if (aircraft == null) return new();
        var (page, _) = await PackagesAsync(null, 0);
        if (page == null || Pilot == null) return new();
        string me = $"{Pilot.Name} {Pilot.Surname}".Trim();
        return page.LoadedPackages.Where(l => l.Aircraft.EndsWith(aircraft.Registration, StringComparison.OrdinalIgnoreCase)
                                              && (l.Pilot.Length == 0 || l.Pilot.Equals(me, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    public async Task<(bool ok, string message)> ReleasePackagesAsync(int aircraftId, IReadOnlyList<FsaPackage> packages)
    {
        var login = await EnsureLoginAsync();
        if (!login.Ok) return (false, login.Explain());
        var (va, _) = Credentials();
        var r = await Web.ReleasePackagesAsync(va, Pilot!.PilotId, packages.Select(p => p.Id), WebSignIn);
        Api.Gate.Forget(FsaApiClient.PackageState);   // or the check below reads what was on board before
        var onBoard = await Api.GetAircraftPackagesAsync(aircraftId);
        if (onBoard.Ok && onBoard.Data != null)
        {
            int still = onBoard.Data.Count(p => packages.Any(x => x.Id == p.Id));
            return (still == 0, still == 0 ? $"Unloaded {packages.Count} packages." : $"{still} of {packages.Count} packages are still on board. FS Airlines said: {r.message}");
        }
        return (false, $"FS Airlines was asked to unload {packages.Count} packages, but what is on the aircraft now could not be checked ({onBoard.Explain()}). Refresh the Packages tab to see.");
    }

    // ---------------- ready-to-fly check ----------------


    private readonly Dictionary<int, List<string>?> _specsByType = new();
    private readonly Dictionary<int, DateTime> _specsFailedUtc = new();

    private async Task<double?> TypeSpecKgAsync(int typeId, string label)
    {
        if (typeId <= 0) return null;
        if (!_specsByType.TryGetValue(typeId, out var specs))
        {
            // a page that could not be read is not asked for again for a minute (one booking asks for several figures
            // of the same type), but never remembered as empty for the session
            if (_specsFailedUtc.TryGetValue(typeId, out var failed) && (DateTime.UtcNow - failed).TotalSeconds < 60) return null;
            var login = await EnsureLoginAsync();
            if (!login.Ok) return null;
            var (va, _) = Credentials();
            (specs, _) = await Web.GetTypeSpecsAsync(va, Pilot!.PilotId, typeId, WebSignIn);
            if (specs != null) { _specsByType[typeId] = specs; _specsFailedUtc.Remove(typeId); }
            else _specsFailedUtc[typeId] = DateTime.UtcNow;
        }
        var line = specs?.FirstOrDefault(l => l.StartsWith(label + ":", StringComparison.OrdinalIgnoreCase));
        double? kg = line != null ? FsaTypeSpecs.Kg(line[(line.IndexOf(':') + 1)..], FsaWeight.Pounds) : null;
        return kg is > 0 ? kg : null;
    }

    /// <summary>
    /// The room for packages on an aircraft the pilot is ABOUT to book (<see cref="FsaPayloadRoom.PreBookingRoom"/>):
    /// FS Airlines' type page for the empty and maximum zero fuel weights (the website), SimBrief's maximum, the
    /// aircraft's seats from the kept airline log, and the pilot's SimBrief plan's cargo when the plan is for this
    /// type and this route. No API call. <c>RoomKg</c> null: not known, only FS Airlines' free payload limits it.
    /// </summary>
    public async Task<PackageRoom> PreBookingRoomAsync(int aircraftId, int typeId, string icao, string dep, string arr)
    {
        icao = icao.Trim().ToUpperInvariant();
        SimBriefPlan? plan = null;
        if (S.SimBriefUsername.Trim().Length > 0)
        {
            try
            {
                var p = (await SimBriefPlans.FetchAsync(S.SimBriefUsername)).plan;
                if (p != null && p.AircraftIcao.Equals(icao, StringComparison.OrdinalIgnoreCase) &&
                    p.Origin.Equals(dep, StringComparison.OrdinalIgnoreCase) && p.Destination.Equals(arr, StringComparison.OrdinalIgnoreCase)) plan = p;
            }
            catch (Exception ex) { Log.Info("packages", $"SimBrief plan: {ex.Message}"); }
        }
        // the seats the aircraft has NOW, from its own page: the airline's log remembers the most it ever carried,
        // which is wrong for a while after a layout change; the log only when the page cannot be read
        int? seats = await AircraftSeatsAsync(aircraftId, icao, typeId);
        // a freighter: the weights of the freighter airframe the pilot chose, not the type's passenger one
        var w = SimBriefMyAirframes.Kept.WeightsFor(icao, freight: seats == 0) ?? FsaPayloadRoom.FromPlan(plan, icao) ?? await SimBriefAirframes.GetAsync(icao);
        double? fsaMzfw = await TypeSpecKgAsync(typeId, "Max Zero Fuel Weight"), dow = await TypeSpecKgAsync(typeId, "Dry Operating Weight");
        double? airframeCargo = seats is int full && FsaPayloadRoom.AirframeCargoRoom(w, full) is double afRoom ? afRoom - FsaPayloadRoom.CrewKg(full) : null;
        double? room = FsaPayloadRoom.PreBookingRoom(fsaMzfw, w?.MzfwKg, dow, seats, plan?.CargoKg, airframeCargo);
        Log.Info("packages", FormattableString.Invariant($"room before booking {aircraftId} ({icao}) {dep}-{arr}: FSA MZFW {fsaMzfw}, SimBrief MZFW {w?.MzfwKg} ({w?.Source}), DOW {dow}, seats {seats}, plan cargo {plan?.CargoKg}, airframe cargo room {airframeCargo}, room {room}"));
        string note = room == null
            ? "How much this aircraft can take under its maximum zero fuel weight is not known, so only FS Airlines' free payload limits the load."
            : plan != null
                ? FormattableString.Invariant($"Your SimBrief plan carries {FsaWeight.Text(plan.CargoKg)} of cargo, so that is the most packages loaded.")
                : seats == 0 ? "That keeps the freighter within its maximum zero fuel weight."
                : "That leaves room for a full cabin under the maximum zero fuel weight.";
        double? mz = (fsaMzfw, w?.MzfwKg) switch { (double a, double b) => Math.Min(a, b), (double a, _) => a, (_, double b) => b, _ => null };
        return new(room, mz, null, note) { Source = w?.Source ?? "" };
    }

    /// <summary>Seats read from an aircraft's own page, kept a minute: one booking asks several times.</summary>
    private readonly Dictionary<int, (int seats, DateTime at)> _seatsRead = new();

    /// <summary>The seats an aircraft has now, 0 for a freighter: its own page on the website; without it, 0 when FS
    /// Airlines lists its type with no seats ("737-800BCF"), else the kept airline log. Null when not known. The type
    /// comes before the log because the log answers by ICAO code, and a freighter shares its code with the passenger
    /// aircraft (B738): it would be given 184 seats.</summary>
    public async Task<int?> AircraftSeatsAsync(int aircraftId, string icao, int typeId)
    {
        try
        {
            if (_seatsRead.TryGetValue(aircraftId, out var kept) && (DateTime.UtcNow - kept.at).TotalSeconds < 60) return kept.seats;
            var login = await EnsureLoginAsync();
            if (login.Ok && await Web.GetAircraftSeatsAsync(Credentials().Item1, Pilot!.PilotId, aircraftId, WebSignIn) is { } now)
            {
                int seats = now.Economy + now.Business + now.First;
                _seatsRead[aircraftId] = (seats, DateTime.UtcNow);
                return seats;
            }
            if (typeId > 0 && (await TypesAsync())?.TryGetValue(typeId, out var type) == true && type.Passengers == 0) return 0;
            return (await EarningsModelAsync(mayAsk: false))?.SeatCount(aircraftId, icao);
        }
        catch (Exception ex) { Log.Info("packages", $"seats: {ex.Message}"); return null; }
    }

    /// <summary>The warning before a scheduled booking that FS Airlines will load more than the airframe carries
    /// (<see cref="FsaPayloadRoom.ScheduledOverWords"/>); null when it fits or is not known. Never throws.</summary>
    public async Task<string?> ScheduledOverWordsAsync(FsaAirframeWeights? w, int aircraftId, int typeId, string icao)
    {
        if (w == null) return null;
        try
        {
            return FsaPayloadRoom.ScheduledOverWords(w, await TypeSpecKgAsync(typeId, "Max Zero Fuel Weight"), await TypeSpecKgAsync(typeId, "Dry Operating Weight"),
                await TypeSpecKgAsync(typeId, "Cargo Space"), await AircraftSeatsAsync(aircraftId, icao, typeId));
        }
        catch (Exception ex) { Log.Info("packages", $"scheduled over warning: {ex.Message}"); return null; }
    }

    /// <summary>FS Airlines' maximum zero fuel weight for a type (its type page), or null.</summary>
    public Task<double?> TypeMzfwAsync(int typeId) => TypeSpecKgAsync(typeId, "Max Zero Fuel Weight");

    /// <summary>The type's cargo space as FS Airlines has it (its type page, read with the website sign-in, kept for
    /// the session with the type's other figures), or null. The most cargo FS Airlines can put on a charter of that type.</summary>
    public Task<double?> TypeCargoSpaceAsync(int typeId) => TypeSpecKgAsync(typeId, "Cargo Space");

    /// <summary>The type's maximum take-off weight from its FS Airlines page, through the same reader as its other
    /// figures (units read, a page that could not be read retried after a minute, never remembered as missing).</summary>
    private Task<double?> TypeMtowAsync(int typeId) => TypeSpecKgAsync(typeId, "Max Take Off Weight");

    /// <summary>
    /// The silent check before Fly!: the booking against the simulator now. Null when there is nothing to compare
    /// (no sign-in, no booking, no sim frame) — the press then goes ahead without a word.
    /// </summary>
    /// <summary>The simulator aircraft's ICAO type ("A359"), or empty before one is detected.</summary>
    public string SimAircraftIcao => _sim.CurrentAircraftIcaoType ?? "";

    /// <param name="flight">The booked flight when the caller has just read it (the Flight tab's ready list), so
    /// it is not read again; null reads it.</param>
    /// <param name="briefing">Its briefing when already read.</param>
    private string? _readyLogged;

    public async Task<List<string>?> ReadyCheckAsync(FsaBookedFlight? flight = null, FsaBriefing? briefing = null, SimBriefPlan? plan = null)
    {
        if (!HasLogin || LastFrame is not { } f || (DateTime.UtcNow - _lastFrameUtc).TotalSeconds > 10) return null;
        var b = flight;
        if (b == null)
        {
            var booked = await LoadBookedFlightAsync();
            if (!booked.Ok || booked.Data == null) return null;
            b = booked.Data;
        }
        if (briefing == null) (briefing, _) = await GetBriefingAsync();
        await TypesAsync();
        var dep = _airports()?.GetAirport(b.Dep);
        double fuelKg = f.FuelLbs * 0.45359237, totalKg = f.TotalWeightLbs * 0.45359237;
        var inputs = new FsaReadyInputs(
            b.Aircraft?.Icao ?? "", b.Aircraft != null ? TypeName(b.Aircraft) : "", _sim.CurrentAircraftIcaoType ?? "",
            dep != null ? FsaPenaltyGuard.DistanceNm(f.Latitude, f.Longitude, dep.Latitude, dep.Longitude) : null, b.Dep,
            fuelKg, FsaReadyCheck.BriefingKg(briefing, "Estimated fuel"),
            totalKg - fuelKg, FsaReadyCheck.BriefingKg(briefing, "ZFW"),
            totalKg, await TypeMtowAsync(b.Aircraft?.TypeId ?? 0))
        {
            SimEmptyKg = f.EmptyWeightLbs > 0 ? f.EmptyWeightLbs * 0.45359237 : null,
            // the plan for this very booking is what the aircraft is loaded to
            PlanZfwKg = plan != null && plan.EstZfwKg > 0 && plan.Origin.Equals(b.Dep, StringComparison.OrdinalIgnoreCase) && plan.Destination.Equals(b.Arr, StringComparison.OrdinalIgnoreCase)
                        && plan.AircraftIcao.Equals(b.Aircraft?.Icao ?? "", StringComparison.OrdinalIgnoreCase) ? plan.EstZfwKg : null,
            AirframeMzfwKg = SimBriefMyAirframes.Kept.WeightsFor(b.Aircraft?.Icao ?? "", b.Passengers == 0)?.MzfwKg,
            AirframeName = SimBriefMyAirframes.Kept.WeightsFor(b.Aircraft?.Icao ?? "", b.Passengers == 0)?.Source ?? "",
            ExpectedDowKg = FsaReadyCheck.BriefingKg(briefing, "DOW"),
            // FS Airlines' own maximum for the type, the figure it loads bookings to; SimBrief's list only without it
            // (its first airframe for a type is just a default, 220,000 kg for an A35K against FS Airlines' 223,000)
            MaxZeroFuelKg = await TypeSpecKgAsync(b.Aircraft?.TypeId ?? 0, "Max Zero Fuel Weight")
                ?? (await SimBriefAirframes.GetAsync(b.Aircraft?.Icao ?? ""))?.MzfwKg,
        };
        var warnings = FsaReadyCheck.Evaluate(inputs);
        // the words, not only the count, so a pilot's log says what the check found; once per change (it runs often)
        string said = string.Join(" | ", warnings);
        if (said != _readyLogged)
        {
            _readyLogged = said;
            Log.Info("fsairlines", FormattableString.Invariant(
                $"ready check: {warnings.Count} warning(s){(warnings.Count > 0 ? ": " + said : "")} (sim ZFW {inputs.SimZfwKg:0} kg, empty {inputs.SimEmptyKg:0} kg; briefing ZFW {inputs.ExpectedZfwKg:0} kg, DOW {inputs.ExpectedDowKg:0} kg)")
                + (inputs.ExpectedZfwKg == null && FsaReadyCheck.BriefingField(briefing, "ZFW") is { } raw ? $" (briefing ZFW not read: \"{raw}\")" : ""));
        }
        return warnings;
    }

    // ---------------- career ----------------

    private List<FsaAirlineFlight>? _myFlights;
    private DateTime _myFlightsAt = DateTime.MinValue;

    /// <summary>The signed-in pilot's whole flight history with the airline (personal bests, streaks, firsts,
    /// milestones), kept ten minutes. Null without a sign-in or when FS Airlines cannot be reached.</summary>
    private List<FsaAircraft>? _fleetCsv;
    private DateTime _fleetCsvAt = DateTime.MinValue;

    /// <summary>
    /// The airline's aircraft from the website's export (FsaAircraftCsv: status, fleet name and last flight included),
    /// with the website sign-in — none of the shared API allowance. Kept 10 minutes; null when the website cannot be read.
    /// </summary>
    /// <summary>A flight was filed: its aircraft has moved, so the next look at the export reads it again (a website
    /// page, none of the API allowance).</summary>
    public void ForgetFleetExport() => _fleetCsvAt = DateTime.MinValue;

    public async Task<List<FsaAircraft>?> FleetFromWebsiteAsync(bool refresh = false)
    {
        if (!refresh && _fleetCsv != null && (DateTime.UtcNow - _fleetCsvAt).TotalMinutes < 10) return _fleetCsv;
        if (!HasLogin) return null;
        var (list, error) = await Web.GetAircraftCsvAsync(Credentials().vaId, WebSignIn);
        // a refresh that fails must not hand back an old export as fresh: the API's list (read fresh) is used instead
        if (list == null) { Log.Info("fsairlines", $"aircraft export: {error}; the API's aircraft list is used"); return refresh ? null : _fleetCsv; }
        Log.Info("fsairlines", $"aircraft export: {list.Count} aircraft (website, no API)");
        _fleetCsv = list;
        _fleetCsvAt = DateTime.UtcNow;
        return list;
    }

    /// <summary>
    /// The fleet for planning (Flight suggestions, the training welcome): the website's export where this pilot may
    /// download it — it sits under the Fleets page's Management Options, so an ordinary pilot may well not — else the
    /// API's list with each aircraft's fleet NAME filled in from the airline's fleet list (kept a week) and its status
    /// number in the export's words (FsaAircraft.StatusWords), so a non-manager gets the same suggestions: only the
    /// exact last-flight date is missing, and then comes from the airline's log.
    /// </summary>
    public Task<List<FsaAircraft>?> FleetForPlanningAsync() => FleetListAsync();

    /// <summary>
    /// The airline's aircraft for the Fleet tab, Flight suggestions and the training window, with fleet number AND name,
    /// status words and (from the export) the last flight. The website's export where this pilot may download it (no
    /// API allowance; built live), its fleet names given their numbers from the fleet list so the Fleet tab's fleet
    /// filter works; else the API's list with names and status words filled in. <paramref name="refresh"/> reads it
    /// again now (the export from the website, the API list through the call gate's Fresh scope set by the caller).
    /// </summary>
    public async Task<List<FsaAircraft>?> FleetListAsync(bool refresh = false)
    {
        var fleets = await FleetsAsync();
        if (await FleetFromWebsiteAsync(refresh) is { } csv)
        {
            var ids = FleetIdsByName(fleets);
            // a fleet name the kept list lacks (a new fleet): the fleet list is read again ONCE per such name, never on
            // every lookup (a renamed or differently spelled fleet would otherwise cost a call each time)
            var unknown = csv.Select(a => a.FleetName).Where(n => n.Length > 0 && !ids.ContainsKey(n) && !_fleetNamesAskedAbout.Contains(n)).ToList();
            if (unknown.Count > 0)
            {
                foreach (var n in unknown) _fleetNamesAskedAbout.Add(n);
                if (await FleetsAsync(refresh: true) is { } newer) ids = FleetIdsByName(newer);
            }
            AircraftReadAtUtc = _fleetCsvAt;
            return csv.Select(a => a.FleetId == 0 && ids.TryGetValue(a.FleetName, out int id) ? a with { FleetId = id } : a).ToList();
        }
        var list = await AircraftAsync(refresh);
        if (list == null) return null;
        var names = fleets?.ToDictionary(f => f.Id, f => f.Name) ?? new Dictionary<int, string>();
        return list.Select(a => a with
        {
            FleetName = a.FleetName.Length == 0 && names.TryGetValue(a.FleetId, out var n) ? n : a.FleetName,
            StatusText = a.StatusText.Length == 0 ? FsaAircraft.StatusWords(a.Status) : a.StatusText,
        }).ToList();
    }

    private readonly HashSet<string> _fleetNamesAskedAbout = new(StringComparer.OrdinalIgnoreCase);
    private bool _autosaveNoticeGiven;

    /// <summary>VATSIM's events and live traffic (VATSIM's public data, none of the FS Airlines allowance).</summary>
    public VatsimActivity Vatsim { get; } = new();

    /// <summary>The briefing room's gathering and what its last briefing suggested.</summary>
    private FsaBriefingGatherer? _briefings;
    public FsaBriefingGatherer Briefings => _briefings ??= new FsaBriefingGatherer(_airports, Vatsim, () => Api.ParseKeptAirlineLog());
    // (its AirportAt is set in the constructor: the navigation database says where a departure airport is)

    /// <summary>The website's quote for moving an aircraft to <paramref name="icao"/> (nothing changes yet).</summary>
    public async Task<(FsaAircraftTransferQuote? quote, string? error)> QuoteAircraftTransferAsync(int aircraftId, string icao)
    {
        var login = await EnsureLoginAsync();
        if (!login.Ok) return (null, login.Explain());
        return await Web.QuoteAircraftTransferAsync(Credentials().vaId, Pilot!.PilotId, aircraftId, icao, WebSignIn);
    }

    /// <summary>
    /// Moves an aircraft (standard or instant), then checks with the website's aircraft list (no API) — or, without
    /// it, the API's list read fresh — that it is there (instant) or on its way (standard). Ok only when confirmed.
    /// </summary>
    public async Task<(bool ok, string message)> TransferAircraftAsync(FsaAircraft aircraft, string icao, bool instant)
    {
        var login = await EnsureLoginAsync();
        if (!login.Ok) return (false, login.Explain());
        var (sent, words) = await Web.ConfirmAircraftTransferAsync(Credentials().vaId, Pilot!.PilotId, aircraft.Id, icao, instant, WebSignIn);
        if (!sent) return (false, words);
        _lastFleetChangeUtc = DateTime.UtcNow;   // the Fleet tab and the move checks read the aircraft again
        List<FsaAircraft>? now;
        using (FsaCallGate.Fresh()) now = await FleetListAsync(refresh: true);
        var after = now?.FirstOrDefault(a => a.Id == aircraft.Id);
        Api.Gate.Forget("getBookableAircraft");
        string maybe = $"The move of {aircraft.Registration} may have gone through. Check the Fleet tab before trying again, so it is not paid twice";
        if (after == null) return (false, $"FS Airlines was asked to move {aircraft.Registration}, but its aircraft list could not be read to check it. {maybe}");
        bool there = string.Equals(after.Location, icao, StringComparison.OrdinalIgnoreCase);
        bool going = !there && !after.FreeForBooking && after.StatusText.Contains("Transfer", StringComparison.OrdinalIgnoreCase);
        if (instant ? there : there || going)
            return (true, there ? $"{aircraft.Registration} is now at {icao}" : $"{aircraft.Registration} is on its way to {icao}");
        string page = words.Length > 200 ? words[..200] : words;
        return (false, $"{aircraft.Registration} still shows at {after.Location}. FS Airlines said: {page}. {maybe}");
    }


    // ---------------- aircraft repair ----------------

    private bool _repairRefused;

    /// <summary>
    /// Whether to offer repairs at all: only where the account manages aircraft. The aircraft export is the sign
    /// (the same Management Options hold both), and a repair page that came back without its tables switches the
    /// offer off for the session.
    /// </summary>
    public bool MayRepairAircraft => HasLogin && !Web.AircraftCsvRefused && !_repairRefused;

    public async Task<(FsaRepairQuote? quote, string? error)> RepairQuoteAsync(FsaAircraft aircraft)
    {
        var login = await EnsureLoginAsync();
        if (!login.Ok) return (null, login.Explain());
        var (quote, error) = await Web.GetRepairQuoteAsync(Credentials().vaId, Pilot!.PilotId, aircraft.Id, WebSignIn);
        // a free aircraft with no repair tables: this account may not repair (an aircraft in maintenance is not free)
        if (quote == null && aircraft.FreeForBooking && error?.Contains("could not be reached", StringComparison.OrdinalIgnoreCase) != true)
        {
            _repairRefused = true;
            Log.Info("fsairlines", $"aircraft repair not offered to this account: {error}");
        }
        return (quote, error);
    }

    /// <summary>Sends the aircraft for maintenance at one of the quote's centres and says what FS Airlines answered.</summary>
    public async Task<(bool ok, string message)> RepairAircraftAsync(FsaAircraft aircraft, FsaRepairCentre centre)
    {
        var login = await EnsureLoginAsync();
        if (!login.Ok) return (false, login.Explain());
        var (sent, words) = await Web.RepairAircraftAsync(Credentials().vaId, Pilot!.PilotId, aircraft.Id, centre.Id, WebSignIn);
        if (!sent) return (false, words);
        _lastFleetChangeUtc = DateTime.UtcNow;
        Api.Gate.Forget("getAircraftList");
        Api.Gate.Forget("getBookableAircraft");
        // "The aircraft has been sent for maintenance ( Returns Dec 03, 19:47 )" (read live 2026-11-30, D-FIBB)
        if (words.Contains("sent for maintenance", StringComparison.OrdinalIgnoreCase))
        {
            var back = System.Text.RegularExpressions.Regex.Match(words, @"Returns\s+([^)]+?)\s*\)");
            return (true, $"{aircraft.Registration} has been sent for maintenance for {centre.Cost.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} v$"
                          + (back.Success ? $". It returns {back.Groups[1].Value.Trim()}, FS Airlines website time." : "."));
        }
        string page = words.Length > 200 ? words[..200] : words;
        return (false, $"FS Airlines did not confirm the repair of {aircraft.Registration}. It said: {page}. Check the Fleet tab before trying again, so it is not paid twice");
    }

    // ---------------- aircraft hold ----------------

    /// <summary>What FS Airlines offers for this aircraft on its Place on hold page (only accounts that manage
    /// aircraft get a button there); its words when nothing is offered.</summary>
    public async Task<(FsaHoldOffer offer, string? error)> HoldOfferAsync(FsaAircraft aircraft)
    {
        var login = await EnsureLoginAsync();
        if (!login.Ok) return (FsaHoldOffer.None, login.Explain());
        return await Web.HoldOfferAsync(Credentials().vaId, Pilot!.PilotId, aircraft.Id, WebSignIn);
    }

    /// <summary>Places the aircraft on hold, or releases it, and checks the fleet list agrees. Call
    /// <see cref="HoldOfferAsync"/> first: it opens the page the button is posted from.</summary>
    public async Task<(bool ok, string message)> SetHoldAsync(FsaAircraft aircraft, bool release)
    {
        var login = await EnsureLoginAsync();
        if (!login.Ok) return (false, login.Explain());
        var (sent, words) = await Web.SetHoldAsync(Credentials().vaId, Pilot!.PilotId, aircraft.Id, release, WebSignIn);
        if (!sent) return (false, words);
        _lastFleetChangeUtc = DateTime.UtcNow;
        Api.Gate.Forget("getAircraftList");
        Api.Gate.Forget("getBookableAircraft");
        var (fleet, _) = await Web.GetAircraftCsvAsync(Credentials().vaId, WebSignIn);
        if (fleet?.FirstOrDefault(a => a.Id == aircraft.Id) is { } now)
        {
            bool held = FsaAircraftHoldParser.IsOnHold(now);
            if (held != release)
                return (true, release ? $"{aircraft.Registration} is off hold and free for booking." : $"{aircraft.Registration} is now on hold. Nobody can book it until the hold is released.");
            string said = words.Length > 200 ? words[..200] : words;
            return (false, $"{aircraft.Registration} is {(held ? "still on hold" : "not on hold")}: the fleet list says {now.StatusText.ToLowerInvariant()}. FS Airlines said: {said}");
        }
        return (true, $"FS Airlines took the request, but the fleet list could not be read to check it. Refresh the Fleet tab.");
    }

    /// <summary>Fleet name to fleet number; a name two fleets share is left out (its aircraft keep no number rather
    /// than the wrong one).</summary>
    private static Dictionary<string, int> FleetIdsByName(List<FsaFleet>? fleets) =>
        (fleets ?? new List<FsaFleet>()).GroupBy(f => f.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Select(f => f.Id).Distinct().Count() == 1)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);

    private (bool? trainee, DateTime at) _traineeRank = (null, DateTime.MinValue);

    /// <summary>
    /// Whether the pilot holds the airline's training rank (FsaTraining.IsTraineeRank), from their profile
    /// (getPilotData, kept 6 hours by the call gate; also read by the Logbook) and the rank list (kept a week). Asked
    /// again after 30 minutes here, so a promotion is noticed. Null when it could not be told.
    /// </summary>
    public async Task<bool?> IsTraineeRankAsync()
    {
        if (_traineeRank.trainee != null && (DateTime.UtcNow - _traineeRank.at).TotalMinutes < 30) return _traineeRank.trainee;
        var login = await EnsureLoginAsync();
        if (!login.Ok) return null;
        var p = await Api.GetPilotProfileAsync(Pilot!.PilotId);
        if (p.Ok) FollowKeptLocation();   // the profile says where the pilot is too: followed when it is newer
        if (!p.Ok || p.Data.ValueKind != System.Text.Json.JsonValueKind.Object) return FsaTraining.IsTraineeRank(0, Pilot.Rank, (await Api.GetRankNamesAsync()).Data);
        var ranks = await Api.GetRankNamesAsync();
        bool? t = FsaTraining.IsTraineeRank(FsaApiClient.I(p.Data, "rank_id"), FsaApiClient.S(p.Data, "rank") is { Length: > 0 } r ? r : Pilot.Rank, ranks.Data);
        _traineeRank = (t, DateTime.UtcNow);
        return t;
    }

    /// <summary>True when the pilot has no flight on record with the airline (a new pilot), false when they have,
    /// null when it could not be told. One report is asked for, through the call gate (usually already kept).</summary>
    public async Task<bool?> IsNewPilotAsync()
    {
        var login = await EnsureLoginAsync();
        if (!login.Ok) return null;
        var r = await Api.GetFlightReportsAsync(login.Data!.PilotId, 1);
        if (r.Status == "NOT FOUND") return true;
        if (!r.Ok || r.Data == null) return null;
        return r.Data.Count == 0;
    }

    /// <summary>The pilot's flights with the airline, an empty list for a pilot with none (FS Airlines answers "NOT
    /// FOUND" then), null when it could not be read.</summary>
    public async Task<List<FsaAirlineFlight>?> HistoryOrEmptyAsync()
    {
        bool? isNew = await IsNewPilotAsync();
        if (isNew == null) return null;
        return isNew.Value ? new List<FsaAirlineFlight>() : await MyFlightsAsync();
    }

    public async Task<List<FsaAirlineFlight>?> MyFlightsAsync(bool refresh = false)
    {
        if (!refresh && _myFlights != null && _myFlightsAt >= LastReportFiledUtc && (DateTime.UtcNow - _myFlightsAt).TotalMinutes < 10) return _myFlights;
        var login = await EnsureLoginAsync();
        if (!login.Ok) return null;
        int me = login.Data!.PilotId;
        // The kept history is a day old at most. FS Airlines lists a report a few seconds after the upload, so a
        // history read straight after a flight can come back without it and then be kept for a day: the challenges
        // said "not done" beside "completed in the airline by you". The pilot's newer flights in the kept airline
        // log (read far more often) are therefore added every time, before and after a fresh read (no request made).
        FsaResult<List<FsaAirlineFlight>> r;
        if (refresh)
        {
            using (FsaCallGate.Fresh()) r = await Api.GetPilotFlightsAsync(me, 5000);
            if (r.Ok) { Api.MergeNewPilotFlights(me); r = await Api.GetPilotFlightsAsync(me, 5000); }
        }
        else
        {
            Api.MergeNewPilotFlights(me);
            r = await Api.GetPilotFlightsAsync(me, 5000);
        }
        if (!r.Ok || r.Data == null) return _myFlights;
        _myFlights = r.Data;
        _myFlightsAt = DateTime.UtcNow;
        return _myFlights;
    }

    public async Task<(List<string>? lines, string? error)> CareerAsync()
    {
        var login = await EnsureLoginAsync();
        if (!login.Ok) return (null, login.Explain());
        var p = await Api.GetPilotProfileAsync(Pilot!.PilotId);
        if (p.Ok) FollowKeptLocation();   // the profile says where the pilot is too: followed when it is newer
        if (!p.Ok || p.Data.ValueKind != System.Text.Json.JsonValueKind.Object) return (null, p.Explain());
        var d = p.Data;
        string Str(string n) => FsaApiClient.S(d, n);
        double Dbl(string n) => FsaApiClient.D(d, n);
        var ranks = await Api.GetRankNamesAsync();
        int rankId = FsaApiClient.I(d, "rank_id");
        if (rankId > 0 && ranks.Data != null && !ranks.Data.ContainsKey(rankId))
        {
            // ranks are kept a week: a rank added since is read in now
            using var fresh = FsaCallGate.Fresh();
            ranks = await Api.GetRankNamesAsync();
        }
        string rank = ranks.Data != null && ranks.Data.TryGetValue(rankId, out var rn) && rn.Length > 0 ? rn : Str("rank");
        double flights = Dbl("flights"), hours = Dbl("hours");
        var lines = new List<string>
        {
            $"{Str("name")} {Str("surname")}, {rank}" + (Str("va_user") is { Length: > 0 } id ? $", pilot {id}" : ""),
            $"FS Airlines rating: {Str("fsa_rating")}",
            $"Location: {AirportName(_airports(), Str("location"))}",
            FormattableString.Invariant($"Budget: {Dbl("budget"):N0} v$"),
            FormattableString.Invariant($"Flights: {flights:N0}"),
            FormattableString.Invariant($"Flight time: {Math.Floor(hours):N0} hours {Math.Round((hours - Math.Floor(hours)) * 60):00} minutes"),
        };
        // the profile's "rating" is the SUM of the flight ratings (86,950 over 873 flights = 99.6, matching the reports)
        if (flights > 0) lines.Add(FormattableString.Invariant($"Average flight rating: {Dbl("rating") / flights:0.0} percent"));
        lines.Add(FormattableString.Invariant($"Distance flown: {Dbl("distance"):N0} nautical miles"));
        lines.Add(FormattableString.Invariant($"Passengers carried: {Dbl("pax"):N0}"));
        lines.Add(FormattableString.Invariant($"Cargo carried: {Dbl("cargo_kg") / 1000:N0} tonnes"));
        lines.Add(FormattableString.Invariant($"Packages delivered: {Dbl("packages_kg") / 1000:N0} tonnes"));
        if (Dbl("lastactive") > 100000)
            lines.Add($"Last active: {DateTimeOffset.FromUnixTimeSeconds((long)Dbl("lastactive")).LocalDateTime:d MMM yyyy, HH:mm}");
        var recent = await Api.GetFlightReportsAsync(Pilot.PilotId, 10);
        if (recent.Ok && recent.Data is { Count: > 0 } r)
        {
            lines.Add(FormattableString.Invariant($"Last {r.Count} flights: average rating {r.Average(x => x.Rating):0.0} percent, {r.Sum(x => x.Hours):0.0} hours"));
            lines.Add(FormattableString.Invariant($"Last flight: {r[0].Number}, {r[0].Dep} to {r[0].Arr}, rating {r[0].Rating:0.#} percent"));
        }
        return (lines, null);
    }

    // ---------------- divert ----------------

    /// <summary>Airports within <paramref name="radiusNm"/> of the aircraft, nearest first, with the longest runway.</summary>
    public List<(string icao, string line)> NearbyAirports(double radiusNm = 150, int max = 25)
    {
        var db = _airports();
        if (db == null || LastFrame is not { } f) return new();
        var result = new List<(string icao, double dist, string line)>();
        foreach (var icao in db.GetNearbyAirportICAOs(f.Latitude, f.Longitude, radiusNm).Where(i => i.Length == 4).Distinct().Take(200))
        {
            var apt = db.GetAirport(icao);
            if (apt == null) continue;
            double dist = FsaPenaltyGuard.DistanceNm(f.Latitude, f.Longitude, apt.Latitude, apt.Longitude);
            if (dist > radiusNm) continue;
            var rwys = db.GetRunways(icao);
            double longest = rwys.Count > 0 ? rwys.Max(r => r.Length) : 0;
            result.Add((icao, dist, FormattableString.Invariant($"{icao} {apt.Name}, {dist:N0} nautical miles") + (longest > 0 ? FormattableString.Invariant($", longest runway {longest:N0} feet") : "")));
        }
        return result.OrderBy(r => r.dist).Take(max).Select(r => (r.icao, r.line)).ToList();
    }

    // ---------------- aircraft types (exact variants) ----------------

    private Dictionary<int, FsaAircraftType>? _types;
    private static string TypesCachePath => Path.Combine(FsaCompanion.Infrastructure.AppPaths.DataFolder, "fsairlines_types.json");

    /// <summary>
    /// FS Airlines' aircraft-type database, so an aircraft is named by its exact variant ("Airbus A350-900ULR")
    /// rather than its ICAO code. One website page, kept on disk for a week (types rarely change); needs the
    /// pilot's sign-in. Null until loaded — names fall back to the ICAO code meanwhile.
    /// </summary>
    public async Task<Dictionary<int, FsaAircraftType>?> TypesAsync()
    {
        if (_types != null) return _types;
        try
        {
            var fi = new FileInfo(TypesCachePath);
            if (fi.Exists && DateTime.UtcNow - fi.LastWriteTimeUtc < TimeSpan.FromDays(7))
            {
                var cached = System.Text.Json.JsonSerializer.Deserialize<List<FsaAircraftType>>(await File.ReadAllTextAsync(fi.FullName));
                if (cached is { Count: > 0 }) return _types = cached.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
            }
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException) { Log.Debug("fsairlines", $"type cache: {ex.Message}"); }
        var login = await EnsureLoginAsync();
        if (!login.Ok) return null;
        var (va, _) = Credentials();
        var list = await Web.GetAircraftTypesAsync(va, Pilot!.PilotId,
            () => Web.SignInAsync(S.FsAirlinesUsername.Trim(), FsaSecret.Unprotect(S.FsAirlinesPasswordProtected)));
        if (list is not { Count: > 0 }) return null;
        _types = list.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(TypesCachePath)!);
            await File.WriteAllTextAsync(TypesCachePath, System.Text.Json.JsonSerializer.Serialize(list));
        }
        catch (IOException ex) { Log.Debug("fsairlines", $"type cache write: {ex.Message}"); }
        return _types;
    }

    /// <summary>"Airbus A350-900ULR (A359)" when the type is known, else the ICAO code's name.</summary>
    /// <summary>"Boeing 737-800" for a type id of FS Airlines' type table; null when the table is not read yet or lacks it.</summary>
    public string? TypeNameById(int typeId) =>
        _types != null && _types.TryGetValue(typeId, out var t) ? $"{t.Manufacturer} {t.Type}".Trim() : null;

    public string TypeName(FsaAircraft a)
    {
        if (a.TypeId > 0 && _types != null && _types.TryGetValue(a.TypeId, out var t))
            return $"{t.Manufacturer} {t.Type}" + (a.Icao.Length > 0 ? $" ({a.Icao})" : "");
        return Forms.AircraftTypes.Name(a.Icao);
    }

    /// <summary>Everything known about one aircraft: its type's specifications (website) and its own cabin and
    /// condition (API).</summary>
    public async Task<List<string>> AircraftDetailsAsync(FsaAircraft a)
    {
        var lines = new List<string> { $"{a.Registration}, {TypeName(a)}" + (a.Name.Length > 0 ? $" \"{a.Name}\"" : ""), $"At {a.Location}" };
        var own = await Api.GetAircraftDetailAsync(a.Id);
        if (own.Ok && own.Data != null) lines.AddRange(own.Data);
        if (a.LastMaintenance is DateTime m) lines.Add($"Last maintenance: {m.ToLocalTime():d MMM yyyy}");
        if (a.TypeId > 0)
        {
            var login = await EnsureLoginAsync();
            if (login.Ok)
            {
                var (va, _) = Credentials();
                var (specs, error) = await Web.GetTypeSpecsAsync(va, Pilot!.PilotId, a.TypeId,
                    () => Web.SignInAsync(S.FsAirlinesUsername.Trim(), FsaSecret.Unprotect(S.FsAirlinesPasswordProtected)));
                if (specs is { Count: > 0 }) { lines.Add("Type specifications:"); lines.AddRange(specs); }
                else if (error != null) lines.Add($"Type specifications: {error}.");
            }
        }
        return lines;
    }

    public void Dispose()
    {
        // a hidden client STAYS hidden when FSA Companion closes (the pilot's choice): the next start finds it and
        // keeps it in the tray, or puts it back on the desktop if hiding has been switched off
        // — except with a flight under way: off the desktop, and with nobody left to wake it, its tracking can stall
        if (Guard.FlightActive) FsaClientWindow.PutBackIfHidden();
        FsaClientWindow.KeepTrackingContinuously(IntPtr.Zero);
        _timer.Stop();
        _timer.Dispose();
        _messageTimer?.Dispose();
        Live.Dispose();
        _sim.FsaGuardDataReceived -= OnGuardFrame;
        StopGuard();
        Ocr.Dispose();
    }
}
