using System.Text.Json;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>What one read of SimBrief gives a booked flight: the plan to use, SimBrief's latest plan (null when it
/// could not be read), and whether the plan to use is the kept one instead of the latest.</summary>
public sealed record SimBriefBookedPlan(SimBriefPlan? Plan, SimBriefPlan? Latest, bool FromKept, string? Error = null);

/// <summary>The one plan kept: which booking it was read for, whose it is, and SimBrief's own answer.</summary>
public sealed record SimBriefKeptPlanFile(string Username, string Number, string Dep, string Arr, int AircraftId, DateTime KeptUtc, string Json);

/// <summary>
/// Remembers the SimBrief plan of the booked flight. SimBrief gives an outside program only the pilot's LATEST plan,
/// so a pilot who planned their booked flight and then made a plan for something else lost the Ready list's times,
/// fuel and route, and was told their plan was for another flight (a pilot's report, 2026-12-26).
/// <para>The rules: SimBrief is always read first, as before (no extra requests). A latest plan for the booking's two
/// airports ALWAYS wins and replaces the kept one, so a plan changed or made again is taken at the next look. The
/// kept one is used only when the latest plan is for other airports, or SimBrief could not be read, and only for the
/// booking it was kept for while its departure still fits (<see cref="FsaOnTime.PlanDateFits"/>; once the flight is
/// under way the date no longer matters). It is dropped when that flight is reported or cancelled.</para>
/// </summary>
public sealed class SimBriefKeptPlan
{
    public static SimBriefKeptPlan Shared { get; } = new(Path.Combine(AppPaths.DataFolder, "booked-simbrief-plan.json"));

    private readonly string _file;
    private readonly object _lock = new();
    private bool _loaded;
    private SimBriefKeptPlanFile? _kept;
    private SimBriefPlan? _plan;

    public SimBriefKeptPlan(string file) => _file = file;

    /// <summary>Reads SimBrief once and chooses the plan for the booking; with no booking, simply the latest plan.</summary>
    public async Task<SimBriefBookedPlan> ReadAsync(string username, FsaBookedFlight? booked)
    {
        var (latest, error) = await SimBriefPlans.FetchAsync(username).ConfigureAwait(false);
        return Choose(username, latest, error, booked, DateTime.UtcNow);
    }

    /// <summary>The plan for the booking out of the latest one just read and the kept one; keeps the latest when it is
    /// the booking's.</summary>
    public SimBriefBookedPlan Choose(string username, SimBriefPlan? latest, string? error, FsaBookedFlight? booked, DateTime nowUtc)
    {
        if (booked == null) return new(latest, latest, false, error);
        bool underWay = booked.InProgressState != null;
        lock (_lock)
        {
            if (latest != null && Same(latest.Origin, booked.Dep) && Same(latest.Destination, booked.Arr))
            {
                // a plan for a departure long past is still the pilot's latest word on this flight, but nothing to go
                // back to; one for later than a day ahead is kept, and used once its day comes
                if (underWay || latest.Times is { } t && t.OutUtc > nowUtc.AddHours(-FsaOnTime.PlanWindowHours)) Keep(username, latest, booked, nowUtc);
                else Forget();
                return new(latest, latest, false, error);
            }
            Load();
            if (_kept is { } k && _plan is { } plan && Same(k.Username, username) && IsFor(k, booked) && Usable(plan, underWay, nowUtc))
                return new(plan, latest, true, error);
            return new(latest, latest, false, error);
        }
    }

    /// <summary>The flight was reported or cancelled: its plan is done with.</summary>
    public void Drop()
    {
        lock (_lock) { Load(); Forget(); }
    }

    private static bool Usable(SimBriefPlan plan, bool underWay, DateTime nowUtc) =>
        underWay || plan.Times is { } t && FsaOnTime.PlanDateFits(t.OutUtc, nowUtc);

    /// <summary>The booking the plan was kept for. An aircraft number missing on either side does not count against it.</summary>
    private static bool IsFor(SimBriefKeptPlanFile k, FsaBookedFlight b) =>
        Same(k.Dep, b.Dep) && Same(k.Arr, b.Arr) && Same(k.Number, b.Number) &&
        (k.AircraftId <= 0 || b.AircraftId <= 0 || k.AircraftId == b.AircraftId);

    private void Keep(string username, SimBriefPlan plan, FsaBookedFlight b, DateTime nowUtc)
    {
        if (plan.SourceJson.Length == 0) return;
        Load();
        // the same plan read again (the Flight tab reads it whenever it is looked at): nothing to write
        if (_kept is { } k && k.Json == plan.SourceJson && Same(k.Username, username) && Same(k.Number, b.Number) && k.AircraftId == b.AircraftId) return;
        _kept = new(username.Trim(), b.Number, b.Dep, b.Arr, b.AircraftId, nowUtc, plan.SourceJson);
        _plan = plan;
        try
        {
            AtomicFile.Write(_file, JsonSerializer.Serialize(_kept));
            Log.Info("simbrief", $"kept the plan {plan.Origin}-{plan.Destination} for {b.Number}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("simbrief", $"keep the plan: {ex.Message}"); }
    }

    private void Forget()
    {
        if (_kept == null) return;
        _kept = null;
        _plan = null;
        try { File.Delete(_file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("simbrief", $"drop the kept plan: {ex.Message}"); }
    }

    private void Load()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            if (!File.Exists(_file)) return;
            var kept = JsonSerializer.Deserialize<SimBriefKeptPlanFile>(File.ReadAllText(_file));
            if (kept is not { Json.Length: > 0 } || SimBriefPlans.Parse(kept.Json).plan is not { } plan) return;
            _kept = kept;
            _plan = plan;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { Log.Warn("simbrief", $"kept plan: {ex.Message}"); }
    }

    /// <summary>The Ready list's line when the kept plan stands in for the latest one; null when it does not.</summary>
    public static string? ReadyLine(SimBriefBookedPlan read) =>
        !read.FromKept || read.Plan is not { } plan ? null
        : read.Latest is { } l
            ? $"Using your saved SimBrief plan for this flight, {plan.Origin} to {plan.Destination}. Your latest SimBrief plan is for {l.Origin} to {l.Destination}."
            : "SimBrief could not be read just now. Using your saved SimBrief plan for this flight.";

    private static bool Same(string? a, string? b) => string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
}
