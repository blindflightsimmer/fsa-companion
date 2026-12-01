using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>
/// Runway lengths and distances as the pilot chose in Settings: feet, metres, or both ("10,200 feet (3,109
/// metres)"). Both is the default; one unit roughly halves the takeoff and landing data's longest lines.
/// </summary>
public static class FsaDistance
{
    /// <summary>"both", "feet" or "metres" (Settings, General tab).</summary>
    public static string Preference { get; set; } = "both";

    public static string Text(int feet, string? preference = null)
    {
        if (feet <= 0) return "unknown";
        string ft = feet.ToString("N0", CultureInfo.InvariantCulture) + " feet";
        string m = Math.Round(feet * 0.3048).ToString("N0", CultureInfo.InvariantCulture) + " metres";
        return (preference ?? Preference) switch { "feet" => ft, "metres" => m, _ => $"{ft} ({m})" };
    }
}
