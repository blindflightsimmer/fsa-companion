using FsaCompanion.Accessibility;
using FsaCompanion.Forms;
using FsaCompanion.Infrastructure;
using FsaCompanion.NavData;
using FsaCompanion.Services;
using FsaCompanion.Sim;

namespace FsaCompanion;

/// <summary>
/// Puts the pieces together: speech, the SimConnect link, the optional navigation database, the FS Airlines
/// service (client reader, log watcher, penalty guard, website/API) and the main window with its hotkeys.
/// </summary>
internal sealed class CompanionApp
{
    private ScreenReaderAnnouncer _announcer = null!;
    private SimConnectManager _sim = null!;
    private FsAirlinesService _service = null!;
    private FsAirlinesForm _form = null!;
    private GlobalHotkeys? _hotkeys;
    private NavDatabase? _nav;
    private NotifyIcon? _clientTray;

    public Form CreateMainWindow()
    {
        // The service is built before any window exists, so nothing has set up the UI thread's context yet. Without
        // one, a notice raised from a worker thread (the rate-limit notice) started the speech queue's timer on a
        // thread that never runs it, and every queued sentence after that was silent until restart.
        if (SynchronizationContext.Current is not WindowsFormsSynchronizationContext)
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        _announcer = new ScreenReaderAnnouncer(IntPtr.Zero);
        Forms.DisplayListBox.Announce = text => _announcer.AnnounceImmediate(text);
        _sim = new SimConnectManager();
        _nav = NavDatabase.Find(SettingsManager.Current.NavDatabasePath);
        _service = new FsAirlinesService(_announcer, _sim, () => _nav);
        _form = new FsAirlinesForm(_service, _announcer);

        _form.SettingsRequested += OpenSettings;
        _form.Shown += (_, _) => OnStarted();
        _form.FormClosed += (_, _) => Shutdown();
        _service.ClientVisibilityChanged += UpdateClientTray;
        _sim.ConnectionChanged += connected =>
        {
            if (!connected) return;
            if (_nav == null) _nav = NavDatabase.Find(SettingsManager.Current.NavDatabasePath);   // the sim's own database, now it is known
            _service.Refresh();
        };
        return _form;
    }

    private void OnStarted()
    {
        // the client first, so it is up (and logged in) by the time the service looks for it
        if (SettingsManager.Current.FsAirlinesStartClient)
        {
            var (started, note) = FsaClientLauncher.Start(SettingsManager.Current.FsAirlinesClientAutoLogin, SettingsManager.Current.FsAirlinesClientReadOnlyFuel, SettingsManager.Current.FsAirlinesClientAutosaveOff);
            if (started) _announcer.AnnounceWithQueue("Starting the FS Airlines client.");
            if (note != null) _announcer.AnnounceWithQueue(note);
        }
        _service.Start();
        _sim.Start();
        ApplyHotkeys(announceProblems: true);

        if (SettingsManager.Current.CheckForUpdates) _ = AnnounceUpdateAsync();
        if (SettingsManager.Current.SpeakWelcome && _service.HasLogin) _ = AnnounceWelcomeAsync();
        if (_service.HasLogin) _ = AnnounceActivityReminderAsync();
        if (_service.HasLogin) _ = AnnounceCompetitionAsync();
        if (_service.HasLogin && !SettingsManager.Current.TrainingWelcomeDismissed) _ = OfferTrainingIfNewAsync();

        // the first start after an update says so (the update closed the app and started the new one by itself)
        string last = SettingsManager.Current.LastRunVersion;
        if (last != AppPaths.Version)
        {
            if (last.Length > 0 && UpdateChecker.IsNewer(AppPaths.Version, last))
                _announcer.AnnounceWithQueue($"FSA Companion updated to version {AppPaths.Version}. Help, What's new lists the changes.");
            SettingsManager.Current.LastRunVersion = AppPaths.Version;
            SettingsManager.Save();
        }

        if (!SettingsManager.Current.FirstRunDone)
        {
            SettingsManager.Current.FirstRunDone = true;
            SettingsManager.Save();
            // first launch: open Settings so the sign-in is the first thing the pilot sees
            if (string.IsNullOrWhiteSpace(SettingsManager.Current.FsAirlinesUsername)) _form.BeginInvoke(new Action(OpenSettings));
        }
    }

    /// <summary>At start-up: offers to install a newer release (the window asks, Yes installs and restarts);
    /// silent when there is none, and on any failure.</summary>
    private async Task AnnounceUpdateAsync()
    {
        await Task.Delay(5000);   // after the window and any first-run Settings have been read out
        var r = await UpdateChecker.CheckAsync();
        if (r.Ok && r.Newer && !_form.IsDisposed) await _form.OfferUpdateAsync(r);
    }

    /// <summary>At start-up: "Pilot location is East Midlands, EGNX. Congratulations Gus, leading the standings this
    /// week!" Queued, so it follows the window's own read-out; silent when neither half could be fetched.</summary>
    private async Task AnnounceWelcomeAsync()
    {
        try
        {
            await Task.Delay(1500);   // let the screen reader read the window first
            var login = await _service.EnsureLoginAsync();
            var flights = await _service.Api.GetAirlineFlightsAsync(500);
            if (_form.IsDisposed) return;
            string? icao = login.Ok ? login.Data!.Location : null;
            string? name = icao is { Length: > 0 } ? _nav?.GetAirport(icao)?.Name : null;
            string text = FsaLeaderboard.Welcome(icao, name, flights.Ok ? flights.Data : null,
                login.Ok ? login.Data!.PilotId : 0, DateTime.UtcNow);
            if (text.Length > 0) _announcer.AnnounceWithQueue(text);
        }
        catch (Exception ex) { Log.Warn("Welcome", ex.Message); }
    }

    /// <summary>
    /// At start-up, the airline's 3-month activity rule (FsaPolicy.ActivityReminder): silent until the deadline is a
    /// month away. Spoken whatever the welcome setting, because it is a warning, not a greeting. Queued after it.
    /// </summary>
    /// <summary>
    /// A pilot still in training (no flights yet, or only training flights and fewer than two at 100 percent) gets the
    /// training window (FsAirlinesForm.OfferTrainingAsync): what training is, or how far they are, and the training
    /// flights with the way back first. Only when the record could be read, and until training is done, or the pilot
    /// ticks "Do not show this again".
    /// </summary>
    private async Task OfferTrainingIfNewAsync()
    {
        try
        {
            await Task.Delay(3500);   // after the start-up speech
            if (_form.IsDisposed) return;
            await _form.OfferTrainingAsync(onlyWhileTraining: true);
        }
        catch (Exception ex) { Log.Warn("Training", ex.Message); }
    }

    private async Task AnnounceActivityReminderAsync()
    {
        try
        {
            await Task.Delay(2000);
            var login = await _service.EnsureLoginAsync();
            if (!login.Ok || _form.IsDisposed) return;
            var reports = await _service.Api.GetFlightReportsAsync(login.Data!.PilotId, 1);
            if (!reports.Ok || reports.Data is not { Count: > 0 } list || _form.IsDisposed) return;
            if (FsaPolicy.ActivityReminder(list[0].When, DateTime.UtcNow) is { } text) _announcer.AnnounceWithQueue(text);
        }
        catch (Exception ex) { Log.Warn("Activity", ex.Message); }
    }

    /// <summary>
    /// At start-up, the friendly competition (FsaCompetition): the first start of a week recaps last week's winners
    /// and sets this week's target, then who passed the pilot since they last looked, then their week streak. With the
    /// recap or a pass among them they come up in a window (PostNotice) once the start-up speech is over; a streak
    /// alone is only spoken. The standings are remembered afterwards (CompetitionState).
    /// </summary>
    private async Task AnnounceCompetitionAsync()
    {
        try
        {
            await Task.Delay(2500);   // after the welcome
            var login = await _service.EnsureLoginAsync();
            if (!login.Ok || _form.IsDisposed) return;
            // the pilot's month (or year) wrapped, when due: in the same window as the competition news, never a second one
            var wrapped = _form.TakeDueWrapped();
            // competition news switched off: nothing of it would be said, so nothing is read for it
            if (!SettingsManager.Current.SpeakCompetitionNews)
            {
                if (wrapped is { } w0) await PostStartupWindowAsync(w0.title, w0.lines, spokenInstead: $"{w0.title} is ready. Bring up FSA Companion to read it.");
                return;
            }
            int me = login.Data!.PilotId;
            var airline = await _service.Api.GetAirlineFlightsAsync(500);
            if (!airline.Ok || airline.Data == null || _form.IsDisposed) return;
            var mine = await _service.MyFlightsAsync();
            var now = DateTime.UtcNow;
            var state = CompetitionState.Load();
            var said = new List<string>();
            bool speak = SettingsManager.Current.SpeakCompetitionNews;
            bool major = false;   // the recap or a pilot passing you: worth a window, not just a sentence
            if (speak && state.RecapWeek != FsaCompetition.WeekKey(now))
            {
                if (FsaCompetition.Recap(airline.Data, now) is { } recap) { said.Add(recap); major = true; }
                state.RecapWeek = FsaCompetition.WeekKey(now);
            }
            if (FsaCompetition.PassedYou(airline.Data, me, state.SnapshotWeek, state.BehindMe, now) is { } passed) { said.Add(passed); major = true; }
            if (mine != null)
            {
                var (weeks, flown) = FsaCompetition.WeekStreak(mine.Where(f => f.When != null).Select(f => f.When!.Value), now);
                if (FsaCompetition.StreakLine(weeks, flown) is { } streak) said.Add(streak);
            }
            (state.SnapshotWeek, state.BehindMe) = FsaCompetition.Snapshot(airline.Data, me, now);
            state.Save();
            if (_form.IsDisposed) return;
            if (wrapped is { } w)
            {
                // one window: the wrapped first, then the week's news under its own heading
                var lines = w.lines.ToList();
                if (speak && said.Count > 0) { lines.Add("This week's competition:"); lines.AddRange(said); }
                await PostStartupWindowAsync(speak && major ? w.title + ", and this week's competition" : w.title, lines,
                    spokenInstead: $"{w.title} is ready{(speak && said.Count > 0 ? ", with this week's competition news" : "")}. Bring up FSA Companion to read it.");
                return;
            }
            if (!speak || said.Count == 0) return;
            if (!major) { _announcer.AnnounceWithQueue(string.Join(" ", said)); return; }   // a streak alone is just spoken
            await PostStartupWindowAsync("Friendly competition", said, "This week's competition");
        }
        catch (Exception ex) { Log.Warn("Competition", ex.Message); }
    }

    /// <summary>The start-up window (the competition news, the wrapped): after the welcome and the other start-up lines
    /// have been spoken, since a window opening cuts the screen reader off; spoken instead when it cannot be shown.</summary>
    /// <param name="spokenInstead">What to say when the window has to wait (it opens when FSA Companion comes to the
    /// front); null to say the lines themselves.</param>
    private async Task PostStartupWindowAsync(string title, List<string> lines, string? listName = null, string? spokenInstead = null)
    {
        for (int i = 0; i < 30 && _announcer.QueuedAnnouncementCount > 0; i++) await Task.Delay(500);
        await Task.Delay(4000);
        if (_form.IsDisposed) return;
        if (!_form.PostNotice(title, listName ?? title, lines)) _announcer.AnnounceWithQueue(spokenInstead ?? string.Join(" ", lines));
    }

    private void ApplyHotkeys(bool announceProblems)
    {
        _hotkeys?.Dispose();
        _hotkeys = null;
        if (!SettingsManager.Current.GlobalHotkeys) return;
        _hotkeys = new GlobalHotkeys();
        _hotkeys.ShowPressed += () => _form.BringForward();
        _hotkeys.StatusPressed += () => _ = AnnounceStatusAsync();
        _hotkeys.AcarsPressed += () => _announcer.AnnounceImmediate(_service.ReadAcarsAloud(DateTime.UtcNow));
        var taken = _hotkeys.Register(SettingsManager.Current);
        if (announceProblems && taken.Count > 0)
            _announcer.AnnounceWithQueue($"{string.Join(" and ", taken)} {(taken.Count == 1 ? "is" : "are")} already used by another program, so FSA Companion cannot use {(taken.Count == 1 ? "it" : "them")}.");
    }

    private void OpenSettings()
    {
        string oldUser = SettingsManager.Current.FsAirlinesUsername, oldPw = SettingsManager.Current.FsAirlinesPasswordProtected;
        using var dlg = new SettingsForm(SettingsManager.Current);
        if (dlg.ShowDialog(_form) != DialogResult.OK) return;
        var s = SettingsManager.Current;
        _announcer.SetAnnouncementMode(s.AnnouncementMode == "SAPI" ? AnnouncementMode.SAPI : AnnouncementMode.ScreenReader);
        _nav = NavDatabase.Find(s.NavDatabasePath);
        ApplyHotkeys(announceProblems: true);
        if (s.FsAirlinesUsername != oldUser || s.FsAirlinesPasswordProtected != oldPw) _service.SignOut();   // a changed sign-in must sign in afresh
        _service.Refresh();
    }

    /// <summary>The status hotkey (Ctrl+Alt+Shift+S by default): one sentence — client state, its page, the flight's phase and penalties, the booked flight.</summary>
    private async Task AnnounceStatusAsync()
    {
        var parts = new List<string>
        {
            _service.ClientRunning ? "FS Airlines client running" : "FS Airlines client not running",
            _sim.IsConnected ? "simulator connected" : "simulator not connected",
        };
        if (_service.ClientRunning)
        {
            var page = await _service.ReadPageAsync(3000);
            if (page != null && page.Title.Length > 0) parts.Add($"page {page.Title}");
            if (page?.Title == "Flying")
            {
                string? state = page.Lines.FirstOrDefault(l => l.Label == "Flight State")?.Text;
                if (state != null) parts.Add(state);
                var penalties = FsaInFlight.PenaltiesFromPage(page);
                if (penalties.Count > 0) parts.Add("penalties: " + string.Join(", ", penalties));
            }
        }
        if (_service.PolicyExitNote is { } note) parts.Add(note.TrimEnd('.'));
        if (_service.HasLogin)
        {
            var booked = _service.Booked != null
                ? new FsaResult<FsaBookedFlight>("SUCCESS", _service.Booked)
                : await _service.LoadBookedFlightAsync();
            parts.Add(booked.Ok && booked.Data is { } b ? $"booked {b.Number}, {b.Dep} to {b.Arr}" : booked.Explain().ToLowerInvariant());
        }
        else parts.Add("not signed in to FS Airlines");
        _announcer.AnnounceImmediate(string.Join(". ", parts) + ".");
    }

    /// <summary>
    /// The tray icon that stands for the hidden client: there while FSA Companion keeps the client hidden, with
    /// Show (also its click and double-click) and Open FSA Companion. Win+B reaches the tray from the keyboard; the
    /// Applications key (or Shift+F10) on the icon opens its menu.
    /// </summary>
    private void UpdateClientTray()
    {
        if (_service.ClientHidden)
        {
            if (_clientTray == null)
            {
                var menu = new ContextMenuStrip();
                menu.Items.Add("&Show the FS Airlines client", null, (_, _) => _service.ShowClient(activate: true));
                menu.Items.Add("&Open FSA Companion", null, (_, _) => ShowMainWindow());
                _clientTray = new NotifyIcon
                {
                    Text = "FS Airlines client, hidden by FSA Companion",
                    Icon = _form.Icon ?? SystemIcons.Application,
                    ContextMenuStrip = menu,
                };
                _clientTray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) _service.ShowClient(activate: true); };
            }
            _clientTray.Visible = true;
        }
        else if (_clientTray != null) _clientTray.Visible = false;
    }

    private void ShowMainWindow()
    {
        if (_form.IsDisposed) return;
        _form.BringForward();   // (the open dialog, when there is one)
    }

    private void Shutdown()
    {
        if (_clientTray != null) { _clientTray.Visible = false; _clientTray.Dispose(); _clientTray = null; }
        _hotkeys?.Dispose();
        _service.Dispose();
        _sim.Dispose();
        _announcer.Dispose();
    }
}
