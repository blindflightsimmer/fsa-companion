using System.Text.Json;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>
/// FS Airlines' maximum landing weight, and the words for a landing over it. FS Airlines judges an overweight
/// landing against its OWN maximum for the aircraft type (from its server's aircraft data; the client keeps it as
/// d_MLW), which nobody can change from the client or the website and which need not be the SimBrief airframe's.
/// The client shows it on its Flying page as "Landing weight: 87400 kg (-6403 kg)". The bracket is not a margin
/// FSA Companion can explain (measured 2026-11-27: it moved only with the fuel, fuel plus it always about 3,100 kg,
/// whatever the aircraft weighed), so only the maximum is used. Pure, apart from <see cref="FsaLandingWeights"/>.
/// </summary>
public static class FsaLandingWeight
{
    /// <summary>FS Airlines' maximum landing weight on a Flying page line ("Landing weight: 87400 kg (-6403 kg)"),
    /// in kilograms; null when the line is not that or the figure is not believable.</summary>
    public static double? MaxFromPage(string? line)
    {
        if (line == null || !line.StartsWith("Landing weight", StringComparison.OrdinalIgnoreCase)) return null;
        int colon = line.IndexOf(':');
        if (colon < 0) return null;
        string first = line[(colon + 1)..];
        int bracket = first.IndexOf('(');
        if (bracket >= 0) first = first[..bracket];
        return FsaWeight.ParseKg(first) is double kg && kg is >= 2_000 and <= 700_000 ? kg : null;
    }

    /// <summary>
    /// The sentence for FS Airlines logging a landing over its maximum: by how much against the simulator's weight at
    /// touchdown, or that FS Airlines counted a heavier weight than the simulator did.
    /// </summary>
    public static string Notice(double? maxKg, double? touchdownKg)
    {
        const string head = "FS Airlines logged a landing over the maximum landing weight";
        const string cost = "The airline's policy says that costs the airline if it is by more than a couple of hundred pounds.";
        if (maxKg is not double max)
            return touchdownKg is double t0 ? $"{head}. Your aircraft weighed {FsaWeight.Text(t0)} at touchdown. {cost}" : $"{head}. {cost}";
        string itsMax = $"FS Airlines' maximum for this aircraft is {FsaWeight.Text(max)}";
        if (touchdownKg is not double t) return $"{head}. {itsMax}. {cost}";
        double over = t - max;
        if (over > 0)
            return $"{head}, by {FsaWeight.Text(over)}: your aircraft weighed {FsaWeight.Text(t)} at touchdown, and {itsMax}. {cost}";
        return $"{head}, though your simulator had the aircraft at {FsaWeight.Text(t)} at touchdown, {FsaWeight.Text(-over)} under {itsMax.Replace("FS Airlines' maximum for this aircraft is ", "FS Airlines' maximum of ")}. " +
               "FS Airlines counted a heavier weight than your simulator did. " + cost;
    }

    /// <summary>
    /// The In flight list's landing weight line, so the maximum can be checked at any time and not only when
    /// something is wrong: the maximum (FS Airlines' own for the type when its client has shown it, else the SimBrief
    /// airframe's, said as such), the aircraft's weight now against it, and the SimBrief plan's landing weight.
    /// Null when nothing is known.
    /// </summary>
    public static string? InFlightLine(double? nowKg, double? fsaMaxKg, double? planMaxKg, double? planLandingKg)
    {
        double? max = fsaMaxKg ?? (planMaxKg > 0 ? planMaxKg : null);
        var parts = new List<string>();
        if (max is double m)
        {
            parts.Add(fsaMaxKg != null ? $"FS Airlines' maximum {FsaWeight.Text(m)}" : $"maximum {FsaWeight.Text(m)} (the SimBrief airframe's; FS Airlines' own is known once its client has shown it)");
            if (nowKg is double now && now > 0)
                parts.Add(now > m
                    ? $"weight now {FsaWeight.Text(now)}, {FsaWeight.Text(now - m)} over the maximum: burn that before landing"
                    : $"weight now {FsaWeight.Text(now)}, {FsaWeight.Text(m - now)} under the maximum");
        }
        else if (nowKg is double now && now > 0) parts.Add($"weight now {FsaWeight.Text(now)}, maximum not known");
        if (planLandingKg is double pl && pl > 0) parts.Add($"SimBrief plan lands at {FsaWeight.Text(pl)}");
        return parts.Count == 0 ? null : "Landing weight: " + string.Join("; ", parts);
    }

    /// <summary>
    /// The Ready list's warning when the SimBrief plan lands over a maximum landing weight: FS Airlines' own for the
    /// type when it is known (it is the one that counts), else the SimBrief airframe's. Null when within it, when the
    /// plan is for another type, or when nothing is known.
    /// </summary>
    public static string? OverLine(SimBriefPlan? plan, string bookedIcao, double? fsaMaxKg)
    {
        if (plan is not { EstLandingKg: > 0 } || !string.Equals(plan.AircraftIcao.Trim(), bookedIcao.Trim(), StringComparison.OrdinalIgnoreCase)) return null;
        double ldw = plan.EstLandingKg;
        if (fsaMaxKg is double fsa && ldw > fsa)
            return $"Your SimBrief plan lands at {FsaWeight.Text(ldw)}, {FsaWeight.Text(ldw - fsa)} over FS Airlines' maximum landing weight of {FsaWeight.Text(fsa)} for the {bookedIcao.ToUpperInvariant()}" +
                   (plan.MaxLandingKg > fsa ? $" (the SimBrief airframe allows {FsaWeight.Text(plan.MaxLandingKg)}, but FS Airlines judges by its own)" : "") +
                   ". Burn or carry less fuel, or the landing is logged as overweight.";
        if (fsaMaxKg == null && plan.MaxLandingKg > 0 && ldw > plan.MaxLandingKg)
            return $"Your SimBrief plan lands at {FsaWeight.Text(ldw)}, {FsaWeight.Text(ldw - plan.MaxLandingKg)} over the SimBrief airframe's maximum landing weight of {FsaWeight.Text(plan.MaxLandingKg)}.";
        return null;
    }
}

/// <summary>FS Airlines' maximum landing weight per aircraft type, as its client has shown it, kept on this computer
/// so the Ready list can check a plan before the client shows it for this flight.</summary>
public sealed class FsaLandingWeights
{
    public Dictionary<string, double> MaxKgByType { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    private static string FilePath => Path.Combine(AppPaths.DataFolder, "landing_weights.json");

    public static FsaLandingWeights Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new();
            var kept = JsonSerializer.Deserialize<FsaLandingWeights>(File.ReadAllText(FilePath)) ?? new();
            kept.MaxKgByType = new Dictionary<string, double>(kept.MaxKgByType, StringComparer.OrdinalIgnoreCase);
            return kept;
        }
        catch (Exception ex) { Log.Warn("fsairlines", $"landing weights: {ex.Message}"); return new(); }
    }

    public double? For(string icao) => icao.Length > 0 && MaxKgByType.TryGetValue(icao.Trim(), out var kg) ? kg : null;

    /// <summary>Records a type's maximum; true when it was new or different.</summary>
    public bool Set(string icao, double kg)
    {
        icao = icao.Trim().ToUpperInvariant();
        if (icao.Length == 0 || (MaxKgByType.TryGetValue(icao, out var had) && Math.Abs(had - kg) < 1)) return false;
        MaxKgByType[icao] = kg;
        try
        {
            Directory.CreateDirectory(AppPaths.DataFolder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch (Exception ex) { Log.Warn("fsairlines", $"landing weights save: {ex.Message}"); }
        return true;
    }
}
