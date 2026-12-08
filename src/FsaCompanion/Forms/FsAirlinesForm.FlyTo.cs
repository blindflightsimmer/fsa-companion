using FsaCompanion.Infrastructure;
using FsaCompanion.Services;

namespace FsaCompanion.Forms;

/// <summary>
/// The Flight tab's first way to book, "Fly to an airport" (2026-12-08, replacing My SimBrief plan): the pilot types
/// where they want to go, and one list answers it whatever the airline flies — the scheduled flights between the two
/// airports, a charter, or (for a pilot who may) a new schedule route. Booking comes BEFORE the SimBrief plan,
/// because FS Airlines decides the passengers and cargo when the flight is booked: a plan made first rarely matches
/// and has to be made again. A plan the pilot already made is still used: when the latest one leaves from where the
/// pilot is, its destination is filled in, and a plan for the two airports chosen gives the aircraft type to start
/// on, a charter's load limits, a new route's times and route, and (as before) the schedule's route and times.
/// </summary>
public sealed partial class FsAirlinesForm
{
    /// <summary>A plan older than this is not this flight's plan: its loads are not used as a charter's limits.</summary>
    private const double PlanIsForThisFlightHours = 12;

    private readonly FlowLayoutPanel _flyToPanel = Section();
    private readonly TextBox _flyToStatus = StatusBox("Fly to an airport status");
    private readonly TextBox _flyToFrom = new() { Width = 90, CharacterCasing = CharacterCasing.Upper, MaxLength = 4, AccessibleName = "From, ICAO code" };
    private readonly TextBox _flyToDest = new() { Width = 90, CharacterCasing = CharacterCasing.Upper, MaxLength = 4, AccessibleName = "To, ICAO code" };
    private readonly Button _flyToFind = new() { Text = "Fi&nd flights or charter", AutoSize = true };
    private readonly Button _flyToAircraft = new() { Text = "Aircraft that can fl&y there", AutoSize = true };

    /// <summary>What the app itself last put in the two boxes: text the pilot typed is never replaced.</summary>
    private string _flyToAutoFrom = "", _flyToAutoDest = "";
    private bool _flyToLoaded;

    private bool FlyToShown => _bookKind.SelectedIndex == FlyToKind;

    private void BuildFlyToPanel(FlowLayoutPanel col)
    {
        col.Controls.Add(Heading("Status"));
        col.Controls.Add(_flyToStatus);
        var row = Row();
        row.Controls.Add(new Label { Text = "From:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }); row.Controls.Add(_flyToFrom);
        row.Controls.Add(new Label { Text = "To:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }); row.Controls.Add(_flyToDest);
        row.Controls.Add(_flyToFind);
        row.Controls.Add(_flyToAircraft);
        col.Controls.Add(row);
        _flyToAircraft.Click += async (_, _) => await SafelyAsync(() => AircraftThatCanFlyThereAsync());
        _flyToFind.Click += async (_, _) => await SafelyAsync(FindFlightsAsync);
        KeyEventHandler enter = async (_, e) =>
        {
            if (e.KeyCode != Keys.Enter || e.Modifiers != Keys.None) return;
            e.Handled = e.SuppressKeyPress = true;
            await SafelyAsync(FindFlightsAsync);
        };
        _flyToFrom.KeyDown += enter;
        _flyToDest.KeyDown += enter;
    }

    /// <summary>Fills in where the pilot is and, when the latest SimBrief plan leaves from there, its destination;
    /// the status box says which. Nothing the pilot typed is replaced.</summary>
    /// <param name="speak">True when the pilot asked (F5): the status is spoken.</param>
    private async Task LoadFlyToAsync(bool speak = false)
    {
        _flyToLoaded = true;
        if (_svc.HasLogin && _svc.Pilot == null) await _svc.EnsureLoginAsync();
        if (IsDisposed) return;
        string here = _svc.Pilot?.Location ?? "";
        if (here.Length > 0 && (_flyToFrom.Text.Length == 0 || _flyToFrom.Text == _flyToAutoFrom))
            _flyToFrom.Text = _flyToAutoFrom = here.ToUpperInvariant();
        var plan = await LatestPlanAsync();
        if (IsDisposed) return;
        string at = here.Length > 0 ? $"You are at {AirportLabel(here)}. " : "";
        bool planFromHere = plan != null && here.Length > 0 && Same(plan.Origin, here) && Same(_flyToFrom.Text, here);
        // the plan's destination, or nothing (a destination filled in before the pilot moved on is taken out again)
        if (_flyToDest.Text.Length == 0 || _flyToDest.Text == _flyToAutoDest)
            _flyToDest.Text = _flyToAutoDest = planFromHere ? plan!.Destination.ToUpperInvariant() : "";
        if (planFromHere && Same(_flyToDest.Text, plan!.Destination))
        {
            string age = plan.GeneratedUtc is { } g ? ", planned " + Ago(DateTime.UtcNow - g) : "";
            _flyToStatus.Text = $"{at}The destination is from your latest SimBrief plan, {plan.Origin} to {plan.Destination}{age}. " +
                                "Press Find flights or charter, or type another airport. FS Airlines sets the passengers and cargo when you book, so plan again in SimBrief after booking.";
        }
        else
            _flyToStatus.Text = $"{at}Type the ICAO code of the airport you want to fly to and press Find flights or charter. " +
                                "You get the airline's flights there, or a charter. Plan in SimBrief after booking, so the plan has the booked load.";
        if (speak) SayResult(_flyToStatus.Text);
    }

    private string? TypedAirport(TextBox box, string what)
    {
        string icao = box.Text.Trim().ToUpperInvariant();
        if (icao.Length == 0) { FocusThenSay(box, $"Type the ICAO code of the airport to fly {what}."); return null; }
        if (icao.Length != 4 || !icao.All(char.IsLetterOrDigit)) { FocusThenSay(box, $"{icao} is not an airport code. Type the four-letter ICAO code."); return null; }
        if (_svc.Airports != null && _svc.Airports.GetAirport(icao) == null) { FocusThenSay(box, $"{icao} is not in your navigation database. Check the code."); return null; }
        return icao;
    }

    /// <summary>
    /// The two airports to one answer: the airline's scheduled flights between them, with a charter or a new schedule
    /// route as the other ways on (<see cref="FlyBetweenAsync"/>); then the move, the aircraft, the booking and the
    /// offer to plan it in SimBrief. A scheduled flight booked here takes its schedule route and times from the first
    /// SimBrief plan read for it, as a flight booked from a plan always did.
    /// </summary>
    private async Task FindFlightsAsync()
    {
        if (!BookingOpen()) return;
        if (!_flyToLoaded) await LoadFlyToAsync();
        // From left empty asks "how do I get there?": the aircraft that can fly it, and where each is
        if (_flyToFrom.Text.Trim().Length == 0 && _flyToDest.Text.Trim().Length > 0) { await AircraftThatCanFlyThereAsync(); return; }
        if (TypedAirport(_flyToFrom, "from") is not { } dep) return;
        if (TypedAirport(_flyToDest, "to") is not { } arr) return;
        if (Same(dep, arr)) { FocusThenSay(_flyToDest, $"That is {dep} itself. Choose another destination."); return; }
        using var chain = BeginChain();
        var latest = await LatestPlanAsync();
        var plan = latest != null && Same(latest.Origin, dep) && Same(latest.Destination, arr) ? latest : null;
        // the schedule is kept a week: before saying the airline does not fly this, read it again (once a session per
        // pair of airports), so a flight another manager added since is offered, not added a second time
        var routes = await _svc.RoutesAsync();
        if (routes != null && !routes.Any(r => Same(r.Dep, dep) && Same(r.Arr, arr)) && _scheduleCheckedFor.Add(dep + ">" + arr))
        {
            using var fresh = FsaCallGate.Fresh();
            await _svc.RoutesAsync(refresh: true);
        }
        if (IsDisposed) return;
        await FlyBetweenAsync(dep, arr, "Fly to an airport", preferIcao: plan?.AircraftIcao is { Length: > 0 } type ? type : null, plan: plan);
        if (IsDisposed) return;
        if (_svc.Booked is { IsCharter: false } b && Same(b.Dep, dep) && Same(b.Arr, arr))
            _addedWithoutPlan.Add(b.Number);   // the schedule's route and times from the plan, once one is read for it
        UpdateAddFlightButtons();
    }

    /// <summary>
    /// "How do I get to this airport?": the airline's free aircraft with the range to fly to the airport in To from
    /// where they are parked (<see cref="FsaWaysThere"/>), the pilot's own airport first. Choosing one puts its
    /// airport in From and goes on as Find flights or charter does, starting the aircraft choice on that type.
    /// </summary>
    private async Task AircraftThatCanFlyThereAsync()
    {
        if (!BookingOpen()) return;
        if (!_flyToLoaded) await LoadFlyToAsync();
        if (TypedAirport(_flyToDest, "to") is not { } arr) return;
        var db = _svc.Airports;
        if (db == null) { SayResult("This needs a navigation database, to know how far each aircraft is from the airport."); return; }
        var fleet = await _svc.FleetListAsync();
        if (IsDisposed) return;
        if (fleet == null) { SayResult("The airline's aircraft list could not be read. Try again in a moment."); return; }
        var positions = await Task.Run(() => db.AllPositions());
        if (IsDisposed) return;
        string here = _svc.Pilot?.Location ?? "";
        var options = FsaWaysThere.Aircraft(fleet, icao => positions.TryGetValue(icao.ToUpperInvariant(), out var p) ? p : null, arr, here);
        if (options.Count == 0) { SayResult($"No free aircraft of the airline has the range to fly to {AirportLabel(arr)} from where it is parked."); return; }
        FsaWaysThere.Option chosen;
        using (var pick = new FsaPickDialog($"Aircraft that can fly to {arr}", "Aircraft, nearest to you first",
                   options.Select(o => FsaWaysThere.Line(o, _svc.TypeName(o.Sample), AirportLabel(o.Airport), arr)).ToList(), "&Fly from there"))
        {
            if (pick.ShowDialog(this) != DialogResult.OK || pick.ChosenIndex < 0) return;
            chosen = options[pick.ChosenIndex];
        }
        _flyToFrom.Text = chosen.Airport;
        using var chain = BeginChain();
        await FlyBetweenAsync(chosen.Airport, arr, "Fly to an airport", preferIcao: chosen.Sample.Icao);
        if (IsDisposed) return;
        UpdateAddFlightButtons();
    }

    /// <summary>The plan's loads as a charter's limits, when the plan is this flight's (made in the last
    /// <see cref="PlanIsForThisFlightHours"/> hours): the charter then matches a plan already made.</summary>
    private void ApplyPlanLimitsToCharter(SimBriefPlan? plan)
    {
        if (plan?.GeneratedUtc is not { } made || (DateTime.UtcNow - made).TotalHours > PlanIsForThisFlightHours) return;
        _limitPax.Checked = plan.Passengers > 0;
        if (plan.Passengers > 0) _limitPaxValue.Value = Math.Clamp(plan.Passengers, (int)_limitPaxValue.Minimum, (int)_limitPaxValue.Maximum);
        _limitCargo.Checked = plan.CargoKg > 0;
        if (plan.CargoKg > 0) _limitCargoValue.Value = Math.Clamp((decimal)plan.CargoKg, _limitCargoValue.Minimum, _limitCargoValue.Maximum);
    }
}
