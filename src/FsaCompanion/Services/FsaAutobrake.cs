namespace FsaCompanion.Services;

/// <summary>
/// The autobrake setting to use on a landing, estimated from SimBrief's own landing figures. SimBrief's flight plan
/// gives the landing distance only with maximum manual braking and reverse thrust (the certification standard, which
/// nobody flies); its autobrake figures come from a separate calculator with no way for an app to read them. So the
/// distance for each autobrake setting is worked out here from the setting's typical deceleration, added onto
/// SimBrief's maximum-braking distance so the approach speed, weight and runway still count, and the suggestion is the
/// LOWEST setting whose distance, plus the usual 15 % margin for a landing distance worked out in flight, fits the
/// runway. Pure; an estimate, and said as one.
/// </summary>
public static class FsaAutobrake
{
    public sealed record Setting(string Name, double DecelFtPerSec2);

    /// <summary>The setting suggested, its estimated distance and what that leaves of the runway; Fits false when even
    /// the highest setting only fits without the 15 % margin.</summary>
    public sealed record Suggestion(string Setting, int DistanceFt, int LeftFt, bool Fits);

    public const double Margin = 1.15;

    private const double Ms2 = 3.2808;   // 1 m/s² in ft/s²

    /// <summary>The aircraft's autobrake settings, lowest first, with their target decelerations (typical values from
    /// the manufacturers' descriptions; the deceleration includes reverse thrust); null for a type not known here.</summary>
    public static IReadOnlyList<Setting>? For(string? aircraftIcao)
    {
        string t = (aircraftIcao ?? "").Trim().ToUpperInvariant();
        if (t.StartsWith("A35") || t.StartsWith("A38"))
            return [new("LO", 1.7 * Ms2), new("2", 2.0 * Ms2), new("3", 2.5 * Ms2), new("4", 3.0 * Ms2), new("HI", 3.5 * Ms2)];
        if (t.StartsWith("A31") || t.StartsWith("A32") || t.StartsWith("A19N") || t.StartsWith("A20N") || t.StartsWith("A21N")
            || t.StartsWith("A33") || t.StartsWith("A34") || t.StartsWith("A30"))
            return [new("LO", 1.7 * Ms2), new("MED", 3.0 * Ms2)];
        if (t.StartsWith("B73") || t.StartsWith("B3") && t.EndsWith("M"))
            return [new("1", 4.0), new("2", 5.0), new("3", 7.2), new("MAX", 14.0)];
        if (t.StartsWith("B74") || t.StartsWith("B75") || t.StartsWith("B76") || t.StartsWith("B77") || t.StartsWith("B78"))
            return [new("1", 4.0), new("2", 5.0), new("3", 6.0), new("4", 7.5), new("MAX", 11.0)];
        if (t.StartsWith("MD11"))
            return [new("MIN", 4.0), new("MED", 6.5), new("MAX", 9.0)];
        return null;
    }

    /// <summary>Maximum manual braking's deceleration on a dry runway, reverse thrust included (about 0.36 g).</summary>
    public const double MaxManualDryFtPerSec2 = 3.5 * Ms2;

    /// <summary>
    /// The suggestion for a landing at <paramref name="vrefKts"/> with <paramref name="headwindKts"/> on the runway
    /// (negative is a tailwind) and <paramref name="ldaFt"/> available, from SimBrief's maximum-manual-braking distances
    /// (<paramref name="dryFt"/>, and <paramref name="wetFt"/> when the runway is <paramref name="wet"/>); null without
    /// the figures, for an unknown type, or when not even the highest setting stops on the runway.
    /// </summary>
    /// <remarks>
    /// A setting's distance is SimBrief's maximum-braking distance plus the longer stop its gentler deceleration needs:
    /// v^2/2 x (1/autobrake - 1/maximum). Maximum braking on a dry runway is taken as about 0.36 g; on a wet one its
    /// deceleration comes from SimBrief's own wet-against-dry difference, and caps every setting there (the friction,
    /// not the setting, then decides). No setting is ever shorter than maximum manual braking.
    /// </remarks>
    public static Suggestion? Suggest(string? aircraftIcao, int vrefKts, int headwindKts, int dryFt, int wetFt, int ldaFt, bool wet)
    {
        if (For(aircraftIcao) is not { } settings || vrefKts < 80 || dryFt <= 0 || ldaFt <= 0) return null;
        // touchdown ground speed: the approach speed less the headwind (a tailwind adds), within reason
        double v = Math.Clamp(vrefKts - headwindKts, vrefKts * 0.7, vrefKts * 1.3) * 1.68781;
        double half = v * v / 2;
        double maxDecel = MaxManualDryFtPerSec2;
        int baseFt = dryFt;
        if (wet && wetFt > dryFt)
        {
            maxDecel = 1 / (1 / MaxManualDryFtPerSec2 + (wetFt - dryFt) / half);
            baseFt = wetFt;
        }
        Suggestion? highest = null;
        foreach (var s in settings)
        {
            double decel = Math.Min(s.DecelFtPerSec2, maxDecel);
            int distance = (int)Math.Round((baseFt + half * (1 / decel - 1 / maxDecel)) / 10) * 10;
            var sug = new Suggestion(s.Name, distance, ldaFt - distance, distance * Margin <= ldaFt);
            if (sug.Fits) return sug;
            if (distance <= ldaFt) highest = sug;
        }
        return highest;
    }
}
