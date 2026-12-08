namespace FsaCompanion.Services;

/// <summary>Which routes the Airline schedule lists are filled from (pure).</summary>
public static class FsaScheduleFilter
{
    /// <summary>
    /// The flights FS Airlines will book now, when that is asked for AND the departure chosen is the pilot's own
    /// airport (FS Airlines only offers flights from there); otherwise the whole schedule.
    /// </summary>
    /// <param name="from">The departure chosen; null for "Any airport".</param>
    public static IEnumerable<FsaRoute> Source(bool bookableOnly, IReadOnlyList<FsaRoute>? bookable, IReadOnlyList<FsaRoute>? routes, string? from, string? pilotAt)
    {
        bool mine = from != null && !string.IsNullOrEmpty(pilotAt) && from.Equals(pilotAt, StringComparison.OrdinalIgnoreCase);
        if (bookableOnly && bookable != null && (mine || routes == null)) return bookable;
        return routes ?? bookable ?? (IEnumerable<FsaRoute>)Array.Empty<FsaRoute>();
    }
}
