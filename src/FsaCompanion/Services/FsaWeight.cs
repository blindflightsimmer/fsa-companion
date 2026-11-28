using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>
/// Weights in the unit the pilot's FS Airlines account uses (<c>weightunit</c> from <c>pilotLogin</c>: "kg" measured
/// 2026-11-28; anything starting "lb" or "pound" is pounds). The FS Airlines client draws its pages in that unit, so
/// FSA Companion's own figures (fuel on board, cargo, packages, the ready check) must match it — a pilot set to pounds
/// heard pounds on the client's page and kilograms on FSA Companion's. Everything is still worked out in kilograms;
/// only the text changes. Until the pilot has signed in, kilograms.
/// </summary>
public static class FsaWeight
{
    public const double PoundsPerKg = 2.2046226218;

    /// <summary>Set from the signed-in pilot's account (<see cref="FsAirlinesService.EnsureLoginAsync"/>).</summary>
    public static bool Pounds { get; set; }

    public static bool IsPounds(string? weightUnit)
    {
        string u = (weightUnit ?? "").Trim().ToLowerInvariant();
        return u.StartsWith("lb", StringComparison.Ordinal) || u.StartsWith("pound", StringComparison.Ordinal);
    }

    /// <summary>"10,218 kg", or "22,527 pounds" for a pilot set to pounds. The word, not "lb": a screen reader spells "lb" out.</summary>
    public static string Text(double kg) => Text(kg, Pounds);

    public static string Text(double kg, bool pounds) => pounds
        ? (kg * PoundsPerKg).ToString("N0", CultureInfo.InvariantCulture) + " pounds"
        : kg.ToString("N0", CultureInfo.InvariantCulture) + " kg";
}
