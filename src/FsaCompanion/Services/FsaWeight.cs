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

    /// <summary>The pilot's account is set to pounds: set from the signed-in pilot (<see cref="FsAirlinesService.EnsureLoginAsync"/>).</summary>
    public static bool AccountPounds { get; set; }

    /// <summary>The pilot's choice in Settings: "account" (the unit the FS Airlines account uses), "kg" or "lbs".</summary>
    public static string Preference { get; set; } = "account";

    /// <summary>Weights are shown in pounds: the pilot chose pounds, or chose the account's unit and it is pounds.
    /// Setting it sets the account's unit (kept for the callers and tests that set it directly).</summary>
    public static bool Pounds
    {
        get => Resolve(Preference, AccountPounds);
        set => AccountPounds = value;
    }

    /// <summary>The rule: pounds when the pilot chose pounds, or chose the account's unit and it is pounds.</summary>
    public static bool Resolve(string? preference, bool accountPounds) => preference switch { "lbs" => true, "kg" => false, _ => accountPounds };

    public static bool IsPounds(string? weightUnit)
    {
        string u = (weightUnit ?? "").Trim().ToLowerInvariant();
        return u.StartsWith("lb", StringComparison.Ordinal) || u.StartsWith("pound", StringComparison.Ordinal);
    }

    /// <summary>"10,218 kg", or "22,527 pounds" for a pilot set to pounds. The word, not "lb": a screen reader spells "lb" out.</summary>
    public static string Text(double kg) => Text(kg, Pounds);

    /// <summary>
    /// A weight as a website page writes it, in kilograms: "62,732 kg", or "138,300 lbs" / "138,300 lb" / "138,300
    /// pounds" for a pilot whose account is set to pounds (the pages follow the account's unit, like the client). The
    /// first number with a weight unit after it; null when there is none, so a figure in an unknown unit is never
    /// taken for kilograms.
    /// </summary>
    public static double? ParseKg(string? text)
    {
        var m = System.Text.RegularExpressions.Regex.Match(text ?? "", @"(\d[\d.,]*)\s*(kgs?|lbs?|pounds?)\b",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        if (!m.Success) return null;
        string digits = System.Text.RegularExpressions.Regex.Replace(m.Groups[1].Value, @"[^\d]", "");
        if (!double.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out double v)) return null;
        return m.Groups[2].Value.StartsWith("k", StringComparison.OrdinalIgnoreCase) ? v : v / PoundsPerKg;
    }

    public static string Text(double kg, bool pounds) => pounds
        ? (kg * PoundsPerKg).ToString("N0", CultureInfo.InvariantCulture) + " pounds"
        : kg.ToString("N0", CultureInfo.InvariantCulture) + " kg";
}

/// <summary>Figures from FS Airlines' aircraft type page.</summary>
public static class FsaTypeSpecs
{
    /// <summary>
    /// A type page weight in kg, by the unit the page prints ("141,096 lbs" is 64,000 kg, not 141,096). With no unit
    /// at all it is taken as kilograms only for a pilot set to kilograms; a figure in any other unit (a cargo space in
    /// cubic metres) or a bare figure for a pilot set to pounds is null: unknown, never read as kilograms.
    /// </summary>
    public static double? Kg(string? text, bool pilotPounds)
    {
        if (FsaWeight.ParseKg(text) is double kg) return kg;
        string t = (text ?? "").Trim();
        if (!System.Text.RegularExpressions.Regex.IsMatch(t, @"^\d[\d.,]*$")) return null;
        return pilotPounds ? null : FsaPackageParser.Kg(t);
    }
}
