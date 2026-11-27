namespace FsaCompanion.Services;

/// <summary>Which charter aircraft the Book tab's list starts on. Never just the first row: a reload that jumped
/// back to row 0 booked a pilot flying the A350-900 a charter on the A320-200 above it (2026-11-27).</summary>
public static class FsaCharterPick
{
    /// <summary>The row to select, or -1 for none (the pilot then chooses, and booking says "Choose a charter
    /// aircraft first"). In order: the aircraft the pilot asked for ("Charter with this aircraft"), the one already
    /// selected before a reload, then the first of the simulator's type.</summary>
    public static int Choose(IReadOnlyList<FsaCharterAircraft> list, int? requestedId, int? previousId, string? simIcao)
    {
        int Find(Func<FsaCharterAircraft, bool> match)
        {
            for (int i = 0; i < list.Count; i++) if (match(list[i])) return i;
            return -1;
        }
        if (requestedId is int r && Find(a => a.Id == r) is var ri and >= 0) return ri;
        if (previousId is int p && Find(a => a.Id == p) is var pi and >= 0) return pi;
        if (!string.IsNullOrWhiteSpace(simIcao))
            return Find(a => string.Equals(a.Icao.Trim(), simIcao.Trim(), StringComparison.OrdinalIgnoreCase));
        return -1;
    }
}
