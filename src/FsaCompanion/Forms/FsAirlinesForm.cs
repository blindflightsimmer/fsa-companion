using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using FsaCompanion.Accessibility;
using FsaCompanion.Infrastructure;
using FsaCompanion.Services;

namespace FsaCompanion.Forms;

/// <summary>
/// FSA Companion's main window (its show-window hotkey from anywhere). The Flight tab follows the flight (book, get
/// ready, fly, debrief — see FsAirlinesForm.Flight.cs); Packages, Fleet and Logbook are for browsing, and their
/// booking buttons all lead back to the Flight tab. What the older tab notes below call tabs:
/// <list type="bullet">
/// <item><b>Client</b> â€” the FSAirlines client's current page, read off its window: the pilot panel, the page's
/// lines, and the client's own buttons, boxes and dropdowns re-presented with proper names, each one named from
/// the line it sits on ("Offload passengers to fit maximum take-off weight"). Pressing one presses the client's.
/// It follows the client page by page; when a page changes under focus, focus moves to the page list so the screen
/// reader reads the new page's name.</item>
/// <item><b>My flight</b> / <b>Book</b> / <b>Fleet</b> / <b>Reports</b> â€” the airline's website data through the
/// official API; booking needs the pilot's FS Airlines sign-in (Settings).</item>
/// </list>
/// Lists are <see cref="DisplayListBox"/>es updated in place (no focus theft); a list's accessible name carries
/// its count ("Routes, 42 found") so filtering needs no announcement. Nothing here announces a UI interaction â€”
/// only results the screen reader cannot see (a booking's outcome, an error).
/// </summary>
public sealed partial class FsAirlinesForm : Form
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);

    private readonly FsAirlinesService _svc;
    private readonly ScreenReaderAnnouncer _announcer;
    private readonly IntPtr _previous;
    // AccessibleTabControl: NVDA says only the tab name when arrowing, not "tab control" before each (as in the EFB)
    private readonly FsaCompanion.Controls.AccessibleTabControl _tabs = new() { Dock = DockStyle.Fill, AccessibleName = "" };
    private readonly System.Windows.Forms.Timer _poll = new() { Interval = 1200 };

    /// <summary>Raised by the File menu's Settings item; the app opens its Settings dialog.</summary>
    public event Action? SettingsRequested;

    public FsAirlinesForm(FsAirlinesService svc, ScreenReaderAnnouncer announcer)
    {
        _svc = svc;
        _announcer = announcer;
        _svc.SimulatorPausedForUpset += said => { if (IsHandleCreated && !IsDisposed) BeginInvoke(() => ShowUpsetPaused(said)); };
        _previous = IntPtr.Zero;
        Text = "FSA Companion";
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(820, 640);
        KeyPreview = true;
        ShowInTaskbar = true;

        _tabs.TabPages.Add(BuildFlightPage());
        _tabs.TabPages.Add(BuildAirlineTab());
        _tabs.TabPages.Add(BuildLiveTab());
        _tabs.TabPages.Add(BuildPackagesTab());
        _tabs.TabPages.Add(BuildFleetTab());
        _tabs.TabPages.Add(BuildLogbookTab());
        _tabs.TabPages.Add(BuildVatsimTab());
        _tabs.TabPages.Add(BuildToursTab());
        Controls.Add(_tabs);
        var menu = BuildMenu();
        Controls.Add(menu);
        MainMenuStrip = menu;

        _tabs.SelectedIndexChanged += async (_, _) => { UpdateLiveWatch(); await OnTabShownAsync(); };
        _poll.Tick += async (_, _) => await PollClientAsync();
        Shown += async (_, _) => { _poll.Start(); await OnTabShownAsync(); };
        Activated += async (_, _) =>
        {
            if (_tabs.SelectedIndex != FlightTab) return;
            if (FlightIsStale) await RefreshFlightAsync();
            else await RefreshSimBriefViewsAsync();
        };
        FormClosed += (_, _) => { _poll.Stop(); _poll.Dispose(); _flightRefreshTimer.Dispose(); };
        // closing mid-flight leaves the tracker with nobody to keep it tracking (FsaClientWindow.KeepTracking): ask first
        FormClosing += (_, e) =>
        {
            if (e.CloseReason != CloseReason.UserClosing || _closingForUpdate || !_svc.TrackingFlight) return;
            if (MessageBox.Show(this, "FS Airlines is tracking a flight. FSA Companion keeps the tracker awake; if you close it now, " +
                    "the tracker can stop tracking and lose the flight. The tracker's window will be put back on the desktop.\n\nClose FSA Companion anyway?",
                    "Flight in progress", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                e.Cancel = true;
        };
        WireFlightStage();
        // Alt+F4 and File, Exit quit, as in any Windows program. Escape minimises instead, so the pilot can get
        // the window out of the way while FS Airlines events, the penalty guard and the hotkeys keep working.
        KeyDown += (_, e) =>
        {
            // (Escape that closes a list's drop-down is the list's own; it does not also minimise the window)
            if (e.KeyCode == Keys.Escape && DeepFocused() is ComboBox { DroppedDown: true }) return;
            if (e.KeyCode == Keys.Escape) { e.Handled = true; WindowState = FormWindowState.Minimized; }
            else if (e.KeyCode == Keys.F5) { e.Handled = true; _ = RefreshCurrentTabAsync(); }
        };
    }

    public void ShowTab(int index) { if (index >= 0 && index < _tabs.TabCount) _tabs.SelectedIndex = index; }

    /// <summary>The tabs: Flight (home, follows the flight), then the browsing tabs.</summary>
    private const int FlightTab = 0, AirlineTab = 1, LiveTab = 2, PackagesTab = 3, FleetTab = 4, LogbookTab = 5, VatsimTab = 6;

    /// <summary>How long a tab must stay selected before it reads anything from FS Airlines: Ctrl+Tab passes through
    /// tabs on the way to another, and each one passed used to spend some of the shared allowance.</summary>
    private const int TabSettleMs = 700;

    private async Task OnTabShownAsync()
    {
        int shown = _tabs.SelectedIndex;
        if (shown is AirlineTab or PackagesTab or FleetTab or LogbookTab or VatsimTab or ToursTab)
        {
            await Task.Delay(TabSettleMs);
            if (IsDisposed || _tabs.SelectedIndex != shown) return;   // passed through: the tab stopped on loads
        }
        switch (_tabs.SelectedIndex)
        {
            case FlightTab:
                if (_quietBookSwitch) break;
                if (FlightIsStale) await RefreshFlightAsync();
                await PollClientAsync(force: true);
                break;
            case PackagesTab:
                // in the air FS Airlines still places the pilot at the departure airport, and packages are loaded
                // before Fly!: nothing there is any use until the flight is filed (F5 still reads)
                if (IsFlying())
                {
                    _pkgStatus.Text = "You are flying. Packages are loaded at an airport before Fly!, so this tab reads them again once your flight is filed. F5 reads them now.";
                    break;
                }
                // packages wait where the pilot IS, and other pilots take them: read again after moving or after a while
                if (_pkgDestinations == null || _pkgIcao != _svc.Pilot?.Location || DateTime.UtcNow - _pkgAt > TimeSpan.FromMinutes(15))
                    await LoadPackageDestinationsAsync();
                break;
            case FleetTab:
                if (_fleet == null) await LoadFleetAsync();
                else if (_svc.Live.Watching ? _svc.FleetMayHaveChanged(_fleetReadAt) : DateTime.UtcNow - _fleetAt > FleetShownFor)
                {
                    // an airline flight started or ended since the list was loaded (seen on the Flight Monitor), or the
                    // monitor could not be read and the list is half an hour old: read the fleet from FS Airlines again
                    using var fresh = FsaCallGate.Fresh();
                    await LoadFleetAsync(refresh: true);
                }
                break;
            case LogbookTab:
                if (_careerList.Items.Count == 0) await LoadCareerAsync();
                if (_reports == null) await LoadReportsAsync();
                break;
            case AirlineTab: await LoadAirlineAsync(); break;
            case VatsimTab: await LoadVatsimAsync(); break;
            case ToursTab: await SafelyAsync(() => LoadToursAsync()); break;
            case LiveTab:
                RenderLive();
                // opened on a list older than a minute, or without the phases yet: read now (off the UI thread)
                if (_svc.Live.Flights == null || DateTime.UtcNow - _svc.Live.FlightsAtUtc > FsaLiveTracker.WatchedEvery) await RefreshLiveAsync(force: false);
                else _ = RefreshLiveAsync(force: false);
                break;
        }
    }

    /// <summary>F5: the pilot asked for it, so nothing kept is used unless only seconds old (FsaCallGate.Fresh).</summary>
    private async Task RefreshCurrentTabAsync()
    {
        using var fresh = FsaCallGate.Fresh();
        switch (_tabs.SelectedIndex)
        {
            case FlightTab:
                await RefreshFlightAsync();
                if (!_hasFlight)
                {
                    await LoadRoutesAsync(refresh: true);
                }
                await PollClientAsync(force: true);
                break;
            case PackagesTab: await LoadPackageDestinationsAsync(); break;
            case FleetTab: await LoadFleetAsync(refresh: true); break;
            case AirlineTab: await LoadAirlineAsync(refresh: true); break;
            case LiveTab: await RefreshLiveAsync(force: true); break;
            case VatsimTab: await LoadVatsimAsync(refresh: true); break;
            case ToursTab: await SafelyAsync(() => LoadToursAsync(refresh: true)); break;
            default: await LoadCareerAsync(); await LoadReportsAsync(); break;
        }
    }

    private static Label Heading(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(3, 8, 3, 2) };

    private static TextBox StatusBox(string name) => new()
    {
        ReadOnly = true, Width = 760, AccessibleName = name, TabStop = true, BorderStyle = BorderStyle.FixedSingle,
    };

    private static DisplayListBox List(string name, int height) => new()
    {
        Width = 760, Height = height, AccessibleName = name, Font = new Font("Segoe UI", 10f),
    };

    private static FlowLayoutPanel Column() => new()
    {
        Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(8),
    };

    private static FlowLayoutPanel Row() => new() { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Width = 770 };

    private static ComboBox Combo(string name, int width = 180) => ComboTypeAhead.Attach(new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList, Width = width, AccessibleName = name,
    });

    private void SayResult(string text) => _announcer.AnnounceImmediate(text);

    private Form? _upsetWindow;

    /// <summary>
    /// The window that releases the upset guard's pause. The guard uses the simulator's plain pause, which Escape does
    /// not release and whose key many pilots have never bound (a pilot, 2026-12-08: "didn't know how to unpause"), so
    /// FSA Companion releases it itself. The window closes by itself once the simulator is running again.
    /// </summary>
    private void ShowUpsetPaused(string said)
    {
        if (_upsetWindow is { IsDisposed: false }) { _upsetWindow.Activate(); return; }
        var w = new Form { Text = "Simulator paused", StartPosition = FormStartPosition.CenterScreen, Size = new Size(560, 260), TopMost = true, KeyPreview = true };
        var text = new TextBox { Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, AccessibleName = "Why the simulator is paused",
            Text = said + "\r\n\r\nThe Escape key in the simulator does not release this pause. Press Resume simulator here when you are ready to fly." };
        var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
        var resume = new Button { Text = "&Resume simulator", AutoSize = true };
        var keep = new Button { Text = "&Leave it paused", AutoSize = true };
        row.Controls.Add(resume); row.Controls.Add(keep);
        w.Controls.Add(text); w.Controls.Add(row);
        var watch = new System.Windows.Forms.Timer { Interval = 1000 };
        watch.Tick += (_, _) => { if (!_svc.UpsetPaused) w.Close(); };
        resume.Click += (_, _) =>
        {
            if (_svc.ResumeSimulator()) w.Close();
            else SayResult("The simulator could not be resumed. Use the simulator's own pause key.");
        };
        keep.Click += (_, _) => w.Close();
        w.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) w.Close(); };
        w.FormClosed += (_, _) => { watch.Dispose(); _upsetWindow = null; };
        w.Shown += (_, _) => { resume.Focus(); watch.Start(); };
        _upsetWindow = w;
        w.Show(this);
    }

    /// <summary>Focus moved first, then the text queued behind what the screen reader says for the new control: speech
    /// followed by a focus move is cut off by the reader's own focus read.</summary>
    private void FocusThenSay(Control c, string text)
    {
        c.Focus();
        _announcer.AnnounceWithQueue(text);
    }

    // =====================================================================
    // Client tab
    // =====================================================================

    private readonly TextBox _clientStatus = StatusBox("Client status");
    private readonly DisplayListBox _pilotList = List("Pilot", 100);
    private readonly Label _pageHeading = Heading("Page");
    private readonly DisplayListBox _pageList = List("Page", 220);
    private readonly FlowLayoutPanel _clientControls = new() { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Width = 770 };
    private readonly Label _clientHeading = Heading("FS Airlines client");
    private readonly Label _controlsHeading = Heading("Controls on this page");
    private readonly Label _pilotHeading = Heading("Pilot");
    private readonly Label _inFlightHeading = Heading("In flight");
    private readonly DisplayListBox _inFlightList = List("In flight", 200);
    private readonly Label _timingsHeading = Heading("Your timings (against your SimBrief plan)");
    private readonly DisplayListBox _timingsList = List("Your timings", 130);
    private bool _inFlightView;
    private string _clientSignature = "";
    private string _controlsKey = "";
    private string _lastTitle = "";
    private bool _polling;

    /// <summary>The FSAirlines client's page, on the Flight tab while there is a flight and the client is open.</summary>
    private void BuildClientPanel(FlowLayoutPanel col)
    {
        col.Controls.Add(_inFlightHeading);
        col.Controls.Add(_inFlightList);
        col.Controls.Add(_timingsHeading);
        col.Controls.Add(_timingsList);
        BuildAcarsPanel(col);   // the flight's company messages, right under the In flight list
        col.Controls.Add(_clientHeading);
        col.Controls.Add(_clientStatus);
        col.Controls.Add(_pageHeading);
        col.Controls.Add(_pageList);
        col.Controls.Add(_controlsHeading);
        col.Controls.Add(_clientControls);
        col.Controls.Add(_pilotHeading);
        col.Controls.Add(_pilotList);
        _inFlightHeading.Visible = _inFlightList.Visible = _timingsHeading.Visible = _timingsList.Visible = false;
    }

    /// <summary>
    /// While flying with the client on its Flying page, the client panel becomes the In flight view: the In flight
    /// list and the client's buttons as Flight actions. The client's own page text (its debug read-out) and the
    /// pilot panel are hidden, and the client status box too (the Flight status above says it all). Any other
    /// client page during a flight (Divert, a fuel page, the report) shows in full, because the pilot works it.
    /// Returns true when focus sat on a control this hid, so the caller can put it on the list now shown.
    /// </summary>
    private bool SetInFlightView(bool on)
    {
        if (on == _inFlightView) return false;
        Control[] mirror = { _clientHeading, _clientStatus, _pageHeading, _pageList, _pilotHeading, _pilotList };
        bool focusLost = (on ? mirror : new Control[] { _inFlightList, _timingsList }).Any(c => c.ContainsFocus);
        _inFlightView = on;
        foreach (var c in mirror) c.Visible = !on;
        _inFlightHeading.Visible = _inFlightList.Visible = _timingsHeading.Visible = _timingsList.Visible = on;
        if (on) RenderTimings();
        SetAcarsVisible(on);
        if (on) RenderAcars();
        // back from a flight to the challenges: their progress read again, so the place just flown to counts
        else if (ChallengesShown && _challengesLoaded && _challengesReadAt < _svc.LastReportFiledUtc) _ = SafelyAsync(() => LoadChallengesAsync());
        _controlsHeading.Text = on ? "Flight actions" : "Controls on this page";
        return focusLost;
    }

    /// <summary>Whether the client panel shows the In flight view for a client page with this title.</summary>
    private bool WantsInFlightView(string? title) => IsFlying() && (string.IsNullOrEmpty(title) || title == "Flying");

    /// <summary>A flight is under way: the client is on its Flying page (it shows it only after Fly!, a second or
    /// so before its log says so), its log said so (the guard is active), or the website does.</summary>
    private bool IsFlying() => _hasFlight && (_svc.Guard.FlightActive
                                              || (_svc.Booked?.InProgressState != null && !_svc.AbortedPending)
                                              || (_svc.ClientRunning && _lastTitle == "Flying"));

    /// <summary>Refreshes the In flight list and the Flight status from the service.</summary>
    private void UpdateInFlight(string? screenProblem)
    {
        if (_svc.Booked is not { } b) return;
        var input = _svc.InFlight(b, screenProblem) with { Booking = BookingFacts(b) };
        var lines = FsaInFlight.Lines(input);
        // the line the pilot is on is not rewritten while it is about the same thing (the screen reader would read
        // it again every poll); it refreshes when they move off it
        int sel = _inFlightList.SelectedIndex;
        if (_inFlightList.Focused && sel >= 0 && sel < lines.Count && lines.Count == _inFlightList.Items.Count
            && SameKind(lines[sel], _inFlightList.Items[sel] as string))
            lines[sel] = _inFlightList.Items[sel] as string ?? lines[sel];
        _inFlightList.SetLines(lines);
        RenderTimings();
        RenderAcars();
        string status = FsaInFlight.Status(input);
        if (_flightStatus.Text != status) _flightStatus.Text = status;
    }

    /// <summary>The flight's timings against its SimBrief plan, under the In flight list. The line the pilot is on keeps
    /// its words while it is the same time (the expected times move every minute, and a rewritten line is read again);
    /// it shows the new figure when they move off it.</summary>
    private void RenderTimings()
    {
        if (!_timingsList.Visible) return;
        var timings = _svc.TimingsLines();
        int tsel = _timingsList.SelectedIndex;
        if (_timingsList.Focused && tsel >= 0 && tsel < timings.Count && _timingsList.Items.Count == timings.Count
            && _timingsList.Items[tsel] is string keptLine && keptLine.Split(':')[0] == timings[tsel].Split(':')[0])
            timings[tsel] = keptLine;
        _timingsList.SetLines(timings);
    }

    /// <summary>Two In flight lines about the same thing (the text before the colon matches).</summary>
    private static bool SameKind(string a, string? b)
    {
        if (b == null) return false;
        int ca = a.IndexOf(':'), cb = b.IndexOf(':');
        return ca > 0 && cb > 0 && a[..ca] == b[..cb];
    }

    /// <summary>The client's buttons in the In flight view: End flight, Divert! and High Speed Approved first, Exit last.</summary>
    internal static int FlightActionRank(string name) => name.Trim().ToLowerInvariant() switch
    {
        "end flight" => 0,
        "divert!" => 1,
        "high speed approved" => 2,
        "exit" => 9,
        _ => 5,
    };

    private List<FsaPageControl> OrderedControls(FsaPage page) =>
        _inFlightView ? page.Controls.OrderBy(c => FlightActionRank(c.Name)).ToList() : page.Controls.ToList();

    private string ControlsKey(FsaPage page, FsaClientWindow.FsaDialog? dialog) =>
        (_inFlightView ? "fly|" : "") + (dialog != null ? $"dlg{dialog.Handle}|" : "")
        + string.Join("|", OrderedControls(page).Select(c => $"{c.Control.Id}:{c.Control.Kind}:{c.Name}"));

    private DateTime _lastOcr = DateTime.MinValue;
    private IntPtr _shownDialog;

    /// <summary>
    /// Every 1.2 s while the Client tab shows. The page's STRUCTURE (controls, title, label column) is checked on a
    /// worker thread â€” talking to the client must never block this window â€” and only a changed structure costs a
    /// full OCR. Figures on an unchanged page: the Flying page's come from the sim every poll (no OCR); other
    /// pages are re-read at most every 6 s.
    /// </summary>
    private async Task PollClientAsync(bool force = false)
    {
        if (_polling || !Visible || _tabs.SelectedIndex != FlightTab) return;
        _polling = true;
        try
        {
            if (ClientPanelWanted() != _clientPanel.Visible || IsFlying() != _stagedFlying)
            {
                ApplyStage();
                if (_hasFlight) _ = LoadReadyListAsync();   // its last line says whether the client is open
            }
            if (!_clientPanel.Visible) return;
            if (!FsAirlinesService.Enabled)
            {
                _clientStatus.Text = "FS Airlines support is off.";
                return;
            }
            if (!_svc.ClientRunning)
            {
                _clientStatus.Text = "The FS Airlines client is not running.";
                _pageHeading.Text = "Page";
                _pageList.SetLines(Array.Empty<string>());
                ClearClientControls();
                return;
            }
            IntPtr w = _svc.ClientWindow;
            // in flight the client's window is pictured only with a reason (FsaCapturePolicy): its controls say
            // whether the page changed, and its log says when something painted did
            bool quiet = _svc.CapturesNeedReason;
            string sig = await Task.Run(() => FsAirlinesService.PageStructure(w, withInk: !quiet));
            bool dialogChanged = (_svc.CurrentDialog?.Handle ?? IntPtr.Zero) != _shownDialog;
            bool structural = force || sig != _clientSignature;
            _clientSignature = sig;
            FsaPage? pageData;
            if (structural || (quiet ? _svc.PageReadDue : (DateTime.UtcNow - _lastOcr).TotalSeconds >= 6))
            {
                pageData = await _svc.ReadPageAsync(structural ? 0 : quiet ? 1000 : 3000, reason: structural);
                _lastOcr = DateTime.UtcNow;
            }
            else pageData = await _svc.ReadPageAsync(figuresOnly: true);
            if (IsDisposed) return;
            if (pageData == null)
            {
                string problem = FsaOcr.Explain(_svc.Ocr.Problem);
                _clientStatus.Text = problem;
                if (WantsInFlightView(null))
                {
                    // the client's screen cannot be read: the In flight view still has the sim and the client's log
                    bool lost = SetInFlightView(true);
                    UpdateInFlight(problem);
                    if (lost) _inFlightList.Focus();
                }
                return;
            }
            ShowPage(pageData, dialogChanged);
        }
        catch (Exception ex) { FsaCompanion.Infrastructure.Log.Warn("fsairlines", $"poll: {ex.Message}"); }
        finally { _polling = false; }
    }

    private void ShowPage(FsaPage page, bool dialogChanged = false)
    {
        bool focusInClientTab = _tabs.SelectedIndex == FlightTab && _clientPanel.ContainsFocus;
        bool titleChanged = page.Title != _lastTitle;
        _lastTitle = page.Title;
        // the client's aborted-flight page (Continue Flight / Delete Flight) means an abort is pending, even one made
        // while FSA Companion was closed; its Flying page means the flight is under way again
        if (page.Title == "Flying") _svc.ClearAbortedFromFlyingPage();
        else if (page.Controls.Any(c => c.Name.Trim().Equals("Continue Flight", StringComparison.OrdinalIgnoreCase))) _svc.MarkAborted();
        if (IsFlying() != _stagedFlying) ApplyStage();   // the Flying page can be the first sign of the flight
        bool inFlight = WantsInFlightView(page.Title);
        bool focusLost = SetInFlightView(inFlight);
        if (inFlight) UpdateInFlight(null);
        DisplayListBox mainList = inFlight ? _inFlightList : _pageList;
        if (focusLost) mainList.Focus();
        string title = page.Title.Length > 0 ? page.Title : "Page";
        var dialog = _svc.CurrentDialog;
        _clientStatus.Text = dialog != null
            ? $"FS Airlines client is waiting for an answer: {dialog.Title}."
            : $"FS Airlines client running. Page: {title}.";
        _pageHeading.Text = title;
        _pageList.AccessibleName = $"{title} page";
        var lines = page.Lines.Select(l => l.Text).ToList();
        // Never rewrite the line the pilot is on: a changed selected row makes the list re-select it and the
        // screen reader start reading it again every second. It refreshes once they move off it.
        int sel = _pageList.SelectedIndex;
        if (!titleChanged && _pageList.Focused && sel >= 0 && sel < lines.Count && sel < _pageList.Items.Count
            && lines.Count == _pageList.Items.Count)
            lines[sel] = _pageList.Items[sel] as string ?? lines[sel];
        _pageList.SetLines(lines);
        // the client paints its pilot box once, at its sign-in: Location and Budget come from what FSA Companion
        // knows instead (never a call of their own).
        _svc.FollowKeptLocation();
        _pilotList.SetLines(FsaPilotBox.Correct(page.Pilot, _svc.Pilot?.Location, _svc.KnownBudget()));

        string key = ControlsKey(page, dialog);
        int? focusedId = _clientControls.ContainsFocus ? FocusedClientControlId() : null;
        if (key != _controlsKey)
        {
            _controlsKey = key;
            RebuildClientControls(page);
            Control? again = focusedId is int id ? FindClientControl(id) : null;
            if (dialog != null && dialogChanged && focusInClientTab) _clientControls.Controls[0].Focus();
            else if (again != null) again.Focus();
            else if (focusInClientTab && (titleChanged || focusedId != null || dialogChanged)) mainList.Focus();
            _shownDialog = dialog?.Handle ?? IntPtr.Zero;
        }
        else UpdateClientControlValues(page);
    }

    private int? FocusedClientControlId()
    {
        foreach (Control c in _clientControls.Controls)
            if (c.ContainsFocus) return FindId(c);
        return null;
    }

    private static int? FindId(Control c) => c.Tag is FsaPageControl p ? p.Control.Id
        : c.Controls.Cast<Control>().Select(FindId).FirstOrDefault(i => i != null);

    private Control? FindClientControl(int id)
    {
        foreach (Control c in _clientControls.Controls)
        {
            if (c.Tag is FsaPageControl p && p.Control.Id == id) return c;
            foreach (Control inner in c.Controls) if (inner.Tag is FsaPageControl q && q.Control.Id == id) return inner;
        }
        return null;
    }

    private void ClearClientControls()
    {
        _controlsKey = "";
        foreach (Control c in _clientControls.Controls.Cast<Control>().ToList()) { _clientControls.Controls.Remove(c); c.Dispose(); }
    }

    private void RebuildClientControls(FsaPage page)
    {
        _clientControls.SuspendLayout();
        ClearClientControls();
        var dialog = _svc.CurrentDialog;
        _controlsKey = ControlsKey(page, dialog);
        if (dialog != null)
        {
            string question = string.Join(". ", new[] { dialog.Title, dialog.Text }.Where(t => t.Length > 0).Distinct());
            _clientControls.Controls.Add(new TextBox
            {
                ReadOnly = true, Width = 740, Text = "The client asks: " + question, AccessibleName = "FS Airlines client question",
                BorderStyle = BorderStyle.FixedSingle,
            });
            for (int i = 0; i < dialog.Buttons.Count; i++)
            {
                int index = i;
                var b = new Button { Text = dialog.Buttons[i].label, AutoSize = true, MinimumSize = new Size(220, 0), AccessibleDescription = "Answers the client's question" };
                b.Click += (_, _) =>
                {
                    if (!_svc.AnswerDialog(index)) SayResult("The client's question has already gone.");
                    _clientSignature = "";
                    _ = Task.Delay(500).ContinueWith(_ => OnUi(async () => await PollClientAsync(force: true)), TaskScheduler.Default);
                };
                _clientControls.Controls.Add(b);
            }
        }
        _clientValues.Clear();
        foreach (var pc in page.Controls) _clientValues[pc.Control.Id] = pc.Control.Text;
        foreach (var pc in OrderedControls(page))
        {
            var c = pc.Control;
            switch (c.Kind)
            {
                case FsaControlKind.Button:
                {
                    var b = new Button { Text = pc.Name, AutoSize = true, Tag = pc, Enabled = c.Enabled, AccessibleDescription = pc.Description, MinimumSize = new Size(220, 0) };
                    b.Click += (_, _) => PressClient(pc);
                    _clientControls.Controls.Add(b);
                    break;
                }
                case FsaControlKind.CheckBox:
                {
                    var cb = new CheckBox { Text = pc.Name, AutoSize = true, Tag = pc, Checked = c.Checked, Enabled = c.Enabled, AccessibleDescription = pc.Description, FlatStyle = FlatStyle.System };
                    cb.CheckedChanged += (_, _) =>
                    {
                        if (_updatingValues) return;
                        _toggledAt[c.Id] = DateTime.UtcNow;
                        FsaClientWindow.Click(_svc.ClientWindow, c.Id);   // a click toggles the client's box
                        _clientSignature = "";
                    };
                    _clientControls.Controls.Add(cb);
                    break;
                }
                case FsaControlKind.ComboBox:
                {
                    var row = Row();
                    row.Controls.Add(new Label { Text = pc.Name + ":", AutoSize = true, Margin = new Padding(3, 6, 3, 3) });
                    var combo = Combo(pc.Name, 220);
                    combo.Tag = pc;
                    combo.Items.AddRange(c.Items.Cast<object>().ToArray());
                    if (c.SelectedIndex >= 0 && c.SelectedIndex < combo.Items.Count) combo.SelectedIndex = c.SelectedIndex;
                    int sent = combo.SelectedIndex;
                    void Send()
                    {
                        int index = combo.SelectedIndex;
                        if (index < 0 || index == sent) return;
                        sent = index;
                        IntPtr w = _svc.ClientWindow;
                        _ = Task.Run(() => FsaClientWindow.SelectIndex(w, c.Id, index));   // never on the UI thread (FSA-2)
                        _clientSignature = "";
                    }
                    combo.SelectionChangeCommitted += (_, _) => Send();
                    // typing a letter selects from code (ComboTypeAhead), which raises no SelectionChangeCommitted;
                    // a choice made while the list is open is sent when it is committed, not on every arrow
                    combo.SelectedIndexChanged += (_, _) =>
                    {
                        if (_updatingValues) { sent = combo.SelectedIndex; return; }
                        if (!combo.DroppedDown) Send();
                    };
                    row.Controls.Add(combo);
                    _clientControls.Controls.Add(row);
                    break;
                }
                case FsaControlKind.Edit:
                {
                    var row = Row();
                    row.Controls.Add(new Label { Text = pc.Name + ":", AutoSize = true, Margin = new Padding(3, 6, 3, 3) });
                    bool multi = c.Bounds.Height > 40;
                    var tb = new TextBox
                    {
                        Tag = pc, Text = c.Text, Width = multi ? 520 : 160, Multiline = multi, Height = multi ? 90 : 23,
                        UseSystemPasswordChar = c.Password, AccessibleName = pc.Name, Enabled = c.Enabled,
                    };
                    void Commit()
                    {
                        if (_clientValues.TryGetValue(c.Id, out var known) && known == tb.Text && !c.Password) return;
                        string text = tb.Text;
                        IntPtr w = _svc.ClientWindow;
                        _clientValues[c.Id] = text;
                        _ = Task.Run(() => FsaClientWindow.SetText(w, c.Id, text));
                        _clientSignature = "";
                    }
                    tb.Leave += (_, _) => Commit();
                    tb.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter && !multi) { e.SuppressKeyPress = true; Commit(); } };
                    row.Controls.Add(tb);
                    _clientControls.Controls.Add(row);
                    break;
                }
            }
        }
        if (IsDivertPage(page)) AddDivertHelper(page);
        _clientControls.ResumeLayout();
    }

    private bool _updatingValues;
    private readonly Dictionary<int, string> _clientValues = new();
    private readonly Dictionary<int, DateTime> _toggledAt = new();

    private void UpdateClientControlValues(FsaPage page)
    {
        _updatingValues = true;
        try
        {
            foreach (var pc in page.Controls)
            {
                var ctl = FindClientControl(pc.Control.Id);
                switch (ctl)
                {
                    // (not for a moment after the pilot toggled it: a page read from before the click would set it
                    // back, and the screen reader says checked, not checked, checked)
                    case CheckBox cb when cb.Checked != pc.Control.Checked:
                        if (!_toggledAt.TryGetValue(pc.Control.Id, out var at) || (DateTime.UtcNow - at).TotalSeconds >= 3) cb.Checked = pc.Control.Checked;
                        break;
                    case ComboBox combo when !combo.Focused && combo.SelectedIndex != pc.Control.SelectedIndex
                                             && pc.Control.SelectedIndex < combo.Items.Count:
                        combo.SelectedIndex = pc.Control.SelectedIndex; break;
                    case TextBox tb when !tb.Focused && !pc.Control.Password && tb.Text != pc.Control.Text:
                        tb.Text = pc.Control.Text; _clientValues[pc.Control.Id] = pc.Control.Text; break;
                    case Button b:
                        // a button going out of use while it has focus: focus moves to the page's list first, or the
                        // keyboard is left on a control that takes no keys
                        if (b.Enabled && !pc.Control.Enabled && b.Focused) _pageList.Focus();
                        b.Enabled = pc.Control.Enabled;
                        break;
                }
            }
        }
        finally { _updatingValues = false; }
    }

    private async void PressClient(FsaPageControl pc)
    {
        if (!_svc.ClientRunning) { SayResult("The FS Airlines client is not running."); return; }
        // the airline's never-submit rule: this flight must not be submitted, and End flight is what submits it
        if (pc.Control.Id == 9 && _svc.SubmissionBlocked)
        {
            SayResult($"Not ended: {_svc.SubmissionBlockReason}, so under the airline's policy this flight must not be submitted. " +
                      (_svc.PolicyExit.Active ? "FSA Companion is exiting the FS Airlines client." : "Press Exit in the client and answer OK."));
            return;
        }
        // the report is on its way and the client frozen until it is answered: a press would only wait in its queue
        if (pc.Control.Id is 9 or 10 && _svc.ReportSending)
        {
            SayResult("The report is already being sent. Wait for FS Airlines report uploaded.");
            return;
        }
        // after a never-submit exit the saved flight is deleted, never carried on
        if (_svc.Hold.Active && (pc.Control.Id == 31 || pc.Name.Trim().Equals("Continue Flight", StringComparison.OrdinalIgnoreCase)))
        {
            SayResult(FsaPolicyHold.ContinueRefusedText(_svc.Hold.Reason));
            return;
        }
        // Fly!: the silent ready check first (booking vs simulator); a mismatch asks before going on
        if (pc.Control.Id == 8)
        {
            if (!_busyActions.Add("fly")) return;   // a second press while the ready check runs: one Fly!, not two
            bool ready;
            try { ready = await ReadyToFlyAsync(); }
            finally { _busyActions.Remove("fly"); }
            if (!ready) { _clientSignature = ""; return; }
        }
        if (pc.Confirm != null &&
            MessageBox.Show(this, pc.Confirm, "FS Airlines", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        // commit any edit box the pilot typed in first (the client reads them when its button is pressed)
        IntPtr w = _svc.ClientWindow;
        var edits = new List<(int id, string text)>();
        foreach (Control row in _clientControls.Controls)
            foreach (Control inner in row.Controls)
                if (inner is TextBox tb && tb.Tag is FsaPageControl tp
                    && (!_clientValues.TryGetValue(tp.Control.Id, out var known) || known != tb.Text))
                {
                    edits.Add((tp.Control.Id, tb.Text));
                    _clientValues[tp.Control.Id] = tb.Text;
                }
        int id = pc.Control.Id;
        if (pc.Name.Trim() is var n && (n.Equals("Delete Flight", StringComparison.OrdinalIgnoreCase) || n.Equals("Continue Flight", StringComparison.OrdinalIgnoreCase)))
            RereadBookingSoon();
        _ = Task.Run(() =>
        {
            foreach (var (eid, text) in edits) FsaClientWindow.SetText(w, eid, text);
            FsaClientWindow.Click(w, id);   // posted: a press that opens the client's question never waits
        });
        _clientSignature = "";
        _ = Task.Delay(500).ContinueWith(_ => OnUi(async () => await PollClientAsync(force: true)), TaskScheduler.Default);
    }

    // =====================================================================
    // My flight tab
    // =====================================================================

    private readonly TextBox _flightStatus = StatusBox("Flight status");
    private readonly DisplayListBox _flightList = List("Booked flight", 200);
    private readonly DisplayListBox _readyList = List("Ready list", 120);
    private readonly Label _readyHeading = Heading("Ready list");
    private readonly DisplayListBox _briefingList = List("Briefing", 260);
    private readonly Label _bookedHeading = Heading("Booked flight");
    private readonly Label _briefingHeading = Heading("Briefing (from the FS Airlines website)");
    /// <summary>In the air the booked flight and briefing lists give way to the In flight list; this opens the briefing.</summary>
    private readonly Button _detailsButton = new()
    {
        Text = "Show FS Airlines &briefing", AutoSize = true, Visible = false,
        AccessibleDescription = "Opens the FS Airlines briefing in a window: fuel, passengers, weights, and the destination's frequencies and runways.",
    };
    private FsaBriefing? _briefing;
    private Button? _shareButton, _resumeSimButton;

    /// <summary>
    /// Share flight (while flying): the first press starts sharing and copies the pilot's link; later presses offer
    /// the link again or stop the sharing.
    /// </summary>
    private async Task ShareFlightAsync()
    {
        if (!_svc.Sharing)
        {
            var (link, problem) = await _svc.StartSharingAsync();
            if (IsDisposed) return;
            if (link == null) { SayResult(problem ?? "The flight could not be shared."); return; }
            bool copied = CopyShareLink(link);
            if (_shareButton != null) _shareButton.Text = "Sharing this flight";
            // a window, not only speech: the copy is invisible, and the pilot must know the link is ready to paste
            var openNow = new TaskDialogButton("Open the page");
            var started = new TaskDialogPage
            {
                Caption = "Share flight",
                Heading = copied ? "Link copied to the clipboard" : "This flight is now shared",
                Text = (copied ? "Your link is on the clipboard: paste it into a message to a friend with Control+V." : "The link could not be copied to the clipboard. It is below: select and copy it from here.") +
                       $"\n\n{link}\n\nThe page shows where you are in text and on a map, until the flight ends. Press Share flight again to copy the link again or to stop sharing.",
                Buttons = { TaskDialogButton.OK, openNow }, DefaultButton = TaskDialogButton.OK, AllowCancel = true,
            };
            if (TaskDialog.ShowDialog(this, started) == openNow)
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(link) { UseShellExecute = true }); } catch (Exception ex) { Log.Info("share", ex.Message); }
            return;
        }
        var copy = new TaskDialogButton("Copy the link again");
        var open = new TaskDialogButton("Open the page");
        var stop = new TaskDialogButton("Stop sharing");
        var page = new TaskDialogPage
        {
            Caption = "Share flight", Heading = "This flight is being shared",
            Text = $"Your link: {_svc.ShareLink}\n\nIt shows this flight until it ends. Your name is not on the page.",
            Buttons = { copy, open, stop, TaskDialogButton.Close }, DefaultButton = copy, AllowCancel = true,
        };
        var chosen = TaskDialog.ShowDialog(this, page);
        if (IsDisposed) return;
        if (chosen == copy && _svc.ShareLink is { } l) SayResult(CopyShareLink(l) ? "Link copied to the clipboard." : "The link could not be copied to the clipboard.");
        else if (chosen == open && _svc.ShareLink is { } u)
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(u) { UseShellExecute = true }); } catch (Exception ex) { Log.Info("share", ex.Message); }
        else if (chosen == stop)
        {
            await _svc.StopSharingAsync();
            if (IsDisposed) return;
            if (_shareButton != null) _shareButton.Text = "Share flight";
            SayResult("Sharing stopped. The page says so.");
        }
    }

    private static bool CopyShareLink(string link)
    {
        try { Clipboard.SetText(link); return true; } catch (System.Runtime.InteropServices.ExternalException) { return false; }
    }

    /// <summary>The booked (or flying) flight: its details, the ready list, the briefing and its buttons.</summary>
    private void BuildBookedPanel(FlowLayoutPanel col)
    {
        col.Controls.Add(_bookedHeading);
        col.Controls.Add(_flightList);
        col.Controls.Add(_readyHeading);
        col.Controls.Add(_readyList);
        col.Controls.Add(_briefingHeading);
        col.Controls.Add(_briefingList);
        var buttons = Row();
        Button B(string t, Func<Task> a) { var b = new Button { Text = t, AutoSize = true }; b.Click += async (_, _) => await a(); return b; }
        buttons.Controls.Add(_detailsButton);
        _detailsButton.Click += (_, _) => ShowDetails();
        buttons.Controls.Add(_shareButton = B("Share flight", ShareFlightAsync));
        _shareButton.Visible = false;
        buttons.Controls.Add(_resumeSimButton = B("Resume simulator", () => { if (!_svc.ResumeSimulator()) SayResult("The simulator could not be resumed. Use the simulator's own pause key."); return Task.CompletedTask; }));
        _resumeSimButton.Visible = false;
        _resumeSimButton.AccessibleDescription = "FSA Companion paused the simulator because the aircraft upset. This starts it again.";
        _shareButton.AccessibleDescription = "Gives you a link to a web page that shows this flight live, in text and on a map, to whoever you send it to. It shows only this flight, until it ends.";
        buttons.Controls.Add(B("Say flight su&mmary", BriefAsync));
        buttons.Controls.Add(B("&Weather at both airports", WeatherAsync));
        buttons.Controls.Add(B("Briefing r&oom", () => SafelyAsync(() => BriefingRoomAsync(null))));
        buttons.Controls.Add(_simBriefButton = B("Plan in &SimBrief", PlanInSimBriefAsync));
        buttons.Controls.Add(_airframeButton = B("SimBrief airframe", () => SafelyAsync(ChangeSimBriefAirframeAsync)));
        buttons.Controls.Add(_readPlanAgainButton = B("Read SimBrief plan a&gain", ReadPlanAgainAsync));
        buttons.Controls.Add(B("Suggest land&ing runway", SuggestRunwayAsync));
        buttons.Controls.Add(_loadPackagesButton = B("Load &packages for this flight", async () =>
        {
            if (_svc.Booked == null) await RefreshFlightAsync();
            if (_svc.Booked is not { } b) { SayResult("You have no FS Airlines flight booked."); return; }
            await LoadPackagesAsync(b.Arr, b.AircraftId);
        }));
        buttons.Controls.Add(_unloadPackagesButton = B("&Unload my packages", async () =>
        {
            if (_svc.Booked == null) await RefreshFlightAsync();
            if (_svc.Booked is not { } b) { SayResult("You have no FS Airlines flight booked."); return; }
            await OfferUnloadAsync(b, beforeCancel: false);
        }));
        buttons.Controls.Add(_startClientButton);
        _startClientButton.Click += (_, _) => StartClient();
        buttons.Controls.Add(B("&Refresh", RefreshFlightAsync));
        buttons.Controls.Add(B("&Cancel booking", CancelAsync));
        col.Controls.Add(buttons);
    }

    // the buttons that belong before Fly!: hidden while the flight is under way (ApplyStage), so the row holds only
    // what is any use in the air
    private Button? _airframeButton, _simBriefButton, _loadPackagesButton, _unloadPackagesButton;

    /// <summary>Shown while the client is closed (an aborted flight needs it back to be continued or deleted).</summary>
    private readonly Button _startClientButton = new()
    {
        Text = "Start the FS Airlines c&lient", AutoSize = true,
        AccessibleDescription = "Starts the FS Airlines client. After an aborted flight it offers Continue Flight or Delete Flight.",
    };

    /// <summary>Starts the FS Airlines client (the pilot asked: the Flight tab's button or the File menu).</summary>
    private void StartClient()
    {
        if (_svc.ClientRunning) { SayResult("The FS Airlines client is already running."); return; }
        var s = SettingsManager.Current;
        var (started, note) = FsaClientLauncher.Start(s.FsAirlinesClientAutoLogin, s.FsAirlinesClientReadOnlyFuel, s.FsAirlinesClientAutosaveOff);
        if (started) SayResult("Starting the FS Airlines client." + (note != null ? " " + note : ""));
        else SayResult(note ?? "The FS Airlines client is already running.");
    }

    /// <summary>Continue Flight or Delete Flight was pressed: the booking changes on FS Airlines, so it is read
    /// again (never a kept answer) a few seconds later, once the client has told the server.</summary>
    private void RereadBookingSoon()
    {
        _ = Task.Delay(8000).ContinueWith(_ => OnUi(async () =>
        {
            _svc.Api.Gate.Forget(FsaApiClient.BookingState);
            await RefreshFlightAsync();
        }), TaskScheduler.Default);
    }

    /// <summary>Reads the booked flight and moves the Flight tab to its stage. One at a time.</summary>
    private string? _onBoardLine;
    private int _onBoardFor;
    private double _onBoardKg = -1;


    /// <summary>The booked flight read now, or the read already under way waited for (up to 15 s): a hotkey pressed
    /// while the first read runs used to be answered "Loading...".</summary>
    private async Task ReadFlightNowAsync()
    {
        if (!_refreshingFlight) { await RefreshFlightAsync(); return; }
        var until = DateTime.UtcNow.AddSeconds(15);
        while (_refreshingFlight && DateTime.UtcNow < until && !IsDisposed) await Task.Delay(200);
    }

    /// <summary>What to say when there is no booked flight to read from: the Flight tab's status, never its placeholder.</summary>
    private string NoBookingWords() =>
        _refreshingFlight || _flightStatus.Text is "" or "Loading..." ? "Your booked flight is still being read from FS Airlines." : _flightStatus.Text;

    private async Task RefreshFlightAsync()
    {
        if (_refreshingFlight) return;
        _refreshingFlight = true;
        try { await RefreshFlightCoreAsync(); }
        finally { _refreshingFlight = false; _lastFlightRefresh = DateTime.UtcNow; }
    }

    private async Task RefreshFlightCoreAsync()
    {
        if (_flightStatus.Text.Length == 0) _flightStatus.Text = "Loading...";
        var r = await _svc.LoadBookedFlightAsync();
        if (IsDisposed) return;
        if (!r.Ok || r.Data is not { } b)
        {
            // not read at all (rate limit, offline) while a booking is known: it stands. Treating "could not be read"
            // as "no flight" opened the booking pages over a real booking and collapsed the In flight view
            if (r.Status != "NOT FOUND" && _hasFlight && _svc.Booked != null)
            {
                _flightStatus.Text = r.Explain() + ". Showing your flight as it was last read.";
                return;
            }
            // "NOT FOUND" is a real answer (no flight); anything else (no sign-in, offline) leaves the stage unknown
            _flightKnown = r.Status == "NOT FOUND";
            _hasFlight = false;
            _flightStatus.Text = _flightKnown ? NoFlightStatus() : r.Explain() + ".";
            _flightList.SetLines(Array.Empty<string>());
            _readyList.SetLines(Array.Empty<string>());
            _briefingList.SetLines(Array.Empty<string>());
            _briefing = null;
            ApplyStage();
            if (_flightKnown && !_quietBookSwitch) await LoadBookKindIfNeededAsync();
            return;
        }
        _flightKnown = true;
        _hasFlight = true;
        if (_svc.HasLogin) await _svc.TypesAsync();
        var db = _svc.Airports;
        var lines = new List<string>
        {
            // never the website's state word: it is read once, at Fly! ("Boarding"), and would stay for the whole
            // flight; the live phase is in the In flight view
            b.Title + (_svc.AbortedPending && !IsFlying() ? ", aborted" : b.InProgressState != null || IsFlying() ? ", under way" : ""),
            $"From {FsAirlinesService.AirportName(db, b.Dep)}",
            $"To {FsAirlinesService.AirportName(db, b.Arr)}",
        };
        if (b.Route is { } rt)
        {
            lines.Add(char.ToUpperInvariant(FlightTime(rt)[0]) + FlightTime(rt)[1..]);
            if (rt.SimRate > 0) lines.Add(FormattableString.Invariant($"Maximum sim rate {rt.SimRate:0.##} times"));
        }
        if (b.Aircraft is { } ac)
            lines.Add(FormattableString.Invariant($"Aircraft {_svc.TypeName(ac)}, {ac.Registration}{(ac.Name.Length > 0 ? $" \"{ac.Name}\"" : "")}, condition {ac.Condition:0} percent, at {ac.Location}"));
        else lines.Add($"Aircraft number {b.AircraftId}");
        lines.Add($"Passengers {b.Passengers}" + (b.PaxBusiness + b.PaxFirst > 0
            ? $" (economy {b.PaxEconomy}, business {b.PaxBusiness}, first {b.PaxFirst})" : ""));
        // the booking's cargo already counts the packages loaded on the aircraft (listed next): not to be loaded twice
        lines.Add(FormattableString.Invariant($"Cargo {FsaWeight.Text(b.CargoKg)}, packages included"));
        if (b.AircraftId > 0)
        {
            // nothing is loaded or delivered in the air: during a flight the line read before it stands
            if (_svc.Guard.FlightActive && _onBoardFor == b.AircraftId && _onBoardLine != null) lines.Add(_onBoardLine);
            else
            {
                // F5: the booking page just read says the packages weigh what they did, so the kept list stands (no call)
                bool unchanged = FsaCallGate.IsFresh && _onBoardFor == b.AircraftId && _onBoardKg >= 0
                                 && FsaReadyCheck.BriefingKg(_svc.RecentBriefing, "Packages") is double pageKg && Math.Abs(pageKg - _onBoardKg) < 2;
                FsaResult<List<FsaLoadedPackage>> onBoard;
                using (unchanged ? FsaCallGate.Kept() : null) onBoard = await _svc.Api.GetAircraftPackagesAsync(b.AircraftId);
                if (onBoard.Ok && onBoard.Data != null)
                {
                    var forHere = onBoard.Data.Where(p => p.Arrival == b.Arr).ToList();
                    _onBoardLine = onBoard.Data.Count == 0 ? "Packages on board: none"
                        : FormattableString.Invariant($"Packages on board: {onBoard.Data.Count} ({FsaWeight.Text(onBoard.Data.Sum(p => p.SizeKg))}), {forHere.Count} for {b.Arr} paying {forHere.Sum(p => p.Payment):N0} v$");
                    _onBoardFor = b.AircraftId;
                    _onBoardKg = onBoard.Data.Sum(p => p.SizeKg);
                    lines.Add(_onBoardLine);
                }
            }
        }
        if (_svc.Pilot is { } p) lines.Add($"You are at {p.Location}" + (p.Location != b.Dep ? $"; the flight departs {b.Dep}" : ""));
        // the departure stand goes in with the booking's own details, there before the pilot loads in; VATSIM can
        // take a moment, so the line is filled in when it answers (rechecked at most once a minute, and at every start)
        int standAt = -1;
        if (Settings.SuggestStands && b.InProgressState == null && !IsFlying())
        {
            standAt = Math.Min(3, lines.Count);
            // no "checking" placeholder: the line goes in when VATSIM answers
            if (_svc.Stands.DepartureLineFor(b) is { } known) lines.Insert(standAt, known);
        }
        // the weather lines asked for earlier stay (a refresh used to drop them from under the cursor)
        lines.AddRange(_flightList.Items.Cast<object>().Select(o => o.ToString() ?? "")
            .Where(l => l.StartsWith($"METAR {b.Dep}:", StringComparison.Ordinal) || l.StartsWith($"METAR {b.Arr}:", StringComparison.Ordinal)));
        _flightList.SetLines(lines);
        if (standAt >= 0) _ = FillDepartureStandAsync(b, standAt);
        _ = LoadBriefingAsync($"{b.Title}|{b.Dep}|{b.Arr}");
        _flightStatus.Text = BookedStatus(b);
        ApplyStage();
    }

    private async Task FillDepartureStandAsync(FsaBookedFlight b, int at)
    {
        string? line = await _svc.Stands.DepartureLineAsync(b);
        if (IsDisposed || _svc.Booked != b) return;
        // the list may have been rewritten meanwhile: only replace the stand line still standing where it was put
        var now = _flightList.Items.Cast<object>().Select(o => o.ToString() ?? "").ToList();
        bool there = at < now.Count && now[at].StartsWith("Departure stand:", StringComparison.Ordinal);
        if (there) { if (line == null) now.RemoveAt(at); else if (now[at] == line) return; else now[at] = line; }
        else if (line != null && at <= now.Count && !now.Any(l => l.StartsWith("Departure stand:", StringComparison.Ordinal))) now.Insert(at, line);
        else return;
        _flightList.SetLines(now);
    }

    private string? _briefingFor;

    private async Task LoadBriefingAsync(string flightKey)
    {
        // the same flight's briefing stays on screen while it is read again: replacing it with "Loading..." on
        // every refresh threw the pilot off the line they were reading
        if (_briefingFor != flightKey || _briefingList.Items.Count == 0) _briefingList.SetLines(new[] { "Loading the briefing..." });
        _briefingFor = flightKey;
        var (briefing, error) = await _svc.GetBriefingAsync();
        if (IsDisposed) return;
        _briefing = briefing;
        if (briefing == null)
        {
            _briefingList.SetLines(new[] { (error ?? "No briefing") + "." });
            _briefingList.AccessibleName = "Briefing";
            await LoadReadyListAsync();
            return;
        }
        var plan = await BookedPlanAsync();
        if (IsDisposed || _briefing != briefing) return;
        ShowBriefingLines(briefing, plan);
        await LoadReadyListAsync();
    }

    private void ShowBriefingLines(FsaBriefing briefing, SimBriefPlan? plan)
    {
        var b = _svc.Booked;
        _briefingList.SetLines(b == null
            ? FsaPlanMatch.BriefingLines(briefing, null, "", "")
            : FsaPlanMatch.BriefingLines(briefing, plan, b.Dep, b.Arr));
        _briefingList.AccessibleName = $"Briefing, {briefing.Sections.Count} sections";
    }

    /// <summary>Back in the window after planning in SimBrief (the flight itself not due a re-read yet): the
    /// SimBrief route in the briefing and the ready list's plan check are read again.</summary>
    private async Task RefreshSimBriefViewsAsync()
    {
        if (_briefing is not { } br || _svc.Booked is not { } b || Settings.SimBriefUsername.Trim().Length == 0) return;
        if ((DateTime.UtcNow - _readyPlanAt).TotalSeconds <= PlanMaxAgeSeconds) return;
        var plan = await BookedPlanAsync();
        if (IsDisposed || _briefing != br || _svc.Booked != b) return;
        ShowBriefingLines(br, plan);
        await LoadReadyListAsync();
    }

    private async Task BriefAsync()
    {
        if (_svc.Booked == null) await ReadFlightNowAsync();
        if (_svc.Booked is not { } b) { SayResult(NoBookingWords()); return; }
        var db = _svc.Airports;
        string text = $"{(b.IsCharter ? "Charter flight" : b.Number)}, {FsAirlinesService.AirportName(db, b.Dep)} to {FsAirlinesService.AirportName(db, b.Arr)}."
                      + (b.InProgressState != null || IsFlying() ? FsaInFlight.BriefProgress(_svc.InFlight(b, null).Phase) : "");
        if (b.Route is { } rt) text += $" {char.ToUpperInvariant(FlightTime(rt)[0])}{FlightTime(rt)[1..]}.";
        if (b.Aircraft is { } ac) text += $" {_svc.TypeName(ac)} {ac.Registration}.";
        text += FormattableString.Invariant($" {b.Passengers} passengers, {FsaWeight.Text(b.CargoKg)} of cargo, packages included.");
        if (!IsFlying() && b.InProgressState == null && _svc.Stands.DepartureLineFor(b) is { } dep) text += " " + dep;
        else if (IsFlying() && _svc.Stands.ArrivalLine is { } arr) text += " " + arr;
        SayResult(text);
    }

    private async Task WeatherAsync()
    {
        if (_svc.Booked == null) await ReadFlightNowAsync();
        if (_svc.Booked is not { } b) { SayResult(NoBookingWords()); return; }
        var depTask = _svc.MetarAsync(b.Dep);
        var arrTask = _svc.MetarAsync(b.Arr);
        string? dep = await depTask, arr = await arrTask;
        var lines = _flightList.Items.Cast<object>().Select(o => o.ToString() ?? "").Where(l => !l.StartsWith("METAR ")).ToList();
        lines.Add($"METAR {b.Dep}: {dep ?? "not available"}");
        lines.Add($"METAR {b.Arr}: {arr ?? "not available"}");
        _flightList.SetLines(lines);
        if (!_flightList.Visible)
        {
            // in the air the booked flight list is folded away: the two reports in a window of their own
            ShowLines($"Weather at {b.Dep} and {b.Arr}", "Weather", lines.Skip(lines.Count - 2).ToList());
            return;
        }
        _flightList.Focus();
        _flightList.SelectedIndex = lines.Count - 2;
    }

    /// <summary>The briefing in a window of its own (the Briefing button, in the air, where the list is folded away).</summary>
    private void ShowDetails()
    {
        var lines = _briefingList.Items.Cast<object>().Select(o => o.ToString() ?? "").ToList();
        if (lines.Count == 0) { SayResult("No briefing yet."); return; }
        ShowLines("FS Airlines briefing", _briefingList.AccessibleName ?? "Briefing", lines);
    }

    /// <summary>The booking's facts for the In flight list, which stands in for the Booked flight list in the air:
    /// the route, the scheduled times, the aircraft and the load.</summary>
    private List<string> BookingFacts(FsaBookedFlight b)
    {
        var db = _svc.Airports;
        var facts = new List<string>
        {
            $"Flight {(b.IsCharter ? "charter" : b.Number)}: {FsAirlinesService.AirportName(db, b.Dep)} to {FsAirlinesService.AirportName(db, b.Arr)}",
        };
        if (b.Route is { } rt)
            facts.Add(char.ToUpperInvariant(FlightTime(rt)[0]) + FlightTime(rt)[1..]);
        if (b.Aircraft is { } ac) facts.Add($"Aircraft {_svc.TypeName(ac)}, {ac.Registration}");
        facts.Add(FormattableString.Invariant($"Passengers {b.Passengers}, cargo {FsaWeight.Text(b.CargoKg)}, packages included"));
        if (_onBoardFor == b.AircraftId && _onBoardLine != null) facts.Add(_onBoardLine);
        if (RouteRecordLine(b) is { } record) facts.Add(record);
        return facts;
    }

    private string? _recordFor, _recordLine;

    /// <summary>Race the clock before departure: the route's record from the airline log already kept (read once per
    /// booked route, never asked for).</summary>
    private string? RouteRecordLine(FsaBookedFlight b)
    {
        string key = b.Dep + ">" + b.Arr;
        if (_recordFor == key) return _recordLine;
        _recordFor = key;
        try
        {
            var log = _airlineFlights ?? _svc.Api.ParseKeptAirlineLog();
            _recordLine = log == null ? null : FlightRace.RecordLine(b.Dep, b.Arr, log);
        }
        catch (Exception ex) { Log.Info("race", ex.Message); _recordLine = null; }
        return _recordLine;
    }

    private void ShowLines(string title, string listName, IReadOnlyList<string> lines)
    {
        using var dlg = new FsaNoticeDialog(title, listName, lines);
        dlg.ShowDialog(this);
    }

    /// <summary>
    /// The booking step "SimBrief airframe": every airframe SimBrief lists for the booked type, starting on the one
    /// last used for this aircraft, else for the type, else a guess from the FS Airlines aircraft
    /// (<see cref="SimBriefAirframeGuess"/>). The choice names the airframe in the SimBrief link and gives the
    /// maximum zero fuel weight the load is kept under. Only for pilots with a SimBrief username; skipped when
    /// SimBrief lists nothing to choose between. Cancel keeps what was kept before. Returns the weights now kept.
    /// <paramref name="freight"/>: no passengers on this booking, so freighter airframes are listed too;
    /// <paramref name="freighter"/>: the aircraft itself has no seats, so the choice starts on one.
    /// </summary>
    private async Task<FsaAirframeWeights?> ChooseSimBriefAirframeAsync(int aircraftId, int typeId, string icao, string typeName, bool freight, bool ask = false, bool freighter = false)
    {
        var mine = SimBriefMyAirframes.Kept;
        _airframeKeptNote = "";
        try
        {
            if (string.IsNullOrWhiteSpace(Settings.SimBriefUsername) || icao.Length == 0) return mine.WeightsFor(icao, freight);
            var choices = (await SimBriefAirframes.ChoicesAsync(icao, fresh: ask)).Where(c => freight || c.Seats != 0).ToList();
            if (IsDisposed || choices.Count < 2) return mine.WeightsFor(icao, freight);
            mine.ByAircraft.TryGetValue(aircraftId.ToString(System.Globalization.CultureInfo.InvariantCulture), out var last);
            string? kept = SimBriefMyAirframes.Pick(icao, mine, Array.Empty<SimBriefAirframeRef>(), freight);
            // an airframe of the pilot's own (from a plan read) is not in SimBrief's public list: offered first
            if (kept != null && choices.All(c => c.Id != kept))
                choices.Insert(0, new SimBriefAirframeChoice(kept, icao.ToUpperInvariant(), "Your own airframe, from your last plan with this type", -1, mine.WeightsFor(icao, freight)));
            if (freighter) { last = SimBriefAirframeGuess.KeptForFreighter(choices, last); kept = SimBriefAirframeGuess.KeptForFreighter(choices, kept); }
            // the airframe this very aircraft was last flown with is used without asking (2026-12-08): the booking
            // says which, and it is changed from the charter's summary or with SimBrief airframe on the Flight tab
            if (!ask && last != null && choices.FirstOrDefault(c => c.Id == last) is { } same)
            {
                SimBriefMyAirframes.Choose(icao, freight, aircraftId, same, DateTime.UtcNow);
                _airframeKeptNote = $"SimBrief airframe: {same.Label}, as last time with this aircraft.";
                return mine.WeightsFor(icao, freight);
            }
            int start = SimBriefAirframeGuess.Index(choices, last, kept, typeName, await _svc.TypeMzfwAsync(typeId), last == null && kept == null ? await _svc.AircraftSeatsAsync(aircraftId, icao, typeId) : null, freight);
            if (IsDisposed) return mine.WeightsFor(icao, freight);
            string Line(SimBriefAirframeChoice c) =>
                c.Label + (c.Name.Length > 0 && !c.Label.Contains(c.Name, StringComparison.OrdinalIgnoreCase) ? ", " + c.Name : "") +
                (c.Seats > 0 ? $", {c.Seats} seats" : c.Seats == 0 ? ", freighter" : "") +
                (c.Weights is { } w ? FormattableString.Invariant($", maximum zero fuel weight {FsaWeight.Text(w.MzfwKg)}, empty {FsaWeight.Text(w.OewKg)}") : "") +
                (c.IsDefault ? ". SimBrief does not keep the booked load with its default: choose your add-on's airframe if it is listed" : "");
            using var pick = new FsaPickDialog(Step($"SimBrief airframe for the {typeName}"), "SimBrief airframe", choices.Select(Line).ToList(), "&Use this airframe", Math.Max(0, start),
                note: "The airframe you fly this aircraft with. Its maximum zero fuel weight is the limit for the load, and Plan in SimBrief uses it.");
            if (pick.ShowDialog(this) != DialogResult.OK || pick.ChosenIndex < 0) return mine.WeightsFor(icao, freight);
            var chosen = choices[pick.ChosenIndex];
            SimBriefMyAirframes.Choose(icao, freight, aircraftId, chosen, DateTime.UtcNow);
            Log.Info("simbrief", $"airframe for {icao} (aircraft {aircraftId}): {chosen.Id}, {chosen.Label}, MZFW {chosen.Weights?.MzfwKg}");
        }
        catch (Exception ex) { Log.Warn("simbrief", $"airframe choice: {ex.Message}"); }   // never in the way of the booking
        return mine.WeightsFor(icao, freight);
    }

    /// <summary>Set by <see cref="ChooseSimBriefAirframeAsync"/> when it used the aircraft's last airframe without
    /// asking: the words that say which. Empty when the pilot was asked, or nothing was chosen.</summary>
    private string _airframeKeptNote = "";

    /// <summary>The Flight tab's SimBrief airframe button: the airframe step again, for the booked flight's aircraft.</summary>
    private async Task ChangeSimBriefAirframeAsync()
    {
        if (_svc.Booked == null) await RefreshFlightAsync();
        if (_svc.Booked?.Aircraft is not { } ac || ac.Icao.Length == 0) { SayResult("Load your booked flight first."); return; }
        if (string.IsNullOrWhiteSpace(Settings.SimBriefUsername)) { SayResult("Enter your SimBrief username in Settings first."); return; }
        var full = (await _svc.FleetListAsync())?.FirstOrDefault(a => a.Registration == ac.Registration);
        bool freight = full != null && await _svc.AircraftSeatsAsync(full.Id, ac.Icao, full.TypeId) == 0;
        string before = SimBriefMyAirframes.Pick(ac.Icao, SimBriefMyAirframes.Kept, Array.Empty<SimBriefAirframeRef>(), freight) ?? "";
        var w = await ChooseSimBriefAirframeAsync(full?.Id ?? 0, full?.TypeId ?? 0, ac.Icao, full != null ? _svc.TypeName(full) : AircraftTypes.Name(ac.Icao), freight, ask: true, freighter: freight);
        string after = SimBriefMyAirframes.Pick(ac.Icao, SimBriefMyAirframes.Kept, Array.Empty<SimBriefAirframeRef>(), freight) ?? "";
        SayResult(after == before ? "The SimBrief airframe is unchanged."
            : "SimBrief airframe changed" + (w != null ? FormattableString.Invariant($": maximum zero fuel weight {FsaWeight.Text(w.MzfwKg)}") : "") + ". Plan in SimBrief uses it; a plan already made is not changed.");
    }

    /// <summary>
    /// The briefing room for the booked flight (the Briefing room button, and the way into SimBrief while the
    /// setting is on): closes into Plan in SimBrief with what the pilot chose. In the air it is only read.
    /// </summary>
    private async Task BriefingRoomAsync(string? stepTitle)
    {
        if (_svc.Booked == null) await RefreshFlightAsync();
        if (_svc.Booked is not { } b) { SayResult("Load your booked flight first."); return; }
        bool planning = !(IsFlying() && _svc.ClientRunning) && b.InProgressState == null;
        string title = $"Briefing room: {(b.IsCharter ? "charter" : b.Number)}, {b.Dep} to {b.Arr}";
        // asked once; after that the window's own box, as it was last left, says whether this is a VATSIM flight
        var s = SettingsManager.Current;
        if (s.BriefingOnVatsim == null)
        {
            s.BriefingOnVatsim = MessageBox.Show(this, "Are you flying this on VATSIM? The briefing room then checks VATSIM's events, traffic and controllers. You can change the answer in the briefing room at any time.",
                "Briefing room", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
            SettingsManager.Save();
        }
        // the pilot's own SimBrief plan for this flight puts its departure in Leaving, chosen first, so a flight
        // planned for this evening is briefed for this evening (Andreas, 2026-12-19)
        DateTime? planOut = null;
        if (planning && await BookedPlanAsync() is { Times: { } times } plan
            && string.Equals(plan.Origin, b.Dep, StringComparison.OrdinalIgnoreCase) && string.Equals(plan.Destination, b.Arr, StringComparison.OrdinalIgnoreCase))
            planOut = times.OutUtc;
        if (IsDisposed || _svc.Booked != b) return;
        using var room = new FsaBriefingRoomDialog(stepTitle != null ? Step("Briefing room", stepTitle) : title,
            (departureUtc, fresh, onVatsim) => _svc.Briefings.BriefingRoomAsync(b, departureUtc, fresh, onVatsim), SayResult, s.BriefingOnVatsim == true, planning, planOut);
        var result = room.ShowDialog(this);
        if (room.OnVatsim != s.BriefingOnVatsim) { s.BriefingOnVatsim = room.OnVatsim; SettingsManager.Save(); }
        if (result != DialogResult.OK || !planning || _svc.Booked != b) return;
        _svc.Briefings.KeepBriefingChoice(b, room.Choice);
        await PlanInSimBriefCoreAsync(room.Choice, room.DepartureUtc);
    }

    /// <summary>After a booking: the briefing room (which ends in SimBrief), or with that setting off the plain
    /// question whether to plan now.</summary>
    private async Task OfferPlanAsync(string bookedWords, string title)
    {
        if (Settings.BriefingRoom) { await BriefingRoomAsync(title); return; }
        if (MessageBox.Show(this, $"{bookedWords} Plan it in SimBrief now?", Step("Plan in SimBrief", title),
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            await PlanInSimBriefCoreAsync(null, null);
    }

    private Task PlanInSimBriefAsync() => Settings.BriefingRoom ? BriefingRoomAsync(null) : PlanInSimBriefCoreAsync(null, null);

    /// <param name="choice">What the pilot chose in the briefing room (null: no suggestions taken).</param>
    /// <param name="leavingUtc">The departure the briefing was worked out for (null: not through the briefing room).</param>
    private async Task PlanInSimBriefCoreAsync(BriefingChoice? choice, DateTime? leavingUtc)
    {
        if (_svc.Booked == null) await RefreshFlightAsync();
        if (_svc.Booked is not { } b) { SayResult("Load your booked flight first."); return; }
        string url;
        // FS Airlines' own SimBrief link (in the briefing) already carries passengers, cargo (packages included) and times
        if (_briefing?.SimBriefUrl is { } link) url = link;
        else
        {
            string airline = b.IsCharter ? "BVI" : new string(b.Number.TakeWhile(char.IsLetter).ToArray());
            string num = b.IsCharter ? "" : b.Number[airline.Length..];
            var q = new List<string> { "orig=" + b.Dep, "dest=" + b.Arr };
            if (b.Aircraft is { } ac && ac.Icao.Length > 0) q.Add("type=" + Uri.EscapeDataString(ac.Icao));
            if (airline.Length > 0) q.Add("airline=" + Uri.EscapeDataString(airline));
            if (num.Length > 0) q.Add("fltnum=" + Uri.EscapeDataString(num));
            if (b.Aircraft is { } a2 && a2.Registration.Length > 0) q.Add("reg=" + Uri.EscapeDataString(a2.Registration));
            url = "https://www.simbrief.com/system/dispatch.php?" + string.Join("&", q);
        }
        // the pilot's own plan for these airports gives the route and time FS Airlines' link lacks (fetched fresh:
        // a plan made since the page was read counts); no username or no plan just opens the link as it is
        // (the booked flight's own plan when the latest is for another flight: SimBriefKeptPlan)
        SimBriefPlan? latest = null;
        if (!string.IsNullOrWhiteSpace(Settings.SimBriefUsername))
        {
            latest = (await SimBriefKeptPlan.Shared.ReadAsync(Settings.SimBriefUsername, b)).Plan;
            url = FsaPlanMatch.WithPlanRouteAndTime(url, latest, b.Dep, b.Arr, out bool used, DateTime.UtcNow);
            if (used) Log.Info("fsairlines", "Plan in SimBrief: route and departure time taken from the latest SimBrief plan (a plan for another date: 30 minutes from now)");
        }
        // never a departure already past or minutes away: the pilot gets half an hour to set up
        url = FsaPlanMatch.WithSetupTime(url, DateTime.UtcNow);
        // our own link (no briefing link) gets the booking's load; FS Airlines' link already has it and is left alone
        url = FsaPlanMatch.WithLoad(url, b.Passengers, b.CargoKg);
        // freight the pilot's airframe cannot carry is left off the plan, so SimBrief's weights and fuel are for the
        // aircraft as it can be loaded (FS Airlines books to its own generic figures for the type)
        string? trimmed = FsaPayloadRoom.TrimmedCargoWords(SimBriefMyAirframes.Kept.WeightsFor(b.Aircraft?.Icao ?? "", b.Passengers == 0),
            b.Passengers, FsaPlanMatch.LinkCargoKg(url) ?? b.CargoKg, out double sendKg);
        if (trimmed != null) url = FsaPlanMatch.WithCargo(url, sendKg);
        // the pilot's own airframe and units, or SimBrief drops the load (and switches a pounds pilot to kilograms)
        string bookedIcao = b.Aircraft?.Icao ?? "";
        string? airframe = await SimBriefMyAirframes.ForAsync(bookedIcao, latest, freight: b.Passengers == 0);
        url = FsaPlanMatch.WithPilotSetup(url, airframe, FsaPlanMatch.LinkPounds(FsaWeight.Preference, latest?.PlansInPounds ?? SimBriefMyAirframes.Kept.PlansInPounds, FsaWeight.Pounds));
        Log.Info("fsairlines", "Plan in SimBrief link: " + url);
        // a schedule arrival that cannot be right ("steh=50&stem=20") goes to SimBrief as the estimate instead
        if (b.Route is { TimesEstimated: true } est) url = FsaPlanMatch.WithScheduledArrival(url, est.ArrTime);
        // the briefing room's answer goes on last: the departure the briefing was worked out for (so the plan's
        // weather and the briefing's are for the same hours), and what the pilot chose of fuel, taxi and alternate
        if (choice != null || leavingUtc != null)
        {
            url = FsaPlanMatch.WithBriefing(url, choice?.ExtraFuelMinutes ?? 0, choice?.ExtraTaxiMinutes ?? 0, choice?.Alternate,
                choice?.DepartureUtc ?? leavingUtc, choice?.Remark);
            url = FsaPlanMatch.WithRunways(url, choice?.DepartureRunway, choice?.ArrivalRunway);
            Log.Info("fsairlines", "Plan in SimBrief link with the briefing room's choices: " + url);
        }
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        // SimBrief keeps the load only for a saved airframe (2026-12-07): without one, say what to enter, or the
        // plan comes back on Auto with a load the booking does not have, and nothing says so
        if (trimmed != null) SayResult("SimBrief opened. " + char.ToUpperInvariant(trimmed[0]) + trimmed[1..]);
        else if ((airframe == null || SimBriefMyAirframes.PrefixOf(airframe).Length == 0) && (b.Passengers > 0 || b.CargoKg > 0))
            SayResult(FormattableString.Invariant($"SimBrief opened. No saved airframe of yours for the {bookedIcao} is known, so SimBrief may leave the load on Auto: choose your airframe, then set {b.Passengers} passengers and {FsaWeight.Text(b.CargoKg)} of freight, packages included."));
    }

    /// <summary>
    /// "flight time 3 hours 45 minutes", or "flight time about 3 hours 45 minutes" when the schedule's times could not be right and the
    /// length comes from the distance. Never the clock times: pilots fly a booking whenever they like, and the
    /// schedule's "09:30 to 10:20" only confused (2026-12-01).
    /// </summary>
    internal static string FlightTime(FsaRoute r) =>
        r.DurationMinutes <= 0 ? "flight time unknown" : $"flight time {(r.TimesEstimated ? "about " : "")}{Duration(r.DurationMinutes)}";

    private Task CancelAsync() => OnceAsync("cancel", false, async () => { await CancelCoreAsync(); return true; });

    private async Task CancelCoreAsync()
    {
        if (_svc.Booked is not { } b) { SayResult("You have no FS Airlines flight booked."); return; }
        if (MessageBox.Show(this, $"Cancel {(b.IsCharter ? "the charter" : b.Number)}, {b.Dep} to {b.Arr}? FS Airlines charges a fine for cancelling.", "FS Airlines",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        var login = await _svc.EnsureLoginAsync();
        if (!login.Ok) { SayResult(login.Explain()); return; }
        // packages this pilot loaded onto the booked aircraft: offer to unload them first (they stay on it otherwise)
        var (go, found) = await OfferUnloadCoreAsync(b, UnloadMoment.BeforeCancel);
        if (!go) return;
        var r = await _svc.PilotCallAsync(p => _svc.Api.CancelFlightAsync(p));
        if (r.Ok) SimBriefKeptPlan.Shared.Drop();
        SayResult(r.Ok ? FormattableString.Invariant($"Booking cancelled.{(r.Data > 0 ? FormattableString.Invariant($" Fine {r.Data:N0} v$.") : "")}") : r.Explain());
        // The Packages page lists only aircraft parked at the pilot's airport, so a flight under way (or aborted and
        // not yet back in the hangar) hid its packages from the offer above, and they stayed on board (2026-12-02,
        // an A330 cancelled after an engine failure: unloaded on the website afterwards). Cancelled, the aircraft is
        // back in the hangar: looked for again, silently when there are none.
        if (r.Ok && !found) await OfferUnloadCoreAsync(b, UnloadMoment.AfterCancel);
        await RefreshFlightAsync();
    }

    // =====================================================================
    // Book tab
    // =====================================================================

    // From and To take a typed ICAO code as well as a choice from the list (the airports the schedule serves): a
    // charter can go anywhere. Typed text is applied on Enter or when the box is left, never on each key.
    private readonly ComboBox _from = new() { DropDownStyle = ComboBoxStyle.DropDown, Width = 220, MaxLength = 30, AccessibleName = "From: choose, or type an ICAO code" };
    private readonly ComboBox _to = new() { DropDownStyle = ComboBoxStyle.DropDown, Width = 220, MaxLength = 30, AccessibleName = "To: choose, or type an ICAO code" };
    private readonly Button _bookSelected = new() { Text = "&Book selected flight", AutoSize = true };
    private readonly Button _estimateEarnings = new() { Text = "&Estimate earnings", AutoSize = true };
    private string _appliedFrom = "", _appliedTo = "", _bookNote = "", _fromFilledFor = "";
    private readonly ComboBox _country = Combo("Destination country", 200);
    private readonly ComboBox _length = Combo("Flight length");
    private readonly ComboBox _day = Combo("Days");
    private readonly CheckBox _bookableOnly = new() { Text = "Only flights I can book now", AutoSize = true, Checked = true, FlatStyle = FlatStyle.System };
    private readonly TextBox _bookStatus = StatusBox("Scheduled flight status");
    private readonly DisplayListBox _routeList = List("Routes", 260);
    private List<FsaRoute>? _routes;
    private List<FsaRoute>? _bookable;
    private List<FsaRoute> _shownRoutes = new();
    private bool _fillingBook;
    // Show real-world routes (2026-12-08): the list shows the real-world file's routes the filters leave, scheduled or not
    private readonly CheckBox _showRealWorld = new() { Text = "Show real-&world routes", AutoSize = true, FlatStyle = FlatStyle.System };
    private Dictionary<string, FsaRealWorldRoute>? _findReal;
    private List<FsaAircraft>? _findRealFleet;
    private IReadOnlyDictionary<string, (double lat, double lon)>? _findPositions;
    private IReadOnlyDictionary<string, FsaRunwayInfo>? _findRunways;
    private bool _findRealLoading, _findRealTried;

    /// <summary>When the real-world list's aircraft were read: older than 10 minutes, they are read again when the
    /// list is next shown (other pilots move aircraft too; BIKF 2026-12-10 kept a copy from mid-flight).</summary>
    private DateTime _findRealAt = DateTime.MinValue;

    private bool FindRealStale => !_findRealTried || (DateTime.UtcNow - _findRealAt).TotalMinutes >= 10;
    private List<FindRealWorldEntry> _shownReal = new();
    private bool RealWorldShown => _showRealWorld.Checked;
    // what is leaving the From airport now (adsb.lol + adsbdb), or arriving at To when From is empty (keyed "ARR:" + To),
    // kept a minute per airport; null list = could not be read
    private readonly ComboBox _realWorldWhich = Combo("Which real-world routes", 200);
    private readonly Dictionary<string, (DateTime at, List<LiveDeparture>? list)> _findLive = new(StringComparer.OrdinalIgnoreCase);
    private Task? _findLiveTask;
    private string? _findLiveFor;
    /// <summary>The pilot has moved onto a line of the Flights list since it was last filled: Book a charter then
    /// takes that line's airports (and aircraft), not a line that was only selected by default.</summary>
    private bool _routeListChosen;
    private bool LeavingNowOnly => RealWorldShown && _realWorldWhich.SelectedIndex == 1;

    // charter (the website's wizard)
    private readonly ComboBox _charterAircraft = Combo("Charter aircraft", 460);
    private readonly TextBox _charterDest = new() { Width = 90, CharacterCasing = CharacterCasing.Upper, MaxLength = 7, AccessibleName = "Charter destination ICAO" };
    private readonly TextBox _charterDestName = new() { Width = 360, ReadOnly = true, AccessibleName = "Destination airport", BorderStyle = BorderStyle.FixedSingle };
    private readonly CheckBox _limitPax = new() { Text = "Limit passengers to", AutoSize = true, FlatStyle = FlatStyle.System };
    private readonly NumericUpDown _limitPaxValue = new() { Minimum = 0, Maximum = 1000, Width = 80, Enabled = false, AccessibleName = "Passenger limit" };
    private readonly CheckBox _limitCargo = new() { Text = "Limit cargo to (kg), including packages loaded when booking", AutoSize = true, FlatStyle = FlatStyle.System };
    private readonly NumericUpDown _limitCargoValue = new() { Minimum = 0, Maximum = 200000, Increment = 500, Width = 100, Enabled = false, AccessibleName = "Cargo limit in kilograms" };
    private List<FsaCharterAircraft> _charterList = new();
    private List<string> _charterTypes = new();
    private int? _charterPreselect;

    // Scheduled flights and charters are two different bookings, so the tab shows one at a time: the Flight type
    // box comes first, and only the chosen half is visible (hidden controls leave the tab order). Each half has
    // its own status box, and charter aircraft load only once Charter is chosen.
    private readonly ComboBox _bookKind = Combo("How do you want to book", 200);
    private readonly TextBox _charterStatus = StatusBox("Charter status");
    private readonly FlowLayoutPanel _scheduledPanel = Section();
    private readonly FlowLayoutPanel _charterPanel = Section();
    private const int ScheduledKind = 0;
    private bool _quietBookSwitch;

    private static FlowLayoutPanel Section() => new()
    {
        AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0),
    };

    private void ApplyBookKind()
    {
        _scheduledPanel.Visible = _bookKind.SelectedIndex == ScheduledKind;
        _charterPanel.Visible = false;   // no Charter page: its controls only hold the charter being built (see CharterAircraftAndBookAsync)
        _flyNextPanel.Visible = FlyNextShown;
        _challengePanel.Visible = ChallengesShown;
        _rosterBookPanel.Visible = RosterShown;
        _myToursPanel.Visible = MyToursShown;
    }

    private async Task LoadBookKindIfNeededAsync()
    {
        // where the pilot is fills in From: read again once they have moved on (after a flight, or a move)
        if (FlyNextShown) { if (!_flyNextLoaded) await LoadFlyNextAsync(); }
        else if (ChallengesShown) { if (!_challengesLoaded) await SafelyAsync(() => LoadChallengesAsync()); }
        else if (RosterShown) { }
        else if (MyToursShown) LoadMyTours();
        else if (_routes == null) await LoadRoutesAsync();
        // where the pilot is fills in From: filled again once they have moved on (after a flight, or a move)
        // (FS Airlines' list of what can be booked now is for the airport the pilot is at, so it is read again)
        else if (!Same(_svc.Pilot?.Location ?? "", _fromFilledFor)) await LoadRoutesAsync();
        _ = SayMissionsOnceAsync();
    }

    /// <summary>Opens the Flight tab's booking on one way of booking without the automatic load, for a caller that
    /// loads (or selects) itself. False (and says why) when a flight is already booked: one booking at a time.</summary>
    private bool ShowBook(int kind)
    {
        if (!BookingOpen()) return false;
        _quietBookSwitch = true;
        try { _bookKind.SelectedIndex = kind; _tabs.SelectedIndex = FlightTab; }
        finally { _quietBookSwitch = false; }
        return true;
    }

    /// <summary>The ways to book, shown while no flight is booked: to an airport, the schedule, a charter and the rest.</summary>
    private void BuildBookPanel(FlowLayoutPanel tabCol)
    {
        var kindRow = Row();
        kindRow.Controls.Add(new Label { Text = "How do you want to book:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) });
        kindRow.Controls.Add(_bookKind);
        // move yourself to any airport (no flight or aircraft needed): the cost is said first, a failure is spoken
        var movePilot = new Button { Text = "Mo&ve me to an airport", AutoSize = true };
        movePilot.Click += async (_, _) => await SafelyAsync(MovePilotAsync);
        kindRow.Controls.Add(movePilot);
        tabCol.Controls.Add(kindRow);
        _bookKind.Items.AddRange(new object[] { "Find a flight", "Flight suggestions", "Challenges", "Roster", "My tours" });
        _bookKind.SelectedIndex = ScheduledKind;
        _bookKind.SelectedIndexChanged += async (_, _) =>
        {
            ApplyBookKind();
            if (!_quietBookSwitch) await LoadBookKindIfNeededAsync();
        };

        // ---- scheduled flights ----
        var col = _scheduledPanel;
        col.Controls.Add(Heading("Status"));
        col.Controls.Add(_bookStatus);
        var f1 = Row();
        f1.Controls.Add(new Label { Text = "From:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }); f1.Controls.Add(_from);
        f1.Controls.Add(new Label { Text = "To:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }); f1.Controls.Add(_to);
        f1.Controls.Add(new Label { Text = "Country:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }); f1.Controls.Add(_country);
        var f2 = Row();
        f2.Controls.Add(new Label { Text = "Length:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }); f2.Controls.Add(_length);
        f2.Controls.Add(new Label { Text = "Days:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }); f2.Controls.Add(_day);
        f2.Controls.Add(_bookableOnly);
        f2.Controls.Add(_showRealWorld);
        f2.Controls.Add(_realWorldWhich);
        col.Controls.Add(f1);
        col.Controls.Add(f2);
        col.Controls.Add(Heading("Flights"));
        col.Controls.Add(_routeList);
        var buttons = Row();
        var book = _bookSelected;
        // on a real-world line not in the schedule this button is "Add to schedule" (Enter there still offers both ways)
        book.Click += async (_, _) => { if (SelectedRealWorld() is { Scheduled: false }) await SafelyAsync(AddSelectedRealWorldAsync); else await BookSelectedAsync(); };
        var move = _moveToDeparture;
        move.Click += async (_, _) => { await TransferAsync(SelectedDeparture()); UpdateMoveButtons(); if (!_moveToDeparture.Visible) _routeList.Focus(); };
        var refresh = new Button { Text = "&Refresh", AutoSize = true };
        refresh.Click += async (_, _) =>
        {
            using var fresh = FsaCallGate.Fresh();
            if (RealWorldShown) { _findRealTried = false; _findLive.Clear(); }
            await LoadRoutesAsync(refresh: true);
            if (RealWorldShown) await LoadFindRealWorldAsync();
        };
        var earnings = _estimateEarnings;
        earnings.Click += async (_, _) => await SafelyAsync(EstimateSelectedRouteAsync);
        _findCharter.Click += async (_, _) => await SafelyAsync(CharterFromPageAsync);
        _flyToAircraft.Click += async (_, _) => await SafelyAsync(AircraftThatCanFlyThereAsync);
        buttons.Controls.Add(book); buttons.Controls.Add(_findCharter); buttons.Controls.Add(_flyToAircraft); buttons.Controls.Add(_addFlightSchedule); buttons.Controls.Add(earnings); buttons.Controls.Add(move); buttons.Controls.Add(refresh);
        AddRosterScheduleButtons(buttons);
        col.Controls.Add(buttons);

        // ---- charter: the website's own wizard, driven from here ----
        // The aircraft list loads when Charter is chosen; this button only re-reads it, keeping the selection.
        col = _charterPanel;
        col.Controls.Add(Heading("Status"));
        col.Controls.Add(_charterStatus);
        var c1 = Row();
        c1.Controls.Add(new Label { Text = "Aircraft:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }); c1.Controls.Add(_charterAircraft);
        var loadAc = new Button { Text = "Refresh charter aircraft &list", AutoSize = true };
        loadAc.Click += async (_, _) => await LoadCharterAircraftAsync(speak: true);
        c1.Controls.Add(loadAc);
        var c2 = Row();
        c2.Controls.Add(new Label { Text = "Destination ICAO:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }); c2.Controls.Add(_charterDest);
        // the airport's name is no longer a box of its own on the page (a read-only stop after every destination):
        // it is still worked out, and the booking question names the airport
        var c3 = Row();
        c3.Controls.Add(_limitPax); c3.Controls.Add(_limitPaxValue); c3.Controls.Add(_limitCargo); c3.Controls.Add(_limitCargoValue);
        var bookCharter = new Button { Text = "Book &charter", AutoSize = true };
        bookCharter.Click += async (_, _) => await BookCharterAsync();
        // no aircraft here to charter (or not the one wanted): move one of the airline's aircraft here
        var moveHere = new Button { Text = "Move an aircraft h&ere", AutoSize = true };
        moveHere.Click += async (_, _) => await SafelyAsync(() => MoveAircraftForCharterAsync());
        var c4 = Row();
        c4.Controls.Add(bookCharter); c4.Controls.Add(moveHere);
        col.Controls.Add(c1); col.Controls.Add(c2); col.Controls.Add(c3); col.Controls.Add(c4);
        _limitPax.CheckedChanged += (_, _) => _limitPaxValue.Enabled = _limitPax.Checked;
        _limitCargo.CheckedChanged += (_, _) => _limitCargoValue.Enabled = _limitCargo.Checked;
        _charterAircraft.SelectedIndexChanged += async (_, _) => await SafelyAsync(ShowCharterCargoSpaceAsync);
        _charterDest.TextChanged += (_, _) =>
        {
            string icao = _charterDest.Text.Trim();
            var apt = icao.Length >= 3 ? _svc.Airports?.GetAirport(icao) : null;
            _charterDestName.Text = icao.Length < 3 ? "" : apt != null ? $"{apt.Name}" : "Not found in your navigation database";
        };
        tabCol.Controls.Add(_scheduledPanel);
        tabCol.Controls.Add(_charterPanel);
        BuildFlyNextPanel();
        tabCol.Controls.Add(_flyNextPanel);
        BuildChallengePanel();
        tabCol.Controls.Add(_challengePanel);
        BuildRosterBookPanel(tabCol);
        BuildMyToursPanel(tabCol);
        WireAddFlightButtons();
        ApplyBookKind();

        _length.Items.AddRange(new object[] { "Any length", "Under 1 hour", "1 to 3 hours", "3 to 6 hours", "Over 6 hours" });
        _length.SelectedIndex = 0;
        _day.Items.AddRange(new object[] { "Any day", "Operating today" });
        _day.SelectedIndex = 0;
        foreach (var c in new[] { _from, _to, _country, _length, _day })
            c.SelectedIndexChanged += (_, _) =>
            {
                if (_fillingBook) return;
                if (c == _from || c == _to) ApplyTypedAirports();   // a choice from the list: its text, applied like typed text
                else ApplyRouteFilter();
            };
        foreach (var c in new[] { _from, _to })
        {
            c.KeyPress += (_, e) => e.KeyChar = char.ToUpperInvariant(e.KeyChar);
            c.Leave += (_, _) => ApplyTypedAirports();
            c.KeyDown += async (_, e) =>
            {
                // Enter on a typed code: the list is filled and what was found is said (the search's result)
                if (e.KeyCode != Keys.Enter || e.Modifiers != Keys.None || c.DroppedDown) return;
                e.Handled = e.SuppressKeyPress = true;
                await SafelyAsync(async () =>
                {
                    ApplyTypedAirports(force: true);
                    // the schedule is kept a week: before saying the airline does not fly this, it is read again (once
                    // a session per pair of airports), so a flight another manager added since is listed, not added twice
                    if (FromIcao() is { } dep && ToIcao() is { } arr && UnknownAirport(dep) == null && UnknownAirport(arr) == null && _routes != null
                        && !_routes.Any(r => Same(r.Dep, dep) && Same(r.Arr, arr)) && _scheduleCheckedFor.Add(dep + ">" + arr))
                    {
                        using var fresh = FsaCallGate.Fresh();
                        await LoadRoutesAsync(refresh: true);
                    }
                    if (RealWorldShown && FromIcao() is { } liveAt && UnknownAirport(liveAt) == null) await EnsureLiveAsync(liveAt, arriving: false);
                    else if (RealWorldShown && FromIcao() == null && ToIcao() is { } arrAt && UnknownAirport(arrAt) == null) await EnsureLiveAsync(arrAt, arriving: true);
                    if (!IsDisposed) SayResult(_bookStatus.Text);
                });
            };
        }
        _bookableOnly.CheckedChanged += async (_, _) => { if (!_quietBookableToggle) await LoadRoutesAsync(); };
        _realWorldWhich.Items.AddRange(new object[] { "All real-world routes", "Leaving or arriving now only", "In the schedule only", "Not in the schedule only" });
        _realWorldWhich.SelectedIndex = 0;
        _realWorldWhich.Visible = false;
        _realWorldWhich.SelectedIndexChanged += (_, _) => { if (RealWorldShown) ApplyRouteFilter(); };
        _showRealWorld.CheckedChanged += async (_, _) => await SafelyAsync(async () =>
        {
            _realWorldWhich.Visible = RealWorldShown;
            if (!RealWorldShown) FillToAndCountry();   // the schedule's destinations and countries again
            if (RealWorldShown && FindRealStale) await LoadFindRealWorldAsync();
            else ApplyRouteFilter();
        });
        _routeList.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; await BookSelectedAsync(); } };
        _routeList.SelectedIndexChanged += (_, _) => { if (_routeList.Focused) _routeListChosen = true; UpdateMoveButtons(); };
    }

    private readonly Button _moveToDeparture = new() { Text = "&Move me to the departure airport", AutoSize = true, Visible = false };
    private readonly Button _moveToAircraft = new() { Text = "&Move me to this aircraft", AutoSize = true, Visible = false };

    /// <summary>The two Move buttons show only when there is somewhere to move to: the selected flight departs, or
    /// the selected aircraft is parked, away from where FS Airlines has the pilot. Where the pilot is not known yet
    /// they show, and the move itself says "You are already at …".</summary>
    private void UpdateMoveButtons()
    {
        string? here = _svc.Pilot?.Location;
        static bool Away(string? there, string? here) =>
            !string.IsNullOrEmpty(there) && (string.IsNullOrEmpty(here) || !string.Equals(there, here, StringComparison.OrdinalIgnoreCase));
        _moveToDeparture.Visible = Away(SelectedDeparture(), here);
        UpdateFindButtons();
        _moveToAircraft.Visible = Away(SelectedAircraft()?.Location, here);
    }

    /// <summary>The page's buttons follow the line chosen. On the real-world list: a scheduled line is booked, a line
    /// not in the schedule is added to it (or chartered); Estimate earnings and Add to roster only for a scheduled
    /// line; Aircraft that can fly there and Add a new flight are hidden, because every line already has an aircraft
    /// there and its own way to add the route. On the schedule list everything is as before.</summary>
    private void UpdateFindButtons()
    {
        if (!RealWorldShown)
        {
            _bookSelected.Text = "&Book selected flight";
            _flyToAircraft.Visible = true;
            UpdateAddFlightButtons();
            _rosterAddSelected.Visible = _roster != null;
            return;
        }
        var sel = SelectedRealWorld();
        bool unscheduled = sel is { Scheduled: false };
        _bookSelected.Text = unscheduled ? "&Add to schedule" : "&Book selected flight";
        _bookSelected.Visible = _shownReal.Count > 0 && (!unscheduled || _svc.CanAddRoutes != false);
        _estimateEarnings.Visible = sel is { Scheduled: true };
        _rosterAddSelected.Visible = _roster != null && sel is { Scheduled: true };
        _flyToAircraft.Visible = false;
        _addFlightSchedule.Visible = false;
    }

    /// <summary>Add to schedule on a real-world line not in the schedule: the Add to schedule window for its two
    /// airports, then the move, the booking (starting on the aircraft the line named) and SimBrief.</summary>
    private async Task AddSelectedRealWorldAsync()
    {
        if (!BookingOpen() || SelectedRealWorld() is not { Scheduled: false } e) return;
        if (_svc.CanAddRoutes == false) { SayResult(FsaRouteInsertParser.NoPermission + ". Book it as a charter instead."); return; }
        using var chain = BeginChain();
        await AddBetweenAsync(e.Dep, e.Arr, FindTitle, null, e.Aircraft);
        if (IsDisposed) return;
        NoteBookedFromPage(e.Dep, e.Arr);
        UpdateAddFlightButtons();
    }

    private FsaRoute? SelectedRoute() => RealWorldShown ? SelectedRealWorld()?.Route
        : _routeList.SelectedIndex >= 0 && _routeList.SelectedIndex < _shownRoutes.Count ? _shownRoutes[_routeList.SelectedIndex] : null;

    /// <summary>The real-world list's selected line, when that list is shown.</summary>
    private FindRealWorldEntry? SelectedRealWorld() =>
        RealWorldShown && _routeList.SelectedIndex >= 0 && _routeList.SelectedIndex < _shownReal.Count ? _shownReal[_routeList.SelectedIndex] : null;

    /// <summary>Where the selected line departs: its scheduled flight's, or an unscheduled real-world route's.</summary>
    private string? SelectedDeparture() => RealWorldShown ? SelectedRealWorld()?.Dep : SelectedRoute()?.Dep;

    /// <summary>The real-world routes file, the airline's aircraft and the airports' positions, for Show real-world
    /// routes; then the list. None of FS Airlines' allowance beyond the fleet list the other pages share.</summary>
    private async Task LoadFindRealWorldAsync()
    {
        if (_findRealLoading) return;
        _findRealLoading = true;
        try
        {
            _bookStatus.Text = "Loading the real-world routes...";
            _findReal = await _svc.RealWorldRoutesAsync();
            _findRealFleet = await _svc.FleetForPlanningAsync();
            var db = _svc.Airports;
            _findPositions ??= db == null ? null : await Task.Run(() => db.AllPositions());
            _findRunways ??= db == null ? null : await Task.Run(() => db.LongestRunways());
            _findRealTried = true;
            _findRealAt = DateTime.UtcNow;
        }
        finally { _findRealLoading = false; }
        if (IsDisposed) return;
        ApplyRouteFilter();
        if (_showRealWorld.Focused || _routeList.Focused) SayResult(_bookStatus.Text);
    }

    private static string LiveKey(string icao, bool arriving) => (arriving ? "ARR:" : "") + icao.Trim().ToUpperInvariant();

    private bool LiveFresh(string key) => _findLive.TryGetValue(key, out var v) && DateTime.UtcNow - v.at < TimeSpan.FromMinutes(1);

    /// <summary>What is leaving <paramref name="icao"/> now (or arriving there, <paramref name="arriving"/>), read when
    /// not read within the last minute (one look at a time per airport); the list is filled again when it comes.</summary>
    private Task EnsureLiveAsync(string icao, bool arriving)
    {
        string key = LiveKey(icao, arriving);
        if (LiveFresh(key)) return Task.CompletedTask;
        if (_findLiveTask != null && Same(_findLiveFor ?? "", key)) return _findLiveTask;
        _findLiveFor = key;
        return _findLiveTask = FetchLiveAsync(icao, arriving);
    }

    private async Task FetchLiveAsync(string icao, bool arriving)
    {
        string key = LiveKey(icao, arriving);
        try
        {
            var db = _svc.Airports;
            (double lat, double lon)? at = _findPositions != null && _findPositions.TryGetValue(icao.ToUpperInvariant(), out var p) ? p
                : db?.GetAirport(icao) is { } a ? (a.Latitude, a.Longitude) : null;
            var list = at is not { } pos ? null
                : arriving ? await FsaLiveTraffic.ArrivalsAsync(icao, pos.lat, pos.lon) : await FsaLiveTraffic.DeparturesAsync(icao, pos.lat, pos.lon);
            _findLive[key] = (DateTime.UtcNow, list);
            Log.Info("live", $"{(arriving ? "arriving at" : "leaving")} {icao} now: {(list == null ? "not read" : string.Join(", ", list.Select(d => $"{d.Callsign} {d.Dep}>{d.Arr} {d.Phase}")))}");
        }
        catch (Exception ex)
        {
            Log.Warn("live", ex.ToString());
            _findLive[key] = (DateTime.UtcNow, null);
        }
        finally
        {
            if (Same(_findLiveFor ?? "", key)) { _findLiveTask = null; _findLiveFor = null; }
        }
        bool stillWanted = arriving ? FromIcao() == null && Same(ToIcao() ?? "", icao) : Same(FromIcao() ?? "", icao);
        if (!IsDisposed && RealWorldShown && stillWanted) ApplyRouteFilter();
    }

    /// <summary>Show real-world routes: the list filled from the real-world file through the page's filters
    /// (FsaFindRealWorld): scheduled routes and routes not in the schedule, each with an aircraft of the airline there
    /// that can fly it.</summary>
    private void ApplyRealWorldFilter(string? from, string? to, string? country)
    {
        var db = _svc.Airports;
        char today = (char)('0' + ((int)DateTime.UtcNow.DayOfWeek == 0 ? 7 : (int)DateTime.UtcNow.DayOfWeek));
        string? bad = UnknownAirport(from) ?? UnknownAirport(to);
        int total = 0;
        // what is leaving From now, or arriving at To when only To is filled in: the list waits for it (a minute's
        // look), so lines do not move under the pilot
        IReadOnlyList<LiveDeparture>? live = null;
        string liveNote = "";
        bool liveChecking = false;
        bool arriving = from == null && to != null;
        string? liveAt = from ?? to;
        string liveWords = arriving ? $"arriving at {to}" : $"leaving {from}";
        if (bad == null && liveAt == null) liveNote = "Type an airport in From to see what is leaving there now, or only one in To to see what is arriving there.";
        else if (bad == null && liveAt != null)
        {
            string key = LiveKey(liveAt, arriving);
            if (LiveFresh(key)) { live = _findLive[key].list; if (live == null) liveNote = $"What is {liveWords} right now could not be read."; }
            else { liveChecking = true; _ = EnsureLiveAsync(liveAt, arriving); }
        }
        // an aircraft list older than 10 minutes is read again (the one just flown is free by now, and others move)
        if (bad == null && FindRealStale && !_findRealLoading) _ = SafelyAsync(LoadFindRealWorldAsync);
        if (_findRealLoading || liveChecking)
        {
            _shownReal = new();
            string wait = _findRealLoading ? "Loading the real-world routes..." : $"Checking what is {liveWords} now...";
            _routeList.SetLines(new List<string> { wait });
            _bookSelected.Visible = _estimateEarnings.Visible = false;
            _routeList.AccessibleName = "Real-world routes, loading";
            _bookStatus.Text = wait;
            UpdateMoveButtons();
            return;
        }
        else if (bad == null && _findReal != null && _findRealFleet != null)
        {
            // an airport's country from the schedule (the navigation database has none)
            var countries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in _routes ?? new List<FsaRoute>())
            {
                if (r.DepCountry.Length > 0) countries.TryAdd(r.Dep.Trim(), r.DepCountry);
                if (r.ArrCountry.Length > 0) countries.TryAdd(r.Arr.Trim(), r.ArrCountry);
            }
            string? CountryOf(string icao) => countries.TryGetValue(icao.Trim(), out var c) ? c : null;
            var positions = _findPositions;
            // every line from From, To and Country left open: the To and Country choices come from these, then narrowed
            int which = _realWorldWhich.SelectedIndex;
            var all = FsaFindRealWorld.List(_findReal, RouteSource(from), _routes ?? new List<FsaRoute>(), _findRealFleet,
                    // one query for every airport (a GetAirport per airport froze lists for seconds); per airport only without it
                    icao => positions != null ? (positions.TryGetValue(icao.Trim().ToUpperInvariant(), out var p) ? p : null)
                        : db?.GetAirport(icao) is { } a ? (a.Latitude, a.Longitude) : null,
                    CountryOf, new FindRealWorldFilter(from, null, null, _length.SelectedIndex, _day.SelectedIndex == 1), today, out _, live, cap: int.MaxValue,
                    runwayOf: _findRunways is { } rw ? icao => rw.TryGetValue(icao.Trim().ToUpperInvariant(), out var ri) ? ri : null : null)
                // the one box: leaving now, in the schedule, or not in it
                .Where(e => which switch { 1 => e.Live != null, 2 => e.Scheduled, 3 => !e.Scheduled, _ => true }).ToList();
            FillRealWorldChoices(all, CountryOf);
            var kept = all.Where(e => (to == null || Same(e.Arr, to)) && (country == null || CountryOf(e.Arr) == country)).ToList();
            total = kept.Count;
            _shownReal = kept.Take(FsaFindRealWorld.MaxLines + kept.Count(e => e.Live != null)).ToList();
        }
        else _shownReal = new();
        bool canAdd = _svc.CanAddRoutes != false;
        int leavingNow = _shownReal.Count(e => e.Live != null);
        // nothing from the airport in From: say why (no routes in the file, no free aircraft there, or none that can fly them)
        string? emptyReason = null;
        if (_shownReal.Count == 0 && from != null && bad == null && _findReal != null && _findRealFleet != null)
        {
            var free = _findRealFleet.Where(a => a.FreeForBooking && !FsaTraining.InTrainingFleet(a) && Same(a.Location, from)).ToList();
            emptyReason = FsaFindRealWorld.EmptyReason(from, _findReal.Values.Count(w => Same(w.Dep, from)), free.Count,
                free.Count(a => a.Condition >= FsaFlyNext.MinCondition));
        }
        string found = bad != null
            ? $"{bad} is not an airport code" + (bad.Length == 4 ? " in your navigation database" : "") + ". Type the four-letter ICAO code, or choose from the list."
            : _findRealLoading ? "Loading the real-world routes..."
            : _findRealFleet == null && _findReal != null ? "The airline's aircraft list could not be read, so the real-world routes cannot be matched to aircraft. Try Refresh in a moment."
            : LeavingNowOnly ? FsaFindRealWorld.LeavingNowStatus(leavingNow, from, live != null, _shownReal.Count(e => e.Scheduled), live?.Count ?? -1, to)
            : FsaFindRealWorld.Status(_shownReal.Count, total, _shownReal.Count(e => e.Scheduled), from, to, _findReal != null, live == null ? null : leavingNow, liveNote, live?.Count ?? -1, emptyReason, arriving);
        _routeList.SetLines(_shownReal.Count == 0 ? new List<string> { found } : _shownReal.Select(e =>
            FsaFindRealWorld.Line(e, icao => FsAirlinesService.AirportName(db, icao), ScheduleLine, FsaLiveTracker.ShortTypeName, canAdd)).ToList());
        _routeList.AccessibleName = $"Real-world routes, {_shownReal.Count} found";
        UpdateMoveButtons();
        _bookStatus.Text = _bookNote + found;
    }

    /// <summary>While real-world routes are shown, To and Country offer only the destinations and countries in that
    /// list (From's real-world routes), not the schedule's; rebuilt only when what they offer changes, keeping the choice.</summary>
    private void FillRealWorldChoices(List<FindRealWorldEntry> lines, Func<string, string?> countryOf)
    {
        var dests = lines.Select(e => e.Arr.ToUpperInvariant()).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
        var lands = lines.Select(e => countryOf(e.Arr)).OfType<string>().Where(c => c.Length > 0).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
        bool was = _fillingBook;
        _fillingBook = true;
        try
        {
            if (!_to.Items.Cast<object>().Skip(1).Select(o => o.ToString()).SequenceEqual(dests))
            {
                string keep = _to.Text;
                _to.BeginUpdate();
                _to.Items.Clear();
                _to.Items.Add(FsaFindFlight.AnyTo);
                _to.Items.AddRange(dests.Cast<object>().ToArray());
                _to.EndUpdate();
                if (FsaFindFlight.Airport(keep, null) is { } t) _to.Text = t; else _to.SelectedIndex = 0;
            }
            if (!_country.Items.Cast<object>().Skip(1).Select(o => o.ToString()).SequenceEqual(lands))
            {
                string? keep = _country.SelectedIndex > 0 ? _country.SelectedItem as string : null;
                _country.BeginUpdate();
                _country.Items.Clear();
                _country.Items.Add("Any country");
                _country.Items.AddRange(lands.Cast<object>().ToArray());
                _country.EndUpdate();
                int k = keep != null ? _country.Items.IndexOf(keep) : -1;
                _country.SelectedIndex = k > 0 ? k : 0;
            }
        }
        finally { _fillingBook = was; }
    }

    /// <summary>A schedule flight as the Flights list says it: "BVI0949, Newcastle to Heathrow, 1 hour 35 minutes, daily".</summary>
    private string ScheduleLine(FsaRoute r)
    {
        var db = _svc.Airports;
        return $"{r.Number}, {FsAirlinesService.AirportName(db, r.Dep)} to {FsAirlinesService.AirportName(db, r.Arr)}, {FlightTime(r)}, {DaysText(r.Days)}";
    }

    /// <summary>The text of From and To put into effect, when it changed since last time: a new From refills To's
    /// choices (keeping a destination already there), and the list is filtered.</summary>
    private void ApplyTypedAirports(bool force = false)
    {
        if (_fillingBook) return;
        string from = _from.Text.Trim(), to = _to.Text.Trim();
        bool fromChanged = !string.Equals(from, _appliedFrom, StringComparison.OrdinalIgnoreCase);
        if (!force && !fromChanged && string.Equals(to, _appliedTo, StringComparison.OrdinalIgnoreCase)) return;
        if (!Same(to, _planDest)) _planDest = "";   // the pilot's own destination now
        if (fromChanged) FillToAndCountry();
        ApplyRouteFilter();
    }

    /// <summary>The code when it is not an airport (not four letters or digits, or not in the navigation database).</summary>
    private string? UnknownAirport(string? icao) =>
        icao == null ? null
        : icao.Length != 4 || !icao.All(char.IsLetterOrDigit) || (_svc.Airports != null && _svc.Airports.GetAirport(icao) == null) ? icao : null;

    private async Task LoadRoutesAsync(bool refresh = false)
    {
        _bookNote = "";
        _bookStatus.Text = "Loading flights...";
        _routes = await _svc.RoutesAsync(refresh);
        _bookable = null;
        if (_bookableOnly.Checked)
        {
            var login = await _svc.EnsureLoginAsync();
            if (login.Ok)
            {
                var r = await _svc.PilotCallAsync(p => _svc.Api.GetBookableRoutesAsync(p));
                // the schedule is kept a week; FS Airlines' bookable list (not counted) names a route it does not
                // know: a flight added since, so the schedule is read in now
                if (r.Ok && r.Data != null && _routes != null && r.Data.Any(x => _routes.All(y => y.Id != x.Id)))
                {
                    using var fresh = FsaCallGate.Fresh();
                    _routes = await _svc.RoutesAsync(refresh: true);
                }
                if (r.Ok && r.Data != null) _bookable = FsaRouteDetails.FillFrom(r.Data, _routes);
                else if (r.Status != "NOT FOUND") _bookNote = r.Explain() + ". ";
                if (r.Status == "NOT FOUND") _bookable = new List<FsaRoute>();
            }
            else _bookNote = login.Explain() + ". Showing every flight instead. ";
        }
        if (_routes == null && _bookable == null) { _bookStatus.Text = "Could not load the routes from FS Airlines."; return; }
        FillFrom();
        ApplyRouteFilter();
        UpdateAddFlightButtons();
        await FillPlanDestinationAsync();
    }

    /// <summary>The routes the lists are filled from. "Only flights I can book now" narrows the pilot's OWN airport
    /// to what FS Airlines will book there now; FS Airlines only ever offers flights from where the pilot is, so for
    /// "Any airport" or another airport the whole schedule is shown (it used to show the pilot's airport's flights
    /// alone, so Any airport listed only its destinations).</summary>
    private IEnumerable<FsaRoute> RouteSource(string? from) =>
        FsaScheduleFilter.Source(_bookableOnly.Checked, _bookable, _routes, from, _svc.Pilot?.Location);

    private void FillFrom()
    {
        _fillingBook = true;
        string keep = _from.Text.Trim();
        _from.Items.Clear();
        string? mine = _svc.Pilot?.Location;
        // the pilot has moved on (a flight flown, or a move): the destination chosen for the last flight is not kept
        if (_fromFilledFor.Length > 0 && !Same(_fromFilledFor, mine ?? "")) ClearTo();
        _fromFilledFor = mine ?? "";
        _from.BeginUpdate();
        _from.Items.Add("Any airport");
        if (!string.IsNullOrEmpty(mine)) _from.Items.Add($"My airport ({mine})");
        _from.Items.AddRange(RouteSource(null).Select(r => r.Dep).Distinct().OrderBy(x => x).Cast<object>().ToArray());
        _from.EndUpdate();
        int idx = keep.Length > 0 ? _from.Items.IndexOf(keep) : -1;
        // a code the pilot typed that the schedule does not serve is kept as typed; "My airport (OLD)" after a move is not
        if (idx < 0 && keep.Length > 0 && !keep.StartsWith("My airport", StringComparison.OrdinalIgnoreCase) && FsaFindFlight.Airport(keep, mine) != null) _from.Text = keep.ToUpperInvariant();
        else _from.SelectedIndex = idx >= 0 ? idx : (!string.IsNullOrEmpty(mine) ? 1 : 0);
        _fillingBook = false;
        FillToAndCountry();
    }

    /// <summary>To back on Any destination, without filtering: for a caller that sets From next.</summary>
    private void ClearTo()
    {
        bool was = _fillingBook;
        _fillingBook = true;
        if (_to.Items.Count > 0) _to.SelectedIndex = 0; else _to.Text = "";
        _planDest = "";
        _fillingBook = was;
    }

    private string? FromIcao() => FsaFindFlight.Airport(_from.Text, _svc.Pilot?.Location);

    private string? ToIcao() => FsaFindFlight.Airport(_to.Text, null);

    private void FillToAndCountry()
    {
        _fillingBook = true;
        string? from = FromIcao();
        var pool = RouteSource(from).Where(r => from == null || Same(r.Dep, from)).ToList();
        string? keepTo = ToIcao();   // a destination already chosen or typed stays, whatever From becomes
        _to.BeginUpdate();
        _to.Items.Clear();
        _to.Items.Add(FsaFindFlight.AnyTo);
        _to.Items.AddRange(pool.Select(r => r.Arr).Distinct().OrderBy(x => x).Cast<object>().ToArray());
        if (keepTo != null) _to.Text = keepTo; else _to.SelectedIndex = 0;
        _to.EndUpdate();
        _country.BeginUpdate();
        _country.Items.Clear();
        _country.Items.Add("Any country");
        _country.Items.AddRange(pool.Select(r => r.ArrCountry).Where(c => c.Length > 0).Distinct().OrderBy(x => x).Cast<object>().ToArray());
        _country.SelectedIndex = 0;
        _country.EndUpdate();
        _fillingBook = false;
    }

    private void ApplyRouteFilter()
    {
        string? from = FromIcao();
        string? to = ToIcao();
        _appliedFrom = _from.Text.Trim();
        _appliedTo = _to.Text.Trim();
        string? country = _country.SelectedIndex > 0 ? _country.SelectedItem as string : null;
        _routeListChosen = false;
        if (RealWorldShown) { ApplyRealWorldFilter(from, to, country); return; }
        int len = _length.SelectedIndex;
        string today = ((int)DateTime.UtcNow.DayOfWeek == 0 ? 7 : (int)DateTime.UtcNow.DayOfWeek).ToString(CultureInfo.InvariantCulture);
        _shownRoutes = RouteSource(from)
            .Where(r => from == null || Same(r.Dep, from))
            .Where(r => to == null || Same(r.Arr, to))
            .Where(r => country == null || r.ArrCountry == country)
            .Where(r => len switch
            {
                1 => r.DurationMinutes > 0 && r.DurationMinutes < 60,
                2 => r.DurationMinutes >= 60 && r.DurationMinutes <= 180,
                3 => r.DurationMinutes > 180 && r.DurationMinutes <= 360,
                4 => r.DurationMinutes > 360,
                _ => true,
            })
            .Where(r => _day.SelectedIndex == 0 || r.Days.Length == 0 || r.Days.Contains(today))
            .OrderBy(r => r.Dep).ThenBy(r => r.DepTime)
            .ToList();
        var db = _svc.Airports;
        bool bookableNow = _bookableOnly.Checked && _bookable != null && from != null && Same(from, _svc.Pilot?.Location ?? "");
        bool inSchedule = to != null && (_routes?.Any(r => (from == null || Same(r.Dep, from)) && Same(r.Arr, to)) ?? false);
        string found = (UnknownAirport(from) ?? UnknownAirport(to)) is { } bad
            ? $"{bad} is not an airport code" + (bad.Length == 4 ? " in your navigation database" : "") + ". Type the four-letter ICAO code, or choose from the list."
            : FsaFindFlight.Status(_shownRoutes.Count, from, to, inSchedule, bookableNow, _svc.CanAddRoutes != false);
        // an empty list says nothing to a screen reader: with no flight, its one line is what was found (not a choice)
        _routeList.SetLines(_shownRoutes.Count == 0 ? new List<string> { found } : _shownRoutes.Select(ScheduleLine).ToList());
        // with no flight listed, what is left is the charter, the aircraft that can fly there and adding the flight
        _bookSelected.Visible = _estimateEarnings.Visible = _shownRoutes.Count > 0;
        _routeList.AccessibleName = $"Flights, {_shownRoutes.Count} found";
        UpdateMoveButtons();
        _bookStatus.Text = _bookNote + found +
                           (_planDest.Length > 0 && Same(to ?? "", _planDest) ? $" {_planDest} is from your latest SimBrief plan: choose Any destination to see every flight." : "");
    }

    private async Task BookSelectedAsync()
    {
        if (RealWorldShown) { await BookSelectedRealWorldAsync(); return; }
        if (_shownRoutes.Count == 0) { SayResult(_bookStatus.Text); return; }   // the list's one line is what was found, not a flight
        if (SelectedRoute() is not { } route) { SayResult("Choose a flight first."); return; }
        using var chain = BeginChain();
        // FS Airlines offers aircraft only for where the pilot is. Booking a flight from another airport (the list
        // Fleet's "Book a flight with this aircraft" shows after a No to the move) used to ask it anyway, get nothing
        // back and say "No aircraft is available at EIDW" with aircraft standing there. Ask the move again instead.
        // The aircraft is settled BEFORE the pilot's paid move (PrepareDepartureAsync): 2026-12-05 the move to EGNX
        // was paid for BVI0367, a 737-800-only flight, with no 737-800 there.
        var (ready, there) = await PrepareDepartureAsync(route, null, $"{route.Number} departs {route.Dep}.");
        if (!ready) return;   // said No, or nothing can fly it from there: already said
        await BookRouteAsync(route, preferAircraftId: there?.Id ?? _preferAircraftId);
        if (!IsDisposed) NoteBookedFromPage(route.Dep, route.Arr);
    }

    /// <summary>Book from the real-world list: a scheduled flight the usual way, starting on the aircraft there that the
    /// line named; a route not in the schedule goes to the usual choice of adding it to the schedule or a charter.</summary>
    private async Task BookSelectedRealWorldAsync()
    {
        if (_shownReal.Count == 0) { SayResult(_bookStatus.Text); return; }
        if (SelectedRealWorld() is not { } e) { SayResult("Choose a route first."); return; }
        using var chain = BeginChain();
        if (e.Route is { } route)
        {
            // the aircraft the line named is the one the aircraft step starts on
            var (ready, there) = await PrepareDepartureAsync(route, e.Aircraft, $"{route.Number} departs {route.Dep}.", preferIcao: e.Aircraft?.Icao);
            if (!ready) return;
            await BookRouteAsync(route, preferIcao: e.Aircraft?.Icao, preferAircraftId: there?.Id ?? e.Aircraft?.Id);
            if (!IsDisposed) NoteBookedFromPage(route.Dep, route.Arr);
            return;
        }
        await FlyBetweenAsync(e.Dep, e.Arr, FindTitle, preferIcao: e.Aircraft?.Icao, preferAircraft: e.Aircraft);
        if (IsDisposed) return;
        NoteBookedFromPage(e.Dep, e.Arr);
        UpdateAddFlightButtons();
    }

    /// <summary>"D-AVDN is in maintenance, so it cannot be booked now." — the Fleet tab's book and charter buttons.</summary>
    private static string StatusSpoken(FsaAircraft a) => a.StatusText.Length > 0 ? a.StatusText.ToLowerInvariant() : "not free";

    private static string NotBookableWords(FsaAircraft a) =>
        $"{a.Registration} is {StatusSpoken(a)}, so it cannot be booked now.";

    /// <summary>
    /// Books a scheduled flight: the pilot chooses from the aircraft FS Airlines offers for it, the list starting on
    /// the aircraft asked for (from the Fleet tab), else one of the plan's or the simulator's type — never silently.
    /// <paramref name="lead"/> is said before the booking's own result ("Added BVI3480 to the schedule.").
    /// </summary>
    private Task<bool> BookRouteAsync(FsaRoute route, string? preferIcao = null, int? preferAircraftId = null, string lead = "",
        bool trainingAircraftOnly = false) =>
        OnceAsync("book", false, () => BookRouteCoreAsync(route, preferIcao, preferAircraftId, lead, trainingAircraftOnly));

    /// <summary>Before booking: when the runway the pilot would land on has no ILS (in use now, or likely from the
    /// wind forecast), that is noted and the pilot chooses whether to go on. True to go on; also when nothing can
    /// be told, or the briefing room is turned off.</summary>
    private async Task<bool> ArrivalIlsOkAsync(string dep, string arr, string? aircraftIcao)
    {
        if (!Settings.BriefingRoom) return true;
        string? note = null;
        try
        {
            bool onVatsim = SettingsManager.Current.BriefingOnVatsim == true;
            var read = Task.Run(() => _svc.Briefings.NoIlsNoteAsync(dep, arr, aircraftIcao, onVatsim));
            if (await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(8))) == read) note = await read;
        }
        catch (Exception ex) { Log.Info("briefing", $"ILS note: {ex.Message}"); }
        if (note == null || IsDisposed) return true;
        return MessageBox.Show(this, note + " Continue with this flight?", "Arrival runway", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
    }

    private async Task<bool> BookRouteCoreAsync(FsaRoute route, string? preferIcao, int? preferAircraftId, string lead, bool trainingAircraftOnly)
    {
        if (!await ArrivalIlsOkAsync(route.Dep, route.Arr, preferIcao)) { SayResult("Not booked."); return false; }
        trainingAircraftOnly = trainingAircraftOnly || FsaTraining.IsTrainingRoute(route);
        // getBookableAircraft does not reliably carry the fleet (Andreas, 2026-11-30: three training jets at EGLL, all
        // refused as "not training"), so the fleet comes from the fleet list by aircraft id first
        var fleetById = (await _svc.FleetListAsync())?.ToDictionary(x => x.Id) ?? new Dictionary<int, FsaAircraft>();
        var names = (await _svc.FleetsAsync())?.ToDictionary(f => f.Id, f => f.Name) ?? new Dictionary<int, string>();
        // the training fleet flies training flights only (his rule, 2026-12-09): never offered for any other flight
        List<FsaAircraft> ForThisFlight(List<FsaAircraft>? list) => (list ?? new()).Where(a => trainingAircraftOnly
            || FsaTraining.IsTrainingAircraft(a, fleetById.GetValueOrDefault(a.Id), names) != true).ToList();
        var acs = await _svc.PilotCallAsync(p => _svc.Api.GetBookableAircraftAsync(p, route.Id));
        if (!acs.Ok && acs.Status != "NOT FOUND") { SayResult(lead + acs.Explain()); return false; }
        var aircraft = ForThisFlight(acs.Ok ? acs.Data : null);
        if (aircraft.Count == 0)
        {
            // none free there: offer to move one of the airline's aircraft, then carry on with it
            string why = acs.Ok && acs.Data is { Count: > 0 }
                ? $"The only aircraft free at {route.Dep} for {route.Number} are training aircraft, and they fly training flights only."
                : FsaFlyNext.NoAircraftWords(route, route.Dep, fleetById.Values, _svc.TypeNameById);
            var (handled, arrived) = trainingAircraftOnly ? (false, null) : await OfferAircraftMoveAsync(route.Dep, route, route.Arr, why);
            if (arrived == null) { if (!handled) SayResult(lead + why); return false; }
            using (FsaCallGate.Fresh()) acs = await _svc.PilotCallAsync(p => _svc.Api.GetBookableAircraftAsync(p, route.Id));
            aircraft = ForThisFlight(acs.Ok ? acs.Data : null);
            if (aircraft.Count == 0) { SayResult(lead + $"{arrived.Registration} is at {route.Dep}, but FS Airlines does not offer it for {route.Number} yet. Try booking again in a moment."); return false; }
            preferAircraftId = arrived.Id;
        }
        if (trainingAircraftOnly)
        {
            // a training flight is flown in the training fleet (the airline's rule): only those are offered
            var known = new List<FsaAircraft>();
            var training = new List<FsaAircraft>();
            foreach (var a in aircraft)
            {
                bool? t = FsaTraining.IsTrainingAircraft(a, fleetById.GetValueOrDefault(a.Id), names);
                if (t == null) continue;
                known.Add(a);
                if (t == true) training.Add(a);
            }
            if (known.Count == 0)
                lead += "Could not tell which aircraft are in the training fleet, so all the bookable ones are listed. ";
            else if (training.Count == 0)
            {
                SayResult(lead + $"No training aircraft is free at {route.Dep} for {route.Number} right now.");
                return false;
            }
            else aircraft = training;
        }
        if (_svc.HasLogin) await _svc.TypesAsync();
        var earn = await EarningsForAsync(route);
        aircraft = aircraft.Select(x => fleetById.TryGetValue(x.Id, out var full) && x.TypeId == 0 ? x with { TypeId = full.TypeId, Icao = x.Icao.Length > 0 ? x.Icao : full.Icao } : x).ToList();
        FsaAircraft ac;
        string pickTitle = Step($"Aircraft for {route.Number}");
        string? pickNote = TakeNote();
        while (true)
        {
            // the last choice moves another of the airline's aircraft here (its cost asked first), then the list comes
            // back with that aircraft chosen; not for training flights (pilots in training cannot move aircraft)
            var items = aircraft.Select(a => FormattableString.Invariant($"{_svc.TypeName(a)}, {a.Registration}{(a.Name.Length > 0 ? $" \"{a.Name}\"" : "")}, condition {a.Condition:0} percent{FsaAircraftHealth.ListNote(a.Condition)}, fuel {FsaWeight.Text(a.FuelKg)}")
                                               + (earn(a) is { } e ? ", " + e.Short : "")).ToList();
            if (!trainingAircraftOnly) items.Add($"Move another of the airline's aircraft to {route.Dep} (you hear the cost first)");
            int chosen;
            using (var pick = new FsaPickDialog(pickTitle, "Aircraft", items, "&Book", PreferredAircraftIndex(aircraft, preferAircraftId, preferIcao), note: pickNote))
            {
                if (pick.ShowDialog(this) != DialogResult.OK || pick.ChosenIndex < 0) { if (lead.Length > 0) SayResult(lead + "Not booked."); return false; }
                chosen = pick.ChosenIndex;
            }
            if (chosen < aircraft.Count)
            {
                ac = aircraft[chosen];
                // another pilot's tour may be waiting for this aircraft: asked, and No goes back to the list
                if (!await TourAircraftOkAsync(ac.Id, ac.Registration, ac.Location)) { preferAircraftId = null; continue; }
                break;
            }
            var (handled, arrived) = await OfferAircraftMoveAsync(route.Dep, route, route.Arr, $"Move an aircraft to {route.Dep} for {route.Number}.",
                preferIcao: preferIcao ?? aircraft.FirstOrDefault()?.Icao, ask: false);
            if (arrived == null) { if (!handled) SayResult($"None of the airline's other free aircraft can fly {route.Number}."); continue; }
            using (FsaCallGate.Fresh()) acs = await _svc.PilotCallAsync(p => _svc.Api.GetBookableAircraftAsync(p, route.Id));
            if (acs.Ok && ForThisFlight(acs.Data) is { Count: > 0 } fresh)
                aircraft = fresh.Select(x => fleetById.TryGetValue(x.Id, out var full) && x.TypeId == 0 ? x with { TypeId = full.TypeId, Icao = x.Icao.Length > 0 ? x.Icao : full.Icao } : x).ToList();
            if (aircraft.All(a => a.Id != arrived.Id)) aircraft = aircraft.Append(arrived).ToList();   // FS Airlines may take a moment to list it
            preferAircraftId = arrived.Id;
        }
        // packages first: once booked, FS Airlines' own cargo has taken the room (not for training flights)
        bool freighter = await _svc.AircraftSeatsAsync(ac.Id, ac.Icao, ac.TypeId) == 0;
        var airframe = await ChooseSimBriefAirframeAsync(ac.Id, ac.TypeId, ac.Icao, _svc.TypeName(ac), freight: freighter, freighter: freighter);
        // a scheduled flight's load cannot be limited: the pilot is told when it will be more than the airframe carries
        if (_airframeKeptNote.Length > 0) lead += _airframeKeptNote + " ";
        if (!trainingAircraftOnly && await _svc.ScheduledOverWordsAsync(airframe, ac.Id, ac.TypeId, ac.Icao) is { } overWords) lead += overWords;
        double packedKg = trainingAircraftOnly ? 0 : await OfferPackagesBeforeBookingAsync(ac.Id, ac.TypeId, ac.Icao, route.Dep, route.Arr);
        if (packedKg > 0) lead += FormattableString.Invariant($"Loaded {FsaWeight.Text(packedKg)} of packages. ");
        var r = await _svc.PilotCallAsync(p => _svc.Api.BookFlightAsync(p, route.Id, ac.Id));
        if (!r.Ok && packedKg > 0) lead += $"The packages are still on {ac.Registration}: book it again, or unload them on the Packages tab. ";
        if (r.Ok)
        {
            _preferAircraftId = null;
            _debriefShown = false;
            await RefreshFlightAsync();
            SayResult(lead + $"Booked {route.Number}, {route.Dep} to {route.Arr}, with {ac.Registration}." +
                      (_svc.MyTourLegWords(route.Dep, route.Arr, ac.Icao) is { } tourLeg ? $" This is {tourLeg}." : TourWrongTypeWords(route.Dep, route.Arr, ac.Icao)) +
                      (FsaAircraftHealth.BookedNote(ac.Registration, ac.Condition) is { } tired ? " " + tired : "") +
                      await AtcNoteAsync(route.Dep, route.Arr));
            return true;
        }
        SayResult(lead + r.Explain() + (string.IsNullOrWhiteSpace(r.Data) ? "." : ": " + r.Data));
        return false;
    }

    /// <summary>The earnings estimate for one aircraft on a route (<see cref="FsaEarnings"/>), or a function giving
    /// null for every aircraft when there is nothing to estimate from (no kept airline log, no distance, no fare).
    /// Never in the way of a booking: a failure only means no estimate.</summary>
    private async Task<Func<FsaAircraft, FsaEarningsEstimate?>> EarningsForAsync(FsaRoute route)
    {
        try
        {
            var model = await _svc.EarningsModelAsync(mayAsk: false);   // never an API call inside a booking
            if (model == null || route.Price <= 0 || _svc.RouteDistanceNm(route.Dep, route.Arr) is not double nm) return _ => null;
            int pilot = _svc.Pilot?.PilotId ?? 0;
            return a => model.Estimate(new FsaEarningsQuery(route.Dep, route.Arr, route.Price, nm, a.Id, a.Icao, route.DurationMinutes, pilot));
        }
        catch (Exception ex)
        {
            Log.Warn("earnings", ex.Message);
            return _ => null;
        }
    }

    /// <summary>
    /// The Estimate earnings button: what the selected route would earn with each type of the airline's aircraft free
    /// at its departure (from the kept fleet list, no API call), else the type flown on it before; then what the
    /// airline's flights say about its fare. Shown in a list to read line by line.
    /// </summary>
    private async Task EstimateSelectedRouteAsync()
    {
        if (SelectedRoute() is not { } route) { SayResult("Choose a route first."); return; }
        _bookStatus.Text = "Working out the estimate...";
        var model = await _svc.EarningsModelAsync(mayAsk: true);
        double? nm = _svc.RouteDistanceNm(route.Dep, route.Arr);
        var lines = FsaEarningsReport.Lines(route, nm, model, _svc.Api.ParseKeptAircraftList(), _svc.Pilot?.PilotId ?? 0, a => _svc.TypeName(a));
        _bookStatus.Text = lines[0];
        using var dlg = new FsaPickDialog($"Estimate for {route.Number}", "Estimate", lines, "&Close");
        dlg.ShowDialog(this);
    }

    /// <summary>VATSIM's airport controllers now (the setting allowing), waiting at most a few seconds for the live
    /// feed; null when off or not read in time.</summary>
    private async Task<VatsimAtcNow?> VatsimAtcAsync()
    {
        if (!Settings.ShowVatsimAtc) return null;
        var read = _svc.Vatsim.AtcAsync();
        await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(5)));
        return read.IsCompletedSuccessfully ? read.Result : null;
    }

    /// <summary>After a booking: who is controlling each of its two airports on VATSIM now, at the airport and over it,
    /// as a notice and never a warning (VatsimAtc.Line); empty when the setting is off or VATSIM could not be read.</summary>
    private async Task<string> AtcNoteAsync(string dep, string arr)
    {
        if (await VatsimAtcAsync() is not { } atc) return "";
        return " " + VatsimAtc.Line(atc, dep, AirportLabel) + " " + VatsimAtc.Line(atc, arr, AirportLabel);
    }

    /// <summary>Where the aircraft list starts: the aircraft asked for, else the closest to the preferred type (the
    /// same type, then the same family: an A321 for an A320neo), else the closest to the simulator's, else the top.</summary>
    private int PreferredAircraftIndex(List<FsaAircraft> aircraft, int? id, string? icao)
    {
        if (id is int want && aircraft.FindIndex(a => a.Id == want) is var i and >= 0) return i;
        int best = 0, bestRank = int.MaxValue;
        for (int k = 0; k < aircraft.Count; k++)
        {
            int rank = FsaRealWorldRoutes.Closeness(aircraft[k].Icao, icao, _svc.SimAircraftIcao);
            if (rank < bestRank) { best = k; bestRank = rank; }
        }
        return best;
    }

    /// <param name="speak">True when the pilot pressed Refresh: the result is spoken. A load that comes with the
    /// tab only writes the status box, so it never talks over the screen reader reading the tab.</param>
    private async Task LoadCharterAircraftAsync(bool speak = false)
    {
        int? previous = _charterAircraft.SelectedIndex >= 0 && _charterAircraft.SelectedIndex < _charterList.Count
            ? _charterList[_charterAircraft.SelectedIndex].Id : null;
        _charterStatus.Text = "Loading the aircraft you can charter...";
        var (dep, list, error) = await _svc.CharterAircraftAsync();
        if (IsDisposed) return;
        _charterLoadFailed = list == null && error != null;   // could not be read, as against none to charter
        var fleet = list is { Count: > 0 } ? (await _svc.FleetListAsync())?.ToDictionary(a => a.Id) ?? new Dictionary<int, FsaAircraft>() : new Dictionary<int, FsaAircraft>();
        if (IsDisposed) return;
        // the training fleet flies training flights only (his rule, 2026-12-09): never chartered
        if (list is { Count: > 0 })
        {
            list = list.Where(a => !(fleet.TryGetValue(a.Id, out var f) && FsaTraining.InTrainingFleet(f))).ToList();
            if (list.Count == 0) error = $"The only aircraft at {dep ?? "your airport"} are training aircraft, and they fly training flights only";
        }
        if (list == null || list.Count == 0)
        {
            _charterStatus.Text = (error ?? "No aircraft can be chartered from your airport") + ".";
            _charterList = new();
            _charterTypes = new();
            _charterAircraft.Items.Clear();
            if (speak) SayResult(_charterStatus.Text);
            return;
        }
        if (_svc.HasLogin) await _svc.TypesAsync();
        if (IsDisposed) return;
        _charterList = list;
        _charterTypes = new();
        _charterAircraft.Items.Clear();
        foreach (var a in list)
        {
            string type = fleet.TryGetValue(a.Id, out var full) ? _svc.TypeName(full) : AircraftTypes.Name(a.Icao);
            _charterTypes.Add(type);
            _charterAircraft.Items.Add($"{a.Registration}, {type}, condition {a.Condition}{FsaAircraftHealth.ListNote(FsaAircraftHealth.Parse(a.Condition))}, fuel {a.Fuel}" + (a.Operator.Length > 0 ? $", {a.Operator}" : ""));
        }
        // a type chosen on the way here (Aircraft that can fly there, a mission, a challenge) comes before the
        // aircraft that was selected last time; only when none of that type is listed does the last one stand
        int pick = _charterPreferIcao != null && _charterPreselect == null ? FsaCharterPick.Choose(list, null, null, _charterPreferIcao) : -1;
        if (pick < 0) pick = FsaCharterPick.Choose(list, _charterPreselect, previous, _charterPreferIcao ?? _svc.SimAircraftIcao);
        _charterAircraft.SelectedIndex = pick;
        _charterPreselect = null;
        _charterPreferIcao = null;
        string chosen = pick >= 0 ? $" Selected: {list[pick].Registration}, {_charterTypes[pick]}." : " Choose one in the Aircraft list.";
        _charterStatus.Text = $"{list.Count} aircraft you can charter from {dep ?? "your airport"}.{chosen}";
        if (speak) SayResult(_charterStatus.Text);
    }

    /// <summary>The Charter booking's Move an aircraft here (and Book charter with nothing to charter): an aircraft of
    /// the airline moved to the pilot's airport, then chosen in the list.</summary>
    private async Task<bool> MoveAircraftForCharterAsync(string? lead = null)
    {
        if (!BookingOpen()) return false;
        var login = await _svc.FreshPilotAsync();
        if (!login.Ok) { SayResult(login.Explain()); return false; }
        string here = login.Data!.Location;
        // where the charter goes first, so only aircraft with the range for it are offered
        string dest = _charterDest.Text.Trim().ToUpperInvariant();
        if (dest.Length != 4 || _svc.Airports?.GetAirport(dest) == null)
        {
            if (AskAirport("Charter", $"Where will the charter go from {here}? Type the destination's ICAO code.", dest) is not { } typed) return false;
            dest = typed;
            _charterDest.Text = dest;
        }
        var (handled, arrived) = await OfferAircraftMoveAsync(here, null, dest, lead ?? $"You are at {here}.");
        if (arrived == null) { if (!handled) SayResult($"The airline has no free aircraft that could be moved to {here}."); return false; }
        _charterPreselect = arrived.Id;
        await LoadCharterAircraftAsync();
        SayResult(_charterStatus.Text);
        return _charterList.Count > 0;
    }

    /// <summary>
    /// With an aircraft chosen and the cargo limit not in use, the cargo box shows the most FS Airlines can load on
    /// that type (its cargo space), so a pilot who ticks the limit starts at the top and steps down instead of from 0.
    /// A limit already ticked (the pilot's, or the SimBrief plan's) is left alone. The box's name says the maximum.
    /// </summary>
    private async Task ShowCharterCargoSpaceAsync()
    {
        int i = _charterAircraft.SelectedIndex;
        if (i < 0 || i >= _charterList.Count) return;
        int id = _charterList[i].Id;
        var full = (await _svc.FleetListAsync())?.FirstOrDefault(a => a.Id == id);
        double? space = full != null ? await _svc.TypeCargoSpaceAsync(full.TypeId) : null;
        if (IsDisposed || _charterAircraft.SelectedIndex != i) return;   // another aircraft chosen meanwhile
        if (space is not double kg)
        {
            _limitCargoValue.AccessibleName = "Cargo limit in kilograms";
            return;
        }
        decimal max = Math.Clamp((decimal)Math.Floor(kg), _limitCargoValue.Minimum, _limitCargoValue.Maximum);
        _limitCargoValue.AccessibleName = FormattableString.Invariant($"Cargo limit in kilograms, this aircraft takes up to {max:N0}");
        if (!_limitCargo.Checked) _limitCargoValue.Value = max;
    }

    private Task BookCharterAsync() => OnceAsync("book-charter", false, async () => { await BookCharterCoreAsync(); return true; });

    private async Task BookCharterCoreAsync()
    {
        if (!BookingOpen()) return;
        if (_charterList.Count == 0) await LoadCharterAircraftAsync();
        if (_charterList.Count == 0 && (_charterLoadFailed || !await MoveAircraftForCharterAsync("No aircraft can be chartered from your airport.")))
        {
            if (_charterLoadFailed) SayResult(_charterStatus.Text + " Try Refresh charter aircraft list.");
            return;
        }
        if (_charterAircraft.SelectedIndex < 0 || _charterAircraft.SelectedIndex >= _charterList.Count) { SayResult("Choose a charter aircraft first."); return; }
        string dest = _charterDest.Text.Trim().ToUpperInvariant();
        if (dest.Length < 3) { SayResult("Enter the destination's ICAO code."); return; }
        var ac = _charterList[_charterAircraft.SelectedIndex];
        string acType = _charterAircraft.SelectedIndex < _charterTypes.Count ? _charterTypes[_charterAircraft.SelectedIndex] : ac.Icao;
        int? pax = _limitPax.Checked ? (int)_limitPaxValue.Value : null;
        int? cargo = _limitCargo.Checked ? (int)_limitCargoValue.Value : null;
        if (!await ArrivalIlsOkAsync(_svc.Pilot?.Location ?? "", dest, ac.Icao)) { SayResult("Not booked."); return; }
        // another pilot's tour may be waiting for this aircraft: asked before the charter's own question
        if (!await TourAircraftOkAsync(ac.Id, ac.Registration, _svc.Pilot?.Location ?? ""))
        {
            SayResult("Not booked. Choose another aircraft for the charter.");
            return;
        }
        // the SimBrief airframe first: its maximum zero fuel weight caps the cargo, so the booking is one the
        // simulator aircraft can be loaded to and the SimBrief plan can carry in full
        var fullAc = (await _svc.FleetListAsync())?.FirstOrDefault(a => a.Id == ac.Id);
        int? askedPax = pax, askedCargo = cargo;
        int? seats = await _svc.AircraftSeatsAsync(ac.Id, ac.Icao, fullAc?.TypeId ?? 0);
        bool freighter = seats == 0;
        bool askAirframe = false;
        while (true)
        {
        pax = askedPax; cargo = askedCargo;
        string capWords = "";
        if (await ChooseSimBriefAirframeAsync(ac.Id, fullAc?.TypeId ?? 0, ac.Icao, acType, freight: pax == 0 || freighter, ask: askAirframe, freighter: freighter) is { } airframeWeights
            && (freighter ? 0 : pax ?? seats) is int seated
            && FsaPayloadRoom.AirframeCargoRoom(airframeWeights, seated) is double cargoRoom)
        {
            // the passengers alone over the airframe: they are limited too (never raised above the pilot's own limit)
            if (cargoRoom - FsaPayloadRoom.CrewKg(seated) < 0 && FsaPayloadRoom.AirframeMaxPassengers(airframeWeights, seated) is int most && most < seated)
            {
                pax = seated = most;
                cargoRoom = FsaPayloadRoom.AirframeCargoRoom(airframeWeights, seated) ?? 0;
                capWords = $" Passengers are limited to {most}: more would pass the airframe's maximum zero fuel weight.";
            }
            int cap = (int)Math.Max(0, cargoRoom - FsaPayloadRoom.CrewKg(seated));
            if (cargo is not int asked || asked > cap)
            {
                cargo = cap;
                capWords += FormattableString.Invariant($" The cargo limit is set from {airframeWeights.Source}: its maximum zero fuel weight of {FsaWeight.Text(airframeWeights.MzfwKg)} leaves {FsaWeight.Text(cap)} for cargo{(seated > 0 ? $" beside {seated} passengers" : "")}.");
            }
        }
        string summary = $"Book a charter with {ac.Registration}, {acType}, to {dest}" + (_charterDestName.Text.Length > 0 && !_charterDestName.Text.StartsWith("Not found") ? $" ({_charterDestName.Text})" : "")
                         + (freighter ? ", a freighter with no passengers" : $", passengers {(pax is int p ? $"limited to {p}" : "not limited")}") + $", cargo {(cargo is int c ? $"limited to {c} kg" : "not limited")}?" + capWords;
        if (_airframeKeptNote.Length == 0)
        {
            if (MessageBox.Show(this, summary, Step("Book the charter?", "FS Airlines charter"), MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            break;
        }
        // the airframe was used without asking: the summary says which, and offers to change it
        var book = new TaskDialogButton("&Book the charter");
        var change = new TaskDialogButton("&Change SimBrief airframe");
        var page = new TaskDialogPage
        {
            Caption = Step("Book the charter?", "FS Airlines charter"), Text = summary + " " + _airframeKeptNote,
            Buttons = { book, change, TaskDialogButton.Cancel }, DefaultButton = TaskDialogButton.Cancel,
        };
        var pressed = TaskDialog.ShowDialog(this, page);
        if (pressed == book) break;
        if (pressed != change) return;
        askAirframe = true;
        }
        // packages first; a cargo limit (the SimBrief plan's cargo) then covers both, so the packages come off it
        double packedKg = await OfferPackagesBeforeBookingAsync(ac.Id, fullAc?.TypeId ?? 0, ac.Icao, _svc.Pilot?.Location ?? "", dest);
        // said with the result: the limit asked for covers the packages too, so FS Airlines' own cargo gets what is left
        string cargoLeft = "";
        if (packedKg > 0 && cargo is int limitKg)
        {
            cargo = Math.Max(0, limitKg - (int)Math.Ceiling(packedKg));
            cargoLeft = FormattableString.Invariant($"Your cargo limit of {limitKg:N0} kilograms covers the packages, so FS Airlines' own cargo is limited to {cargo:N0} kilograms. ");
        }
        // packages loaded for a charter that is then not booked stay on the aircraft: the pilot is told
        string stillLoaded = packedKg > 0 ? $" The packages are still on {ac.Registration}: book the charter again, or unload them on the Packages tab." : "";
        _charterStatus.Text = "Booking the charter...";
        var r = await _svc.BookCharterAsync(ac.Id, dest, pax, cargo);
        // the website may answer with a confirmation step: show its words and ask again
        while (!r.Booked && r.Confirm is { } pending)
        {
            if (MessageBox.Show(this, (pending.Text.Length > 0 ? pending.Text : "FS Airlines asks you to confirm the charter.") + $"\n\nPress Yes to {pending.SubmitLabel}.",
                    "FS Airlines charter", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                _charterStatus.Text = "Charter not booked." + stillLoaded;
                SayResult(_charterStatus.Text);
                return;
            }
            r = await _svc.ConfirmCharterAsync(pending);
        }
        _charterStatus.Text = r.Booked ? $"Charter booked: {ac.Registration} to {dest}." : r.Message + stillLoaded;
        if (r.Booked) { _debriefShown = false; await RefreshFlightAsync(); }
        SayResult(r.Booked ? (packedKg > 0 ? FormattableString.Invariant($"Loaded {FsaWeight.Text(packedKg)} of packages. ") : "") + cargoLeft + $"Charter booked, {ac.Registration} to {dest}." +
                             (_svc.MyTourLegWords(_svc.Pilot?.Location ?? "", dest, ac.Icao) is { } tourLeg ? $" This is {tourLeg}." : TourWrongTypeWords(_svc.Pilot?.Location ?? "", dest, ac.Icao))
                           : r.Message + stillLoaded);
    }

    /// <summary>Move me to an airport: asks where, then the usual move (its cost, Yes or No, any failure spoken).</summary>
    private async Task MovePilotAsync()
    {
        using var chain = BeginChain();
        var login = await _svc.FreshPilotAsync();
        if (!login.Ok) { SayResult(login.Explain()); return; }
        string here = login.Data!.Location;
        if (AskAirport("Move me", $"You are at {FsAirlinesService.AirportName(_svc.Airports, here)}. Move to which airport? Type its ICAO code.") is not { } to) return;
        await TransferAsync(to);
    }

    private bool _charterLoadFailed;

    private async Task TransferAsync(string? icao)
    {
        if (string.IsNullOrEmpty(icao)) { SayResult("Choose a route or aircraft first."); return; }
        var login = await _svc.EnsureLoginAsync();
        if (!login.Ok) { SayResult(login.Explain()); return; }
        if (login.Data!.Location == icao) { SayResult($"You are already at {icao}."); return; }
        if (await MoveToAsync(icao, "") is true) { SayResult($"Moved to {icao}."); _pkgDestinations = null; _careerList.Items.Clear(); await LoadRoutesAsync(); }
    }

    /// <summary>
    /// Makes sure the pilot is at <paramref name="icao"/>: true when already there or moved (after saying the
    /// cost and asking), false when they said No, null when the move failed (already said why).
    /// <paramref name="why"/> leads the question ("BVI1803 departs LIMC.").
    /// </summary>
    private async Task<bool?> MoveToAsync(string icao, string why)
    {
        var answer = await AskMoveAsync(icao, why);
        return answer switch
        {
            MoveAnswer.There => true,
            MoveAnswer.No => false,
            MoveAnswer.Yes => await PerformMoveAsync(icao) ? true : null,
            _ => null,
        };
    }

    private enum MoveAnswer { There, Yes, No, Failed }

    /// <summary>The move's question on its own (the cost, Yes or No, No by default), so a caller can settle what else is
    /// needed (an aircraft moved there) before anything is paid. Where the pilot is comes from a fresh sign-in when the
    /// one kept across a restart may be out of date.</summary>
    private Task<MoveAnswer> AskMoveAsync(string icao, string why) =>
        OnceAsync("ask-move", MoveAnswer.Failed, () => AskMoveCoreAsync(icao, why));

    private readonly HashSet<string> _busyActions = new();

    /// <summary>
    /// One at a time: an action that books, moves, pays or presses the client is not started again while it is
    /// still under way. These wait on FS Airlines before their first question, so a second press of the button (or
    /// Enter held down) used to start the whole thing twice: two "Move to X?" boxes, and a second Yes paid again.
    /// </summary>
    private async Task<T> OnceAsync<T>(string action, T whenBusy, Func<Task<T>> work)
    {
        if (!_busyActions.Add(action)) return whenBusy;
        try { return await work(); }
        finally { _busyActions.Remove(action); }
    }

    private async Task<MoveAnswer> AskMoveCoreAsync(string icao, string why)
    {
        var login = await _svc.FreshPilotAsync();
        if (!login.Ok) { SayResult(login.Explain()); return MoveAnswer.Failed; }
        var p = login.Data!;
        if (string.Equals(p.Location, icao, StringComparison.OrdinalIgnoreCase)) return MoveAnswer.There;
        var cost = await _svc.Api.GetTransferCostAsync(p.Location, icao);
        string costText = cost.Ok ? FormattableString.Invariant($"{cost.Data:N0} v$") : "an unknown amount";
        string question = (why.Length > 0 ? why + " " : "") + $"You are at {p.Location}. Move to {icao}? It costs {costText}.";
        return MessageBox.Show(this, WithNote(question), Step($"Move to {icao}?", "FS Airlines"), MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes
            ? MoveAnswer.Yes : MoveAnswer.No;
    }

    /// <summary>The move the pilot said Yes to; false (and says why) when FS Airlines refuses.</summary>
    private Task<bool> PerformMoveAsync(string icao) => OnceAsync("move", false, () => PerformMoveCoreAsync(icao));

    private async Task<bool> PerformMoveCoreAsync(string icao)
    {
        // already there (an earlier answer moved the pilot while this question was still open): nothing to pay
        if (_svc.Pilot is { } at && !_svc.PilotIsKept && string.Equals(at.Location, icao, StringComparison.OrdinalIgnoreCase)) return true;
        var r = await _svc.PilotCallAsync(pilot => _svc.Api.TransferPilotAsync(pilot, icao));
        if (!r.Ok)
        {
            // no answer at all: FS Airlines may still have moved the pilot, so where they are is read again
            if (r.Error != null) await _svc.EnsureLoginAsync(force: true);
            bool moved = r.Error != null && _svc.Pilot is { } p2 && string.Equals(p2.Location, icao, StringComparison.OrdinalIgnoreCase);
            if (!moved) { SayResult(r.Explain()); return false; }
            return true;
        }
        // where the pilot is now comes from a new sign-in; if that fails, the move itself still says where
        var login = await _svc.EnsureLoginAsync(force: true);
        if (!login.Ok) _svc.PilotMovedTo(icao);
        return true;
    }

    // =====================================================================
    // Fleet tab
    // =====================================================================

    private readonly ComboBox _fleetFilter = Combo("Fleet", 200);
    private readonly ComboBox _typeFilter = Combo("Aircraft type", 200);
    // typed codes too: the choices are only airports with aircraft, so typing ESSA in a list box landed on another airport
    private readonly ComboBox _locationFilter = new() { DropDownStyle = ComboBoxStyle.DropDown, Width = 200, MaxLength = 30, AccessibleName = "Location: choose, or type an ICAO code" };
    private readonly ComboBox _conditionFilter = Combo("Condition", 160);
    private readonly TextBox _search = new() { Width = 200, AccessibleName = "Search registration, name, type or airport" };
    private readonly TextBox _fleetStatus = StatusBox("Fleet status");
    private readonly DisplayListBox _fleetList = List("Aircraft", 280);
    private List<FsaAircraft>? _fleet;
    private List<FsaFleet> _fleets = new();
    private List<FsaAircraft> _shownAircraft = new();
    private bool _fillingFleet;

    private TabPage BuildFleetTab()
    {
        var page = new TabPage("Fleet");
        var col = Column();
        col.Controls.Add(Heading("Status"));
        col.Controls.Add(_fleetStatus);
        var f1 = Row();
        f1.Controls.Add(new Label { Text = "Fleet:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }); f1.Controls.Add(_fleetFilter);
        f1.Controls.Add(new Label { Text = "Type:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }); f1.Controls.Add(_typeFilter);
        f1.Controls.Add(new Label { Text = "Location:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }); f1.Controls.Add(_locationFilter);
        var f2 = Row();
        f2.Controls.Add(new Label { Text = "Condition:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }); f2.Controls.Add(_conditionFilter);
        f2.Controls.Add(new Label { Text = "Search:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }); f2.Controls.Add(_search);
        col.Controls.Add(f1);
        col.Controls.Add(f2);
        col.Controls.Add(Heading("Aircraft"));
        col.Controls.Add(_fleetList);
        var buttons = Row();
        var flights = new Button { Text = "&Book a flight with this aircraft", AutoSize = true };
        flights.Click += async (_, _) =>
        {
            if (SelectedAircraft() == null) { SayResult("Choose an aircraft first."); return; }
            if (!BookingOpen()) return;
            if (await CurrentAircraftAsync() is not { } a) return;
            // on hold: offer to take it off hold first (instant), then carry on with the booking
            if (FsaAircraftHoldParser.IsOnHold(a))
            {
                if (await OfferReleaseHoldAsync(a, "booked") is not { } released) return;
                a = released;
            }
            // in maintenance, booked, being sold or moving: never offer a paid pilot move for an aircraft FS Airlines will not book
            if (!a.FreeForBooking) { SayResult(NotBookableWords(a)); return; }
            // FS Airlines books only from where the pilot is: offer the move first (cost, then Yes or No)
            bool moved = false;
            string? here = _svc.Pilot?.Location;
            if (!string.IsNullOrEmpty(here) && !string.Equals(here, a.Location, StringComparison.OrdinalIgnoreCase))
            {
                var answer = await MoveToAsync(a.Location, $"{a.Registration} is at {a.Location}.");
                if (answer == null) return;   // the move failed, and said why
                moved = answer == true;
            }
            _preferAircraftId = a.Id;
            await ShowFlightsFromAsync(a.Location, moved);
        };
        var move = _moveToAircraft;
        move.Click += async (_, _) =>
        {
            if (await CurrentAircraftAsync() is not { } a) return;
            await TransferAsync(a.Location);
            UpdateMoveButtons();
            if (!_moveToAircraft.Visible) _fleetList.Focus();
        };
        _fleetList.SelectedIndexChanged += (_, _) => UpdateMoveButtons();
        var charterThis = new Button { Text = "&Charter with this aircraft", AutoSize = true };
        charterThis.Click += async (_, _) =>
        {
            if (await CurrentAircraftAsync() is not { } a) return;
            if (FsaAircraftHoldParser.IsOnHold(a))
            {
                if (await OfferReleaseHoldAsync(a, "chartered") is not { } released) return;
                a = released;
            }
            if (!a.FreeForBooking) { SayResult(NotBookableWords(a)); return; }
            // the training fleet flies training flights only, and a charter never is one
            if (FsaTraining.InTrainingFleet(a)) { SayResult($"{a.Registration} is a training aircraft, and it flies training flights only, so it cannot be chartered."); return; }
            if (_svc.Pilot is { } p && p.Location.Length > 0 && a.Location != p.Location)
            {
                SayResult($"{a.Registration} is at {a.Location} and you are at {p.Location}. Move to {a.Location} first.");
                return;
            }
            // a destination already in Find a flight's To box is used; otherwise it is asked for
            string typed = ToIcao() ?? "";
            await SafelyAsync(() => CharterBetweenAsync(null, typed.Length == 4 && !Same(typed, a.Location) ? typed : null, $"Charter with {a.Registration}", preselectId: a.Id));
        };
        buttons.Controls.Add(charterThis);
        // move the aircraft itself (the website's Transfer Aircraft: instant or standard), by default to where you are
        var moveAircraft = new Button { Text = "Mo&ve this aircraft", AutoSize = true };
        moveAircraft.Click += async (_, _) => await SafelyAsync(async () =>
        {
            if (await CurrentAircraftAsync() is not { } a) return;
            if (!a.FreeForBooking) { SayResult($"{a.Registration} is {StatusSpoken(a)}, so it cannot be moved now."); return; }
            using var chain = BeginChain();
            string here = _svc.Pilot?.Location ?? "";
            if (AskAirport($"Move {a.Registration}", $"{a.Registration} is at {a.Location}. Move it to which airport? Type its ICAO code.",
                    Same(here, a.Location) ? "" : here) is not { } to) return;
            if (!Same(a.Location, to) && !await TourAircraftOkAsync(a.Id, a.Registration, a.Location, "Move")) { SayResult($"{a.Registration} was not moved."); return; }
            await MoveAircraftToAsync(a, to);
            // instant or standard, or a move that may have gone through: show the aircraft list as it is now
            if (_svc.FleetMayHaveChanged(_fleetReadAt)) { await LoadFleetAsync(); _fleetList.Focus(); }
        });
        buttons.Controls.Add(moveAircraft);
        // repair (the website's Repair aircraft page): only for accounts that manage aircraft
        _repairAircraft.Click += async (_, _) => await SafelyAsync(RepairSelectedAircraftAsync);
        _repairAircraft.Visible = _svc.MayRepairAircraft;
        _fleetList.SelectedIndexChanged += (_, _) => _repairAircraft.Visible = _svc.MayRepairAircraft;
        buttons.Controls.Add(_repairAircraft);
        // hold (the website's Place on hold, and Release Hold on the same page): accounts that manage aircraft
        _holdAircraft.Click += async (_, _) => await SafelyAsync(HoldOrReleaseSelectedAircraftAsync);
        _fleetList.SelectedIndexChanged += (_, _) => UpdateHoldButton();
        UpdateHoldButton();
        buttons.Controls.Add(_holdAircraft);
        var details = new Button { Text = "Aircraft &details", AutoSize = true };
        details.Click += async (_, _) => await ShowAircraftDetailsAsync();
        buttons.Controls.Add(details);
        var story = new Button { Text = "Aircraft's &story", AutoSize = true };
        story.Click += async (_, _) => await SafelyAsync(ShowAircraftStoryAsync);
        buttons.Controls.Add(story);
        var refresh = new Button { Text = "&Refresh", AutoSize = true };
        refresh.Click += async (_, _) => { using var fresh = FsaCallGate.Fresh(); await LoadFleetAsync(refresh: true); };
        buttons.Controls.Add(flights); buttons.Controls.Add(move); buttons.Controls.Add(refresh);
        col.Controls.Add(buttons);
        page.Controls.Add(col);

        _conditionFilter.Items.AddRange(new object[] { "Any condition", "90 percent or better", "Below 90 percent" });
        _conditionFilter.SelectedIndex = 0;
        foreach (var c in new[] { _fleetFilter, _typeFilter, _locationFilter, _conditionFilter })
            c.SelectedIndexChanged += (_, _) => { if (!_fillingFleet) ApplyFleetFilter(); };
        _search.TextChanged += (_, _) => ApplyFleetFilter();
        _locationFilter.KeyPress += (_, e) => e.KeyChar = char.ToUpperInvariant(e.KeyChar);
        _locationFilter.Leave += (_, _) => { if (!_fillingFleet) ApplyFleetFilter(); };
        _locationFilter.KeyDown += (_, e) =>
        {
            // Enter on a typed code: the list is filled and what was found is said (the search's result)
            if (e.KeyCode != Keys.Enter || e.Modifiers != Keys.None || _locationFilter.DroppedDown) return;
            e.Handled = e.SuppressKeyPress = true;
            ApplyFleetFilter();
            if (LocationChoice() is { } at)
                SayResult(_shownAircraft.Count == 0 ? $"No aircraft at {at} with these filters." : $"{_shownAircraft.Count} aircraft at {at}.");
        };
        _fleetList.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; await ShowAircraftDetailsAsync(); } };
        return page;
    }

    private readonly Button _repairAircraft = new() { Text = "Re&pair this aircraft", AutoSize = true };
    private readonly Button _holdAircraft = new() { Text = "Place on h&old", AutoSize = true, Visible = false };

    /// <summary>"Place on hold" for a free aircraft, "Take off hold" for a held one, hidden for any other aircraft
    /// (booked, in maintenance, being moved or sold, mothballed) and for accounts that do not manage aircraft.</summary>
    private void UpdateHoldButton()
    {
        var a = SelectedAircraft();
        bool held = a != null && FsaAircraftHoldParser.IsOnHold(a);
        _holdAircraft.Text = held ? "Take off h&old" : "Place on h&old";
        _holdAircraft.Visible = _svc.MayRepairAircraft && !_holdRefused && a != null && (held || a.FreeForBooking);
    }

    private bool _holdRefused;

    /// <summary>Places the selected aircraft on hold, or takes it off hold, after a Yes (No is the default). An account
    /// the website refuses is told once, and the button goes.</summary>
    private Task HoldOrReleaseSelectedAircraftAsync() => OnceAsync("hold-aircraft", false, async () =>
    {
        if (await CurrentAircraftAsync() is not { } a) return false;
        bool release = FsaAircraftHoldParser.IsOnHold(a);
        if (!release && !a.FreeForBooking) { SayResult($"{a.Registration} is {StatusSpoken(a)}, so it cannot be placed on hold now."); return false; }
        if (!await HoldOfferedAsync(a, release)) return false;
        string text = release
            ? $"Take {a.Registration} at {a.Location} off hold? It will be free for booking again."
            : $"Place {a.Registration} at {a.Location} on hold?\n\nWhile it is on hold nobody can book it. Taking it off hold is instant and costs nothing.";
        string title = release ? $"Take {a.Registration} off hold" : $"Place {a.Registration} on hold";
        if (MessageBox.Show(this, text, title, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
        {
            SayResult(release ? "Left on hold." : "Not placed on hold.");
            return false;
        }
        var (ok, message) = await _svc.SetHoldAsync(a, release);
        await LoadFleetAsync();
        UpdateHoldButton();
        FocusThenSay(_fleetList, message);   // focus first: a focus move after the result would cut it off
        return ok;
    });

    /// <summary>Whether the website offers what is wanted (a hold, or a release); says why not when it does not.</summary>
    private async Task<bool> HoldOfferedAsync(FsaAircraft a, bool release)
    {
        var (offer, error) = await _svc.HoldOfferAsync(a);
        if (offer == (release ? FsaHoldOffer.Release : FsaHoldOffer.Hold)) return true;
        if (offer == FsaHoldOffer.None && error?.Contains("could not be reached", StringComparison.OrdinalIgnoreCase) != true)
        {
            _holdRefused = true;
            UpdateHoldButton();
        }
        SayResult(offer != FsaHoldOffer.None
            ? $"{a.Registration} has changed since the list was read: it is {(offer == FsaHoldOffer.Release ? "on hold" : "not on hold")}. Refresh the Fleet tab."
            : error ?? "FS Airlines did not offer it.");
        return false;
    }

    /// <summary>
    /// Booking or chartering an aircraft that is on hold: asks whether to take it off hold first (Yes, No default) and
    /// returns the aircraft as it is now once it is off hold, so the booking carries on; null when it stays on hold.
    /// A pilot who may not release holds is told so.
    /// </summary>
    private async Task<FsaAircraft?> OfferReleaseHoldAsync(FsaAircraft a, string what)
    {
        if (!_svc.MayRepairAircraft)
        {
            SayResult($"{a.Registration} is on hold, so it cannot be {what}. Only a manager can take it off hold.");
            return null;
        }
        if (MessageBox.Show(this, $"{a.Registration} is on hold, so it cannot be {what}.\n\nTake it off hold now?",
                $"{a.Registration} is on hold", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
        {
            SayResult("Left on hold.");
            return null;
        }
        if (!await HoldOfferedAsync(a, release: true)) return null;
        var (ok, message) = await _svc.SetHoldAsync(a, release: true);
        await LoadFleetAsync();
        UpdateHoldButton();
        SayResult(message);
        if (!ok) return null;
        return SelectedAircraft() is { } now && now.Id == a.Id && now.FreeForBooking ? now : a with { StatusText = "Free For Booking" };
    }

    /// <summary>
    /// Reads the website's repair quote for the selected aircraft, names the work, the time out of service and the
    /// cheapest centre against FS Airlines' own price, and repairs only on Yes (No is the default: it costs the
    /// airline). An account that may not repair is told so once, and the button goes.
    /// </summary>
    private Task RepairSelectedAircraftAsync() => OnceAsync("repair-aircraft", false, async () =>
    {
        if (await CurrentAircraftAsync() is not { } a) return false;
        if (!a.FreeForBooking) { SayResult($"{a.Registration} is {StatusSpoken(a)}, so it cannot be repaired now."); return false; }
        var (quote, error) = await _svc.RepairQuoteAsync(a);
        if (quote?.Cheapest is not { } centre)
        {
            _repairAircraft.Visible = _svc.MayRepairAircraft;
            if (!_repairAircraft.Visible) _fleetList.Focus();
            SayResult(error ?? "FS Airlines gave no repair quote.");
            return false;
        }
        string N(long v) => v.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        string own = quote.Centres.FirstOrDefault(c => c.IsFsa) is { } fsa && !centre.IsFsa ? $" FS Airlines' own service would cost {N(fsa.Cost)} v$." : "";
        string text = $"{a.Registration} at {a.Location} is at {quote.ConditionPercent.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} percent. " +
                      $"It needs: {FsaAircraftRepairParser.NeedsSpoken(quote.Needs)}; it cannot be flown meanwhile.\n\n" +
                      $"Cheapest: {centre.Line}.{own}\n" + (quote.Balance < 0 ? $"The airline is {N(-quote.Balance)} v$ in debt." : $"The airline has {N(quote.Balance)} v$.") + "\n\n" +
                      $"Repair {a.Registration} for {N(centre.Cost)} v$?";
        if (MessageBox.Show(this, text, $"Repair {a.Registration}", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
        {
            SayResult("Not repaired.");
            return false;
        }
        var (ok, message) = await _svc.RepairAircraftAsync(a, centre);
        await LoadFleetAsync();
        FocusThenSay(_fleetList, message);   // focus first: a focus move after the result would cut it off
        return ok;
    });

    private FsaAircraft? SelectedAircraft() =>
        _fleetList.SelectedIndex >= 0 && _fleetList.SelectedIndex < _shownAircraft.Count ? _shownAircraft[_fleetList.SelectedIndex] : null;

    private DateTime _fleetAt = DateTime.MinValue;
    /// <summary>When the list shown came from FS Airlines (it can be a kept answer older than <see cref="_fleetAt"/>).</summary>
    private DateTime _fleetReadAt = DateTime.MinValue;

    /// <summary>How long the Fleet tab's list is shown before opening the tab reads it again: other pilots move
    /// aircraft during the day.</summary>
    private static readonly TimeSpan FleetShownFor = TimeSpan.FromMinutes(30);

    /// <summary>Loads the fleet. A reload keeps the pilot's filters, search and selected aircraft.</summary>
    private async Task LoadFleetAsync(bool refresh = false)
    {
        // one load at a time: a second one asked for meanwhile (Refresh pressed twice, the tab opened during a
        // reload) runs once this one is done, instead of two refilling the filters over each other
        if (_loadingFleet) { _fleetLoadAgain = true; _fleetLoadAgainRefresh |= refresh; return; }
        _loadingFleet = true;
        try { await LoadFleetCoreAsync(refresh); }
        finally { _loadingFleet = false; }
        if (_fleetLoadAgain && !IsDisposed)
        {
            bool again = _fleetLoadAgainRefresh;
            _fleetLoadAgain = _fleetLoadAgainRefresh = false;
            await LoadFleetAsync(again);
        }
    }

    private bool _loadingFleet, _fleetLoadAgain, _fleetLoadAgainRefresh;

    /// <summary>A filter's choices, changed only when they differ: the same list is left alone (a combo cleared and
    /// refilled under the focus is read out again, once at its first choice and once back at the pilot's), and a
    /// changed one keeps the pilot's choice, set once.</summary>
    private static void SetFilterChoices(ComboBox combo, List<string> items)
    {
        if (combo.Items.Count == items.Count && combo.Items.Cast<object>().Select(o => o as string).SequenceEqual(items))
        {
            if (combo.SelectedIndex < 0 && items.Count > 0) combo.SelectedIndex = 0;
            return;
        }
        string? keep = combo.SelectedItem as string;
        combo.BeginUpdate();
        try
        {
            combo.Items.Clear();
            combo.Items.AddRange(items.Cast<object>().ToArray());
            int k = keep == null ? -1 : items.IndexOf(keep);
            if (items.Count > 0) combo.SelectedIndex = k > 0 ? k : 0;
        }
        finally { combo.EndUpdate(); }
    }

    private async Task LoadFleetCoreAsync(bool refresh)
    {
        int? keepId = SelectedAircraft()?.Id;
        _fleetStatus.Text = "Loading fleet...";
        _fleet = await _svc.FleetListAsync(refresh);
        _fleetAt = DateTime.UtcNow;
        _fleetReadAt = _svc.AircraftReadAtUtc;
        if (_svc.HasLogin) await _svc.TypesAsync();   // exact variant names (one page, cached a week)
        _fleets = await _svc.FleetsAsync() ?? new List<FsaFleet>();
        if (_fleet != null && _fleet.Any(a => a.FleetId > 0 && _fleets.All(f => f.Id != a.FleetId)))
            _fleets = await _svc.FleetsAsync(refresh: true) ?? _fleets;   // a fleet added since the kept list
        if (_fleet == null) { _fleetStatus.Text = "Could not load the fleet from FS Airlines."; return; }
        if (_svc.Pilot == null && _svc.HasLogin) await _svc.EnsureLoginAsync();
        _fillingFleet = true;
        try
        {
            var fleetNames = new List<string> { "All fleets" };
            fleetNames.AddRange(_fleets.OrderBy(f => f.Name).Select(f => f.Name));
            SetFilterChoices(_fleetFilter, fleetNames);
            var typeNames = new List<string> { "All types" };
            typeNames.AddRange(_fleet.Select(_svc.TypeName).Distinct().OrderBy(x => x));
            SetFilterChoices(_typeFilter, typeNames);
        }
        finally { _fillingFleet = false; }
        ApplyFleetFilter();
        SelectAircraft(keepId);
        _fleetStatus.Text = $"{_fleet.Count} aircraft in {_fleets.Count} fleets.";
    }

    private void SelectAircraft(int? id)
    {
        int i = id is int v ? _shownAircraft.FindIndex(a => a.Id == v) : -1;
        if (i >= 0) _fleetList.SelectedIndex = i;
    }

    /// <summary>
    /// The selected aircraft as FS Airlines has it NOW, for an action that depends on where it is (move to it, book
    /// or charter with it): the list may be up to half an hour old, and moving the pilot costs money. Reads the
    /// fleet once (one call), updates the list, and says so when the aircraft has moved since.
    /// </summary>
    private async Task<FsaAircraft?> CurrentAircraftAsync()
    {
        if (SelectedAircraft() is not { } shown) { SayResult("Choose an aircraft first."); return null; }
        // no airline flight has started or ended since the list was loaded (the Flight Monitor is watched for free):
        // the aircraft is where the list says, without asking FS Airlines
        if (!_svc.FleetMayHaveChanged(_fleetReadAt)) return shown;
        List<FsaAircraft>? now;
        using (FsaCallGate.Fresh()) now = await _svc.FleetListAsync(refresh: true);
        if (IsDisposed) return null;
        var a = now?.FirstOrDefault(x => x.Id == shown.Id);
        if (now == null || a == null) return shown;   // could not read it: act on what is shown, as before
        _fleet = now;
        _fleetAt = DateTime.UtcNow;
        _fleetReadAt = _svc.AircraftReadAtUtc;
        if (!string.Equals(a.Location, shown.Location, StringComparison.OrdinalIgnoreCase))
        {
            ApplyFleetFilter();
            SelectAircraft(a.Id);
            _fleetStatus.Text = $"{a.Registration} has moved to {a.Location} since the list was loaded.";
            SayResult(_fleetStatus.Text);
        }
        return a;
    }

    private void ApplyFleetFilter()
    {
        if (_fleet == null) return;
        string? fleetName = _fleetFilter.SelectedIndex > 0 ? _fleetFilter.SelectedItem as string : null;
        int? fleetId = fleetName != null ? _fleets.FirstOrDefault(f => f.Name == fleetName)?.Id : null;
        string? type = _typeFilter.SelectedIndex > 0 ? _typeFilter.SelectedItem as string : null;
        var narrowed = _fleet
            .Where(a => fleetId == null || a.FleetId == fleetId)
            .Where(a => type == null || _svc.TypeName(a) == type)
            .Where(a => _conditionFilter.SelectedIndex switch { 1 => a.Condition >= 90, 2 => a.Condition < 90, _ => true })
            .ToList();
        // Location offers only the airports where those aircraft are now (a type chosen: just its airports)
        SetLocationChoices(FsaFleetPlaces.Choices(narrowed, _svc.Pilot?.Location));
        string? location = LocationChoice();
        string q = _search.Text.Trim();
        _shownAircraft = narrowed
            .Where(a => location == null || string.Equals(a.Location, location, StringComparison.OrdinalIgnoreCase))
            .Where(a => q.Length == 0 || a.Registration.Contains(q, StringComparison.OrdinalIgnoreCase) || a.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                        || a.Location.Contains(q, StringComparison.OrdinalIgnoreCase) || a.Icao.Contains(q, StringComparison.OrdinalIgnoreCase)
                        || _svc.TypeName(a).Contains(q, StringComparison.OrdinalIgnoreCase))
            .OrderBy(a => a.Location).ThenBy(a => a.Registration)
            .ToList();
        var fleetNames = _fleets.ToDictionary(f => f.Id, f => f.Name);
        _fleetList.SetLines(_shownAircraft.Select(a =>
            FormattableString.Invariant($"{a.Registration}, {_svc.TypeName(a)}{(a.Name.Length > 0 ? $" \"{a.Name}\"" : "")}, at {a.Location}, condition {a.Condition:0} percent{FsaAircraftHealth.ListNote(a.Condition)}") +
            (fleetNames.TryGetValue(a.FleetId, out var fn) ? $", {fn}" : a.FleetName.Length > 0 ? $", {a.FleetName}" : "") +
            FleetExtras(a)).ToList());
        _fleetList.AccessibleName = $"Aircraft, {_shownAircraft.Count} found";
        UpdateMoveButtons();
    }

    /// <summary>The Location filter's choices, changed only when they differ (a combo refilled under the focus is
    /// read out again); the pilot's airport is kept when it is still offered, else it goes back to Anywhere.</summary>
    private void SetLocationChoices(List<string> items)
    {
        var box = _locationFilter;
        // a code typed into the box (not one of the choices) is kept as typed
        string typed = box.SelectedIndex < 0 ? box.Text.Trim() : "";
        if (box.Items.Count == items.Count && box.Items.Cast<object>().Select(o => o as string).SequenceEqual(items))
        {
            if (box.SelectedIndex < 0 && typed.Length == 0 && items.Count > 0) { _fillingFleet = true; try { box.SelectedIndex = 0; } finally { _fillingFleet = false; } }
            return;
        }
        string? keep = box.SelectedItem as string;
        bool was = _fillingFleet;
        _fillingFleet = true;
        box.BeginUpdate();
        try
        {
            box.Items.Clear();
            box.Items.AddRange(items.Cast<object>().ToArray());
            int i = typed.Length > 0 ? items.FindIndex(x => string.Equals(FsaFleetPlaces.AirportOf(x), FsaFleetPlaces.AirportOf(typed), StringComparison.OrdinalIgnoreCase)) : -2;
            if (i >= 0) box.SelectedIndex = i;
            else if (i == -1) box.Text = typed;
            else if (items.Count > 0) box.SelectedIndex = FsaFleetPlaces.KeepIndex(items, keep);
        }
        finally { box.EndUpdate(); _fillingFleet = was; }
    }

    /// <summary>The airport the Location box stands for: the choice, or a code typed into it; null for Anywhere.</summary>
    private string? LocationChoice()
    {
        string text = _locationFilter.SelectedIndex >= 0 ? _locationFilter.SelectedItem as string ?? "" : _locationFilter.Text.Trim();
        return FsaFleetPlaces.AirportOf(text)?.Trim().ToUpperInvariant() is { Length: > 0 } a ? a : null;
    }

    /// <summary>What the export adds to an aircraft's line: its status when it is not free to book, and when it last
    /// flew. Nothing for an aircraft from the API's list that is free (as before).</summary>
    private static string FleetExtras(FsaAircraft a)
    {
        string s = a.FreeForBooking ? "" : $", {StatusSpoken(a)}";
        if (a.LastFlightUtc is { } last)
        {
            int d = (int)(DateTime.UtcNow - last).TotalDays;
            s += d <= 0 ? ", last flew today" : d == 1 ? ", last flew yesterday" : $", last flew {d} days ago";
        }
        return s;
    }

    /// <summary>One at a time: a second Enter while the first is read would ask FS Airlines twice.</summary>
    private Task ShowAircraftDetailsAsync() => OnceAsync("aircraft-details", false, async () => { await ShowAircraftDetailsCoreAsync(); return true; });

    private async Task ShowAircraftDetailsCoreAsync()
    {
        if (SelectedAircraft() is not { } a) { SayResult("Choose an aircraft first."); return; }
        _fleetStatus.Text = $"Loading {a.Registration}...";
        var lines = await _svc.AircraftDetailsAsync(a);
        _fleetStatus.Text = $"{_fleet?.Count ?? 0} aircraft.";
        using var dlg = new FsaPickDialog($"{a.Registration} details", "Details", lines, "&Close");
        dlg.ShowDialog(this);
    }

    /// <summary>
    /// The selected aircraft's story (FsaAircraftStory): what the fleet list says of it and what the airline's kept
    /// logbook holds for its aircraft id, with airport names and positions from the navigation database when there
    /// is one. No FS Airlines call of its own: the fleet list shown and the kept logbook. The database is read off
    /// the window's thread. Nothing is spoken: the window opens on the first line, which the screen reader reads.
    /// </summary>
    private async Task ShowAircraftStoryAsync()
    {
        if (SelectedAircraft() is not { } a) { SayResult("Choose an aircraft first."); return; }
        int shownCount = _fleet?.Count ?? 0;
        _fleetStatus.Text = $"Reading the story of {a.Registration}...";
        List<string> lines;
        try
        {
            // the kept logbook as it is: a story is no reason to spend an FS Airlines call on a fresher one (asked for
            // only when nothing has been kept yet)
            var log = _svc.Api.ParseKeptAirlineLog() ?? await _svc.AirlineLogAsync();
            string fleetName = _fleets.FirstOrDefault(f => f.Id == a.FleetId)?.Name ?? a.FleetName;
            var db = _svc.Airports;
            var codes = (log ?? new List<FsaAirlineFlight>()).Where(f => f.AircraftId == a.Id)
                .SelectMany(f => new[] { f.Dep, f.Arr }).Append(a.Location)
                .Select(c => c.Trim().ToUpperInvariant()).Where(c => c.Length > 0).Distinct().ToList();
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            IReadOnlyDictionary<string, (double lat, double lon)>? positions = null;
            if (db != null)
                await Task.Run(() =>
                {
                    positions = db.AllPositions();
                    foreach (var c in codes) names[c] = FsAirlinesService.AirportName(db, c);
                });
            var places = new AircraftStoryPlaces(
                c => names.TryGetValue(c, out var n) ? n : c,
                c => positions != null && positions.TryGetValue(c, out var p) ? p : null,
                FsaChallenges.CountryForCount,
                FsaChallenges.ContinentOf);
            lines = FsaAircraftStory.Lines(a, _svc.TypeName(a), fleetName, log, DateTime.UtcNow, places);
        }
        finally { _fleetStatus.Text = $"{shownCount} aircraft."; }
        using var dlg = new FsaPickDialog($"The story of {a.Registration}", "Story", lines, "", showOk: false, cancelText: "&Close");
        dlg.ShowDialog(this);
    }

    /// <summary>
    /// The schedule from one airport (Fleet's "Book a flight with this aircraft", after it offered the move). FS
    /// Airlines lets a pilot book only from where they are, so for an airport elsewhere (the pilot said No to the
    /// move) "Only flights I can book now" is switched off (its list holds only the pilot's own airport) and the
    /// pilot is told to move there first. <paramref name="justMoved"/> reloads the bookable list for the new airport.
    /// Never silently shows another airport.
    /// </summary>
    private async Task ShowFlightsFromAsync(string? icao, bool justMoved = false)
    {
        if (string.IsNullOrEmpty(icao)) { SayResult("Choose an aircraft first."); return; }
        if (!ShowBook(ScheduledKind)) return;
        string? here = _svc.Pilot?.Location;
        bool away = !string.IsNullOrEmpty(here) && !string.Equals(here, icao, StringComparison.OrdinalIgnoreCase);
        if (away && _bookableOnly.Checked)
        {
            _quietBookableToggle = true;
            try { _bookableOnly.Checked = false; }
            finally { _quietBookableToggle = false; }
            await LoadRoutesAsync();
        }
        else if (_routes == null || justMoved) await LoadRoutesAsync();
        if (IsDisposed) return;
        int i = _from.Items.IndexOf(icao);
        if (i < 0 && string.Equals(here, icao, StringComparison.OrdinalIgnoreCase)) i = 1;
        if (i < 0)
        {
            _bookStatus.Text = $"The airline has no scheduled flights from {icao}.";
            SayResult(_bookStatus.Text);
            return;
        }
        ClearTo();   // every flight from there, whatever destination was in To
        _from.SelectedIndex = i;
        ApplyTypedAirports(force: true);
        _routeList.Focus();
        if (justMoved) _announcer.AnnounceWithQueue($"Moved to {icao}.");
        else if (away)
        {
            // queued, so it follows the screen reader's read-out of the list it has just moved to
            _bookStatus.Text = $"Flights from {icao}. You are at {here}: move to {icao} before you book one.";
            _announcer.AnnounceWithQueue(_bookStatus.Text);
        }
    }

    private bool _quietBookableToggle;

    // =====================================================================
    // Reports tab
    // =====================================================================

    private readonly TextBox _reportStatus = StatusBox("Logbook status");
    private readonly DisplayListBox _reportList = List("Recent flights", 200);
    private readonly DisplayListBox _reportDetail = List("Report", 220);
    private List<FsaReportSummary>? _reports;

    /// <summary>Logbook: the pilot's career, then their recent flights and the report of the one chosen.</summary>
    private TabPage BuildLogbookTab()
    {
        var page = new TabPage("Logbook");
        var col = Column();
        col.Controls.Add(Heading("Status"));
        col.Controls.Add(_reportStatus);
        col.Controls.Add(Heading("My career"));
        col.Controls.Add(_careerList);
        col.Controls.Add(Heading("Recent flights (Enter opens the report)"));
        col.Controls.Add(_reportList);
        col.Controls.Add(Heading("Report"));
        col.Controls.Add(_reportDetail);
        var refresh = new Button { Text = "&Refresh", AutoSize = true };
        refresh.Click += async (_, _) => { using var fresh = FsaCallGate.Fresh(); await LoadCareerAsync(); await LoadReportsAsync(); };
        var record = Row();
        record.Controls.Add(refresh);
        var all = new Button { Text = "All f&lights", AutoSize = true };
        all.Click += async (_, _) => await OnceAsync("all-flights", false, async () => { await ShowAllFlightsAsync(); return true; });
        record.Controls.Add(all);
        var passport = new Button { Text = "&Passport", AutoSize = true };
        passport.Click += async (_, _) => await ShowRecordAsync("Passport", "Countries you have flown to",
            h => FsaPassport.PassportLines(h, FsaChallenges.CountryForCount, AirportLabel));
        var airports = new Button { Text = "Airports &visited", AutoSize = true };
        airports.Click += async (_, _) => await ShowRecordAsync("Airports visited", "Airports you have flown to or from",
            h => FsaPassport.AirportLines(h, AirportLabel));
        var types = new Button { Text = "Aircraft &types", AutoSize = true };
        types.Click += async (_, _) => await ShowRecordAsync("Aircraft types", "Your hours on each type",
            h => FsaPassport.TypeLines(h, DateTime.UtcNow, FsaLiveTracker.ShortTypeName));
        record.Controls.Add(passport); record.Controls.Add(airports); record.Controls.Add(types);
        col.Controls.Add(record);
        page.Controls.Add(col);
        _reportList.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; await OpenReportAsync(); } };
        _reportList.DoubleClick += async (_, _) => await OpenReportAsync();
        return page;
    }

    private async Task LoadReportsAsync()
    {
        _reportStatus.Text = "Loading...";
        var login = await _svc.EnsureLoginAsync();
        if (!login.Ok) { _reportStatus.Text = login.Explain() + "."; return; }
        var r = await _svc.Api.GetFlightReportsAsync(login.Data!.PilotId, 20);
        if (!r.Ok || r.Data == null) { _reportStatus.Text = r.Status == "NOT FOUND" ? "No flight reports yet." : r.Explain() + "."; return; }
        _reports = r.Data;
        _reportList.SetLines(_reports.Select(x =>
            $"{(x.When is DateTime t ? t.ToLocalTime().ToString("d MMM", CultureInfo.InvariantCulture) + ", " : "")}{x.Number}, {x.Dep} to {x.Arr}" +
            (x.PlannedArr.Length > 0 && x.PlannedArr != x.Arr ? $" (planned {x.PlannedArr})" : "") +
            FormattableString.Invariant($", rating {x.Rating:0.#} percent, {AircraftTypes.Name(x.AircraftType)}")).ToList());
        _reportList.AccessibleName = $"Recent flights, {_reports.Count}";
        _reportStatus.Text = $"{_reports.Count} recent flights.";
    }

    /// <summary>One at a time: a second Enter while the first is read would ask FS Airlines twice.</summary>
    private Task OpenReportAsync() => OnceAsync("open-report", false, async () => { await OpenReportCoreAsync(); return true; });

    private async Task OpenReportCoreAsync()
    {
        if (_reports == null || _reportList.SelectedIndex < 0 || _reportList.SelectedIndex >= _reports.Count) return;
        var summary = _reports[_reportList.SelectedIndex];
        var r = await _svc.Api.GetReportDetailAsync(summary.Id);
        if (!r.Ok || r.Data is not { } d) { SayResult(r.Explain()); return; }
        _reportDetail.SetLines(ReportLines(d));
        _reportDetail.AccessibleName = $"Report for {d.Number}";
        _reportDetail.Focus();
        if (_reportDetail.Items.Count > 0) _reportDetail.SelectedIndex = 0;
    }

    /// <summary>A flight report, one fact a line (the Logbook's report and the Flight tab's last flight).</summary>
    private static List<string> ReportLines(FsaReportDetail d)
    {
        var lines = new List<string>();
        // the policy check first: a report that broke the airline's policy says so before anything else
        if (FsaPolicy.Check(d.LandingVs, FsAirlinesService.HardLandingLimitFpm, d.RatingReasons, overweight: false, submitted: true) is { } policy)
            lines.Add(policy);
        lines.AddRange(new[]
        {
            $"{d.Number}, {d.Dep} to {d.Arr}" + (d.PlannedArr.Length > 0 && d.PlannedArr != d.Arr ? $", planned {d.PlannedArr}" : ""),
            FormattableString.Invariant($"Rating {d.Rating:0.#} percent"),
        });
        lines.AddRange(d.RatingReasons.Count == 0 ? new[] { "No penalties" } : d.RatingReasons.Select(x => "Penalty or event: " + x));
        if (d.LandingVs is int vs) lines.Add($"Touchdown {Math.Abs(vs)} feet per minute");
        lines.Add(FormattableString.Invariant($"Flight time {d.Hours:0.0} hours, distance {d.Distance:0} nautical miles"));
        lines.Add(FormattableString.Invariant($"Passengers {d.Passengers}, cargo {FsaWeight.Text(d.CargoKg)}"));
        lines.Add(FormattableString.Invariant($"Fuel used {FsaWeight.Text(d.FuelUsed)}"));
        lines.Add(FormattableString.Invariant($"Salary {d.Salary:N0} v$, profit {d.Profit:N0} v$"));
        if (d.SimRate > 0) lines.Add(FormattableString.Invariant($"Sim rate {d.SimRate:0.##}"));
        if (d.Cheat) lines.Add("Flagged for review by FS Airlines");
        if (d.Comment.Length > 0) lines.Add("Comment: " + d.Comment);
        foreach (var (label, value) in d.Extra.Take(25)) lines.Add($"{label}: {value}");
        return lines;
    }

    // ---------------- formatting ----------------

    internal static string Hhmm(int t) => t < 0 ? "--:--" : FormattableString.Invariant($"{t / 100:00}:{t % 100:00}");

    /// <summary>Spelled out ("3 hours 45 minutes", "1 hour"): "3 h 45" reads as "3 h 45" through a screen reader.</summary>
    internal static string Duration(int minutes) => minutes <= 0 ? "unknown length" : FsaOnTime.Span(minutes);

    internal static string DaysText(string days)
    {
        if (days.Length == 0 || days == "1234567") return "daily";
        string[] names = { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" };
        return string.Join(" ", days.Where(char.IsDigit).Select(c => c - '1').Where(i => i is >= 0 and < 7).Select(i => names[i]));
    }
}

/// <summary>Which lines of a pick list a typed search keeps: every word typed must be somewhere in the line, in any
/// order, upper or lower case alike ("320 egll" finds "A320neo, G-ABCD, at Heathrow (EGLL)").</summary>
internal static class FsaPickFilter
{
    /// <summary>The indexes (into <paramref name="items"/>) of the lines that match, in their own order; all of
    /// them for an empty search.</summary>
    public static List<int> Matches(IReadOnlyList<string> items, string? search)
    {
        var words = (search ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var found = new List<int>(items.Count);
        for (int i = 0; i < items.Count; i++)
            if (words.All(w => items[i].Contains(w, StringComparison.OrdinalIgnoreCase))) found.Add(i);
        return found;
    }
}

/// <summary>
/// A one-list chooser (OK / Cancel), Enter picks. Focus opens on the list. A list of <see cref="FindFrom"/> lines or
/// more has a Find box (one Shift+Tab back from the list): typing in it narrows the list a moment later, Down arrow
/// goes into the list, Escape empties the box (and cancels the dialog when it is already empty). Nothing is spoken
/// while typing; with no line left the list holds the one line "No matches". <see cref="ChosenIndex"/> is always
/// the line's place in the list as it was given, whatever the search shows.
/// </summary>
internal sealed class FsaPickDialog : Form
{
    /// <summary>The fewest lines for which the Find box is there: a short list is quicker by arrow.</summary>
    internal const int FindFrom = 8;
    internal const string NoMatches = "No matches";

    private readonly DisplayListBox _list;
    private IReadOnlyList<string> _items;
    private string _listName;
    private readonly string? _note;
    private readonly Button _ok;
    private readonly Func<int, string>? _okTextFor;
    private readonly TextBox? _find;
    private readonly System.Windows.Forms.Timer? _findTimer;
    /// <summary>For each row shown, its index in the items given; -1 for a row that is not a choice (the note, "No matches").</summary>
    private List<int> _rows = new();

    /// <summary>The chosen line's index in the items given to the dialog; -1 when the cursor is on no choice.</summary>
    public int ChosenIndex => _list.SelectedIndex >= 0 && _list.SelectedIndex < _rows.Count ? _rows[_list.SelectedIndex] : -1;

    /// <param name="extra">More buttons after the main one, each closing the window with its own result (Retry,
    /// Ignore...): other ways on from the same step. <paramref name="showOk"/> false leaves only those (a list that is
    /// just a message).</param>
    /// <param name="note">A sentence to read before choosing: the list's first line (not a choice), and read with
    /// the list's name when the dialog opens.</param>
    /// <param name="sort">A Sort combo box under the Find box: its choices, the one in force, and what the list
    /// becomes for a choice (the lines, in the new order, and the list's name). The list is changed in place.</param>
    /// <param name="okTextFor">The main button's text for the line the cursor is on (its index in the items now
    /// shown), when it depends on the line.</param>
    public FsaPickDialog(string title, string listName, IReadOnlyList<string> items, string okText, int initialIndex = 0,
        IReadOnlyList<(string text, DialogResult result)>? extra = null, bool showOk = true, string cancelText = "Cancel", string? note = null,
        (IReadOnlyList<string> choices, int selected, Func<int, (IReadOnlyList<string> items, string listName)> apply)? sort = null,
        Func<int, string>? okTextFor = null)
    {
        _okTextFor = okTextFor;
        _ok = new Button { Text = okText, DialogResult = DialogResult.OK, Dock = DockStyle.Bottom, Visible = showOk };
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(640, 360);
        _items = items;
        _listName = listName;
        _note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        _list = new DisplayListBox { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 10f) };
        ShowRows(Enumerable.Range(0, items.Count).ToList(), initialIndex >= 0 && initialIndex < items.Count ? initialIndex : 0);
        var ok = _ok;
        var cancel = new Button { Text = cancelText, DialogResult = DialogResult.Cancel, Dock = DockStyle.Bottom };
        Controls.Add(_list);
        if (sort is { } so)
        {
            // straight after the list in the Tab order, drawn between the Find box and the list
            var sortLabel = new Label { Text = "&Sort:", AutoSize = true, Dock = DockStyle.Left, Padding = new Padding(4, 6, 4, 0), TabIndex = 0 };
            var sortBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, AccessibleName = "Sort", TabIndex = 1 };
            sortBox.Items.AddRange(so.choices.Cast<object>().ToArray());
            sortBox.SelectedIndex = Math.Clamp(so.selected, 0, so.choices.Count - 1);
            sortBox.SelectedIndexChanged += (_, _) =>
            {
                (_items, _listName) = so.apply(sortBox.SelectedIndex);
                _findTimer?.Stop();
                ShowRows(_find != null ? FsaPickFilter.Matches(_items, _find.Text) : Enumerable.Range(0, _items.Count).ToList(), -1);
            };
            var sortRow = new Panel { Dock = DockStyle.Top, Height = sortBox.PreferredHeight + 6, Padding = new Padding(0, 2, 4, 2) };
            sortRow.Controls.Add(sortBox);
            sortRow.Controls.Add(sortLabel);
            Controls.Add(sortRow);
        }
        _list.SelectedIndexChanged += (_, _) => UpdateOkText();
        UpdateOkText();
        Controls.Add(ok);
        foreach (var (text, result) in extra ?? Array.Empty<(string, DialogResult)>())
            Controls.Add(new Button { Text = text, DialogResult = result, Dock = DockStyle.Bottom });
        Controls.Add(cancel);
        if (showOk) AcceptButton = ok;
        CancelButton = cancel;

        if (items.Count >= FindFrom)
        {
            // added last: the last place in the Tab order, so focus still opens on the list and the box is one
            // Shift+Tab back from it (it is drawn above the list all the same)
            var label = new Label { Text = "&Find:", AutoSize = true, Dock = DockStyle.Left, Padding = new Padding(4, 6, 4, 0), TabIndex = 0 };
            _find = new TextBox { Dock = DockStyle.Fill, AccessibleName = "Find", AccessibleDescription = "Type to narrow the list. Down arrow goes to the list.", TabIndex = 1 };
            var row = new Panel { Dock = DockStyle.Top, Height = _find.PreferredHeight + 6, Padding = new Padding(0, 2, 4, 2) };
            row.Controls.Add(_find);
            row.Controls.Add(label);
            Controls.Add(row);
            _findTimer = new System.Windows.Forms.Timer { Interval = 350 };
            _findTimer.Tick += (_, _) => ApplyFind();
            _find.TextChanged += (_, _) => { _findTimer.Stop(); _findTimer.Start(); };
            _find.KeyDown += (_, e) =>
            {
                if (e.KeyCode != Keys.Down || e.Alt || e.Control) return;
                e.Handled = e.SuppressKeyPress = true;
                ApplyFind();
                _list.Focus();
            };
            Disposed += (_, _) => _findTimer.Dispose();
        }
    }

    /// <summary>Escape in a Find box with text in it empties the box (the whole list is back); only in an empty box,
    /// or anywhere else, does it cancel. Enter picks from the list as the search stands now, not as it stood a
    /// moment before the last key.</summary>
    protected override bool ProcessDialogKey(Keys keyData)
    {
        if (_find != null && _find.Focused)
        {
            if (keyData == Keys.Escape && _find.Text.Length > 0)
            {
                _find.Clear();
                ApplyFind();
                return true;
            }
            if (keyData == Keys.Enter) ApplyFind();
        }
        return base.ProcessDialogKey(keyData);
    }

    private void UpdateOkText()
    {
        if (_okTextFor == null || ChosenIndex < 0) return;
        string text = _okTextFor(ChosenIndex);
        if (_ok.Text != text) _ok.Text = text;
    }

    /// <summary>The main button on a line that is not a choice (the note, "No matches") does not close the dialog.</summary>
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (DialogResult == DialogResult.OK && ChosenIndex < 0 && _list.SelectedIndex >= 0 && _items.Count > 0)
        {
            e.Cancel = true;
            DialogResult = DialogResult.None;
        }
        base.OnFormClosing(e);
    }

    private void ApplyFind()
    {
        _findTimer?.Stop();
        if (_find == null) return;
        int keep = ChosenIndex;
        ShowRows(FsaPickFilter.Matches(_items, _find.Text), keep);
    }

    /// <summary>Fills the list with these lines of the items (and the note first, "No matches" when none), the
    /// cursor on <paramref name="select"/> when it is among them, else on the first choice.</summary>
    private void ShowRows(List<int> matches, int select)
    {
        var rows = new List<int>();
        var lines = new List<string>();
        if (_note != null) { rows.Add(-1); lines.Add(_note); }
        foreach (int i in matches) { rows.Add(i); lines.Add(_items[i]); }
        if (matches.Count == 0 && _items.Count > 0) { rows.Add(-1); lines.Add(NoMatches); }
        _rows = rows;
        _list.SetLines(lines);
        while (_list.Items.Count > lines.Count) _list.Items.RemoveAt(_list.Items.Count - 1);   // (SetLines leaves an emptied list alone)
        _list.AccessibleName = (_note != null ? _note + " " : "") + $"{_listName}, {matches.Count}";
        if (lines.Count == 0) return;
        int at = rows.IndexOf(select >= 0 ? select : int.MinValue);
        if (at < 0) at = rows.FindIndex(r => r >= 0);
        if (at < 0) at = lines.Count - 1;   // only "No matches"
        if (_list.SelectedIndex != at) _list.SelectedIndex = at;
    }

    /// <summary>For tests: the lines the list shows now.</summary>
    internal IReadOnlyList<string> ShownLines => _list.Items.Cast<object>().Select(o => o?.ToString() ?? "").ToList();

    /// <summary>For tests: what typing this in the Find box leaves (applied at once, no waiting).</summary>
    internal void FindNow(string text)
    {
        if (_find == null) return;
        _find.Text = text;
        ApplyFind();
    }

    internal bool HasFind => _find != null;

    /// <summary>For tests: the cursor on this shown row.</summary>
    internal void SelectShownRow(int row) => _list.SelectedIndex = row;
}

/// <summary>A read-only list of lines with an OK button: news the pilot reads line by line, at their own pace.</summary>
internal sealed class FsaNoticeDialog : Form
{
    public FsaNoticeDialog(string title, string listName, IReadOnlyList<string> lines)
    {
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(640, 360);
        var list = new DisplayListBox { Dock = DockStyle.Fill, AccessibleName = $"{listName}, {lines.Count}", Font = new Font("Segoe UI", 10f) };
        list.SetLines(lines);
        if (lines.Count > 0) list.SelectedIndex = 0;
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Dock = DockStyle.Bottom };
        Controls.Add(list);
        Controls.Add(ok);
        AcceptButton = ok;
        CancelButton = ok;
    }
}

/// <summary>Friendly names for the ICAO type codes the airline's fleet uses; unknown codes are spoken as they are.</summary>
internal static class AircraftTypes
{
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["A19N"] = "A319neo", ["A20N"] = "A320neo", ["A21N"] = "A321neo", ["A318"] = "A318", ["A319"] = "A319", ["A320"] = "A320", ["A321"] = "A321",
        ["A332"] = "A330-200", ["A333"] = "A330-300", ["A338"] = "A330-800", ["A339"] = "A330-900", ["A306"] = "A300-600", ["A310"] = "A310",
        ["A342"] = "A340-200", ["A343"] = "A340-300", ["A345"] = "A340-500", ["A346"] = "A340-600", ["A359"] = "A350-900", ["A35K"] = "A350-1000",
        ["A388"] = "A380", ["BCS1"] = "A220-100", ["BCS3"] = "A220-300", ["B736"] = "737-600", ["B737"] = "737-700", ["B738"] = "737-800",
        ["B739"] = "737-900", ["B37M"] = "737 MAX 7", ["B38M"] = "737 MAX 8", ["B39M"] = "737 MAX 9", ["B744"] = "747-400", ["B748"] = "747-8",
        ["B74F"] = "747 freighter", ["B752"] = "757-200", ["B753"] = "757-300", ["B762"] = "767-200", ["B763"] = "767-300", ["B764"] = "767-400",
        ["B772"] = "777-200", ["B77L"] = "777-200LR", ["B77W"] = "777-300ER", ["B788"] = "787-8", ["B789"] = "787-9", ["B78X"] = "787-10",
        ["MD11"] = "MD-11", ["CRJ7"] = "CRJ-700", ["CRJ9"] = "CRJ-900", ["CRJX"] = "CRJ-1000", ["E170"] = "E170", ["E175"] = "E175",
        ["E190"] = "E190", ["E195"] = "E195", ["DH8D"] = "Dash 8-400", ["AT76"] = "ATR 72-600", ["AT75"] = "ATR 72-500", ["C172"] = "Cessna 172",
        ["B350"] = "King Air 350", ["GLEX"] = "Global Express", ["GL5T"] = "Global 5000", ["GL7T"] = "Global 7500", ["C700"] = "Citation Longitude",
    };

    public static string Name(string icao) => string.IsNullOrEmpty(icao) ? "unknown type" : Names.TryGetValue(icao, out var n) ? $"{n} ({icao})" : icao;
}
