using FsaCompanion.Infrastructure;
using FsaCompanion.Services;

namespace FsaCompanion.Forms;

/// <summary>
/// The parts of the Flight tab's "Find a flight" page that came from Find a flight (the two were merged
/// 2026-12-08; the page itself, with the schedule list and its filters, is built in BuildBookPanel): a charter
/// between the two airports typed, the aircraft that can fly to the one in To, and the latest SimBrief plan's
/// destination filled in. Booking comes BEFORE the SimBrief plan, because FS Airlines decides the passengers and
/// cargo when the flight is booked; a plan already made still gives the aircraft type to start on and a charter's limits.
/// </summary>
public sealed partial class FsAirlinesForm
{
    /// <summary>A plan older than this is not this flight's plan: its loads are not used as a charter's limits, and
    /// its destination is not filled in.</summary>
    private const double PlanIsForThisFlightHours = 12;

    private const string FindTitle = "Find a flight";
    private readonly Button _findCharter = new() { Text = "Book a c&harter", AutoSize = true };
    private readonly Button _flyToAircraft = new() { Text = "Aircraft that can fl&y there", AutoSize = true };

    /// <summary>The destination the app itself put in To (from the SimBrief plan): said in the status while it stands.</summary>
    private string _planDest = "";
    private bool _planDestTried;

    /// <summary>An airport typed in From or To, checked: null (and the box focused, with why) when it is not one.</summary>
    private string? CheckedAirport(Control box, string? icao, string what)
    {
        if (icao == null) { FocusThenSay(box, $"Type the ICAO code of the airport to fly {what} first."); return null; }
        if (icao.Length != 4 || !icao.All(char.IsLetterOrDigit)) { FocusThenSay(box, $"{icao} is not an airport code. Type the four-letter ICAO code."); return null; }
        if (_svc.Airports != null && _svc.Airports.GetAirport(icao) == null) { FocusThenSay(box, $"{icao} is not in your navigation database. Check the code."); return null; }
        return icao;
    }

    /// <summary>Once per session, when the page first has its routes: the latest SimBrief plan's destination goes in
    /// To when the plan is recent and leaves from where the pilot is. Nothing the pilot chose is replaced.</summary>
    private async Task FillPlanDestinationAsync()
    {
        if (_planDestTried) return;
        string here = _svc.Pilot?.Location ?? "";
        if (here.Length == 0) return;   // not known yet (not logged in): tried again when the flights are next loaded
        _planDestTried = true;
        if (ToIcao() != null || !Same(FromIcao() ?? "", here)) return;
        var plan = await LatestPlanAsync();
        if (IsDisposed || plan?.GeneratedUtc is not { } made || (DateTime.UtcNow - made).TotalHours > PlanIsForThisFlightHours) return;
        if (!Same(plan.Origin, here) || ToIcao() != null) return;
        _planDest = plan.Destination.ToUpperInvariant();
        _fillingBook = true;
        _to.Text = _planDest;
        _fillingBook = false;
        ApplyRouteFilter();
    }

    /// <summary>
    /// Book a charter: between the airports in From and To (From open means where the pilot is). The usual charter
    /// steps follow: the move, the aircraft, the limits, the summary, SimBrief. A recent SimBrief plan for the two
    /// airports gives the aircraft type to start on and the limits to start from.
    /// </summary>
    private async Task CharterFromPageAsync()
    {
        if (!BookingOpen()) return;
        ApplyTypedAirports();
        if (CheckedAirport(_to, ToIcao(), "to") is not { } arr) return;
        string? from = FromIcao() ?? _svc.Pilot?.Location?.ToUpperInvariant();
        if (CheckedAirport(_from, string.IsNullOrEmpty(from) ? null : from, "from") is not { } dep) return;
        if (Same(dep, arr)) { FocusThenSay(_to, $"That is {dep} itself. Choose another destination."); return; }
        using var chain = BeginChain();
        var routes = await _svc.RoutesAsync();
        // a pilot still in training flies the training flights first (Flight suggestions has them)
        if (routes != null && await _svc.MyFlightsAsync() is { } history && FsaTraining.Progress(history, routes).NeedsTraining && await _svc.IsTraineeRankAsync() != false)
        {
            SayResult("You are still in training: fly your training flights first. Flight suggestions on the Flight tab shows them.");
            return;
        }
        var latest = await LatestPlanAsync();
        if (IsDisposed) return;
        var plan = latest != null && Same(latest.Origin, dep) && Same(latest.Destination, arr) ? latest : null;
        await CharterBetweenAsync(dep, arr, FindTitle, plan?.AircraftIcao is { Length: > 0 } type ? type : null, plan);
    }

    /// <summary>
    /// "How do I get to this airport?": the airline's free aircraft with the range to fly to the airport in To from
    /// where they are parked (<see cref="FsaWaysThere"/>), the pilot's own airport first. Choosing one puts its
    /// airport in From and goes on to the flights and the charter from there, starting the aircraft choice on that type.
    /// </summary>
    private async Task AircraftThatCanFlyThereAsync()
    {
        if (!BookingOpen()) return;
        ApplyTypedAirports();
        if (CheckedAirport(_to, ToIcao(), "to") is not { } arr) return;
        var db = _svc.Airports;
        if (db == null) { SayResult("This needs a navigation database, to know how far each aircraft is from the airport."); return; }
        var fleet = await _svc.FleetListAsync();
        if (IsDisposed) return;
        if (fleet == null) { SayResult("The airline's aircraft list could not be read. Try again in a moment."); return; }
        var positions = await Task.Run(() => db.AllPositions());
        if (IsDisposed) return;
        string here = _svc.Pilot?.Location ?? "";
        // nearest first to the airport in From (EGNX to EFRO: aircraft at or near EGNX); with From open, to the pilot
        string near = FromIcao() is { } typedFrom && UnknownAirport(typedFrom) == null ? typedFrom : here;
        string? nearName = Same(near, here) ? null : near.ToUpperInvariant();
        var options = FsaWaysThere.Aircraft(fleet, icao => positions.TryGetValue(icao.ToUpperInvariant(), out var p) ? p : null, arr, near);
        if (options.Count == 0) { SayResult($"No free aircraft of the airline has the range to fly to {AirportLabel(arr)} from where it is parked."); return; }
        FsaWaysThere.Option chosen;
        using (var pick = new FsaPickDialog($"Aircraft that can fly to {arr}", $"Aircraft, nearest to {nearName ?? "you"} first",
                   options.Select(o => FsaWaysThere.Line(o, _svc.TypeName(o.Sample), AirportLabel(o.Airport), arr, nearName)).ToList(), "&Fly from there"))
        {
            if (pick.ShowDialog(this) != DialogResult.OK || pick.ChosenIndex < 0) return;
            chosen = options[pick.ChosenIndex];
        }
        _from.Text = chosen.Airport.ToUpperInvariant();
        ApplyTypedAirports();
        using var chain = BeginChain();
        await FlyBetweenAsync(chosen.Airport, arr, FindTitle, preferIcao: chosen.Sample.Icao);
        if (IsDisposed) return;
        NoteBookedFromPage(chosen.Airport, arr);
        UpdateAddFlightButtons();
    }

    /// <summary>A scheduled flight booked from this page takes its schedule route and times from the first SimBrief
    /// plan read for it (the setting and the pilot's rights decide whether the schedule is then updated).</summary>
    private void NoteBookedFromPage(string dep, string arr)
    {
        if (_svc.Booked is { IsCharter: false } b && Same(b.Dep, dep) && Same(b.Arr, arr)) _addedWithoutPlan.Add(b.Number);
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
