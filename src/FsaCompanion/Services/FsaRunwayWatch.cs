namespace FsaCompanion.Services;

/// <summary>What the runway watch remembers: the landing runway the pilot was last given and at which airport (and
/// whether that was the plan's), and a change seen once but not yet sent.</summary>
public sealed record RunwayWatchState(string? Told, string? Airport, bool ToldFromPlan, string? Seen);

/// <summary>A look's outcome: the state to keep, and whether to send a runway change (from which runway).</summary>
public sealed record RunwayWatchResult(RunwayWatchState State, bool Send, string From, bool FromPlan);

/// <summary>
/// Pure: one look of the runway watch. The runway the pilot was given is the last one sent for this airport, else
/// the plan's (only for the planned destination). While the ATIS still names it, nothing is sent; with nothing given
/// at all, the ATIS runway is noted quietly, since there is nothing to change from. When the ATIS stops naming it, the
/// change is sent on the second look in a row that sees the same runways (an ATIS changing over, or a controller
/// handing over, is not a runway change). The network the ATIS came from does not matter here: a pilot who moves from
/// VATSIM to SayIntentions and is given another runway has had a runway change.
/// </summary>
public static class FsaRunwayWatch
{
    /// <param name="planned">The plan's landing runway when the plan is for this destination, else null.</param>
    /// <param name="named">The arrival runways the ATIS names, cleaned, only those the airport has.</param>
    /// <param name="chosen">The one of them the figures would be for (the most into the wind).</param>
    public static RunwayWatchResult Step(RunwayWatchState st, string dest, string? planned, IReadOnlyList<string> named, string chosen)
    {
        if (named.Count == 0) return new(st, false, "", false);
        bool sameAirport = string.Equals(st.Airport, dest, StringComparison.OrdinalIgnoreCase);
        string? told = sameAirport ? st.Told : null;
        bool fromPlan = sameAirport && st.ToldFromPlan;
        if (told == null && FsaAtcRunways.Clean(planned) is { Length: > 0 } p) { told = p; fromPlan = true; }
        if (!FsaAtcRunways.NoLongerNamed(told, named))
            return new(told != null ? new(told, dest, fromPlan, null) : new(FsaAtcRunways.Clean(chosen), dest, false, null), false, "", false);
        string key = dest.ToUpperInvariant() + ":" + string.Join(",", named.Select(FsaAtcRunways.Clean).OrderBy(n => n, StringComparer.Ordinal));
        if (st.Seen != key) return new(st with { Seen = key }, false, "", false);
        return new(new(FsaAtcRunways.Clean(chosen), dest, false, null), true, told!, fromPlan);
    }
}
