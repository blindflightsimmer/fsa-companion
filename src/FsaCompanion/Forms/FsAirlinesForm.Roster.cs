using FsaCompanion.Infrastructure;
using FsaCompanion.Services;

namespace FsaCompanion.Forms;

/// <summary>
/// Create roster (Book tab, Find a flight): the pilot says how many flights, how long they have today and which
/// aircraft; FsaRoster builds a day of flights from the schedule, each leaving from where the last one lands; the
/// pilot accepts it, shows another, or changes what they asked. FS Airlines books one flight at a time, so the roster
/// is kept on this computer (FsaRosterState) and, each time a report is filed, the next flight is offered — the same
/// move, booking, aircraft list and SimBrief steps as any flight. A real-world route the airline does not fly yet is
/// added to the schedule (Insert Route) when it is reached. A flight that has gone (taken, removed) is replaced: the
/// rest of the day is built again from where the pilot is, still ending at the day's home. Nothing of FS Airlines'
/// API allowance is spent that booking a flight by hand would not spend.
/// </summary>
public sealed partial class FsAirlinesForm
{
    private FsaRosterState? _roster = FsaRosterState.Load();
    // on the Flight tab, above everything else, whenever there is a roster (booked, flying or not)
    private readonly FlowLayoutPanel _rosterPanel = Section();
    private readonly DisplayListBox _rosterList = List("Your roster", 170);
    /// <summary>The roster leg behind each line of the list (-1 for the summary lines).</summary>
    private List<int> _rosterLineLeg = new();
    private readonly Button _rosterNext = new() { Text = "Book &next roster flight", AutoSize = true };
    private readonly Button _rosterAdd = new() { Text = "Add fli&ghts to roster", AutoSize = true };
    private readonly Button _rosterClear = new() { Text = "C&lear roster", AutoSize = true };
    // on Find a flight panel
    private readonly Button _rosterCreate = new() { Text = "Create ro&ster", AutoSize = true };
    private readonly Button _rosterAddSelected = new() { Text = "A&dd selected flight to roster", AutoSize = true, Visible = false };
    private int _askFlights = 3;
    private decimal _askHours = 8;
    private bool _askHome = true, _askReal, _askManual;
    private int _askAircraft;

    /// <summary>The roster on the Flight tab: the list (Delete removes a flight not flown yet), Book next roster
    /// flight, Add flights, Clear roster. Hidden while there is no roster.</summary>
    private void BuildRosterPanel(FlowLayoutPanel col)
    {
        _rosterPanel.Controls.Add(Heading("Your roster (Delete removes a flight)"));
        _rosterPanel.Controls.Add(_rosterList);
        var row = Row();
        row.Controls.Add(_rosterNext);
        row.Controls.Add(_rosterAdd);
        row.Controls.Add(_rosterClear);
        _rosterPanel.Controls.Add(row);
        col.Controls.Add(_rosterPanel);
        _rosterNext.Click += async (_, _) => await SafelyAsync(BookRosterLegAsync);
        _rosterAdd.Click += async (_, _) => await SafelyAsync(AddRosterFlightsAsync);
        _rosterClear.Click += (_, _) => ClearRoster("Clear roster");
        _rosterList.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) { e.Handled = true; RemoveSelectedRosterFlight(); } };
        UpdateRosterUi();
    }

    /// <summary>Add selected flight to roster, beside Book selected flight (shown while there is a roster).</summary>
    private void AddRosterScheduleButtons(FlowLayoutPanel row)
    {
        row.Controls.Add(_rosterAddSelected);
        _rosterAddSelected.Click += async (_, _) => await SafelyAsync(AddSelectedRouteToRosterAsync);
    }

    /// <summary>Each airport's longest runway, for a roster's airports to suit its aircraft (null: not judged).</summary>
    private static Func<string, FsaRunwayInfo?>? RosterRunways(NavData.IAirportDataProvider? db) =>
        db?.LongestRunways() is { } all ? icao => all.TryGetValue(icao, out var r) ? r : null : null;

    private const int RosterKind = 3;
    private readonly FlowLayoutPanel _rosterBookPanel = Section();
    private readonly Label _rosterBookText = new() { AutoSize = true, MaximumSize = new Size(640, 0), Margin = new Padding(3, 6, 3, 6) };
    private bool RosterShown => _bookKind.SelectedIndex == RosterKind;

    private string? _journeyTo;

    /// <summary>
    /// Plan a journey: the scheduled flights from where the pilot is to the airport they type, one connecting to the
    /// next (FsaJourney); Fly the first flight goes through the usual steps for it. The destination is remembered
    /// while FSA Companion runs, so after each flight the same button gives the rest of the journey.
    /// </summary>
    private async Task PlanJourneyAsync()
    {
        if (!BookingOpen()) return;
        string here = _svc.Pilot?.Location ?? "";
        if (here.Length == 0) { SayResult("Where you are is not known yet. Try again in a moment."); return; }
        var routes = await _svc.RoutesAsync();
        if (IsDisposed) return;
        if (routes == null) { SayResult("The airline's schedule could not be read. Try again in a moment."); return; }
        var db = _svc.Airports;
        var positions = db == null ? null : await Task.Run(() => db.AllPositions());
        if (IsDisposed) return;
        var dist = FsaRoster.Distances(icao => positions != null && positions.TryGetValue(icao.ToUpperInvariant(), out var p) ? p : null);
        (List<FsaJourney.Leg>, List<string>) Find(string to)
        {
            if (UnknownAirport(to) is { } unknown) return (new(), new List<string> { unknown });
            if (Same(to, here)) return (new(), new List<string> { $"You are already at {AirportLabel(here)}." });
            var legs = FsaJourney.Find(routes, here, to, dist);
            return legs.Count > 0 ? (legs, FsaJourney.Lines(legs, AirportLabel))
                : (legs, new List<string> { $"No chain of up to {FsaJourney.MaxFlights} scheduled flights goes from {AirportLabel(here)} to {AirportLabel(to)}.", "Find a flight can book a charter there, or show the aircraft that can fly there." });
        }
        FsaJourney.Leg first; int count; string dest;
        using (var dlg = new FsaJourneyDialog(AirportLabel(here), _journeyTo, Find))
        {
            if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Journey.Count == 0) return;
            first = dlg.Journey[0]; count = dlg.Journey.Count; dest = dlg.Destination;
        }
        _journeyTo = dest;
        using var chain = BeginChain();
        if (count > 1) NoteForNextDialog($"Journey to {AirportLabel(dest)}: flight 1 of {count}. After it, Plan a journey gives the rest.");
        await FlyBetweenAsync(first.Dep, first.Arr, count > 1 ? $"Journey to {dest}, flight 1 of {count}" : $"Journey to {dest}");
    }

    /// <summary>"Roster" in How do you want to book: what a roster is, and Create roster.</summary>
    private void BuildRosterBookPanel(FlowLayoutPanel tabCol)
    {
        _rosterBookPanel.Controls.Add(Heading("Roster"));
        _rosterBookPanel.Controls.Add(_rosterBookText);
        var rosterButtons = Row();
        rosterButtons.Controls.Add(_rosterCreate);
        var journey = new Button { Text = "Plan a &journey", AutoSize = true,
            AccessibleDescription = "Finds the scheduled flights that take you to an airport, one connecting to the next, and books the first." };
        rosterButtons.Controls.Add(journey);
        _rosterBookPanel.Controls.Add(rosterButtons);
        _rosterCreate.Click += async (_, _) => await SafelyAsync(CreateRosterAsync);
        journey.Click += async (_, _) => await SafelyAsync(PlanJourneyAsync);
        tabCol.Controls.Add(_rosterBookPanel);
        UpdateRosterBookText();
    }

    private void UpdateRosterBookText()
    {
        _rosterBookText.Text = _roster is { } s && s.Next is { } next
            ? $"You have a roster: flight {s.Done + 1} of {s.Legs.Count} next, {LegName(next)}, {Place(next.Dep)} to {Place(next.Arr)}. It is at the top of this tab. Create a new roster to replace it."
            : "A roster is a day of flights in one aircraft, each leaving from where the last one lands. FSA Companion builds it from the airline's schedule for the flights and time you give, or you pick the flights yourself. It books one flight at a time, and offers the next after each report.";
        _rosterCreate.AccessibleDescription = _rosterBookText.Text;
    }

    private void UpdateRosterUi()
    {
        var s = _roster;
        bool on = s != null;
        _rosterPanel.Visible = on;
        _rosterAddSelected.Visible = on;
        _rosterNext.Visible = s?.Next != null || s?.CarryOn != null;
        _rosterCreate.Text = on ? "Create a new ro&ster" : "Create ro&ster";
        UpdateRosterBookText();
        if (s == null) return;
        var lines = new List<string>();
        var legOf = new List<int>();
        void Add(string line, int leg) { lines.Add(line); legOf.Add(leg); }
        if (s.Legs.Count == 0)
            Add("No flights on your roster yet. Press Add flights to roster, or choose a flight on Find a flight and press Add selected flight to roster.", -1);
        else
        {
            Add(s.Next is { } leg
                ? $"Flight {s.Done + 1} of {s.Legs.Count} next: {LegName(leg)}, {Place(leg.Dep)} to {Place(leg.Arr)}." + (s.Done > 0 ? $" {s.Done} flown." : "")
                : $"All {FsaRoster.Count(s.Legs.Count)} flown. Add more flights, or clear the roster.", -1);
            if (s.CarryOn is { } co)
                Add($"You diverted to {Place(co.At)}. Book next roster flight asks whether to fly on to {Place(co.To)} first.", -1);
            var body = RosterLines(s.AsPlan(), s.Done);
            for (int i = 0; i < body.Count; i++) Add(body[i], i >= 1 && i <= s.Legs.Count ? i - 1 : -1);
        }
        int keep = _rosterList.SelectedIndex;
        _rosterList.SetLines(lines);
        _rosterLineLeg = legOf;
        _rosterList.AccessibleName = s.Next != null ? $"Your roster, flight {s.Done + 1} of {s.Legs.Count} next" : "Your roster";
        if (lines.Count > 0) _rosterList.SelectedIndex = Math.Clamp(keep, 0, lines.Count - 1);
    }

    private static string LegName(FsaRosterLeg l) => l.Charter ? "a charter" : l.IsNew ? (l.Number.Length > 0 ? l.Number : "a new route") : l.Number;
    private string Place(string icao) => FsAirlinesService.AirportName(_svc.Airports, icao);
    private static DateTime NextStart() { var t = DateTime.UtcNow.AddMinutes(30); return t.AddMinutes(5 - t.Minute % 5).AddSeconds(-t.Second); }

    private List<string> RosterLines(FsaRosterPlan p, int done = 0) =>
        FsaRoster.Lines(p, NextStart(), Place, FsaLiveTracker.ShortTypeName, done);

    private void SaveRoster()
    {
        _roster?.Save();
        UpdateRosterUi();
    }

    private void RemoveSelectedRosterFlight()
    {
        if (_roster is not { } s) return;
        int line = _rosterList.SelectedIndex;
        int leg = line >= 0 && line < _rosterLineLeg.Count ? _rosterLineLeg[line] : -1;
        if (leg < 0) return;
        var l = s.Legs[leg];
        if (!s.Remove(leg)) { SayResult($"{LegName(l)} is flown already."); return; }
        Log.Info("roster", $"removed leg {leg + 1} {l.Dep}-{l.Arr}");
        SaveRoster();
        int left = s.Legs.Count - s.Done;
        // a flight taken out of the middle leaves a gap: the one after it no longer leaves from where the one before lands
        string gap = leg > 0 && leg < s.Legs.Count && !Same(s.Legs[leg - 1].Arr, s.Legs[leg].Dep)
            ? $" {LegName(s.Legs[leg])} leaves from {Place(s.Legs[leg].Dep)}, but the flight before it lands at {Place(s.Legs[leg - 1].Arr)}; you will be offered a move when you get to it."
            : "";
        string stillBooked = leg == s.Done && _svc.Booked is { } bk && Same(bk.Dep, l.Dep) && Same(bk.Arr, l.Arr) ? " It is still booked with FS Airlines." : "";
        SayResult($"Removed {LegName(l)}, {Place(l.Dep)} to {Place(l.Arr)}. {(left == 0 ? "No flights left to fly" : FsaRoster.Count(left) + " left to fly")}.{gap}{stillBooked}");
    }

    private void ClearRoster(string title)
    {
        if (_roster is not { } s) return;
        int left = s.Legs.Count - s.Done;
        string what = left > 0 ? $"the {FsaRoster.Count(left)} left on your roster" : "your roster";
        if (MessageBox.Show(this, $"Clear {what}? A flight you have already booked stays booked.",
                title, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        Log.Info("roster", $"cleared with {left} left");
        _roster = null;
        FsaRosterState.Clear();
        UpdateRosterUi();
        SayResult("Roster cleared.");
    }

    // ---------------- adding flights by hand ----------------

    private Task AddRosterFlightsAsync() => OnceAsync("roster", true, async () => { await AddRosterFlightsCoreAsync(); return true; });

    /// <summary>
    /// The pilot picks the flights: the schedule's flights from where the roster ends (or where the pilot is), one
    /// at a time; each added flight's arrival is where the next list starts, so the day chains. "Flights from
    /// another airport" lists another departure. Done closes it, offering to book the first flight.
    /// </summary>
    private async Task AddRosterFlightsCoreAsync()
    {
        if (_roster is not { } s) return;
        var login = await _svc.EnsureLoginAsync();
        if (!login.Ok) { SayResult(login.Explain() + "."); return; }
        var routes = await _svc.RoutesAsync();
        if (IsDisposed) return;
        if (routes == null) { SayResult("The airline's schedule could not be read from FS Airlines. Try again in a moment."); return; }
        var db = _svc.Airports;
        var distance = FsaRoster.Distances(icao => db?.GetAirport(icao) is { } x ? (x.Latitude, x.Longitude) : null);
        string? from = null;
        int added = 0;
        while (true)
        {
            string at = from ?? (s.Legs.Count > 0 ? s.Legs[^1].Arr : _svc.Pilot?.Location is { Length: > 0 } p ? p : s.Here);
            from = null;
            var booked = (_svc.Live.Booked ?? Array.Empty<FsaBookedLive>()).Select(x => x.Number).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var flights = routes.Where(r => Same(r.Dep, at) && r.FlightType != 1)
                .OrderBy(r => r.State != 0 || booked.Contains(r.Number)).ThenBy(r => r.DepTime).ToList();
            var items = flights.Select(r =>
                $"{r.Number}, to {Place(r.Arr)}, {FsaRoster.Hours(LegMinutes(r, distance))}, {DaysText(r.Days)}" +
                (r.State != 0 || booked.Contains(r.Number) ? ", booked by another pilot right now" : "") +
                (s.Legs.Skip(s.Done).Any(l => l.RouteId == r.Id) ? ", already on your roster" : "")).ToList();
            if (flights.Count == 0) items.Add($"The airline has no flights from {Place(at)}.");
            items.Add("Flights from another airport...");
            int count = s.Legs.Count - s.Done;
            string title = $"Add a flight from {Place(at)} ({FsaRoster.Count(count)} to fly on your roster)";
            int chosen;
            using (var pick = new FsaPickDialog(title, $"Flights from {at}", items, "&Add, then pick the next", 0, cancelText: "&Done"))
            {
                if (pick.ShowDialog(this) != DialogResult.OK) break;
                chosen = pick.ChosenIndex;
            }
            if (chosen < 0) break;
            if (chosen >= flights.Count)
            {
                if (chosen == items.Count - 1 && AskAirport("Flights from another airport", "Flights from which airport? Type its ICAO code.") is { } other)
                    from = other.ToUpperInvariant();
                else if (chosen != items.Count - 1) from = at;
                continue;
            }
            var route = flights[chosen];
            if (route.State != 0 || booked.Contains(route.Number))
            {
                MessageBox.Show(this, $"{route.Number} is booked by another pilot right now. Choose another flight.", title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                from = at;
                continue;
            }
            s.Append(new FsaRosterLeg(route.Dep.ToUpperInvariant(), route.Arr.ToUpperInvariant(), LegMinutes(route, distance), route.Id, route.Number));
            added++;
            SaveRoster();
            Log.Info("roster", $"added by hand {route.Number} {route.Dep}-{route.Arr}");
        }
        if (added == 0) return;
        SayResult($"{FsaRoster.Count(added)} added. {FsaRoster.Count(s.Legs.Count - s.Done)} to fly on your roster.");
        await OfferFirstRosterBookingAsync();
    }

    /// <summary>The flight time for a roster line in the roster's aircraft (<see cref="FsaScheduleTimes.FlightMinutes"/>).</summary>
    private int LegMinutes(FsaRoute r, Func<string, string, double?> distance) =>
        FsaScheduleTimes.FlightMinutes(r, _roster?.AircraftIcao ?? "", distance(r.Dep, r.Arr));

    /// <summary>The flight chosen in Find a flight list added to the roster; the list then shows flights from
    /// its arrival, so the next pick carries on from there.</summary>
    private async Task AddSelectedRouteToRosterAsync()
    {
        if (_roster is not { } s) { SayResult("Create a roster first."); return; }
        if (SelectedRoute() is not { } route) { SayResult("Choose a flight first."); return; }
        if (s.Legs.Count > s.Done && !Same(s.Legs[^1].Arr, route.Dep) &&
            MessageBox.Show(this, $"{route.Number} leaves from {Place(route.Dep)}, but your roster ends at {Place(s.Legs[^1].Arr)}. Add it anyway? You would be offered a move when you come to it.",
                "Add to roster", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        var db = _svc.Airports;
        var distance = FsaRoster.Distances(icao => db?.GetAirport(icao) is { } x ? (x.Latitude, x.Longitude) : null);
        s.Append(new FsaRosterLeg(route.Dep.ToUpperInvariant(), route.Arr.ToUpperInvariant(), LegMinutes(route, distance), route.Id, route.Number));
        SaveRoster();
        Log.Info("roster", $"added from the schedule {route.Number} {route.Dep}-{route.Arr}");
        // the list carries on from the arrival
        int at = _from.Items.IndexOf(route.Arr.ToUpperInvariant());
        if (at < 0) at = _from.Items.Cast<object>().Select(x => x as string ?? "").ToList().FindIndex(x => Same(x, route.Arr));
        if (at >= 0) { ClearTo(); _from.SelectedIndex = at; ApplyTypedAirports(force: true); }
        SayResult($"Added {route.Number}, {Place(route.Dep)} to {Place(route.Arr)}. {FsaRoster.Count(s.Legs.Count - s.Done)} to fly on your roster." +
                  (at >= 0 ? $" The list now shows flights from {Place(route.Arr)}." : ""));
        await Task.CompletedTask;
    }

    /// <summary>After flights are added by hand with nothing booked: book the roster's next flight now?</summary>
    private async Task OfferFirstRosterBookingAsync()
    {
        if (_roster?.Next is not { } next || _hasFlight) return;
        if (MessageBox.Show(this, $"Book your next roster flight, {LegName(next)}, {Place(next.Dep)} to {Place(next.Arr)}, now?", "Your roster",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            await BookRosterLegCoreAsync();
    }

    // ---------------- making one ----------------

    private Task CreateRosterAsync() => OnceAsync("roster", true, async () => { await CreateRosterCoreAsync(); return true; });

    private async Task CreateRosterCoreAsync()
    {
        var login = await _svc.EnsureLoginAsync();
        if (!login.Ok) { SayResult(login.Explain() + "."); return; }
        if (_roster is { Next: not null } old &&
            MessageBox.Show(this, $"You already have a roster with {FsaRoster.Count(old.Legs.Count - old.Done)} left. Replace it with a new one?",
                "Create roster", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        string here = _svc.Pilot?.Location ?? "";
        _bookStatus.Text = "Reading the schedule and the fleet for your roster...";
        var routes = await _svc.RoutesAsync();
        var fleet = await _svc.FleetListAsync();
        var history = await _svc.MyFlightsAsync();
        if (IsDisposed) return;
        _bookStatus.Text = "";
        if (routes == null || fleet == null) { UpdateRosterUi(); SayResult("FS Airlines could not be reached for the schedule or the fleet. Try again in a moment."); return; }
        // training first: a roster is the airline's normal flying, which comes after the training flights
        if (history != null && FsaTraining.Progress(history, routes).NeedsTraining && await _svc.IsTraineeRankAsync() != false)
        {
            UpdateRosterUi();
            SayResult("Rosters come after training. Fly your training flights first: Flight suggestions lists them.");
            return;
        }
        // the whole schedule is the pool; FS Airlines' bookable list holds only the flights from where the pilot is
        // now, so it decides the first flight alone (a route it names that the kept schedule lacks is added)
        var bookable = await _svc.PilotCallAsync(p => _svc.Api.GetBookableRoutesAsync(p));
        HashSet<int>? firstIds = null;
        var pool = routes;
        if (bookable.Ok && bookable.Data is { Count: > 0 } b)
        {
            var filled = FsaRouteDetails.FillFrom(b, routes);
            firstIds = filled.Select(r => r.Id).ToHashSet();
            pool = routes.Concat(filled.Where(r => routes.All(x => x.Id != r.Id))).ToList();
        }
        var free = fleet.Where(a => a.FreeForBooking && !FsaTraining.InTrainingFleet(a) && !FsaRoster.IsGeneralAviation(a) && a.Condition >= FsaFlyNext.MinCondition).ToList();
        var freeHere = free.Where(a => Same(a.Location, here)).OrderBy(a => _svc.TypeName(a)).ThenBy(a => a.Registration).ToList();
        // aircraft elsewhere: the nearest to the pilot first (by name of the airport when no distance is known)
        var rosterDb = _svc.Airports;
        var rosterPositions = rosterDb == null ? null : await Task.Run(() => rosterDb.AllPositions());
        if (IsDisposed) return;
        double? AwayNm(string icao) =>
            rosterPositions != null && rosterPositions.TryGetValue(here.ToUpperInvariant(), out var me) && rosterPositions.TryGetValue(icao.ToUpperInvariant(), out var p)
                ? FsaPenaltyGuard.DistanceNm(me.lat, me.lon, p.lat, p.lon) : null;
        var freeAway = free.Where(a => !Same(a.Location, here)).OrderBy(a => AwayNm(a.Location) ?? double.MaxValue).ThenBy(a => Place(a.Location)).ThenBy(a => _svc.TypeName(a)).ToList();
        var choices = new List<FsaAircraft?> { null };
        var items = new List<string> { freeHere.Count > 0 ? $"Any free aircraft at {Place(here)} ({freeHere.Count})" : $"Any free aircraft at {Place(here)} (none free right now)" };
        foreach (var a in freeHere) { choices.Add(a); items.Add($"{_svc.TypeName(a)}, {a.Registration}, here at {Place(here)}, condition {a.Condition:0} percent"); }
        foreach (var a in freeAway) { choices.Add(a); items.Add($"{_svc.TypeName(a)}, {a.Registration}, {(AwayNm(a.Location) is double nm ? $"{nm:N0} nautical miles away, " : "")}at {Place(a.Location)} (the roster starts there; you are offered a move)"); }
        var (form, _) = await _svc.RouteFormAsync();   // who may add routes: a website page, kept for the session
        bool canAdd = form != null;
        UpdateRosterUi();

        while (true)
        {
            if (IsDisposed) return;
            int pickAt;
            using (var dlg = new FsaRosterDialog(items, _askAircraft < items.Count ? _askAircraft : 0, canAdd, _askFlights, _askHours, _askHome, _askReal, _askManual))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                (_askFlights, _askHours, _askHome, _askReal, _askAircraft, _askManual) = (dlg.Flights, dlg.Hours, dlg.EndHome, dlg.RealWorld, dlg.AircraftIndex, dlg.Manual);
                pickAt = dlg.AircraftIndex;
            }
            if (_askManual)
            {
                // an empty roster, then the flights picked one after another from the schedule
                _roster = new FsaRosterState { Manual = true, Here = here, CreatedUtc = DateTime.UtcNow };
                SaveRoster();
                Log.Info("roster", "created by hand");
                await AddRosterFlightsCoreAsync();
                return;
            }
            // the first flight is booked straight away: not while another is booked
            if (!BookingOpen()) return;
            var chosen = pickAt >= 0 && pickAt < choices.Count ? choices[pickAt] : null;
            var aircraft = chosen != null ? new List<FsaAircraft> { chosen } : freeHere;
            if (aircraft.Count == 0)
            {
                MessageBox.Show(this, $"No aircraft of the airline is free at {Place(here)}. Choose one of the aircraft at another airport in the Aircraft list; the roster then starts there and you are offered a move.",
                    "Create roster", MessageBoxButtons.OK, MessageBoxIcon.Information);
                continue;
            }
            string start = chosen?.Location ?? here;
            Dictionary<string, FsaRealWorldRoute>? real = null;
            string realNote = "";
            if (_askReal)
            {
                real = await _svc.RealWorldRoutesAsync();
                if (real == null) realNote = "The real-world routes could not be downloaded, so this roster uses the schedule only.";
            }
            int minutes = (int)Math.Round(_askHours * 60);
            var booked = (_svc.Live.Booked ?? Array.Empty<FsaBookedLive>()).Select(x => x.Number).ToList();
            var db = _svc.Airports;
            var request = new FsaRosterRequest(start, _askFlights, minutes, _askHome, aircraft, pool, booked, DateTime.UtcNow,
                FsaRoster.Distances(icao => db?.GetAirport(icao) is { } x ? (x.Latitude, x.Longitude) : null),
                real, FirstLegIds: Same(start, here) ? firstIds : null, Runway: RosterRunways(db));
            var plan = await PreviewRosterAsync(request, "Your roster", realNote, Same(start, here) ? "" : $"The roster starts at {Place(start)}, where {chosen!.Registration} is; booking the first flight offers you a move there.");
            if (plan == null) return;
            if (plan.Value.plan == null) continue;   // Change what I asked
            var p = plan.Value.plan;
            _roster = FsaRosterState.From(p, start, _askHome, minutes, DateTime.UtcNow);
            _roster.RealWorld = real != null;
            _roster.Save();
            Log.Info("roster", $"created {p.Signature} ({p.DutyMinutes} of {minutes} min)");
            UpdateRosterUi();
            await BookRosterLegCoreAsync();
            return;
        }
    }

    /// <summary>
    /// Builds and shows a roster: Accept, Show another (never the same one twice), Change what I asked, Cancel.
    /// Null: cancelled. (null plan): change what was asked. A roster that cannot end back home is tried once
    /// without, and said so.
    /// </summary>
    private async Task<(FsaRosterPlan? plan, bool)?> PreviewRosterAsync(FsaRosterRequest request, string title, string note, string startNote, bool replacing = false)
    {
        var avoid = new List<string>();
        while (true)
        {
            string before = _bookStatus.Text;
            _bookStatus.Text = "Building a roster...";
            var q = request with { Avoid = avoid };
            var result = await Task.Run(() => FsaRoster.Build(q));
            _bookStatus.Text = before;
            string homeNote = "";
            if (result.Plan == null && q.FinishHere && avoid.Count == 0)
            {
                var anywhere = await Task.Run(() => FsaRoster.Build(q with { FinishHere = false }));
                if (anywhere.Plan != null) { result = anywhere; homeNote = $"No roster could end back at {Place(q.Home)}, so this one ends elsewhere."; }
            }
            UpdateRosterUi();
            if (IsDisposed) return null;
            if (result.Plan is not { } plan)
            {
                MessageBox.Show(this, result.Note ?? "No roster could be built.", title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                if (avoid.Count > 0) { avoid.Clear(); continue; }   // back to the first one
                return replacing ? null : (null, false);
            }
            var lines = new List<string>();
            foreach (var n in new[] { note, homeNote, result.Note ?? "", startNote }) if (n.Length > 0) lines.Add(n);
            lines.AddRange(RosterLines(plan));
            var extra = new List<(string, DialogResult)> { ("Show &another roster", DialogResult.Retry) };
            if (!replacing) extra.Add(("C&hange what I asked", DialogResult.Ignore));
            using var pick = new FsaPickDialog(title, "Roster", lines, replacing ? "&Accept, book the next flight" : "&Accept, book the first flight", 0, extra);
            switch (pick.ShowDialog(this))
            {
                case DialogResult.OK: return (plan, true);
                case DialogResult.Retry: avoid.Add(plan.Signature); continue;
                case DialogResult.Ignore: return (null, false);
                default: return null;
            }
        }
    }

    // ---------------- flying it ----------------

    private Task BookRosterLegAsync() => OnceAsync("roster", true, async () => { await BookRosterLegCoreAsync(); return true; });

    /// <summary>The roster's next flight: the move, the booking and SimBrief, as any flight. A new route is added to
    /// the schedule first; a flight that has gone is replaced with the rest of the day built again.</summary>
    private async Task BookRosterLegCoreAsync(int depth = 0)
    {
        // after a diversion left for later: fly on to where the aircraft was going, or not, asked first
        if (_roster is { CarryOn: { } co } cs && BookingOpen())
        {
            var answer = MessageBox.Show(this, $"You diverted to {Place(co.At)}. Fly on to {Place(co.To)} next, as a flight on your roster?" +
                    (cs.Next == null ? " Your roster is otherwise complete." : $" Otherwise your next roster flight is {LegName(cs.Next)}, {Place(cs.Next.Dep)} to {Place(cs.Next.Arr)}."),
                "Roster", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (answer == DialogResult.Cancel) return;
            if (answer == DialogResult.Yes) { if (!await AcceptCarryOnAsync(cs, co)) return; }
            else if (DeclineCarryOn(cs)) return;   // that was the last of it
        }
        if (_roster is not { } s || s.Next == null) { UpdateRosterUi(); SayResult("You have no roster flight to book."); return; }
        if (!BookingOpen()) return;
        // flights filed while FSA Companion was closed: counted now from the pilot's kept flight list (no new call)
        if (depth == 0 && _svc.Pilot?.Location is { Length: > 0 } at && !Same(at, s.Next.Dep) && await _svc.MyFlightsAsync() is { } mine)
        {
            int caught = s.CatchUp(mine, at);
            if (caught > 0)
            {
                Log.Info("roster", $"caught up {caught} flight(s) filed while closed");
                if (s.Finished)
                {
                    _roster = null;
                    FsaRosterState.Clear();
                    UpdateRosterUi();
                    SayResult($"Your roster is already complete: all {FsaRoster.Count(s.Legs.Count)} are flown.");
                    return;
                }
                s.Save();
                UpdateRosterUi();
            }
        }
        var leg = s.Next!;
        int index = s.Done;
        string lead = $"Roster flight {index + 1} of {s.Legs.Count}. ";
        if (leg.Charter)
        {
            // the flight on from a diversion, where the airline has no scheduled flight: a charter, in the roster's aircraft
            Log.Info("roster", $"booking leg {index + 1}/{s.Legs.Count} charter {leg.Dep}-{leg.Arr}");
            await CharterBetweenAsync(leg.Dep, leg.Arr, $"Roster flight {index + 1} of {s.Legs.Count}", s.AircraftIcao);
            return;
        }
        var routes = await _svc.RoutesAsync();
        FsaRoute? route;
        if (!leg.IsNew)
        {
            route = routes?.FirstOrDefault(r => r.Id == leg.RouteId);
            if (route == null)
            {
                using (FsaCallGate.Fresh()) routes = await _svc.RoutesAsync(refresh: true);
                route = routes?.FirstOrDefault(r => r.Id == leg.RouteId);
            }
            if (route == null) { await ReplaceRestAsync(s, lead + $"{leg.Number}, {Place(leg.Dep)} to {Place(leg.Arr)}, is no longer in the airline's schedule.", depth); return; }
        }
        else
        {
            // added already (by this roster after a list that had not caught up, or by someone else): book that
            if (leg.Number.Length > 0) using (FsaCallGate.Fresh()) routes = await _svc.RoutesAsync(refresh: true);
            route = routes?.Where(r => Same(r.Dep, leg.Dep) && Same(r.Arr, leg.Arr) && r.FlightType != 1)
                .OrderByDescending(r => leg.Number.Length > 0 && Same(r.Number, leg.Number)).FirstOrDefault();
            if (route == null) route = await AddRosterRouteAsync(s, index, leg, lead, depth);
            if (route == null) return;   // said
            s.Scheduled(index, route.Id, route.Number);
            s.Save();
            UpdateRosterUi();
        }
        if (route.State != 0 || (_svc.Live.Booked?.Any(b => Same(b.Number, route.Number)) ?? false))
        {
            await ReplaceRestAsync(s, lead + $"{route.Number}, {Place(route.Dep)} to {Place(route.Arr)}, has been booked by another pilot.", depth);
            return;
        }
        var fleet = await _svc.FleetListAsync();
        var ac = fleet?.FirstOrDefault(a => a.Id == s.AircraftId);
        // the last roster flight landed this aircraft here: true whatever a fleet list read before the landing says
        bool justLanded = ac != null && index > 0 && Same(s.Legs[index - 1].Arr, leg.Dep) && _lastBookedAircraftId == s.AircraftId
                          && (_lastReport == null || Same(_lastReport.Arr, leg.Dep));
        Log.Info("roster", $"booking leg {index + 1}/{s.Legs.Count} {route.Number} {route.Dep}-{route.Arr}{(justLanded ? " (aircraft just landed here)" : "")}");
        if (!await FlyRouteAsync(route, ac, $"Roster flight {index + 1} of {s.Legs.Count}", preferIcao: s.AircraftIcao, lead: lead, aircraftJustLanded: justLanded)) return;
        // flown in another aircraft than planned (the planned one was taken): the rest follows the one booked
        if (_svc.Booked is { AircraftId: > 0 } bk && bk.AircraftId != s.AircraftId)
        {
            s.AircraftId = bk.AircraftId;
            s.Registration = bk.Aircraft?.Registration ?? "";
            if (bk.Aircraft?.Icao is { Length: > 0 } icao) s.AircraftIcao = icao;
            if (bk.Aircraft?.TypeId is > 0 and var t) s.TypeId = t;
        }
        s.Save();
        UpdateRosterUi();
    }

    /// <summary>A roster flight the airline does not fly yet: explained, then the Add route window (filled in, the
    /// pilot checks it), then the new route from the schedule. Null when it was not added (said).</summary>
    private async Task<FsaRoute?> AddRosterRouteAsync(FsaRosterState s, int index, FsaRosterLeg leg, string lead, int depth)
    {
        var (form, error) = await _svc.RouteFormAsync(refresh: true);   // fresh: its next flight number
        if (error != null) { SayResult(lead + error + ". The route could not be added; press Book next roster flight to try again."); return null; }
        if (form == null)
        {
            await ReplaceRestAsync(s, lead + $"{Place(leg.Dep)} to {Place(leg.Arr)} is not in the airline's schedule, and your account may not add routes.", depth);
            return null;
        }
        if (MessageBox.Show(this,
                $"{lead}{Place(leg.Dep)} to {Place(leg.Arr)} is a route real airlines fly that this airline does not fly yet. " +
                "Next, the Add to schedule window opens, filled in. Check the details and press Add to schedule; the flight is then booked like any other (whether or not Book it now is ticked).",
                "Add a roster route", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK)
        {
            SayResult("Not added. Press Book next roster flight when you are ready, or Cancel rest of my roster.");
            return null;
        }
        var start = NextStart();
        int dep = start.Hour * 100 + start.Minute, arrAt = (start.Hour * 60 + start.Minute + leg.Minutes) % 1440;
        var db = _svc.Airports;
        int nm = db?.GetAirport(leg.Dep) is { } x && db.GetAirport(leg.Arr) is { } y ? (int)FsaFuelCheck.Nm(x.Latitude, x.Longitude, y.Latitude, y.Longitude) : 0;
        var trip = new SimBriefPlan("", "", leg.Dep, leg.Arr, "", s.AircraftIcao, "", "", dep, arrAt / 60 * 100 + arrAt % 60, leg.Minutes, 0, 0, nm, 0, null);
        FsaNewRoute nr;
        using (var dlg = new FsaAddRouteDialog(form, FsaPlanMatch.NewRoute(trip, form), s.AircraftIcao, await _svc.FleetListAsync() ?? new List<FsaAircraft>()))
        {
            if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Result is not { } r)
            {
                SayResult("Not added. Press Book next roster flight when you are ready, or Cancel rest of my roster.");
                return null;
            }
            nr = r;
        }
        var (added, message) = await _svc.InsertRouteAsync(nr);
        if (!added) { SayResult(lead + message + ". Press Book next roster flight to try again."); return null; }
        // remembered at once: a second try must find this route, never add it again
        s.Scheduled(index, 0, nr.Number.ToUpperInvariant());
        s.Save();
        Log.Info("roster", $"added {nr.Number} {nr.Dep}-{nr.Arr} for leg {index + 1}");
        using (FsaCallGate.Fresh())
        {
            var fresh = await _svc.RoutesAsync(refresh: true);
            var route = fresh?.FirstOrDefault(r => Same(r.Number, nr.Number) && Same(r.Dep, nr.Dep) && Same(r.Arr, nr.Arr));
            if (route == null) SayResult($"Added {nr.Number}, {nr.Dep} to {nr.Arr}, to the schedule. It is not in the schedule list yet; press Book next roster flight in a moment.");
            return route;
        }
    }

    /// <summary>The rest of the day built again from where the pilot is (a flight has gone), still ending at the
    /// day's home and keeping away from airports already visited; the pilot sees it and accepts it or keeps the roster.</summary>
    private async Task ReplaceRestAsync(FsaRosterState s, string why, int depth)
    {
        if (depth >= 2) { SayResult(why + " Pick the next flight from Find a flight, or cancel the rest of your roster."); return; }
        string start = _svc.Pilot?.Location is { Length: > 0 } at ? at : s.Next?.Dep ?? s.Here;
        var rest = s.Legs.Skip(s.Done).ToList();
        int minutes = rest.Sum(l => l.Minutes) + Math.Max(0, rest.Count - 1) * FsaRoster.TurnaroundMinutes + 30;
        var routes = await _svc.RoutesAsync();
        var fleet = await _svc.FleetListAsync();
        if (routes == null || fleet == null) { SayResult(why + " FS Airlines could not be reached to find another flight. Try Book next roster flight in a moment."); return; }
        var aircraft = fleet.Where(a => a.Id == s.AircraftId && Same(a.Location, start)).ToList();
        if (aircraft.Count == 0)
            aircraft = fleet.Where(a => a.FreeForBooking && !FsaTraining.InTrainingFleet(a) && !FsaRoster.IsGeneralAviation(a) && a.Condition >= FsaFlyNext.MinCondition && Same(a.Location, start))
                .OrderByDescending(a => Same(a.Icao, s.AircraftIcao)).ToList();
        var booked = (_svc.Live.Booked ?? Array.Empty<FsaBookedLive>()).Select(x => x.Number).ToList();
        var db = _svc.Airports;
        var visited = s.Legs.Take(s.Done).SelectMany(l => new[] { l.Dep, l.Arr }).Append(s.Here).ToList();
        // its first flight is booked straight away: one the pilot may book from here (FS Airlines' list, as at creation)
        var bookable = Same(start, _svc.Pilot?.Location ?? "") ? await _svc.PilotCallAsync(p => _svc.Api.GetBookableRoutesAsync(p)) : null;
        HashSet<int>? firstIds = bookable is { Ok: true, Data: { Count: > 0 } bl } ? bl.Select(r => r.Id).ToHashSet() : null;
        var request = new FsaRosterRequest(start, rest.Count, minutes, s.FinishHere, aircraft, routes, booked, DateTime.UtcNow,
            FsaRoster.Distances(icao => db?.GetAirport(icao) is { } x ? (x.Latitude, x.Longitude) : null),
            NewRoutes: s.RealWorld ? await _svc.RealWorldRoutesAsync() : null,
            EndAt: s.FinishHere ? s.Here : null, AlreadyVisited: visited, FirstLegIds: firstIds, Runway: RosterRunways(db));
        var plan = await PreviewRosterAsync(request, "Rest of your roster", why + " Here is the rest of the day built again:", "", replacing: true);
        if (plan?.plan is not { } p) { SayResult("Your roster is unchanged. Press Book next roster flight to try again, or Cancel rest of my roster."); return; }
        s.ReplaceRest(p.Legs);
        if (p.AircraftId != s.AircraftId) { s.AircraftId = p.AircraftId; s.AircraftIcao = p.AircraftIcao; s.Registration = p.Registration; s.TypeId = p.TypeId; }
        s.Save();
        Log.Info("roster", $"rest replaced: {p.Signature}");
        UpdateRosterUi();
        await BookRosterLegCoreAsync(depth + 1);
    }

    // ---------------- after each flight ----------------

    /// <summary>
    /// A report was filed: the roster moves on (the next flight flown, or diverted from its departure) and the next
    /// flight is offered in a window — Book the next flight, Later, Cancel the rest — shown when FSA Companion is in
    /// front, never over the simulator (else it is spoken and waits). The last flight closes the roster.
    /// </summary>
    private void AfterFlightForRoster(int reportId, string dep, string arr)
    {
        if (_roster is not { } s || s.Next == null) return;
        if (s.Counted(reportId)) return;
        var (moved, note) = s.AfterFlight(dep, arr);
        if (!moved)
        {
            UpdateRosterUi();
            if (note.Length > 0) _announcer.AnnounceQueued(note);
            return;
        }
        if (reportId > 0) s.CountedReportIds.Add(reportId);
        Log.Info("roster", $"flown {dep}-{arr}, {s.Done} of {s.Legs.Count}");
        if (s.CarryOn is { } co)
        {
            s.Save();
            UpdateRosterUi();
            OfferCarryOn(s, co, note);
            return;
        }
        if (s.Finished)
        {
            var summary = new List<string> { $"Roster complete: {FsaRoster.Count(s.Legs.Count)}, {FsaRoster.Hours(s.Legs.Sum(l => l.Minutes))} flying. Well flown." };
            if (note.Length > 0) summary.Add(note);
            summary.AddRange(RosterLines(s.AsPlan(), s.Done).Skip(1));
            _roster = null;
            FsaRosterState.Clear();
            UpdateRosterUi();
            if (!PostNotice("Roster complete", "Roster", summary)) _announcer.AnnounceQueued(summary[0]);
            return;
        }
        s.Save();
        UpdateRosterUi();
        var next = s.Next!;
        var lines = new List<string>();
        if (note.Length > 0) lines.Add(note);
        lines.AddRange(RosterLines(s.AsPlan(), s.Done));
        int nextLine = lines.FindIndex(l => l.EndsWith(" Next.", StringComparison.Ordinal));
        string title = $"Roster: flight {s.Done + 1} of {s.Legs.Count}";
        bool shown = PostWindow(() =>
        {
            var dlg = new FsaPickDialog(title, "Roster", lines, "&Book the next flight", Math.Max(0, nextLine),
                new[] { ("Cancel the &rest of my roster", DialogResult.Abort) }, cancelText: "&Later");
            dlg.FormClosed += (_, _) =>
            {
                var r = dlg.DialogResult;
                BeginInvoke(new Action(async () =>
                {
                    if (r == DialogResult.OK) await SafelyAsync(BookRosterLegAsync);
                    else if (r == DialogResult.Abort) ClearRoster("Cancel rest of my roster");
                    // Later: nothing to say, the window closing is the answer
                }));
            };
            return dlg;
        });
        if (!shown) _announcer.AnnounceQueued($"Next on your roster: {LegName(next)}, {Place(next.Dep)} to {Place(next.Arr)}. Bring up FSA Companion to book it.");
    }

    // ---------------- after a diversion ----------------

    /// <summary>
    /// A roster flight diverted: the flight on to where it was going is offered — Fly on (added as the next roster flight
    /// and booked straight away), Skip it (the roster carries on from its next flight), Later (asked again at Book next
    /// roster flight), Cancel the rest. The flight on is a scheduled one where the airline has it, else a charter in the
    /// roster's aircraft. Shown when FSA Companion is in front, never over the simulator.
    /// </summary>
    private void OfferCarryOn(FsaRosterState s, FsaCarryOn co, string note)
    {
        var lines = new List<string> { $"You diverted to {Place(co.At)} instead of {Place(co.To)}." };
        lines.Add(s.Next is { } n
            ? $"Fly on to {Place(co.To)} as your next roster flight, then carry on with {LegName(n)}, {Place(n.Dep)} to {Place(n.Arr)}. Or skip it and fly {LegName(n)} next."
            : $"Fly on to {Place(co.To)} to finish your roster there, or skip it and finish your roster now.");
        if (note.Length > 0 && s.Next is { } nn && !Same(nn.Dep, co.At)) lines.Add($"Skipping it, {LegName(nn)} leaves from {Place(nn.Dep)}, so you will be offered a move there.");
        bool shown = PostWindow(() =>
        {
            var dlg = new FsaPickDialog("Roster: diverted", "Roster", lines, $"&Fly on to {co.To}", 0,
                new[] { ("&Skip it", DialogResult.Ignore), ("Cancel the &rest of my roster", DialogResult.Abort) }, cancelText: "&Later");
            dlg.FormClosed += (_, _) =>
            {
                var r = dlg.DialogResult;
                BeginInvoke(new Action(async () =>
                {
                    if (_roster != s || s.CarryOn != co) return;   // answered already
                    if (r == DialogResult.OK) await SafelyAsync(async () => { if (await AcceptCarryOnAsync(s, co)) await BookRosterLegAsync(); });
                    else if (r == DialogResult.Ignore) { if (!DeclineCarryOn(s)) SayResult($"Skipped. Next on your roster: {LegName(s.Next!)}, {Place(s.Next!.Dep)} to {Place(s.Next!.Arr)}. Press Book next roster flight when you are ready."); }
                    else if (r == DialogResult.Abort) ClearRoster("Cancel rest of my roster");
                    // Later: nothing to say, the window closing is the answer
                }));
            };
            return dlg;
        });
        if (!shown) _announcer.AnnounceQueued($"You diverted to {Place(co.At)}. Bring up FSA Companion to fly on to {Place(co.To)} as your next roster flight, or skip it.");
    }

    /// <summary>The flight on from a diversion added as the next roster flight: the airline's scheduled flight between
    /// the two airports where there is one free to book, else a charter. False when the roster has changed meanwhile.</summary>
    private async Task<bool> AcceptCarryOnAsync(FsaRosterState s, FsaCarryOn co)
    {
        if (_roster != s || s.CarryOn != co) return false;
        var routes = await _svc.RoutesAsync() ?? new List<FsaRoute>();
        var booked = (_svc.Live.Booked ?? Array.Empty<FsaBookedLive>()).Select(b => b.Number.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var db = _svc.Airports;
        double? nm = db?.GetAirport(co.At) is { } a && db.GetAirport(co.To) is { } b ? FsaFuelCheck.Nm(a.Latitude, a.Longitude, b.Latitude, b.Longitude) : null;
        var route = routes.FirstOrDefault(r => Same(r.Dep, co.At) && Same(r.Arr, co.To) && r.State == 0 && r.FlightType != 1 && !booked.Contains(r.Number.Trim()));
        var leg = route != null
            ? new FsaRosterLeg(co.At, co.To, FsaScheduleTimes.FlightMinutes(route, s.AircraftIcao, nm), route.Id, route.Number)
            : new FsaRosterLeg(co.At, co.To, nm is double d ? FsaScheduleTimes.EstimateMinutes(d, s.AircraftIcao) : 30, 0, "", Charter: true);
        s.AcceptCarryOn(leg);
        s.Save();
        Log.Info("roster", $"carry-on {co.At}-{co.To} added as {(route != null ? route.Number : "a charter")}");
        UpdateRosterUi();
        return true;
    }

    /// <summary>The flight on from a diversion skipped. True when that finished the roster (said).</summary>
    private bool DeclineCarryOn(FsaRosterState s)
    {
        s.DeclineCarryOn();
        if (s.Finished)
        {
            _roster = null;
            FsaRosterState.Clear();
            UpdateRosterUi();
            SayResult($"Roster complete: {FsaRoster.Count(s.Done)} flown.");
            return true;
        }
        s.Save();
        UpdateRosterUi();
        return false;
    }
}
