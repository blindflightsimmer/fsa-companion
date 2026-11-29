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
        col.Controls.Add(Heading("VATSIM events (press Enter to fly to one)"));
        col.Controls.Add(_eventList);
        var eventButtons = Row();
        var flyEvent = new Button { Text = "&Fly to this event", AutoSize = true };
        flyEvent.Click += async (_, _) => await FlySelectedEventAsync();
        var details = new Button { Text = "Event &details", AutoSize = true };
        details.Click += (_, _) => ShowEventDetails();
        var refresh = new Button { Text = "&Refresh", AutoSize = true };
        refresh.Click += async (_, _) => await LoadVatsimAsync(refresh: true);
        eventButtons.Controls.Add(flyEvent); eventButtons.Controls.Add(details); eventButtons.Controls.Add(refresh);
        col.Controls.Add(eventButtons);
        col.Controls.Add(Heading("Busiest airports on VATSIM now (press Enter to fly from one)"));
        col.Controls.Add(_busyList);
        var flyBusy = new Button { Text = "Fly from this &airport", AutoSize = true };
        flyBusy.Click += async (_, _) => await FlySelectedBusyAsync();
        col.Controls.Add(flyBusy);
        page.Controls.Add(col);

        _eventWhen.Items.AddRange(new object[] { "On now", "Next 24 hours", "Next 7 days", "All upcoming" });
        _eventWhen.SelectedIndex = 1;
        _eventWhere.Items.AddRange(new object[] { "Any airport", "Airports in our schedule" });
        _eventWhere.SelectedIndex = 0;
        _eventWhen.SelectedIndexChanged += async (_, _) => await ShowEventsAsync();
        _eventWhere.SelectedIndexChanged += async (_, _) => await ShowEventsAsync();
        _eventList.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; await FlySelectedEventAsync(); } };
        _busyList.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; await FlySelectedBusyAsync(); } };
        _vatsimStatus.Text = "Reading VATSIM's events and traffic...";
        return page;
    }

    private string Name(string icao) => FsAirlinesService.AirportName(_svc.Airports, icao);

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
            if (IsDisposed) return;
            _shownBusy = busiest ?? new();
            _busyList.SetLines(_shownBusy.Count > 0 ? _shownBusy.Select(b => VatsimTraffic.Describe(b, Name)).ToList()
                : new List<string> { busiest == null ? "VATSIM's live traffic could not be read." : "Nobody is flying on VATSIM right now." });
            _busyList.AccessibleName = $"Busiest airports on VATSIM now, {_shownBusy.Count}";
            if (_shownBusy.Count > 0 && _busyList.SelectedIndex < 0) _busyList.SelectedIndex = 0;
            await ShowEventsAsync();
        }
        catch (Exception ex) { Log.Warn("vatsim", ex.ToString()); _vatsimStatus.Text = "VATSIM could not be read: " + ex.Message; }
        finally { _vatsimLoading = false; }
    }

    private async Task ShowEventsAsync()
    {
        if (_allEvents == null) { _vatsimStatus.Text = "VATSIM's events could not be read. Press Refresh to try again."; _eventList.SetLines(Array.Empty<string>()); return; }
        ISet<string>? served = null;
        if (_eventWhere.SelectedIndex == 1)
        {
            var routes = await _svc.RoutesAsync();
            served = routes == null ? null : new HashSet<string>(routes.SelectMany(r => new[] { r.Dep, r.Arr }), StringComparer.OrdinalIgnoreCase);
        }
        var now = DateTime.UtcNow;
        _shownEvents = VatsimEvents.Filter(_allEvents, now, (VatsimEventWhen)Math.Max(0, _eventWhen.SelectedIndex), served);
        if (IsDisposed) return;
        _eventList.SetLines(_shownEvents.Count > 0 ? _shownEvents.Select(e => VatsimEvents.Describe(e, now, Name)).ToList()
            : new List<string> { "No events for this choice. Try Next 7 days or Any airport." });
        _eventList.AccessibleName = $"VATSIM events, {_shownEvents.Count}";
        if (_shownEvents.Count > 0) _eventList.SelectedIndex = 0;
        _vatsimStatus.Text = $"{_shownEvents.Count} VATSIM events" + (_eventWhere.SelectedIndex == 1 ? " at airports in our schedule" : "") +
                             $", and the {_shownBusy.Count} busiest airports on VATSIM now. Press Enter on one to fly there.";
    }

    private void ShowEventDetails()
    {
        int i = _eventList.SelectedIndex;
        if (i < 0 || i >= _shownEvents.Count) return;
        var e = _shownEvents[i];
        var lines = new List<string> { VatsimEvents.Describe(e, DateTime.UtcNow, Name) };
        if (e.Summary.Length > 0) lines.Add(e.Summary);
        lines.AddRange(VatsimEvents.AirportsOf(e).Select(Name));
        if (e.Link.Length > 0) lines.Add("More on VATSIM's website: " + e.Link);
        PostWindow(() => new FsaNoticeDialog(e.Name, "Event", lines));
    }

    private async Task FlySelectedEventAsync()
    {
        int i = _eventList.SelectedIndex;
        if (i < 0 || i >= _shownEvents.Count) return;
        var e = _shownEvents[i];
        string here = _svc.Pilot?.Location ?? "";
        var legs = VatsimEvents.Legs(e, Name, here);
        if (legs.Count == 0) { SayResult("This event names no airport to fly to."); return; }
        var leg = legs[0];
        if (legs.Count > 1)
        {
            using var pick = new FsaPickDialog($"Fly to {e.Name}", "How to fly to the event", legs.Select(l => l.Label).ToList(), "&Next");
            if (pick.ShowDialog(this) != DialogResult.OK || pick.ChosenIndex < 0) return;
            leg = legs[pick.ChosenIndex];
        }
        await FlyBetweenAsync(leg.Dep, leg.Arr, e.Name);
    }

    private async Task FlySelectedBusyAsync()
    {
        int i = _busyList.SelectedIndex;
        if (i < 0 || i >= _shownBusy.Count) return;
        await FlyBetweenAsync(_shownBusy[i].Icao, null, $"From {Name(_shownBusy[i].Icao)}");
    }

    /// <summary>
    /// From <paramref name="dep"/> to <paramref name="arr"/> (either may be open): the airline's scheduled flights that
    /// fly it, those from the pilot's airport first, with a charter or a new schedule route as the alternative; with
    /// none scheduled, the charter or the new route. Then the usual steps (move, aircraft, booking, SimBrief).
    /// </summary>
    private async Task FlyBetweenAsync(string? dep, string? arr, string title)
    {
        try
        {
            if (!BookingOpen()) return;
            var login = await _svc.EnsureLoginAsync();
            if (!login.Ok) { SayResult(login.Explain()); return; }
            string here = login.Data!.Location;
            var routes = await _svc.RoutesAsync();
            if (routes == null) { SayResult("The airline's schedule could not be read. Try again in a moment."); return; }
            // a pilot still in training flies the training flights first (Where to fly next has them)
            if (await _svc.MyFlightsAsync() is { } history && FsaTraining.Progress(history, routes).NeedsTraining && await _svc.IsTraineeRankAsync() != false)
            {
                SayResult("You are still in training: fly your training flights first. Where to fly next on the Flight tab shows them.");
                return;
            }
            var flights = VatsimFlights.Scheduled(routes, dep, arr, here, DateTime.UtcNow);
            bool canAdd = dep != null && arr != null && _svc.CanAddRoutes != false;
            const string Charter = "Book a charter instead", Add = "Add it to the airline schedule";
            var items = flights.Take(40).Select(r => RouteLine(r, here)).ToList();
            var extras = new List<string> { Charter };
            if (canAdd) extras.Add(Add);
            string where = dep != null && arr != null ? $"{dep} to {arr}" : dep != null ? $"from {dep}" : $"to {arr}";
            using (var pick = new FsaPickDialog(flights.Count > 0 ? $"{title}: scheduled flights {where}" : $"{title}: no scheduled flight {where}",
                       flights.Count > 0 ? "Scheduled flights" : "What to do", items.Concat(extras).ToList(), "&Next"))
            {
                if (pick.ShowDialog(this) != DialogResult.OK || pick.ChosenIndex < 0) return;
                int k = pick.ChosenIndex;
                if (k < items.Count)
                {
                    var route = flights[k];
                    await FlyRouteAsync(route, null, title);
                    return;
                }
                if ((items.Concat(extras).ElementAt(k)) == Add) { await AddBetweenAsync(dep!, arr!, title); return; }
            }
            await CharterBetweenAsync(dep, arr, title);
        }
        catch (Exception ex)
        {
            Log.Warn("vatsim", ex.ToString());
            SayResult("Something went wrong: " + ex.Message);
        }
    }

    private string RouteLine(FsaRoute r, string here)
    {
        string length = r.DurationMinutes > 0 ? $", {r.DurationMinutes / 60} hours {r.DurationMinutes % 60} minutes" : "";
        string from = string.Equals(r.Dep, here, StringComparison.OrdinalIgnoreCase) ? ", from your airport" : $", after a move to {r.Dep}";
        return $"{r.Number}, {Name(r.Dep)} to {Name(r.Arr)}, departs {r.DepTime:0000} UTC{length}{from}";
    }

    /// <summary>A charter: the move to the departure (an event's "into" leaves from where the pilot is), the destination
    /// asked for when the way chosen leaves it open, then the Charter booking with it filled in and the aircraft that
    /// can be chartered there; with none, the offer to move an aircraft there.</summary>
    private async Task CharterBetweenAsync(string? dep, string? arr, string title)
    {
        if (dep != null && await MoveToAsync(dep, $"The charter leaves from {dep}.") != true) return;
        string? dest = arr;
        if (dest == null)
        {
            dest = FsaInputBox.Ask(this, title, $"Where to from {dep}? Type the destination's ICAO code.");
            if (string.IsNullOrWhiteSpace(dest)) return;
            dest = dest.Trim().ToUpperInvariant();
        }
        if (!ShowBook(CharterKind)) return;
        _charterDest.Text = dest;
        await LoadCharterAircraftAsync();
        if (_charterList.Count == 0)
        {
            string at = dep ?? _svc.Pilot?.Location ?? "your airport";
            var (handled, arrived) = await OfferAircraftMoveAsync(at, null, dest, $"No aircraft can be chartered from {at}.");
            if (arrived == null) { if (!handled) SayResult($"No aircraft can be chartered from {at} right now."); return; }
            _charterPreselect = arrived.Id;
            await LoadCharterAircraftAsync();
            if (_charterList.Count == 0) { SayResult($"{arrived.Registration} is at {at}, but the charter list does not show it yet. Press Refresh charter aircraft list in a moment."); return; }
        }
        _charterAircraft.Focus();
        SayResult($"Charter to {Name(dest)} ready. Choose the aircraft and press Book charter.");
    }

    /// <summary>A new schedule route for a pilot who may add routes: the usual Add to schedule window with the two
    /// airports, today's next hour and a time from the distance, then the move, the booking and SimBrief.</summary>
    private async Task AddBetweenAsync(string dep, string arr, string title)
    {
        var (form, error) = await _svc.RouteFormAsync(refresh: true);
        if (error != null) { SayResult(error + ". Whether you may add routes could not be checked."); return; }
        if (form == null) { SayResult(FsaRouteInsertParser.NoPermission + "."); return; }
        var db = _svc.Airports;
        double nm = db?.GetAirport(dep) is { } a && db.GetAirport(arr) is { } b ? FlightDebrief.Metres(a.Latitude, a.Longitude, b.Latitude, b.Longitude) / 1852 : 0;
        var now = DateTime.UtcNow.AddHours(1);
        int depTime = now.Hour * 100;
        int minutes = Math.Max(30, FsaFlyNext.MinutesFor(nm));
        var arrive = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0).AddMinutes(minutes);
        var initial = new FsaNewRoute(form.SuggestedNumber, dep, arr, depTime, arrive.Hour * 100 + arrive.Minute, "1234567", "", "", "", null, 16, null);
        using var dlg = new FsaAddRouteDialog(form, initial, _svc.SimAircraftIcao ?? "", await _svc.FleetListAsync() ?? new List<FsaAircraft>());
        if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Result is not { } nr) return;
        var (added, message) = await _svc.InsertRouteAsync(nr);
        if (!added) { SayResult(message + "."); return; }
        string lead = $"Added {nr.Number}, {nr.Dep} to {nr.Arr}, to the schedule. ";
        var fresh = await _svc.RoutesAsync(refresh: true);
        var route = fresh?.FirstOrDefault(r => r.Number == nr.Number.ToUpperInvariant() && Same(r.Dep, nr.Dep) && Same(r.Arr, nr.Arr));
        if (!dlg.BookNow || route == null) { SayResult(lead + (dlg.BookNow ? "It is not in the schedule list yet; book it from Airline schedule in a moment." : "").Trim()); return; }
        await FlyRouteAsync(route, null, title);
    }

    /// <summary>
    /// No aircraft free where the flight leaves: offers the airline's free aircraft that can fly it (the route allows its
    /// type, it has the range; nearest first), asks the website what moving the chosen one costs, and offers the instant
    /// transfer (there now) or the standard one (there in some hours), then moves it and checks it moved (the website's
    /// aircraft list). Handled is true once the pilot was asked (nothing more to say); Arrived is the aircraft when it is
    /// now at <paramref name="at"/>, so the booking can go on with it.
    /// </summary>
    private async Task<(bool handled, FsaAircraft? arrived)> OfferAircraftMoveAsync(string at, FsaRoute? route, string? to, string lead)
    {
        var fleet = await _svc.FleetListAsync();
        var db = _svc.Airports;
        if (fleet == null || db?.GetAirport(at) is not { } here) return (false, null);
        double trip = to != null && db.GetAirport(to) is { } dest ? FlightDebrief.Metres(here.Latitude, here.Longitude, dest.Latitude, dest.Longitude) / 1852 : 0;
        var candidates = fleet.Where(a => a.FreeForBooking && !Same(a.Location, at) && FsaAircraftRange.CanFly(a.Icao, trip) && (route == null || FsaFlyNext.Allowed(route, a)))
            .Select(a => (a, nm: db.GetAirport(a.Location) is { } p ? FlightDebrief.Metres(p.Latitude, p.Longitude, here.Latitude, here.Longitude) / 1852 : double.MaxValue))
            .OrderBy(x => x.nm).Take(30).ToList();
        if (candidates.Count == 0) return (false, null);
        if (MessageBox.Show(this, $"{lead} Move one of the airline's aircraft to {at}?", "FS Airlines", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return (true, null);
        FsaAircraft ac;
        using (var pick = new FsaPickDialog($"Aircraft to move to {at}", "Aircraft",
                   candidates.Select(x => FormattableString.Invariant($"{_svc.TypeName(x.a)}, {x.a.Registration}, at {Name(x.a.Location)}{(x.nm < double.MaxValue ? $", {x.nm:N0} nautical miles away" : "")}, condition {x.a.Condition:0} percent")).ToList(),
                   "&Next"))
        {
            if (pick.ShowDialog(this) != DialogResult.OK || pick.ChosenIndex < 0) return (true, null);
            ac = candidates[pick.ChosenIndex].a;
        }
        return (true, await MoveAircraftToAsync(ac, at));
    }

    /// <summary>One aircraft to <paramref name="at"/>: the website's quote, instant (there now) or standard (there in
    /// some hours), the move and the check that it moved; every outcome is spoken. The aircraft when it is now there.
    /// Shared by the offers above and the Fleet tab's Move this aircraft.</summary>
    private async Task<FsaAircraft?> MoveAircraftToAsync(FsaAircraft ac, string at)
    {
        if (Same(ac.Location, at)) { SayResult($"{ac.Registration} is already at {at}."); return ac; }
        var (quote, error) = await _svc.QuoteAircraftTransferAsync(ac.Id, at);
        if (quote == null) { SayResult($"{ac.Registration} cannot be moved: {error}."); return null; }
        string hours = quote.Hours.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        var choices = new List<string>
        {
            FormattableString.Invariant($"Instant transfer: {ac.Registration} is at {at} straight away, for {quote.InstantCost:N0} v$"),
            FormattableString.Invariant($"Standard transfer: {ac.Registration} arrives in {hours} hours, for {quote.StandardCost:N0} v$"),
        };
        bool instant;
        using (var how = new FsaPickDialog(FormattableString.Invariant($"Move {ac.Registration} from {ac.Location} to {at}, {quote.DistanceNm:N0} nautical miles"), "Transfer", choices, "&Move it"))
        {
            if (how.ShowDialog(this) != DialogResult.OK || how.ChosenIndex < 0) return null;
            instant = how.ChosenIndex == 0;
        }
        var (ok, message) = await _svc.TransferAircraftAsync(ac, at, instant);
        if (!ok) { SayResult(message + "."); return null; }
        if (!instant) { SayResult($"{message}, in about {hours} hours. Book once it has arrived."); return null; }
        SayResult(FormattableString.Invariant($"Moved {ac.Registration} to {Name(at)}, for {quote.InstantCost:N0} v$."));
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
