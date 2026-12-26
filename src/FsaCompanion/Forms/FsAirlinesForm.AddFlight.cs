using FsaCompanion.Infrastructure;
using FsaCompanion.Services;

namespace FsaCompanion.Forms;

/// <summary>
/// A new schedule route before any SimBrief plan exists (2026-12-07, asked for: fill the schedule, book, then plan):
/// a button on Find a flight panel (Find a flight does the same from its own two boxes). Once the booked flight's SimBrief
/// plan is read, the schedule entry takes the plan's route and times, as a plan-first booking always did. Also the
/// booked flight's Read SimBrief plan again: a plan regenerated after booking had no way in but Refresh, which said
/// nothing about it.
/// </summary>
public sealed partial class FsAirlinesForm
{
    private const string AddFlightTitle = "Add a flight";

    private readonly Button _addFlightSchedule = new() { Text = "Add a &new flight to the schedule...", AutoSize = true };
    private Button? _readPlanAgainButton;

    /// <summary>Flight numbers this session added without a plan: their schedule route and times come from the first
    /// SimBrief plan read for the booked flight's two airports (<see cref="FillAddedRouteFromPlan"/>).</summary>
    private readonly HashSet<string> _addedWithoutPlan = new(StringComparer.OrdinalIgnoreCase);

    private void WireAddFlightButtons()
    {
        _addFlightSchedule.Click += async (_, _) => await SafelyAsync(() =>
            AddFlightToScheduleAsync(FromIcao(), ToIcao()));
        UpdateAddFlightButtons();
    }

    /// <summary>Shown unless this pilot is known not to be allowed to add routes; while that is unknown the button
    /// shows and pressing it explains.</summary>
    private void UpdateAddFlightButtons() => _addFlightSchedule.Visible = _svc.CanAddRoutes != false && !RealWorldShown;   // the real-world list adds per line

    /// <summary>
    /// Asks for the two airports (starting on the ones the schedule filter or the pilot's position gives), then:
    /// when the airline already flies them, the usual list of those flights with Book, Charter and Add as choices,
    /// so a flight is not added twice by mistake; otherwise the Add to schedule window, then the move, the booking
    /// and the offer to plan it in SimBrief.
    /// </summary>
    private async Task AddFlightToScheduleAsync(string? from, string? to)
    {
        if (!BookingOpen()) return;
        if (_svc.CanAddRoutes == false) { SayResult(FsaRouteInsertParser.NoPermission + "."); UpdateAddFlightButtons(); return; }
        using var chain = BeginChain();
        if (AskAirport(AddFlightTitle, "Fly from which airport? Type its ICAO code.", from ?? _svc.Pilot?.Location ?? "") is not { } dep) return;
        if (AskAirport(AddFlightTitle, $"Fly from {dep} to which airport? Type its ICAO code.", to ?? "") is not { } arr) return;
        if (Same(dep, arr)) { SayResult($"That is {dep} itself. Choose another destination."); return; }
        // the schedule is kept a week: read it again, so a flight another manager added since is offered, not added twice
        List<FsaRoute>? routes;
        using (FsaCallGate.Fresh()) routes = await _svc.RoutesAsync(refresh: true);
        if (IsDisposed) return;
        bool scheduled = routes?.Any(r => Same(r.Dep, dep) && Same(r.Arr, arr)) ?? false;
        if (scheduled) await FlyBetweenAsync(dep, arr, AddFlightTitle);
        else await AddBetweenAsync(dep, arr, AddFlightTitle);
        UpdateAddFlightButtons();
    }

    /// <summary>A booked flight this session added without a plan, and a SimBrief plan for its two airports: the
    /// schedule's route and times are replaced from the plan (in the background, once; the setting and the pilot's
    /// rights still decide, in <see cref="FsAirlinesService.UpdateScheduleRouteAsync"/>).</summary>
    private void FillAddedRouteFromPlan(FsaBookedFlight b, SimBriefPlan? plan)
    {
        if (plan == null || b.IsCharter || b.Route is not { } route) return;
        if (!Same(plan.Origin, b.Dep) || !Same(plan.Destination, b.Arr)) return;
        if (!_addedWithoutPlan.Remove(b.Number)) return;
        _ = _svc.UpdateScheduleRouteAsync(route, plan);
    }

    /// <summary>
    /// Read SimBrief plan again (booked flight): the plan is fetched now, whatever was read a moment ago, the briefing's
    /// SimBrief lines and the ready list are redone, and what was read is said: the airports, how old it is, and
    /// whether it fits the booking.
    /// </summary>
    private async Task ReadPlanAgainAsync()
    {
        if (Settings.SimBriefUsername.Trim().Length == 0) { SayResult("Enter your SimBrief username in Settings, on the FS Airlines tab."); return; }
        if (_svc.Booked == null) await RefreshFlightAsync();
        if (_svc.Booked is not { } b) { SayResult(NoBookingWords()); return; }
        var (plan, error) = await SimBriefPlans.FetchAsync(Settings.SimBriefUsername);
        if (IsDisposed || _svc.Booked != b) return;
        _latestPlan = plan;
        _readyPlanAt = DateTime.UtcNow;
        var used = UseForBooking(plan);
        bool saved = _readyRead is { FromKept: true };
        if (_briefing is { } br) ShowBriefingLines(br, used);
        await LoadReadyListAsync();
        if (IsDisposed || _svc.Booked != b) return;
        string savedWords = saved ? " The ready list uses your saved plan for this flight" + (used?.GeneratedUtc is { } sg ? ", planned " + Ago(DateTime.UtcNow - sg) : "") + "." : "";
        if (plan == null) { SayResult((error ?? "Your SimBrief plan could not be read") + "." + savedWords); return; }
        string age = plan.GeneratedUtc is { } g ? ", planned " + Ago(DateTime.UtcNow - g) : "";
        string fit = !Same(plan.Origin, b.Dep) || !Same(plan.Destination, b.Arr)
            ? saved ? $" It is not for this flight, {b.Dep} to {b.Arr}.{savedWords}"
              : $" It is not for this flight, {b.Dep} to {b.Arr}: Plan in SimBrief makes one with the booking filled in."
            : FsaPlanMatch.Differences(plan, b, b.Aircraft?.Icao ?? "").Count == 0 ? " It matches the booking." : " The ready list says what to check.";
        SayResult($"SimBrief plan read: {plan.Origin} to {plan.Destination}{age}.{fit}");
    }
}
