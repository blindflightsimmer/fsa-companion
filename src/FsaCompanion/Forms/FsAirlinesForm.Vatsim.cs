using FsaCompanion.Infrastructure;
using FsaCompanion.Services;

namespace FsaCompanion.Forms;

/// <summary>
/// The VATSIM tab: VATSIM's events and the airports busiest on VATSIM right now (VATSIM's own public data, none of the
/// FS Airlines allowance). Choosing one goes through the usual steps: the way to fly it (an event's route, or into or
/// out of one of its airports), a scheduled flight when the airline flies it, else a charter or a new schedule route,
/// the move to the departure, an aircraft moved there when none is free, the booking and SimBrief.
/// </summary>
public sealed partial class FsAirlinesForm
{
    private readonly TextBox _vatsimStatus = StatusBox("VATSIM status");
    private readonly ComboBox _eventWhen = Combo("Show events", 180);
    private readonly ComboBox _eventWhere = Combo("Event airports", 220);
    private readonly DisplayListBox _eventList = List("VATSIM events", 200);
    private readonly DisplayListBox _busyList = List("Busiest airports on VATSIM now", 170);
    private readonly DisplayListBox _atcList = List("Airports with ATC online on VATSIM now", 170);
    private List<VatsimAtcAirport> _shownAtc = new();
    private List<VatsimEvent> _shownEvents = new();
    private List<VatsimBusyAirport> _shownBusy = new();
    private List<VatsimEvent>? _allEvents;
    private bool _vatsimLoading;

    private TabPage BuildVatsimTab()
    {
        var page = new TabPage("VATSIM");
        var col = Column();
        col.Controls.Add(Heading("Status"));
        col.Controls.Add(_vatsimStatus);
        var filters = Row();
        filters.Controls.Add(new Label { Text = "Show:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) });
        filters.Controls.Add(_eventWhen);
        filters.Controls.Add(new Label { Text = "Airports:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) });
        filters.Controls.Add(_eventWhere);
        col.Controls.Add(filters);
        col.Controls.Add(Heading("VATSIM events (press Enter to fly into or out of one)"));
        col.Controls.Add(_eventList);
        var eventButtons = Row();
        var flyInto = new Button { Text = "Fly &into this event", AutoSize = true };
        flyInto.Click += async (_, _) => await SafelyAsync(() => FlySelectedEventAsync(into: true));
        var flyOut = new Button { Text = "Fly &out of this event", AutoSize = true };
        flyOut.Click += async (_, _) => await SafelyAsync(() => FlySelectedEventAsync(into: false));
        var details = new Button { Text = "Event &details", AutoSize = true };
        details.Click += (_, _) => ShowEventDetails();
        var refresh = new Button { Text = "&Refresh", AutoSize = true };
        refresh.Click += async (_, _) => await LoadVatsimAsync(refresh: true);
        eventButtons.Controls.Add(flyInto); eventButtons.Controls.Add(flyOut); eventButtons.Controls.Add(details); eventButtons.Controls.Add(refresh);
        col.Controls.Add(eventButtons);
        col.Controls.Add(Heading("Busiest airports on VATSIM now (press Enter to fly into or out of one)"));
        col.Controls.Add(_busyList);
        var busyButtons = Row();
        var busyInto = new Button { Text = "Fly into this &airport", AutoSize = true };
        busyInto.Click += async (_, _) => await SafelyAsync(() => FlySelectedBusyAsync(into: true));
        var busyOut = new Button { Text = "Fly out of this air&port", AutoSize = true };
        busyOut.Click += async (_, _) => await SafelyAsync(() => FlySelectedBusyAsync(into: false));
        busyButtons.Controls.Add(busyInto); busyButtons.Controls.Add(busyOut);
        col.Controls.Add(busyButtons);
        col.Controls.Add(Heading("Airports with ATC online on VATSIM now (press Enter to fly into or out of one)"));
        col.Controls.Add(_atcList);
        var atcButtons = Row();
        var atcInto = new Button { Text = "Fly i&nto this ATC airport", AutoSize = true };
        atcInto.Click += async (_, _) => await SafelyAsync(() => FlySelectedAtcAsync(into: true));
        var atcOut = new Button { Text = "Fly o&ut of this ATC airport", AutoSize = true };
        atcOut.Click += async (_, _) => await SafelyAsync(() => FlySelectedAtcAsync(into: false));
        atcButtons.Controls.Add(atcInto); atcButtons.Controls.Add(atcOut);
        col.Controls.Add(atcButtons);
        page.Controls.Add(col);

        _eventWhen.Items.AddRange(new object[] { "On now", "Next 24 hours", "Next 7 days", "All upcoming" });
        _eventWhen.SelectedIndex = 1;
        _eventWhere.Items.AddRange(new object[] { "Any airport", "Airports in our schedule" });
        _eventWhere.SelectedIndex = 0;
        _eventWhen.SelectedIndexChanged += async (_, _) => await ShowEventsAsync();
        _eventWhere.SelectedIndexChanged += async (_, _) => await ShowEventsAsync();
        _eventList.KeyDown += async (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.Handled = e.SuppressKeyPress = true;
            if (SelectedEvent() == null) return;   // the line is a message, not an event: it already says what to do
            using var chain = BeginChain();
            if (AskInto("event") is bool into) await SafelyAsync(() => FlySelectedEventAsync(into));
        };
        _busyList.KeyDown += async (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.Handled = e.SuppressKeyPress = true;
            if (SelectedBusy() == null) return;
            using var chain = BeginChain();
            if (AskInto("airport") is bool into) await SafelyAsync(() => FlySelectedBusyAsync(into));
        };
        _atcList.KeyDown += async (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.Handled = e.SuppressKeyPress = true;
            if (SelectedAtc() == null) return;
            using var chain = BeginChain();
            if (AskInto("airport") is bool into) await SafelyAsync(() => FlySelectedAtcAsync(into));
        };
        _vatsimStatus.Text = "Reading VATSIM's events and traffic...";
        return page;
    }

    private string AirportLabel(string icao) => FsAirlinesService.AirportName(_svc.Airports, icao);

    /// <summary>Both lists from VATSIM (kept a few minutes; Refresh or F5 reads again).</summary>
    private async Task LoadVatsimAsync(bool refresh = false)
    {
        if (_vatsimLoading) return;
        _vatsimLoading = true;
        try
        {
            _vatsimStatus.Text = "Reading VATSIM's events and traffic...";
            var events = _svc.Vatsim.EventsAsync(refresh);
            var busy = _svc.Vatsim.BusyAirportsAsync(refresh);
            _allEvents = await events;
            var busiest = await busy;
            var atc = await _svc.Vatsim.AtcAsync();   // the same feed, already read
            var shownBusy = busiest ?? new();
            var atcNow = atc;
            // the airport names come from the navigation database: read them away from the window's thread
            var (busyLines, shownAtc, atcLines) = await Task.Run(() =>
            {
                var bl = shownBusy.Select(b => VatsimTraffic.Describe(b, AirportLabel) + (atcNow?.At(b.Icao) is { } a ? $". ATC: {a.Words}" : atcNow?.KnowsAbove == true ? ". No ATC" : "")).ToList();
                var traffic = shownBusy.ToDictionary(b => b.Icao, b => b.Total, StringComparer.OrdinalIgnoreCase);
                // the most positions first (a fully staffed airport is the best VATSIM has to offer), then the busiest
                var sa = (atcNow?.Local.Keys ?? Enumerable.Empty<string>()).Select(k => atcNow!.At(k)!).OrderByDescending(a => a.Positions.Count).ThenByDescending(a => traffic.GetValueOrDefault(a.Icao))
                    .ThenBy(a => a.Icao, StringComparer.Ordinal).ToList();
                var al = sa.Select(a => $"{AirportLabel(a.Icao)}: {a.Words}" + (traffic.TryGetValue(a.Icao, out int n) ? $", {n} pilots departing or arriving" : "")).ToList();
                return (bl, sa, al);
            });
            if (IsDisposed) return;
            _shownBusy = shownBusy;
            _busyList.SetLines(_shownBusy.Count > 0 ? busyLines
                : new List<string> { busiest == null ? "VATSIM's live traffic could not be read." : "Nobody is flying on VATSIM right now." });
            _shownAtc = shownAtc;
            _atcList.SetLines(_shownAtc.Count > 0 ? atcLines
                : new List<string> { atc == null ? "VATSIM's live controllers could not be read." : "No airport controllers are online on VATSIM right now." });
            _atcList.AccessibleName = $"Airports with ATC online on VATSIM now, {_shownAtc.Count}";
            if (_shownAtc.Count > 0 && _atcList.SelectedIndex < 0) _atcList.SelectedIndex = 0;
            _busyList.AccessibleName = $"Busiest airports on VATSIM now, {_shownBusy.Count}";
            if (_shownBusy.Count > 0 && _busyList.SelectedIndex < 0) _busyList.SelectedIndex = 0;
            await ShowEventsAsync();
        }
        catch (Exception ex) { Log.Warn("vatsim", ex.ToString()); _vatsimStatus.Text = "VATSIM could not be read: " + ex.Message; }
        finally { _vatsimLoading = false; }
    }

    private int _eventsShowRun;

    private async Task ShowEventsAsync()
    {
        int run = ++_eventsShowRun;   // a filter changed again while this one waited: only the newest shows
        if (_allEvents == null) { _vatsimStatus.Text = "VATSIM's events could not be read. Press Refresh to try again."; _eventList.SetLines(Array.Empty<string>()); return; }
        ISet<string>? served = null;
        if (_eventWhere.SelectedIndex == 1)
        {
            var routes = await _svc.RoutesAsync();
            if (run != _eventsShowRun) return;
            served = routes == null ? null : new HashSet<string>(routes.SelectMany(r => new[] { r.Dep, r.Arr }), StringComparer.OrdinalIgnoreCase);
        }
        var now = DateTime.UtcNow;
        var all = _allEvents;
        var when = (VatsimEventWhen)Math.Max(0, _eventWhen.SelectedIndex);
        // the airport names come from the navigation database: read them away from the window's thread
        var (shown, lines) = await Task.Run(() =>
        {
            var list = VatsimEvents.Filter(all, now, when, served);
            return (list, list.Select(e => VatsimEvents.Describe(e, now, AirportLabel)).ToList());
        });
        if (run != _eventsShowRun || IsDisposed) return;
        // the event the cursor is on stays selected through a reload (the same event, wherever it now is in the list)
        var was = SelectedEvent();
        int keep = was == null ? -1 : shown.FindIndex(e => was.Id != 0 ? e.Id == was.Id : e.Name == was.Name && e.StartUtc == was.StartUtc);
        _shownEvents = shown;
        _eventList.SetLines(_shownEvents.Count > 0 ? lines
            : new List<string> { "No events for this choice. Try Next 7 days or Any airport." });
        _eventList.AccessibleName = $"VATSIM events, {_shownEvents.Count}";
        if (_shownEvents.Count > 0)
        {
            int to = keep >= 0 ? keep : 0;   // gone (or nothing was selected): the first one
            if (_eventList.SelectedIndex != to) _eventList.SelectedIndex = to;
        }
        _vatsimStatus.Text = $"{_shownEvents.Count} VATSIM events" + (_eventWhere.SelectedIndex == 1 ? " at airports in our schedule" : "") +
                             $", the {_shownBusy.Count} busiest airports on VATSIM now, and {_shownAtc.Count} airports with ATC online. Press Enter on one to fly into or out of it.";
    }

    private void ShowEventDetails()
    {
        int i = _eventList.SelectedIndex;
        if (i < 0 || i >= _shownEvents.Count) return;
        var e = _shownEvents[i];
        var lines = new List<string> { VatsimEvents.Describe(e, DateTime.UtcNow, AirportLabel) };
        if (e.Summary.Length > 0) lines.Add(e.Summary);
        lines.AddRange(VatsimEvents.AirportsOf(e).Select(AirportLabel));
        if (e.Link.Length > 0) lines.Add("More on VATSIM's website: " + e.Link);
        PostWindow(() => new FsaNoticeDialog(e.Name, "Event", lines));
    }

    /// <summary>Enter on a list: into or out of it (null when cancelled).</summary>
    private bool? AskInto(string what)
    {
        using var pick = new FsaPickDialog(Step($"Fly into or out of this {what}"), "Fly", new[] { $"Fly into this {what}", $"Fly out of this {what}" }, "&Next");
        return pick.ShowDialog(this) == DialogResult.OK && pick.ChosenIndex >= 0 ? pick.ChosenIndex == 0 : null;
    }

    /// <summary>Into or out of the selected event: with more than one way (several airports, or routes it names), the
    /// pilot chooses; then <see cref="FlyIntoAsync"/> or <see cref="FlyBetweenAsync"/>.</summary>
    private VatsimEvent? SelectedEvent() =>
        _eventList.SelectedIndex >= 0 && _eventList.SelectedIndex < _shownEvents.Count ? _shownEvents[_eventList.SelectedIndex] : null;

    private VatsimAtcAirport? SelectedAtc() =>
        _atcList.SelectedIndex >= 0 && _atcList.SelectedIndex < _shownAtc.Count ? _shownAtc[_atcList.SelectedIndex] : null;

    private async Task FlySelectedAtcAsync(bool into)
    {
        if (SelectedAtc() is not { } a) { SayResult("Choose an airport in the list first."); return; }
        if (into) await FlyIntoAsync(a.Icao, $"Into {AirportLabel(a.Icao)}");
        else await FlyBetweenAsync(a.Icao, null, $"Out of {AirportLabel(a.Icao)}");
    }

    private VatsimBusyAirport? SelectedBusy() =>
        _busyList.SelectedIndex >= 0 && _busyList.SelectedIndex < _shownBusy.Count ? _shownBusy[_busyList.SelectedIndex] : null;

    /// <summary>A button's or Enter's work, with anything that goes wrong said rather than only logged.</summary>
    private async Task SafelyAsync(Func<Task> work)
    {
        try { await work(); }
        catch (Exception ex) { Log.Warn("vatsim", ex.ToString()); SayResult("Something went wrong: " + ex.Message); }
    }

    /// <summary>An airport code typed by the pilot: four letters or digits, known to the navigation database when
    /// there is one; otherwise said why and null.</summary>
    private string? AskAirport(string title, string prompt, string initial = "")
    {
        if (TakeNote() is { } note) prompt = note + " " + prompt;
        string? text = FsaInputBox.Ask(this, Step(title), prompt, initial);
        if (string.IsNullOrWhiteSpace(text)) return null;
        string icao = text.Trim().ToUpperInvariant();
        if (icao.Length != 4 || !icao.All(char.IsLetterOrDigit)) { SayResult($"{icao} is not an airport code. Type the four-letter ICAO code."); return null; }
        if (_svc.Airports != null && _svc.Airports.GetAirport(icao) == null) { SayResult($"{icao} is not in your navigation database, so it was not used. Check the code."); return null; }
        return icao;
    }

    private async Task FlySelectedEventAsync(bool into)
    {
        if (SelectedEvent() is not { } e) { SayResult("Choose an event in the list first."); return; }
        using var chain = BeginChain();
        var legs = VatsimEvents.Legs(e, AirportLabel, into);
        if (legs.Count == 0) { SayResult("This event names no airport to fly to."); return; }
        var leg = legs[0];
        if (legs.Count > 1)
        {
            using var pick = new FsaPickDialog(Step($"Fly {(into ? "into" : "out of")} {e.Name}"), into ? "Where to fly into" : "Where to fly out of", legs.Select(l => l.Label).ToList(), "&Next");
            if (pick.ShowDialog(this) != DialogResult.OK || pick.ChosenIndex < 0) return;
            leg = legs[pick.ChosenIndex];
        }
        var hours = (e.StartUtc, e.EndUtc);
        if (leg.Dep != null && leg.Arr != null) await FlyBetweenAsync(leg.Dep, leg.Arr, e.Name, eventHours: hours, into: true);   // an event route: both ends known
        else if (into) await FlyIntoAsync(leg.Arr!, e.Name, hours);
        else await FlyBetweenAsync(leg.Dep, null, e.Name, eventHours: hours, into: false);
    }

    private async Task FlySelectedBusyAsync(bool into)
    {
        if (SelectedBusy() is not { } busy) { SayResult("Choose an airport in the list first."); return; }
        string icao = busy.Icao;
        if (into) await FlyIntoAsync(icao, $"Into {AirportLabel(icao)}");
        else await FlyBetweenAsync(icao, null, $"Out of {AirportLabel(icao)}");
    }

    /// <summary>
    /// Into <paramref name="arr"/>: from the airport the pilot is at, or from another one they type; then the flights
    /// from there to <paramref name="arr"/> (or a charter). The move to another airport is asked for, with its cost,
    /// only once a flight or charter is chosen. Already at <paramref name="arr"/>, only another airport is offered.
    /// </summary>
    private async Task FlyIntoAsync(string arr, string title, (DateTime start, DateTime end)? eventHours = null, string? preferIcao = null)
    {
        if (!BookingOpen()) return;
        using var chain = BeginChain();
        var login = await _svc.FreshPilotAsync();
        if (!login.Ok) { SayResult(login.Explain()); return; }
        string here = login.Data!.Location;
        bool there = Same(here, arr);
        var options = new List<string>();
        if (!there) options.Add($"Fly from where I am, {AirportLabel(here)}");
        options.Add("Fly from another airport (you are asked to move there once you choose a flight)");
        using (var pick = new FsaPickDialog(Step(there ? $"You are already at {AirportLabel(arr)}" : $"Fly into {AirportLabel(arr)}: where from?"), "Start from", options, "&Next", note: TakeNote()))
        {
            if (pick.ShowDialog(this) != DialogResult.OK || pick.ChosenIndex < 0) return;
            if (!there && pick.ChosenIndex == 0) { await FlyBetweenAsync(here, arr, title, preferIcao, eventHours, true); return; }
        }
        if (AskAirport(title, $"Fly from which airport? Type its ICAO code. You will fly from there to {arr}.") is not { } from) return;
        if (Same(from, arr)) { SayResult($"That is {arr} itself. Choose another airport to fly from."); return; }
        await FlyBetweenAsync(from, arr, title, preferIcao, eventHours, true);   // the move is offered once a flight or charter is chosen
    }

    /// <summary>
    /// From <paramref name="dep"/> to <paramref name="arr"/> (either may be open): the airline's scheduled flights that
    /// fly it, those from the pilot's airport first, with a charter or a new schedule route as the alternative; with
    /// none scheduled, the charter or the new route. Then the usual steps (move, aircraft, booking, SimBrief).
    /// </summary>
    /// <param name="preferIcao">An aircraft type to start the aircraft choice on (a challenge that needs one).</param>
    /// <param name="eventHours">A VATSIM event's hours: each flight then says whether you would land (or leave) during
    /// it, and those that would come first.</param>
    /// <param name="plan">The pilot's SimBrief plan for these two airports, when there is one: a charter takes its
    /// loads as limits and a new schedule route its times and route.</param>
    private async Task FlyBetweenAsync(string? dep, string? arr, string title, string? preferIcao = null,
        (DateTime start, DateTime end)? eventHours = null, bool into = true, SimBriefPlan? plan = null, FsaAircraft? preferAircraft = null)
    {
        using var chain = BeginChain();
        try
        {
            if (!BookingOpen()) return;
            var login = await _svc.FreshPilotAsync();
            if (!login.Ok) { SayResult(login.Explain()); return; }
            string here = login.Data!.Location;
            var routes = await _svc.RoutesAsync();
            if (routes == null) { SayResult("The airline's schedule could not be read. Try again in a moment."); return; }
            // a pilot still in training flies the training flights first (Flight suggestions has them)
            if (await _svc.MyFlightsAsync() is { } history && FsaTraining.Progress(history, routes).NeedsTraining && await _svc.IsTraineeRankAsync() != false)
            {
                SayResult("You are still in training: fly your training flights first. Flight suggestions on the Flight tab shows them.");
                return;
            }
            var flights = VatsimFlights.Scheduled(routes, dep, arr, here, DateTime.UtcNow);
            if (eventHours is { } ev)   // landing (or leaving) during the event first; the order within each kept
                flights = flights.Select((r, i) => (r, i, rank: VatsimFlights.EventTiming(DateTime.UtcNow, r.DurationMinutes, ev.start, ev.end, into)?.rank ?? 3))
                    .OrderBy(x => x.rank).ThenBy(x => x.i).Select(x => x.r).ToList();
            bool canAdd = dep != null && arr != null && _svc.CanAddRoutes != false;
            // one step: a scheduled flight from the list, or the two other ways on as their own buttons
            string where = dep != null && arr != null ? $"{AirportLabel(dep)} to {AirportLabel(arr)}" : dep != null ? $"from {AirportLabel(dep)}" : $"to {AirportLabel(arr!)}";
            var items = flights.Count > 0 ? flights.Take(40).Select(r => RouteLine(r, here, eventHours, into)).ToList()
                : new List<string> { $"The airline has no scheduled flight {where}. Book a charter" + (canAdd ? ", or add it to the airline schedule." : ".") };
            var extra = new List<(string, DialogResult)> { ("Book a c&harter instead", DialogResult.Retry) };
            if (canAdd) extra.Add(("&Add it to the airline schedule", DialogResult.Ignore));
            DialogResult answer;
            int k;
            using (var pick = new FsaPickDialog(Step(flights.Count > 0 ? $"{title}: scheduled flights {where}" : $"{title}: no scheduled flight {where}"),
                       flights.Count > 0 ? "Scheduled flights" : "No scheduled flight", items, "&Book this flight", 0, extra, showOk: flights.Count > 0, note: TakeNote()))
            {
                answer = pick.ShowDialog(this);
                k = pick.ChosenIndex;
            }
            // an aircraft suggested for this trip (Find a flight's real-world list): the aircraft step starts on it
            if (answer == DialogResult.OK && k >= 0 && k < flights.Count) await FlyRouteAsync(flights[k], preferAircraft, title, preferIcao: preferIcao);
            else if (answer == DialogResult.Retry) await CharterBetweenAsync(dep, arr, title, preferIcao, plan, preferAircraft?.Id);
            else if (answer == DialogResult.Ignore) await AddBetweenAsync(dep!, arr!, title, plan, preferAircraft);
        }
        catch (Exception ex)
        {
            Log.Warn("vatsim", ex.ToString());
            SayResult("Something went wrong: " + ex.Message);
        }
    }

    private string RouteLine(FsaRoute r, string here, (DateTime start, DateTime end)? eventHours = null, bool into = true)
    {
        string length = r.DurationMinutes > 0 ? $", {(r.TimesEstimated ? "about " : "")}{FsaOnTime.Span(r.DurationMinutes)}" : "";
        string from = string.Equals(r.Dep, here, StringComparison.OrdinalIgnoreCase) ? ", from your airport" : $", after a move to {r.Dep}";
        string timing = eventHours is { } ev && VatsimFlights.EventTiming(DateTime.UtcNow, r.DurationMinutes, ev.start, ev.end, into) is { } t ? $"; leaving within the hour, {t.words}" : "";
        return $"{r.Number}, {AirportLabel(r.Dep)} to {AirportLabel(r.Arr)}, departs {r.DepTime:0000} UTC{length}{from}{timing}";
    }

    /// <summary>A charter: the move to the departure (an event's "into" leaves from where the pilot is), the destination
    /// asked for when the way chosen leaves it open, then the Charter booking with it filled in and the aircraft that
    /// can be chartered there; with none, the offer to move an aircraft there.</summary>
    private async Task CharterBetweenAsync(string? dep, string? arr, string title, string? preferIcao = null, SimBriefPlan? plan = null, int? preselectId = null)
    {
        if (!BookingOpen()) return;
        using var chain = BeginChain();
        string at = dep ?? _svc.Pilot?.Location ?? "";
        // the destination first, and an aircraft at the departure, before anything costs money
        string? dest = arr ?? AskAirport(title, $"Where to from {at}? Type the destination's ICAO code.");
        if (dest == null) return;
        if (Same(dest, at)) { SayResult($"The charter would leave from and land at {at}. Choose another destination."); return; }
        bool freeThere = (await _svc.FleetListAsync())?.Any(a => a.FreeForBooking && !FsaTraining.InTrainingFleet(a) && Same(a.Location, at)) ?? true;
        // the pilot's own move agreed first, then an aircraft moved there if none is free, then the pilot's move
        var answer = dep != null ? await AskMoveAsync(dep, $"The charter leaves from {dep}.") : MoveAnswer.There;
        if (answer is MoveAnswer.No or MoveAnswer.Failed) return;
        int? arrivedId = null;
        if (!freeThere)
        {
            var (handled, arrived) = await OfferAircraftMoveAsync(at, null, dest, $"The airline has no aircraft free at {at} to charter.");
            if (arrived == null)
            {
                // one utterance: a second SayResult would cut the first off
                if (!handled) SayResult($"The airline has no aircraft free at {at} to charter right now." + (answer == MoveAnswer.Yes ? " You were not moved there." : ""));
                else if (answer == MoveAnswer.Yes) SayResult($"No aircraft is at {at} to charter, so you were not moved there.");
                return;
            }
            arrivedId = arrived.Id;
        }
        if (answer == MoveAnswer.Yes && !await PerformMoveAsync(dep!)) return;
        // a charter starts with no limits, unless a plan made for this flight gives them
        _limitPax.Checked = _limitCargo.Checked = false;
        ApplyPlanLimitsToCharter(plan);
        if (_missionFreight) { _limitPax.Checked = true; _limitPaxValue.Value = 0; }   // a cargo mission: no passengers
        _charterPreselect = arrivedId ?? preselectId;
        if (preferIcao != null) _charterPreferIcao = preferIcao;   // a challenge that needs a type: the list starts on it
        await CharterAircraftAndBookAsync(at, dest, title);
    }

    /// <summary>
    /// The rest of every charter, in one order: the aircraft, the limits, then the booking itself (the SimBrief
    /// airframe, the summary to confirm, the packages) and the offer to plan it in SimBrief. The destination and any
    /// limits to start from are set before this. There is no Charter page any more (2026-12-08): the list of
    /// aircraft and the limit boxes it had are these two steps.
    /// </summary>
    private async Task CharterAircraftAndBookAsync(string at, string dest, string title)
    {
        _charterDest.Text = dest;
        await LoadCharterAircraftAsync();
        if (IsDisposed) return;
        if (_charterList.Count == 0)
        {
            // none listed: either FS Airlines' charter page could not be read, or nothing is free here (a move is offered)
            if (_charterLoadFailed) { SayResult($"The aircraft you can charter at {at} could not be read: {_charterStatus.Text} Try again in a moment."); return; }
            if (!await MoveAircraftForCharterAsync($"No aircraft can be chartered from {at}.") || _charterList.Count == 0) return;
        }
        var names = _charterAircraft.Items.Cast<object>().Select(o => o.ToString() ?? "").ToList();
        using (var pick = new FsaPickDialog(Step($"Charter to {AirportLabel(dest)}: aircraft"), "Aircraft you can charter", names, "&Next", Math.Max(0, _charterAircraft.SelectedIndex), note: TakeNote()))
        {
            if (pick.ShowDialog(this) != DialogResult.OK || pick.ChosenIndex < 0) return;
            _charterAircraft.SelectedIndex = pick.ChosenIndex;
        }
        await ShowCharterCargoSpaceAsync();   // the most this type takes, for the cargo limit to start from
        if (IsDisposed) return;
        using (var limits = new FsaCharterLimitsDialog(Step($"Charter to {AirportLabel(dest)}: limits"),
                   "FS Airlines fills a charter with as many passengers and as much cargo as the aircraft takes. Tick a limit to carry less; " +
                   "leave both unticked for no limit. The load is then kept within your SimBrief airframe in the next steps.",
                   _limitPax.Checked ? (int)_limitPaxValue.Value : null, _limitCargo.Checked ? (int)_limitCargoValue.Value : null,
                   _limitCargoValue.Value, _limitCargoValue.AccessibleName ?? "Cargo limit in kilograms"))
        {
            if (limits.ShowDialog(this) != DialogResult.OK) return;
            _limitPax.Checked = limits.PassengerLimit is int;
            if (limits.PassengerLimit is int p) _limitPaxValue.Value = Math.Clamp(p, (int)_limitPaxValue.Minimum, (int)_limitPaxValue.Maximum);
            _limitCargo.Checked = limits.CargoLimitKg is int;
            if (limits.CargoLimitKg is int c) _limitCargoValue.Value = Math.Clamp(c, _limitCargoValue.Minimum, _limitCargoValue.Maximum);
        }
        await BookCharterAsync();
        if (_hasFlight && _svc.Booked is { IsCharter: true } &&
            MessageBox.Show(this, $"The charter to {dest} is booked. Plan it in SimBrief now?", Step("Plan in SimBrief", title), MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            await PlanInSimBriefAsync();
    }

    /// <summary>A new schedule route for a pilot who may add routes: the usual Add to schedule window with the two
    /// airports, today's next hour and a time from the distance, then the move, the booking and SimBrief.</summary>
    private async Task AddBetweenAsync(string dep, string arr, string title, SimBriefPlan? plan = null, FsaAircraft? preferAircraft = null)
    {
        using var chain = BeginChain();
        var (form, error) = await _svc.RouteFormAsync(refresh: true);
        if (error != null) { SayResult(error + ". Whether you may add routes could not be checked."); return; }
        if (form == null) { SayResult(FsaRouteInsertParser.NoPermission + "."); return; }
        var db = _svc.Airports;
        double nm = db?.GetAirport(dep) is { } a && db.GetAirport(arr) is { } b ? FlightDebrief.Metres(a.Latitude, a.Longitude, b.Latitude, b.Longitude) / 1852 : 0;
        var now = DateTime.UtcNow.AddHours(1);
        int depTime = now.Hour * 100;
        int minutes = Math.Max(30, FsaFlyNext.MinutesFor(nm));
        var arrive = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0).AddMinutes(minutes);
        // a plan already made for these two airports gives the times and the route; otherwise the next hour and the distance
        var initial = plan != null && plan.DepTimeUtc >= 0 ? FsaPlanMatch.NewRoute(plan, form)
            : new FsaNewRoute(form.SuggestedNumber, dep, arr, depTime, arrive.Hour * 100 + arrive.Minute, "1234567", "", "", "", null, 16, null);
        using var dlg = new FsaAddRouteDialog(form, initial, plan?.AircraftIcao is { Length: > 0 } planType ? planType : preferAircraft?.Icao ?? _svc.SimAircraftIcao ?? "", await _svc.FleetListAsync() ?? new List<FsaAircraft>());
        dlg.Text = Step(dlg.Text);
        if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Result is not { } nr) return;
        var (added, message) = await _svc.InsertRouteAsync(nr);
        if (!added) { SayResult(message + "."); return; }
        _addedWithoutPlan.Add(nr.Number.ToUpperInvariant());   // its route and times come from the SimBrief plan, once read
        string lead = $"Added {nr.Number}, {nr.Dep} to {nr.Arr}, to the schedule. ";
        var fresh = await _svc.RoutesAsync(refresh: true);
        var route = fresh?.FirstOrDefault(r => r.Number == nr.Number.ToUpperInvariant() && Same(r.Dep, nr.Dep) && Same(r.Arr, nr.Arr));
        if (!dlg.BookNow || route == null) { SayResult(lead + (dlg.BookNow ? "It is not in the schedule list yet; book it from Find a flight in a moment." : "").Trim()); return; }
        await FlyRouteAsync(route, preferAircraft, title);
    }

    /// <summary>
    /// No aircraft free where the flight leaves: offers the airline's free aircraft that can fly it (the route allows its
    /// type, it has the range; nearest first), asks the website what moving the chosen one costs, and offers the instant
    /// transfer (there now) or the standard one (there in some hours), then moves it and checks it moved (the website's
    /// aircraft list). Handled is true once the pilot was asked (nothing more to say); Arrived is the aircraft when it is
    /// now at <paramref name="at"/>, so the booking can go on with it.
    /// </summary>
    /// <param name="preferIcao">The type wanted: the closest types are listed first (same type, then family), then the nearest.</param>
    /// <param name="ask">False when the pilot already chose to move one (the aircraft list's last choice): no Yes/No first.</param>
    private async Task<(bool handled, FsaAircraft? arrived)> OfferAircraftMoveAsync(string at, FsaRoute? route, string? to, string lead,
        Func<FsaAircraft, bool>? only = null, string? preferIcao = null, bool ask = true)
    {
        var fleet = await _svc.FleetListAsync();
        if (fleet == null) { SayResult($"{lead} The airline's aircraft list could not be read, so no aircraft could be offered to move. Try again in a moment."); return (true, null); }
        var db = _svc.Airports;
        // every airport's position in one query, off the window's thread (a lookup per aircraft froze the window for
        // seconds with a large fleet); without a navigation database: no distances, the list unsorted, no range check
        var positions = db == null ? null : await Task.Run(() => db.AllPositions());
        (double lat, double lon)? Pos(string icao) => positions != null && positions.TryGetValue(icao.ToUpperInvariant(), out var p) ? p : null;
        var here = Pos(at);
        double trip = here is { } h && to != null && Pos(to) is { } dest ? FlightDebrief.Metres(h.lat, h.lon, dest.lat, dest.lon) / 1852 : 0;
        // the training fleet flies training flights only, which never move an aircraft: never offered to move here
        var candidates = fleet.Where(a => a.FreeForBooking && !FsaTraining.InTrainingFleet(a) && !Same(a.Location, at) && FsaAircraftRange.CanFly(a.Icao, trip) && (route == null || FsaFlyNext.Allowed(route, a)) && (only == null || only(a)))
            .Select(a => (a, nm: here is { } hh && Pos(a.Location) is { } p ? FlightDebrief.Metres(p.lat, p.lon, hh.lat, hh.lon) / 1852 : double.MaxValue))
            .OrderBy(x => FsaRealWorldRoutes.Closeness(x.a.Icao, preferIcao, _svc.SimAircraftIcao)).ThenBy(x => x.nm).Take(30).ToList();
        if (candidates.Count == 0) return (false, null);
        if (ask && MessageBox.Show(this, WithNote($"{lead} Move one of the airline's aircraft to {at}? You will hear the cost before anything is paid."), Step($"Move an aircraft to {at}?", "FS Airlines"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return (true, null);
        FsaAircraft ac;
        using (var pick = new FsaPickDialog(Step($"Aircraft to move to {at}"), "Aircraft",
                   candidates.Select(x => FormattableString.Invariant($"{_svc.TypeName(x.a)}, {x.a.Registration}, at {AirportLabel(x.a.Location)}{(x.nm < double.MaxValue ? $", {x.nm:N0} nautical miles away" : "")}, condition {x.a.Condition:0} percent")).ToList(),
                   "&Next"))
        {
            if (pick.ShowDialog(this) != DialogResult.OK || pick.ChosenIndex < 0) return (true, null);
            ac = candidates[pick.ChosenIndex].a;
        }
        // moving away an aircraft another pilot's tour is waiting for strands them: asked first
        if (!await TourAircraftOkAsync(ac.Id, ac.Registration, ac.Location, "Move")) { SayResult($"{ac.Registration} was not moved."); return (true, null); }
        return (true, await MoveAircraftToAsync(ac, at));
    }

    /// <summary>One aircraft to <paramref name="at"/>: the website's quote, instant (there now) or standard (there in
    /// some hours), the move and the check that it moved; every outcome is spoken. The aircraft when it is now there.
    /// Shared by the offers above and the Fleet tab's Move this aircraft.</summary>
    private Task<FsaAircraft?> MoveAircraftToAsync(FsaAircraft ac, string at) =>
        OnceAsync<FsaAircraft?>("move-aircraft", null, () => MoveAircraftToCoreAsync(ac, at));

    private async Task<FsaAircraft?> MoveAircraftToCoreAsync(FsaAircraft ac, string at)
    {
        if (Same(ac.Location, at)) { SayResult($"{ac.Registration} is already at {at}."); return ac; }
        var (quote, error) = await _svc.QuoteAircraftTransferAsync(ac.Id, at);
        if (quote == null) { SayResult($"{ac.Registration} cannot be moved: {error}."); return null; }
        string hours = quote.Hours.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        // the pilot chooses between what the website offers right now (instant is not always on offer)
        var kinds = new List<(bool instant, string text)>();
        if (quote.InstantOffered) kinds.Add((true, FormattableString.Invariant($"Instant transfer: {ac.Registration} is at {at} straight away, for {quote.InstantCost:N0} v$")));
        if (quote.StandardOffered) kinds.Add((false, FormattableString.Invariant($"Standard transfer: {ac.Registration} arrives in {FsaAircraftTransferParser.ArrivalWords(quote.Hours, DateTime.UtcNow)}, for {quote.StandardCost:N0} v$")));
        if (!quote.InstantOffered) kinds.Add((false, "(No instant transfer is offered for this move right now.)"));
        bool instant;
        using (var how = new FsaPickDialog(Step(FormattableString.Invariant($"Move {ac.Registration} from {ac.Location} to {at}, {quote.DistanceNm:N0} nautical miles")), "Transfer",
                   kinds.Select(k => k.text).ToList(), "&Next", initialIndex: quote.InstantOffered && quote.StandardOffered ? 1 : 0))
        {
            if (how.ShowDialog(this) != DialogResult.OK || how.ChosenIndex < 0) return null;
            if (kinds[how.ChosenIndex].text.StartsWith("(", StringComparison.Ordinal)) return null;   // the note, not a choice
            instant = kinds[how.ChosenIndex].instant;
        }
        // the money question, on its own, No by default: the airline pays for the move
        long cost = instant ? quote.InstantCost : quote.StandardCost;
        string arrives = FsaAircraftTransferParser.ArrivalWords(quote.Hours, DateTime.UtcNow);
        string way = instant ? "an instant transfer" : $"a standard transfer, arriving in {arrives}";
        // a standard transfer: said BEFORE the money, the aircraft is in transit and cannot be booked until it arrives,
        // so no flight can be booked with it before then (and the pilot is not moved for a flight it cannot fly yet)
        string wait = instant ? "" : $" {ac.Registration} cannot be booked until it has arrived, so nothing can be flown with it before then.";
        if (MessageBox.Show(this, FormattableString.Invariant($"Move {ac.Registration} to {at} by {way}? The airline pays {cost:N0} v$.{wait}"), Step($"Pay to move {ac.Registration}?", "FS Airlines"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return null;
        var (ok, message) = await _svc.TransferAircraftAsync(ac, at, instant);
        if (!ok) { SayResult(message + "."); return null; }
        if (!instant) { SayResult($"{message}. It arrives in {arrives}, and cannot be booked until then. Book it once it has arrived."); return null; }
        SayResult(FormattableString.Invariant($"Moved {ac.Registration} to {AirportLabel(at)}, for {quote.InstantCost:N0} v$."));
        return ac with { Location = at.ToUpperInvariant() };
    }
}

/// <summary>A one-line question with OK and Cancel.</summary>
internal static class FsaInputBox
{
    public static string? Ask(IWin32Window owner, string title, string prompt, string initial = "")
    {
        using var f = new Form { Text = title, StartPosition = FormStartPosition.CenterParent, Size = new Size(460, 160), FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false };
        var label = new Label { Text = prompt, AutoSize = false, Dock = DockStyle.Top, Height = 40, Padding = new Padding(6) };
        var box = new TextBox { Dock = DockStyle.Top, AccessibleName = prompt, CharacterCasing = CharacterCasing.Upper, Text = initial };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Dock = DockStyle.Bottom };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Dock = DockStyle.Bottom };
        f.Controls.Add(box); f.Controls.Add(label); f.Controls.Add(ok); f.Controls.Add(cancel);
        f.AcceptButton = ok; f.CancelButton = cancel;
        f.Shown += (_, _) => { box.Focus(); box.SelectAll(); };
        return f.ShowDialog(owner) == DialogResult.OK ? box.Text : null;
    }
}
