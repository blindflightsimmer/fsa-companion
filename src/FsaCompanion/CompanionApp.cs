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
        // every spoken line is written to the log, so "it said something odd" can be traced afterwards (a wrongly
        // spoken penalty could not be, 2026-12-05)
        _announcer.Trace = (how, text) => Log.Info("said", $"{how}: {text}");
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
            // "Starting" is not said: "FS Airlines client connected" follows in seconds. With the client hidden, a
            // missing saved login is said by the hidden-login watch instead (it shows the client, so it can be acted on)
            if (note != null && !(started && SettingsManager.Current.FsAirlinesHideClient)) _announcer.AnnounceWithQueue(note);
        }
        _service.Start();
        _sim.Start();
        ApplyHotkeys(announceProblems: true);
        if (!string.IsNullOrWhiteSpace(SettingsManager.Current.SimBriefUsername)) SimBriefAirframes.RefreshInBackground();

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

    /// <summary>Lower-cases the first letter only ("FS Airlines" keeps its capitals mid-sentence).</summary>
    private static string LowerFirst(string s) => s.Length == 0 ? s : char.ToLowerInvariant(s[0]) + s[1..];

    /// <summary>The day the activity reminder was last said (UTC, yyyy-MM-dd): at most once a day, not every start.</summary>
    private static string ActivityReminderDayFile => Path.Combine(AppPaths.DataFolder, "activity_reminder_day.txt");

    private async Task AnnounceActivityReminderAsync()
    {
        try
        {
            string today = DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            if (File.Exists(ActivityReminderDayFile) && File.ReadAllText(ActivityReminderDayFile).Trim() == today) return;
            await Task.Delay(2000);
            var login = await _service.EnsureLoginAsync();
            if (!login.Ok || _form.IsDisposed) return;
            var reports = await _service.Api.GetFlightReportsAsync(login.Data!.PilotId, 1);
            if (!reports.Ok || reports.Data is not { Count: > 0 } list || _form.IsDisposed) return;
            if (FsaPolicy.ActivityReminder(list[0].When, DateTime.UtcNow) is { } text)
            {
                _announcer.AnnounceWithQueue(text);
                AtomicFile.Write(ActivityReminderDayFile, today);
            }
        }
        catch (Exception ex) { Log.Warn("Activity", ex.Message); }
    }

    /// <summary>
    /// At start-up, the friendly competition (FsaCompetition): the first start of a week recaps last week's winners
    /// and sets this week's target, then who passed the pilot since they last looked, then their week streak. With the
    /// news is all spoken, never a window: it can come at any start. The one start-up window is the month's Wrapped,
    /// once a month, after the speech. The standings are remembered afterwards (CompetitionState).
    /// </summary>
    private async Task AnnounceCompetitionAsync()
    {
        try
        {
            await Task.Delay(2500);   // after the welcome
            var login = await _service.EnsureLoginAsync();
            if (!login.Ok || _form.IsDisposed) return;
            // the pilot's month (or year) wrapped, when due: the start-up's only window, once a month, after the speech
            var wrapped = _form.PeekDueWrapped();
            // competition news switched off: nothing of it would be said, so nothing is read for it
            if (!SettingsManager.Current.SpeakCompetitionNews)
            {
                await ShowWrappedAtStartAsync(wrapped);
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
            if (speak && state.RecapWeek != FsaCompetition.WeekKey(now))
            {
                if (FsaCompetition.Recap(airline.Data, now) is { } recap) said.Add(recap);
                state.RecapWeek = FsaCompetition.WeekKey(now);
            }
            if (FsaCompetition.PassedYou(airline.Data, me, state.SnapshotWeek, state.BehindMe, now) is { } passed) said.Add(passed);
            if (mine != null)
            {
                var (weeks, flown) = FsaCompetition.WeekStreak(mine.Where(f => f.When != null).Select(f => f.When!.Value), now);
                if (FsaCompetition.StreakLine(weeks, flown) is { } streak) said.Add(streak);
            }
            (state.SnapshotWeek, state.BehindMe) = FsaCompetition.Snapshot(airline.Data, me, now);
            state.Save();
            if (_form.IsDisposed) return;
            if (speak && said.Count > 0) _announcer.AnnounceWithQueue(string.Join(" ", said));
            await ShowWrappedAtStartAsync(wrapped);
        }
        catch (Exception ex) { Log.Warn("Competition", ex.Message); }
    }

    /// <summary>The month's Wrapped at start-up, when due: once the welcome and the competition news have been spoken
    /// (a window opening cuts the screen reader off). When FSA Companion is not in front it waits for it, and a short
    /// line says it is ready.</summary>
    private async Task ShowWrappedAtStartAsync((string title, List<string> lines)? wrapped)
    {
        if (wrapped is not { } w || _form.IsDisposed) return;
        for (int i = 0; i < 60 && _announcer.QueuedAnnouncementCount > 0; i++) await Task.Delay(500);
        await Task.Delay(4000);
        if (_form.IsDisposed) return;
        if (!_form.PostNotice(w.title, w.title, w.lines)) _announcer.AnnounceWithQueue($"{w.title} is ready. Bring up FSA Companion to read it.");
        _form.MarkDueWrappedShown();   // only now: a start that never got this far shows it next time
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
        // whatever goes wrong part-way, what is known by then is still spoken: the hotkey never answers with silence
        var parts = new List<string>();
        try { await CollectStatusAsync(parts); }
        catch (Exception ex)
        {
            Log.Warn("Status", ex.ToString());
            parts.Add("the rest of the status could not be read");
        }
        try { _announcer.AnnounceImmediate(string.Join(". ", parts) + "."); }
        catch (Exception ex) { Log.Warn("Status", ex.ToString()); }
    }

    private async Task CollectStatusAsync(List<string> parts)
    {
        parts.Add(_service.ClientRunning ? "FS Airlines client running" : "FS Airlines client not running");
        parts.Add(_sim.IsConnected ? "simulator connected" : "simulator not connected");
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
            parts.Add(booked.Ok && booked.Data is { } b ? $"booked {b.Number}, {b.Dep} to {b.Arr}" : LowerFirst(booked.Explain()));
        }
        else parts.Add("not signed in to FS Airlines");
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
