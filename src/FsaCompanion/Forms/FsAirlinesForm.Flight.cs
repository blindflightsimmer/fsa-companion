using System.Globalization;
using FsaCompanion.Infrastructure;
using FsaCompanion.Services;

namespace FsaCompanion.Forms;

/// <summary>
/// The Flight tab: one page that follows the flight, so the pilot never has to work out which tab to use.
/// <list type="number">
/// <item><b>Book</b> (no flight booked): "How do you want to book" — from the SimBrief plan, the airline schedule, or
/// a charter. After a flight, the last flight's report sits above it with the same choices for the trip back.</item>
/// <item><b>Get ready</b> (booked): the flight, a ready list, the briefing and the flight's buttons; the FSAirlines
/// client's page appears below once the client is open.</item>
/// <item><b>Fly</b> (under way): the client's page first, the flight below it.</item>
/// </list>
/// The stage only changes after something the pilot did (book, cancel, Fly!) or when the flight really ends, and each
/// of those already says so (the booking's result, "FS Airlines flight started", "report uploaded"), so moving the
/// page says nothing more. Focus left on a section that disappears goes to the status box, which names the stage.
/// </summary>
public sealed partial class FsAirlinesForm
{
    private readonly FlowLayoutPanel _flightCol = Column();
    private readonly FlowLayoutPanel _debriefPanel = Section();
    private readonly FlowLayoutPanel _bookPanel = Section();
    private readonly FlowLayoutPanel _bookedPanel = Section();
    private readonly FlowLayoutPanel _clientPanel = Section();
    private readonly FlowLayoutPanel _simbriefPanel = Section();
    private readonly System.Windows.Forms.Timer _flightRefreshTimer = new() { Interval = 2000 };

    private bool _hasFlight;
    private bool _stagedFlying;
    private bool _flightKnown;
    private bool _refreshingFlight;
    private DateTime _lastFlightRefresh = DateTime.MinValue;
    private bool _debriefShown;
    private int? _preferAircraftId;
    private string? _charterPreferIcao;
    private int? _lastBookedAircraftId;

    private static UserSettings Settings => SettingsManager.Current;

    private bool FlightIsStale => (DateTime.UtcNow - _lastFlightRefresh).TotalSeconds > 30;

    private TabPage BuildFlightPage()
    {
        var page = new TabPage("Flight");
        var col = _flightCol;
        col.Controls.Add(Heading("Status"));
        col.Controls.Add(_flightStatus);
        BuildRosterPanel(col);
        BuildDebriefPanel(_debriefPanel);
        col.Controls.Add(_debriefPanel);
        BuildBookPanel(_bookPanel);
        col.Controls.Add(_bookPanel);
        BuildBookedPanel(_bookedPanel);
        col.Controls.Add(_bookedPanel);
        BuildClientPanel(_clientPanel);
        col.Controls.Add(_clientPanel);
        page.Controls.Add(col);
        ApplyStage();
        return page;
    }

    private void WireFlightStage()
    {
        // The service says something changed (a client event, a booking read): read the flight again shortly,
        // coalesced, and never in answer to the read this window has just made itself.
        _svc.StateChanged += (_, _) => OnUi(() =>
        {
            if (_refreshingFlight || (DateTime.UtcNow - _lastFlightRefresh).TotalSeconds < 3) return;
            _flightRefreshTimer.Stop();
            _flightRefreshTimer.Start();
        });
        _flightRefreshTimer.Tick += async (_, _) =>
        {
            _flightRefreshTimer.Stop();
            if (Visible && WindowState != FormWindowState.Minimized) await RefreshFlightAsync();
        };
        // the never-submit rule exited the client: tell the pilot in a dialog, but never over the simulator (a dialog
        // there takes the keyboard away mid-taxi). Shown now if this window is in front, else when it is next opened.
        // Said once: the dialog when this window is in front (the screen reader reads it), else spoken now and the
        // dialog kept for when the window is next opened (the service leaves the speaking to this handler).
        _svc.PolicyExitClientClosed += text => OnUi(() =>
        {
            _pendingPolicyExitNote = text;
            if (GetForegroundWindow() == Handle) ShowPolicyExitNote();
            else _announcer.AnnounceWithQueue(text);
            _ = RefreshFlightAsync();
        });
        Activated += (_, _) =>
        {
            if (_pendingPolicyExitNote != null) BeginInvoke(new Action(ShowPolicyExitNote));
            else if (_notices.Count > 0) BeginInvoke(new Action(ShowNextNotice));
        };
        _svc.MessagesArrived += list => OnUi(() => ShowNewMessages(list));
        _svc.FlightReportUploaded += () => OnUi(async () =>
        {
            // the pilot is somewhere new and has a new flight on record: lists that depend on either read again
            // when next shown (the bookable schedule, packages here, the logbook)
            _routes = null;
            _flyNextLoaded = false;   // the suggestions were for where the pilot and the aircraft were before this flight
            _pkgDestinations = null;
            _reports = null;
            _careerList.Items.Clear();
            _debriefShown = true;
            // the flight just filed: the service clears Booked as the report uploads, before this event is raised
            var flown = _svc.LastFlownBooking ?? _svc.Booked;
            _svc.ForgetFleetExport();
            await RefreshFlightAsync();
            await Task.Delay(3000);   // the report reaches the airline's list a moment after the client's upload
            _lastReport = null;
            try { await LoadDebriefAsync(); }
            catch (Exception ex) { Log.Warn("debrief", ex.ToString()); }   // the roster still moves on
            // the pilot's tours move on by the report just filed: a leg flown, or the tour completed
            var tourNews = await AfterFlightForToursAsync();
            if (tourNews.Count > 0 && !PostNotice("Tours", "Your tour after this flight", tourNews))
                _announcer.AnnounceWithQueue(string.Join(" ", tourNews));
            // the roster moves on: by the report (where it really landed) when it is this flight's, else by the booking
            if (_lastReport is { } rep && (flown == null || Same(rep.Dep, flown.Dep)) && _roster?.Counted(rep.Id) != true)
                AfterFlightForRoster(rep.Id, rep.Dep, rep.Arr);
            else if (flown != null)
                AfterFlightForRoster(0, flown.Dep, flown.Arr);   // the list has not caught up yet (or showed an older one)
        });
    }

    private string? _pendingPolicyExitNote;
    /// <summary>The report LoadDebriefAsync read last (the roster checks it against the flight just filed).</summary>
    private FsaReportSummary? _lastReport;

    private void ShowPolicyExitNote()
    {
        if (_pendingPolicyExitNote is not { } text || IsDisposed) return;
        _pendingPolicyExitNote = null;
        MessageBox.Show(this, text, "FS Airlines client exited: airline policy", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private readonly Queue<Func<Form>> _notices = new();
    private bool _showingNotice;

    /// <summary>
    /// News worth reading line by line (the competition's after-flight news and start-up recap) as a window. Shown
    /// at once, and true returned, only when this window is in front with no other dialog; otherwise it waits for
    /// the window to be opened next, never over the simulator, and false tells the caller to speak it meanwhile.
    /// Notices wait behind the policy-exit note and the update offer, and show one after another.
    /// </summary>
    public bool PostNotice(string title, string listName, List<string> lines) =>
        lines.Count > 0 && PostWindow(() => new FsaNoticeDialog(title, listName, lines));

    /// <summary>Any such window (the notices, the flight debrief), with the same rules as <see cref="PostNotice"/>.</summary>
    private bool PostWindow(Func<Form> make)
    {
        if (IsDisposed) return false;
        _notices.Enqueue(make);
        // a window of ours is open in front (the debrief): this one is queued behind it and shows when it closes
        if (_showingNotice && Form.ActiveForm != null) return true;
        if (GetForegroundWindow() != Handle || NoticeBlocked) return false;
        BeginInvoke(new Action(ShowNextNotice));
        return true;
    }

    private bool NoticeBlocked => _showingNotice || _offeringUpdate || _pendingPolicyExitNote != null;

    private void ShowNextNotice()
    {
        if (IsDisposed || NoticeBlocked || _notices.Count == 0) return;
        var make = _notices.Dequeue();
        _showingNotice = true;
        try
        {
            using var dlg = make();
            dlg.ShowDialog(this);
        }
        finally { _showingNotice = false; }
        if (_notices.Count > 0 && !IsDisposed) BeginInvoke(new Action(ShowNextNotice));
    }

    private void OnUi(Action a)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { try { BeginInvoke(a); } catch (InvalidOperationException) { } }
        else a();
    }

    /// <summary>Whether the client's page belongs on the Flight tab: the client is open and there is a flight (or
    /// FS Airlines could not say, as without a sign-in — the client's page is still worth having then).</summary>
    private bool ClientPanelWanted() => _svc.ClientRunning && (_hasFlight || !_flightKnown);

    /// <summary>Shows the sections of the flight's stage.</summary>
    private void ApplyStage()
    {
        Control? focused = DeepFocused();
        bool flying = IsFlying();
        _stagedFlying = flying;
        _svc.Live.OwnFlightWatched = flying;   // the In flight list's live-map line keeps up while flying
        _flightCol.SuspendLayout();
        // the ready list is about getting ready; while flying it has nothing to say
        _readyHeading.Visible = _readyList.Visible = !flying;
        // planning and packages belong before Fly!; in the air they only lengthen the row. They come back with an
        // abort (IsFlying goes false) and when the client closes mid-flight
        bool underWay = flying && _svc.ClientRunning;
        if (_simBriefButton != null) _simBriefButton.Visible = !underWay;
        if (_readPlanAgainButton != null) _readPlanAgainButton.Visible = !underWay;
        // the package buttons only when there may be something to do: from what was already read, never a new read
        if (_loadPackagesButton != null) _loadPackagesButton.Visible = !underWay && PackagesMayBeWaiting();
        if (_unloadPackagesButton != null) _unloadPackagesButton.Visible = !underWay && PackagesMayBeAboard();
        // in the air the In flight list leads and carries the booking's facts; the briefing folds into a button
        _bookedHeading.Visible = _flightList.Visible = _briefingHeading.Visible = _briefingList.Visible = !underWay;
        _detailsButton.Visible = underWay;
        if (!flying && _inFlightView) SetInFlightView(false);   // the flight ended: the client's page shows in full again
        _bookPanel.Visible = !_hasFlight;
        _debriefPanel.Visible = !_hasFlight && _debriefShown;
        _bookedPanel.Visible = _hasFlight;
        _clientPanel.Visible = ClientPanelWanted();
        _startClientButton.Visible = !_svc.ClientRunning;
        // flying: the client's page (the In flight list and its actions) at the very top, above the status; otherwise
        // the flight first and the client's page after it
        int booked = _flightCol.Controls.GetChildIndex(_bookedPanel), client = _flightCol.Controls.GetChildIndex(_clientPanel);
        if (flying && client != 0) _flightCol.Controls.SetChildIndex(_clientPanel, 0);
        else if (!flying && client < booked) _flightCol.Controls.SetChildIndex(_clientPanel, booked);
        // Tab follows what is shown: moving a panel changes where it is drawn but not its place in the Tab order, so
        // in flight Tab still reached the status and the booked flight before the In flight list. The Tab order is
        // the column's own order, in flight and (put back) on the ground
        for (int i = 0; i < _flightCol.Controls.Count; i++)
            if (_flightCol.Controls[i].TabIndex != i) _flightCol.Controls[i].TabIndex = i;
        _flightCol.ResumeLayout();
        if (_hasFlight && _svc.Booked is { } b) _flightStatus.Text = BookedStatus(b);   // it names the client's state too
        if (focused != null && !focused.Visible && _tabs.SelectedIndex == FlightTab)
        {
            if (_inFlightList.Visible) _inFlightList.Focus();
            else _flightStatus.Focus();
        }
    }

    /// <summary>False only when the booked flight's list says the booked aircraft carries no packages (read with the
    /// booking): Unload would have nothing to unload. Not known yet: true, so the button is there.</summary>
    private bool PackagesMayBeAboard() =>
        !(_svc.Booked is { } b && b.AircraftId > 0 && _onBoardFor == b.AircraftId && _onBoardKg is >= 0 and < 1);

    /// <summary>False only when the Packages tab's list, read at the departure within the last 15 minutes, has no
    /// package for the booked flight's destination. Not read (or older): true, so the button is there.</summary>
    private bool PackagesMayBeWaiting() =>
        !(_svc.Booked is { } b && _pkgDestinations != null && _pkgIcao != null && Same(_pkgIcao, b.Dep)
          && DateTime.UtcNow - _pkgAt <= TimeSpan.FromMinutes(15)
          && !_pkgDestinations.Any(d => Same(d.Icao, b.Arr) && d.Count > 0));

    private Control? DeepFocused()
    {
        Control? c = ActiveControl;
        while (c is ContainerControl cc && cc.ActiveControl != null) c = cc.ActiveControl;
        return c;
    }

    private string NoFlightStatus() => "No flight booked. Choose how to book below.";

    private string BookedStatus(FsaBookedFlight b)
    {
        string what = $"{(b.IsCharter ? "charter" : b.Number)}, {b.Dep} to {b.Arr}";
        if (IsFlying()) return FsaInFlight.Status(_svc.InFlight(b, null));
        if (_svc.PolicyExitNote is { } note) return note;
        if (_svc.AbortedPending) return AbortedStatus(what);   // the client was exited under the policy: say so until the next flight
        return $"Booked: {what}. " + (_svc.ClientRunning
            ? "When the ready list is clear, press Fly! in the client below."
            : "Start the FS Airlines client when you are ready to fly.");
    }

    /// <summary>The client aborted the flight; FS Airlines still has it in progress until the client is told.</summary>
    private string AbortedStatus(string what) =>
        $"Aborted: {what}. FS Airlines still lists it as in progress until the client is told. " + (_svc.ClientRunning
            ? "Press Delete Flight in the client below to end it and put it back in the hangar." + ContinueNote
            : "Press Start the FS Airlines client: it offers Delete Flight, to end it and put it back in the hangar." + ContinueNote);

    /// <summary>Continue Flight carries on from the client's FSA Autosave, which FSA Companion switches off by default.</summary>
    private static string ContinueNote => Settings.FsAirlinesClientAutosaveOff
        ? " Continue Flight has no autosave to carry on from, because FSA Companion switches the client's autosave off."
        : " Continue Flight carries on from the FSA Autosave.";

    /// <summary>One booking at a time: false (and says so) while a flight is booked or under way.</summary>
    private bool BookingOpen()
    {
        // never read (FS Airlines refused or did not answer): a booking may exist, and a paid move to another
        // airport before FS Airlines refuses the second booking would strand the pilot away from it
        if (!_flightKnown && _svc.HasLogin)
        {
            SayResult("Whether you already have a flight booked could not be read from FS Airlines yet. Press F5 on the Flight tab, then try again.");
            return false;
        }
        if (!_hasFlight || _svc.Booked is not { } b) return true;
        SayResult($"You already have {(b.IsCharter ? "a charter" : b.Number)}, {b.Dep} to {b.Arr}, booked. Cancel it on the Flight tab to book another.");
        return false;
    }

    // =====================================================================
    // the ready list (booked, before Fly!)
    // =====================================================================

    private SimBriefPlan? _readyPlan;
    private DateTime _readyPlanAt = DateTime.MinValue;

    /// <summary>How long a fetched SimBrief plan is reused: short, so a plan made a moment ago shows on the next look.</summary>
    private const int PlanMaxAgeSeconds = 15;

    /// <summary>The pilot's latest SimBrief plan, read again when older than <see cref="PlanMaxAgeSeconds"/>; null
    /// with no username or when SimBrief could not be read. Shared by the briefing's route and the ready list.</summary>
    private async Task<SimBriefPlan?> LatestPlanAsync()
    {
        if (Settings.SimBriefUsername.Trim().Length == 0) return null;
        if (_readyPlan == null || (DateTime.UtcNow - _readyPlanAt).TotalSeconds > PlanMaxAgeSeconds)
        {
            var (plan, _) = await SimBriefPlans.FetchAsync(Settings.SimBriefUsername);
            _readyPlan = plan;
            _readyPlanAt = DateTime.UtcNow;
        }
        return _readyPlan;
    }

    /// <summary>
    /// What still needs doing before Fly!, one line each: where the pilot is, the simulator against the booking
    /// (the ready check's own rules), the SimBrief plan against the booking, and the client. Unlike the check at
    /// Fly!, this list is always there to read, so it also says what is fine.
    /// </summary>
    private async Task LoadReadyListAsync()
    {
        if (_svc.Booked is not { } b) return;
        _lastBookedAircraftId = b.AircraftId > 0 ? b.AircraftId : _lastBookedAircraftId;
        if (_svc.AbortedPending && !IsFlying())
        {
            _readyList.SetLines(new[] { "The flight was aborted. Delete Flight or Continue Flight in the FS Airlines client settles it." });
            _readyList.AccessibleName = "Ready list";
            return;
        }
        if (b.InProgressState != null)
        {
            _readyList.SetLines(new[] { "The flight is under way." });
            _readyList.AccessibleName = "Ready list";
            return;
        }
        var lines = new List<string>();
        int toCheck = 0;
        // where to be comes first: the departure stand leads the list
        if (_svc.Stands.DepartureLineFor(b) is { Length: > 0 } stand) lines.Add(stand);
        if (_svc.Pilot is { Location.Length: > 0 } p && !Same(p.Location, b.Dep))
        {
            lines.Add($"FS Airlines has you at {p.Location}; the flight departs {b.Dep}.");
            toCheck++;
        }
        List<string>? sim;
        try { sim = await _svc.ReadyCheckAsync(b, _briefing); }
        catch (Exception ex) { Log.Warn("fsairlines", $"ready list: {ex.Message}"); sim = null; }
        if (IsDisposed) return;
        if (sim == null) lines.Add("The simulator is not connected, so the aircraft, fuel and weights are not checked yet.");
        else if (sim.Count == 0) lines.Add("The simulator's aircraft, position, fuel and weights match the booking.");
        else { lines.AddRange(sim); toCheck += sim.Count; }
        string? overMzfw = null;
        if (Settings.SimBriefUsername.Trim().Length > 0)
        {
            await LatestPlanAsync();
            if (IsDisposed || _svc.Booked != b) return;
            FillAddedRouteFromPlan(b, _readyPlan);
            try { overMzfw = await _svc.OverMzfwLineAsync(b, _briefing, _readyPlan); }
            catch (Exception ex) { Log.Warn("fsairlines", $"ready list MZFW: {ex.Message}"); }
            if (IsDisposed || _svc.Booked != b) return;
            if (_readyPlan == null) lines.Add("Your SimBrief plan could not be read.");
            else
            {
                var diffs = FsaPlanMatch.Differences(_readyPlan, b, b.Aircraft?.Icao ?? "");
                // a plan for another date is not timed against (FsaOnTime.PlanWindowHours): a new plan fixes it
                if (_readyPlan.Times is { } planTimes && !FsaOnTime.PlanDateFits(planTimes.OutUtc, DateTime.UtcNow))
                    diffs = diffs.Append(FsaOnTime.WrongDateLine(planTimes.OutUtc, DateTime.UtcNow)).ToList();
                if (diffs.Count == 0)
                    lines.Add("Your SimBrief plan matches the booking." + (overMzfw == null && FsaPlanMatch.LoadNote(_readyPlan, b) is { } note ? " " + note : ""));
                else
                {
                    lines.AddRange(diffs);
                    lines.Add("Plan in SimBrief makes a new plan with the booked flight filled in.");
                    toCheck += diffs.Count;
                }
            }
        }
        else
        {
            try { overMzfw = await _svc.OverMzfwLineAsync(b, _briefing, null); }
            catch (Exception ex) { Log.Warn("fsairlines", $"ready list MZFW: {ex.Message}"); }
            if (IsDisposed || _svc.Booked != b) return;
        }
        if (overMzfw != null) { lines.Add(overMzfw); toCheck++; }
        if (FsaLandingWeight.OverLine(_readyPlan, b.Aircraft?.Icao ?? "", _svc.LandingWeights.For(b.Aircraft?.Icao ?? "")) is { } overLanding) { lines.Add(overLanding); toCheck++; }
        lines.Add(_svc.ClientRunning ? "The FS Airlines client is open." : "The FS Airlines client is not open yet.");
        // the brief: what the flight is, after what is wrong with it (load, fuel, times, stand)
        lines.AddRange(FsaPreflightBrief.Lines(_briefing, _readyPlan, b, DateTime.UtcNow));
        if (IsDisposed || _svc.Booked != b) return;
        // a flight that is the next leg of one of the pilot's tours says so first
        if (b.Aircraft?.Icao is { Length: > 0 } tourType)
        {
            if (_svc.MyTourLegWords(b.Dep, b.Arr, tourType) is { } tourLeg) lines.Insert(0, $"Tour: this flight is {tourLeg}.");
            else if (TourWrongTypeWords(b.Dep, b.Arr, tourType) is { Length: > 0 } wrong) lines.Insert(0, "Tour:" + wrong);
        }
        else if (FsaTours.NextLegWords(_svc.MyTourRuns().Where(r => r.tour.Types is not { Length: > 0 }), b.Dep, b.Arr) is { } anyLeg) lines.Insert(0, $"Tour: this flight is {anyLeg}.");
        _readyList.SetLines(lines);
        _readyList.AccessibleName = toCheck == 0 ? "Ready list, nothing to fix" : $"Ready list, {toCheck} to check";
    }

    // =====================================================================
    // a trip to book: from the SimBrief plan, or the way back after a flight
    // =====================================================================

    /// <summary>The three ways to book one trip, shared by the SimBrief plan and the trip back.</summary>
    private sealed class TripActions
    {
        public readonly Button Book = new() { AutoSize = true };
        public readonly Button Charter = new() { AutoSize = true };
        public readonly Button Add = new() { AutoSize = true };
        public List<FsaRoute> Matches = new();
        public bool IsReturn;
        public int? AircraftId;
        /// <summary>The trip, fresh: the SimBrief plan is fetched again (null stops the action, already explained).</summary>
        public Func<Task<SimBriefPlan?>> Fresh = () => Task.FromResult<SimBriefPlan?>(null);
    }

    private TripActions NewTripActions(bool isReturn)
    {
        var t = new TripActions { IsReturn = isReturn };
        t.Book.Click += async (_, _) => await BookTripScheduledAsync(t);
        t.Charter.Click += async (_, _) => await CharterTripAsync(t);
        t.Add.Click += async (_, _) => await AddTripToScheduleAsync(t);
        return t;
    }

    /// <summary>
    /// Sets the trip's buttons and returns the sentence that explains them. Book appears only when the airline
    /// already flies those two airports (whatever the flight number); Add to schedule only when it does not AND this
    /// pilot may add routes — shown also while that is unknown (the check failed), when pressing it explains.
    /// </summary>
    private readonly HashSet<string> _scheduleCheckedFor = new(StringComparer.OrdinalIgnoreCase);

    private async Task<string> UpdateTripActionsAsync(TripActions t, SimBriefPlan trip)
    {
        var routes = await _svc.RoutesAsync() ?? new List<FsaRoute>();
        t.Matches = FsaPlanMatch.ScheduledFlights(trip, routes);
        // the schedule is kept a week: before saying the airline does not fly this, read it again (once a session
        // per pair of airports), so a flight another manager added since is offered, not added a second time
        if (t.Matches.Count == 0 && _scheduleCheckedFor.Add(trip.Origin + ">" + trip.Destination))
        {
            using var fresh = FsaCallGate.Fresh();
            t.Matches = FsaPlanMatch.ScheduledFlights(trip, await _svc.RoutesAsync(refresh: true) ?? routes);
        }
        bool scheduled = t.Matches.Count > 0;
        var (form, formError) = _svc.HasLogin ? await _svc.RouteFormAsync() : (null, "no sign-in");
        bool mayAdd = form != null || formError != null && _svc.HasLogin;
        string o = trip.Origin, d = trip.Destination;
        t.Book.Visible = scheduled;
        t.Book.Text = t.IsReturn
            ? (t.Matches.Count == 1 ? $"Book the &return flight, {t.Matches[0].Number}" : "Book a &return flight")
            : (t.Matches.Count == 1 ? $"&Book scheduled flight {t.Matches[0].Number}" : $"&Book a scheduled flight ({t.Matches.Count} on this route)");
        t.Charter.Visible = true;
        t.Charter.Text = t.IsReturn ? $"Charter bac&k to {d}" : "Book as a &charter";
        t.Add.Visible = !scheduled && mayAdd;
        t.Add.Text = t.IsReturn ? "Add the return to the sc&hedule..." : "&Add to schedule...";

        string s = scheduled
            ? $"The airline flies {o} to {d}: " + string.Join(", ", t.Matches.Take(3).Select(r => $"{r.Number}, {FlightTime(r)}")) +
              (t.Matches.Count > 3 ? $", and {t.Matches.Count - 3} more" : "") + ". Book it, or book a charter instead."
            : $"The airline has no scheduled flight from {o} to {d}. Book a charter" + (t.Add.Visible ? ", or add it to the schedule." : ".");
        if (_svc.Pilot is { Location.Length: > 0 } p && !Same(p.Location, o))
            s += $" You are at {p.Location}; booking offers to move you to {o} first.";
        return s;
    }

    private async Task BookTripScheduledAsync(TripActions t)
    {
        if (!BookingOpen()) return;
        using var chain = BeginChain();
        var trip = await t.Fresh();
        if (trip == null || t.Matches.Count == 0) return;
        var route = t.Matches[0];
        if (t.Matches.Count > 1)
        {
            using var pick = new FsaPickDialog(Step($"Flights from {trip.Origin} to {trip.Destination}"), "Scheduled flights",
                t.Matches.Select(r => $"{r.Number}, {FlightTime(r)}, {DaysText(r.Days)}").ToList(), "&Choose");
            if (pick.ShowDialog(this) != DialogResult.OK || pick.ChosenIndex < 0) return;
            route = t.Matches[pick.ChosenIndex];
        }
        // an aircraft at the departure is settled before the pilot's move is paid for
        var (ready, there) = await PrepareDepartureAsync(route, null, $"{route.Number} departs {route.Dep}.");
        if (!ready) return;
        if (await BookRouteAsync(route, there?.Icao ?? trip.AircraftIcao, there?.Id ?? t.AircraftId) && !t.IsReturn)
            _ = _svc.UpdateScheduleRouteAsync(route, trip);   // the schedule's route and times from the plan, in the background
    }

    /// <summary>Fills in the charter form from the trip (destination, the plan's loads as limits, its aircraft type),
    /// for the pilot to check and book — the charter's own confirmation stays the one place a charter is booked.</summary>
    private async Task CharterTripAsync(TripActions t)
    {
        if (!BookingOpen()) return;
        using var chain = BeginChain();
        var trip = await t.Fresh();
        if (trip == null) return;
        string from = t.IsReturn ? "The trip back" : "Your plan";
        // an aircraft to charter at the departure is settled before the pilot's move is paid for
        bool freeThere = (await _svc.FleetListAsync())?.Any(a => a.FreeForBooking && Same(a.Location, trip.Origin)) ?? true;
        var answer = await AskMoveAsync(trip.Origin, $"A charter leaves from where you are, and {from.ToLowerInvariant()} departs {trip.Origin}.");
        if (answer is MoveAnswer.No or MoveAnswer.Failed) return;
        int? arrivedId = null;
        if (!freeThere)
        {
            var (handled, arrived) = await OfferAircraftMoveAsync(trip.Origin, null, trip.Destination, $"The airline has no aircraft free at {trip.Origin} to charter.");
            if (arrived == null)
            {
                // one utterance: a second SayResult would cut the reason off
                if (!handled) SayResult($"The airline has no aircraft free at {trip.Origin} to charter right now." + (answer == MoveAnswer.Yes ? " You were not moved there." : ""));
                else if (answer == MoveAnswer.Yes) SayResult($"No aircraft is at {trip.Origin} to charter, so you were not moved there.");
                return;
            }
            arrivedId = arrived.Id;
        }
        if (answer == MoveAnswer.Yes && !await PerformMoveAsync(trip.Origin)) return;
        if (!ShowBook(CharterKind)) return;
        _charterDest.Text = trip.Destination;
        _limitPax.Checked = trip.Passengers > 0;
        if (trip.Passengers > 0) _limitPaxValue.Value = Math.Clamp(trip.Passengers, (int)_limitPaxValue.Minimum, (int)_limitPaxValue.Maximum);
        _limitCargo.Checked = trip.CargoKg > 0;
        if (trip.CargoKg > 0) _limitCargoValue.Value = Math.Clamp((decimal)trip.CargoKg, _limitCargoValue.Minimum, _limitCargoValue.Maximum);
        _charterPreferIcao = trip.AircraftIcao.Length > 0 ? trip.AircraftIcao : null;
        _charterPreselect = arrivedId ?? t.AircraftId;
        await LoadCharterAircraftAsync();
        if (IsDisposed) return;
        _charterStatus.Text = $"{from} is filled in: to {trip.Destination}" +
                              (trip.Passengers > 0 ? FormattableString.Invariant($", up to {trip.Passengers} passengers and {FsaWeight.Text(trip.CargoKg)} of cargo") : "") +
                              ". Check the aircraft and press Book charter. " + _charterStatus.Text;
        _charterStatus.Focus();
    }

    private async Task AddTripToScheduleAsync(TripActions t)
    {
        if (!BookingOpen()) return;
        using var chain = BeginChain();
        var trip = await t.Fresh();
        if (trip == null) return;
        var (form, error) = await _svc.RouteFormAsync(refresh: true);   // fresh: its next flight number
        if (error != null) { SayResult(error + ". Whether you may add routes could not be checked."); return; }
        if (form == null) { t.Add.Visible = false; SayResult(FsaRouteInsertParser.NoPermission + "."); return; }
        var routes = await _svc.RoutesAsync(refresh: true);
        if (routes != null && FsaPlanMatch.ScheduledFlights(trip, routes) is { Count: > 0 } already)
        {
            // someone added it since the page was read: the page now offers to book it instead
            string text = await UpdateTripActionsAsync(t, trip);
            if (t.IsReturn) _returnStatus.Text = text; else _sbStatus.Text = text;
            if (!t.Add.Visible) t.Book.Focus();
            SayResult($"The airline already flies {trip.Origin} to {trip.Destination} as {already[0].Number}. Book that instead.");
            return;
        }
        using var dlg = new FsaAddRouteDialog(form, FsaPlanMatch.NewRoute(trip, form), trip.AircraftIcao, await _svc.FleetListAsync() ?? new List<FsaAircraft>());
        dlg.Text = Step(dlg.Text);
        if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Result is not { } nr) return;
        var (added, message) = await _svc.InsertRouteAsync(nr);
        if (!added) { SayResult(message + "."); return; }
        string lead = $"Added {nr.Number}, {nr.Dep} to {nr.Arr}, to the schedule. ";
        var fresh = await _svc.RoutesAsync(refresh: true);
        var route = fresh?.FirstOrDefault(r => r.Number == nr.Number.ToUpperInvariant() && Same(r.Dep, nr.Dep) && Same(r.Arr, nr.Arr));
        if (!dlg.BookNow || route == null)
        {
            SayResult(lead + (dlg.BookNow ? "It is not in the schedule list yet; book it from Airline schedule in a moment." : "").Trim());
            if (t.IsReturn) _returnStatus.Text = await UpdateTripActionsAsync(t, trip);
            else _sbStatus.Text = await UpdateTripActionsAsync(t, trip);
            return;
        }
        var (ready, there) = await PrepareDepartureAsync(route, null, lead + $"{route.Number} departs {route.Dep}.");
        if (!ready) { SayResult(lead + "Not booked."); return; }
        await BookRouteAsync(route, there?.Icao ?? trip.AircraftIcao, there?.Id ?? t.AircraftId, lead);
    }

    // =====================================================================
    // My SimBrief plan
    // =====================================================================

    private readonly TextBox _sbStatus = StatusBox("SimBrief plan status");
    private readonly DisplayListBox _sbList = List("SimBrief plan", 170);
    private SimBriefPlan? _plan;
    private TripActions _planActions = null!;

    private void BuildSimBriefPanel(FlowLayoutPanel col)
    {
        _planActions = NewTripActions(isReturn: false);
        _planActions.Fresh = FreshPlanAsync;
        col.Controls.Add(Heading("Status"));
        col.Controls.Add(_sbStatus);
        col.Controls.Add(Heading("Your latest SimBrief plan"));
        col.Controls.Add(_sbList);
        var row = Row();
        row.Controls.Add(_planActions.Book);
        row.Controls.Add(_planActions.Charter);
        row.Controls.Add(_planActions.Add);
        row.Controls.Add(_addFlightSimBrief);
        var reload = new Button { Text = "Read plan a&gain", AutoSize = true };
        reload.Click += async (_, _) => await LoadSimBriefAsync(speak: true);
        row.Controls.Add(reload);
        col.Controls.Add(row);
        HideTripButtons(_planActions);
    }

    private static void HideTripButtons(TripActions t) { t.Book.Visible = t.Charter.Visible = t.Add.Visible = false; }

    /// <param name="speak">True when the pilot asked (Read plan again, F5): the result is spoken.</param>
    private async Task LoadSimBriefAsync(bool speak = false)
    {
        _sbStatus.Text = "Reading your latest SimBrief plan...";
        var (plan, error) = await SimBriefPlans.FetchAsync(Settings.SimBriefUsername);
        if (IsDisposed) return;
        if (plan == null)
        {
            _plan = null;
            _sbStatus.Text = (error ?? "No SimBrief plan") + ".";
            _sbList.SetLines(Array.Empty<string>());
            HideTripButtons(_planActions);
            if (speak) SayResult(_sbStatus.Text);
            return;
        }
        await ShowPlanAsync(plan);
        if (speak) SayResult(_sbStatus.Text);
    }

    private async Task ShowPlanAsync(SimBriefPlan plan)
    {
        Control? focused = DeepFocused();
        _plan = plan;
        var db = _svc.Airports;
        var lines = new List<string>
        {
            $"{(plan.Callsign.Length > 0 ? plan.Callsign + ", " : "")}{FsAirlinesService.AirportName(db, plan.Origin)} to {FsAirlinesService.AirportName(db, plan.Destination)}",
            $"Aircraft {AircraftTypes.Name(plan.AircraftIcao)}" + (plan.Registration.Length > 0 ? $", {plan.Registration}" : ""),
        };
        if (plan.DepTimeUtc >= 0)
            lines.Add($"Departs {Hhmm(plan.DepTimeUtc)} UTC, arrives {Hhmm(plan.ArrTimeUtc)} UTC, block time {Duration(plan.BlockMinutes)}");
        if (plan.DistanceNm > 0)
            lines.Add(FormattableString.Invariant($"Distance {plan.DistanceNm:N0} nautical miles") +
                      (plan.CruiseAltitudeFt > 0 ? FormattableString.Invariant($", cruise at flight level {plan.CruiseAltitudeFt / 100:000}") : ""));
        lines.Add(FormattableString.Invariant($"Passengers {plan.Passengers}") + (plan.BaggageKg > 0 ? $", their bags {FsaWeight.Text(plan.BaggageKg)}" : "") +
                  $", freight {FsaWeight.Text(plan.CargoKg)}");
        if (plan.Route.Length > 0) lines.Add("Route: " + plan.Route);
        if (plan.GeneratedUtc is { } g) lines.Add("Planned " + Ago(DateTime.UtcNow - g));
        _sbList.SetLines(lines);
        _sbList.AccessibleName = $"SimBrief plan, {plan.Origin} to {plan.Destination}";
        if (_svc.HasLogin && _svc.Pilot == null) await _svc.EnsureLoginAsync();
        _sbStatus.Text = await UpdateTripActionsAsync(_planActions, plan);
        UpdateAddFlightButtons();
        if (focused is { Visible: false } && _tabs.SelectedIndex == FlightTab) _sbStatus.Focus();
    }

    /// <summary>
    /// The plan, fetched again for an action: the pilot may have made a new one since the page was read. A plan for
    /// another route updates the page and stops (the buttons were about the old one); otherwise the action goes on
    /// with the fresh times and loads.
    /// </summary>
    private async Task<SimBriefPlan?> FreshPlanAsync()
    {
        var old = _plan;
        var (plan, error) = await SimBriefPlans.FetchAsync(Settings.SimBriefUsername);
        if (IsDisposed) return null;
        if (plan == null) { SayResult((error ?? "Your SimBrief plan could not be read") + "."); return null; }
        bool sameRoute = old != null && Same(old.Origin, plan.Origin) && Same(old.Destination, plan.Destination);
        await ShowPlanAsync(plan);
        if (!sameRoute)
        {
            SayResult($"Your SimBrief plan has changed: it is now {plan.Origin} to {plan.Destination}. Check the choices and press again.");
            return null;
        }
        return plan;
    }

    private static string Ago(TimeSpan t) => t.TotalMinutes < 2 ? "just now"
        : t.TotalHours < 1 ? $"{(int)t.TotalMinutes} minutes ago"
        : t.TotalDays < 1 ? $"{(int)t.TotalHours} hour{((int)t.TotalHours == 1 ? "" : "s")} ago"
        : $"{(int)t.TotalDays} day{((int)t.TotalDays == 1 ? "" : "s")} ago";

    // =====================================================================
    // after a flight: its report, and the trip back
    // =====================================================================

    private readonly DisplayListBox _debriefList = List("Last flight", 170);
    private readonly Button _showDebrief = new() { Text = "Show &debrief", AutoSize = true, Visible = false };
    private (string title, List<DebriefSection> sections, string? share)? _lastDebrief;
    private readonly TextBox _returnStatus = StatusBox("The trip back");
    private TripActions _returnActions = null!;
    private SimBriefPlan? _returnTrip;

    private void BuildDebriefPanel(FlowLayoutPanel col)
    {
        _returnActions = NewTripActions(isReturn: true);
        _returnActions.Fresh = () => Task.FromResult(_returnTrip);
        col.Controls.Add(Heading("Last flight"));
        col.Controls.Add(_debriefList);
        _showDebrief.Click += (_, _) => { if (_lastDebrief is { } d) ShowDebriefWindow(d); };
        col.Controls.Add(_showDebrief);
        col.Controls.Add(Heading("The trip back"));
        col.Controls.Add(_returnStatus);
        var row = Row();
        row.Controls.Add(_returnActions.Book);
        row.Controls.Add(_returnActions.Charter);
        row.Controls.Add(_returnActions.Add);
        col.Controls.Add(row);
        HideTripButtons(_returnActions);
    }

    /// <summary>The report of the flight just flown, and the choices for flying back where it came from (from where
    /// it really landed, so a diversion's trip back starts at the diversion airport).</summary>
    private async Task LoadDebriefAsync()
    {
        _debriefList.SetLines(new[] { "Loading the report..." });
        var login = await _svc.EnsureLoginAsync();
        if (!login.Ok) { _debriefList.SetLines(new[] { login.Explain() + "." }); return; }
        var last = await _svc.NewestReportAsync();
        if (IsDisposed) return;
        if (last == null) { _debriefList.SetLines(new[] { "The report is not available yet. Open the Logbook tab later." }); return; }
        _lastReport = last;
        var detail = await _svc.Api.GetReportDetailAsync(last.Id);
        if (IsDisposed) return;
        var report = detail.Ok && detail.Data is { } d ? ReportLines(d)
            : new List<string> { FormattableString.Invariant($"{last.Number}, {last.Dep} to {last.Arr}, rating {last.Rating:0.#} percent") };
        // what the flight did in the friendly competition: right after the policy check, ahead of the report itself
        var news = await CompetitionNewsAsync(last.Id);
        if (IsDisposed) return;
        report.InsertRange(report.Count > 0 && report[0].StartsWith("Policy check", StringComparison.Ordinal) ? 1 : 0, _challengeNews.Concat(_personalNews).Concat(news));
        await PresentDebrief(last, news);
        _debriefList.SetLines(report);
        _debriefList.AccessibleName = $"Last flight, {last.Dep} to {last.Arr}";
        _returnTrip = new SimBriefPlan("", "", last.Arr, last.Dep, "", last.AircraftType, "", "", -1, -1, 0, 0, 0, 0, 0, null);
        _returnActions.AircraftId = _lastBookedAircraftId;
        _returnStatus.Text = await UpdateTripActionsAsync(_returnActions, _returnTrip);
        ApplyStage();
    }

    /// <summary>
    /// After a flight, the friendly competition (FsaCompetition.FlightNews): places climbed, the airline's goal, the
    /// streak, personal bests, firsts and milestones. Shown in a window when the setting is on (PostNotice), and
    /// remembered for "who passed you" at the next start. Falls back to the plain week line when the flight is not
    /// in the airline's log yet.
    /// </summary>
    private async Task<List<string>> CompetitionNewsAsync(int reportId)
    {
        try
        {
            var airline = await _svc.Api.GetAirlineFlightsAsync(2000);   // reaches back far enough for "the airline's first flight into"
            if (!airline.Ok || airline.Data == null || _svc.Pilot == null) return await YourWeekAsync();
            _airlineFlights = airline.Data;
            _airlineFlightsAt = DateTime.UtcNow;
            // read afresh: a flight earlier today (Four in a Day, Busy Week) must count with this one
            var history = await _svc.MyFlightsAsync(refresh: true) ?? new List<FsaAirlineFlight>();
            var mine = airline.Data.FirstOrDefault(f => f.Id == reportId) ?? history.FirstOrDefault(f => f.Id == reportId);
            if (mine == null) return await YourWeekAsync();
            var all = airline.Data.Any(f => f.Id == mine.Id) ? airline.Data : airline.Data.Append(mine).ToList();
            var now = DateTime.UtcNow;
            // the pilot's own firsts and milestones are their own section (always told, below); the competition keeps the rest
            var news = FsaCompetition.FlightNews(all, history, mine, now, icao => FsAirlinesService.AirportName(_svc.Airports, icao), includePersonal: false);
            // challenges this flight completed: told whether or not the competition news is on (PresentDebrief)
            var myFlights = history.Any(f => f.Id == mine.Id) ? history : history.Append(mine).ToList();
            var completed = FsaChallenges.CompletedByFlight(await _svc.ChallengesAsync(), myFlights, mine, now);
            _challengeNews = completed.Select(c => $"Challenge complete: {c.Title}. {c.Task}").ToList();
            // new airports and countries, types, career milestones and anniversaries, from the pilot's whole FS Airlines record
            _personalNews = FsaPassport.FlightNews(myFlights, mine, FsaChallenges.CountryForCount,
                icao => FsAirlinesService.AirportName(_svc.Airports, icao), FsaLiveTracker.ShortTypeName);
            if (completed.Count > 0) Log.Info("challenges", $"completed by {mine.Number}: {string.Join(", ", completed.Select(c => c.Id))}");
            var state = CompetitionState.Load();
            (state.SnapshotWeek, state.BehindMe) = FsaCompetition.Snapshot(all, _svc.Pilot.PilotId, now);
            state.Save();
            // shown by PresentDebrief: in the flight debrief, or as its own window when the debrief is off
            _competitionNews = news;
            return news.Count > 0 ? news : await YourWeekAsync();
        }
        catch (Exception ex)
        {
            Log.Warn("Competition", $"flight news: {ex.Message}");
            return new List<string>();
        }
    }

    private List<string> _competitionNews = new();
    private List<string> _challengeNews = new();
    private List<string> _personalNews = new();

    /// <summary>
    /// After a filed report: the flight debrief (FlightDebrief, from FSA Companion's own recording, the runway landed
    /// on and the report's row in the airline log already read for the competition — no extra FS Airlines calls),
    /// with the competition news as a section and Share my flight. Shown at once when this window is in front, else
    /// its verdict is spoken and it opens when the window is next shown; Show debrief opens it again.
    /// </summary>
    /// <summary>
    /// The recording, when it is this flight's: it must have run until a few minutes ago and ended near the arrival.
    /// FSA Companion started after the landing (the file holds the flight before), or closed during the flight and
    /// opened again after it, would otherwise debrief another flight. Empty: the debrief says it was not recorded.
    /// </summary>
    private IReadOnlyList<FlightSample> RecordingOf(string dep, string arr, NavData.IAirportDataProvider? db)
    {
        var s = _svc.Recorder.Samples;
        if (s.Count == 0) return Array.Empty<FlightSample>();
        bool Near(FlightSample x, string icao) => db?.GetAirport(icao) is not { } ap || FlightDebrief.Metres(x.Lat, x.Lon, ap.Latitude, ap.Longitude) <= 30 * 1852;
        // it must end at this flight's arrival, and either start at its departure (a whole flight, however long ago it
        // landed: a report uploaded later) or have run until a few minutes ago (a recording resumed in the air)
        if (!Near(s[^1], arr)) return Array.Empty<FlightSample>();
        bool whole = db?.GetAirport(dep) != null && Near(s[0], dep);
        if (!whole && (DateTime.UtcNow - s[^1].Utc).TotalMinutes > 30) return Array.Empty<FlightSample>();
        return s;
    }

    private async Task PresentDebrief(FsaReportSummary last, List<string> news)
    {
        var compNews = _competitionNews;
        _competitionNews = new();
        var challengeNews = _challengeNews;
        _challengeNews = new();
        var personalNews = _personalNews;
        _personalNews = new();
        try
        {
            var mine = _airlineFlights?.FirstOrDefault(f => f.Id == last.Id);
            string arr = mine?.Arr ?? last.Arr;
            var db = _svc.Airports;
            var input = new FlightDebriefInput(RecordingOf(mine?.Dep ?? last.Dep, arr, db), arr, db?.GetRunways(arr) ?? new List<NavData.Runway>(),
                db?.GetAirport(arr), _svc.FiledTouchdownFpm, _svc.FiledPenalties, mine, _airlineFlights ?? new List<FsaAirlineFlight>(),
                icao => FsAirlinesService.AirportName(db, icao), _svc.FiledOnTime, _svc.FiledLateMinutes);
            var result = FlightDebrief.Build(input);
            // the landing joins the pilot's own landing-conditions record (kept on this computer), debrief shown or not
            if (result.Landing is { } landed)
                personalNews = personalNews.Concat(_svc.RecordLanding(landed, FsAirlinesService.AirportName(db, arr))).ToList();
            if (!Settings.ShowFlightDebrief)
            {
                // a challenge completed just by flying, and the pilot's own milestones: always told, whatever the
                // competition setting, in one window
                var own = challengeNews.Concat(personalNews).ToList();
                if (own.Count > 0 && !PostNotice(challengeNews.Count > 0 ? "Challenge complete" : "Your milestones",
                        challengeNews.Count > 0 ? "Challenges and milestones from this flight" : "What this flight added to your record", own))
                    _announcer.AnnounceWithQueue(string.Join(" ", own));
                if (compNews.Count > 0 && Settings.SpeakCompetitionNews && !PostNotice("Friendly competition", "Your flight in the competition", compNews))
                    _announcer.AnnounceWithQueue(string.Join(" ", compNews));
                return;
            }
            var sections = result.Sections.ToList();
            // training: how far this flight took the pilot, and what comes next (OfferTrainingAsync after the debrief)
            bool offerTraining = false;
            string? congrats = null;   // spoken only when the debrief cannot open now (it leads the debrief otherwise)
            if (mine != null && await _svc.RoutesAsync() is { } allRoutes && allRoutes.Any(r => r.FlightType == 1 && Same(r.Dep, mine.Dep) && Same(r.Arr, mine.Arr)))
            {
                var history = await _svc.HistoryOrEmptyAsync() ?? new List<FsaAirlineFlight>();
                if (history.All(f => f.Id != mine.Id)) history = history.Prepend(mine).ToList();
                var progress = FsaTraining.Progress(history, allRoutes, await _svc.IsTraineeRankAsync());
                string first = _svc.Pilot?.Name ?? "";
                if (progress.JustCompleted)
                {
                    congrats = FsaTraining.Congratulations(first, _svc.Live.AirlineName ?? "the airline");
                    sections.Insert(1, new DebriefSection("Training", new List<string> { congrats }));
                    Log.Info("training", $"completed with {mine.Number}");
                }
                else if (progress.NeedsTraining)
                {
                    sections.Insert(1, new DebriefSection("Training", FsaTraining.Continue(first, progress, null, icao => FsAirlinesService.AirportName(_svc.Airports, icao)).Take(1)
                        .Append("Press Next training flight, below, to choose your next one.").ToList()));
                    offerTraining = true;
                }
            }
            if (personalNews.Count > 0) sections.Insert(Math.Min(1, sections.Count), new DebriefSection("Your milestones", personalNews));
            if (challengeNews.Count > 0) sections.Insert(Math.Min(1, sections.Count), new DebriefSection("Challenge complete", challengeNews));
            if (compNews.Count > 0 && Settings.SpeakCompetitionNews) sections.Add(new DebriefSection("Friendly competition", compNews));
            string? share = mine != null ? FlightShare.Text(mine, result, result.Highlights.Concat(challengeNews).Concat(personalNews.Take(2)).Concat(compNews.Take(2)), icao => FsAirlinesService.AirportName(db, icao)) : null;
            string title = $"Flight debrief, {last.Dep} to {last.Arr}";
            _lastDebrief = (title, sections, share);
            _showDebrief.Visible = true;
            Log.Info("debrief", $"{last.Number} {last.Dep}-{last.Arr}: {result.Score} {result.Verdict}, {_svc.Recorder.Samples.Count} samples");
            // one window: a pilot in training reaches the next training flight from the debrief's own button
            var filed = mine;
            if (!PostWindow(() =>
                {
                    var dlg = new FsaDebriefDialog(title, sections, share, SayResult, nextTraining: offerTraining);
                    dlg.FormClosed += (_, _) =>
                    {
                        if (dlg.DialogResult == DialogResult.Yes && !IsDisposed)
                            BeginInvoke(new Action(async () => await OfferTrainingAsync(onlyWhileTraining: true, justFiled: filed)));
                    };
                    return dlg;
                }))
                _announcer.AnnounceWithQueue((congrats != null ? congrats + " " : "") + (challengeNews.Count > 0 ? string.Join(" ", challengeNews) + " " : "")
                    + $"{result.Sections[0].Lines[0]} The full debrief opens when you bring FSA Companion to the front.");
        }
        catch (Exception ex) { Log.Warn("debrief", ex.ToString()); }
    }

    private void ShowDebriefWindow((string title, List<DebriefSection> sections, string? share) d)
    {
        using var dlg = new FsaDebriefDialog(d.title, d.sections, d.share, SayResult);
        dlg.ShowDialog(this);
    }

    /// <summary>After a flight: where it puts the pilot this week, and the next step up (the Airline tab's rule).</summary>
    private async Task<List<string>> YourWeekAsync()
    {
        var r = await _svc.Api.GetAirlineFlightsAsync(500);
        if (!r.Ok || r.Data == null || _svc.Pilot == null) return new List<string>();
        _airlineFlights = r.Data;
        _airlineFlightsAt = DateTime.UtcNow;
        var (from, to) = FsaLeaderboard.Period(0, DateTime.UtcNow);
        var you = FsaLeaderboard.Build(r.Data, from, to, _svc.Pilot.PilotId, "this week").You;
        return you.Select(l => l.StartsWith("You are number", StringComparison.Ordinal) ? "This week: " + l : l).ToList();
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
