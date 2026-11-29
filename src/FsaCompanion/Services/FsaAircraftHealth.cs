using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>
/// Pure: aircraft condition. FS Airlines wears an aircraft a little each flight; below 95 percent the pilot is told,
/// in the aircraft lists and when booking one, so a tired aircraft is not picked without knowing (his rule, 2026-11-29).
/// </summary>
public static class FsaAircraftHealth
{
    public const double WarnBelowPercent = 95;

    public static bool Low(double condition) => condition > 0 && condition < WarnBelowPercent;

    /// <summary>", below 95 percent" for a list line, or "".</summary>
    public static string ListNote(double condition) => Low(condition) ? ", below 95 percent" : "";

    /// <summary>The sentence after booking a tired aircraft, or null.</summary>
    public static string? BookedNote(string registration, double condition) =>
        Low(condition) ? $"{registration} is at {condition.ToString("0", CultureInfo.InvariantCulture)} percent condition, below 95 percent." : null;

    /// <summary>The charter page's condition text ("93 %", "93.4%") as a number; 0 when it is not one.</summary>
    public static double Parse(string text) =>
        double.TryParse(new string(text.Where(c => char.IsDigit(c) || c == '.').ToArray()), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;
}
