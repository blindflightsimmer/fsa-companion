using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>
/// Pure: scheduled times that cannot be right, and what to use instead. FS Airlines' schedule is full of them
/// (measured 2026-12-01 on BVI's 3,628 routes): 7 are not times at all (BVI0090 arrives "5020", BVI0408 "12300020"),
/// 1,475 are under half the flight time the distance needs (FS Airlines' default "0930 to 1020" on 8,000-mile
/// flights) and 348 over twice it (Fort Lauderdale to Miami in 24 hours). Such a route keeps its departure (or the
/// first four digits of a run-together one) and gets an arrival from the distance, the same estimate Where to fly
/// next uses (440 knots plus 25 minutes), rounded to five minutes.
/// </summary>
public static class FsaScheduleTimes
{
    public const double TooShort = 0.5, TooLong = 2.0;
    public const int DefaultDep = 930, DefaultArr = 1020, DefaultSlotSlackMinutes = 15;

    public static bool ValidHhmm(int t) => t >= 0 && t / 100 < 24 && t % 100 < 60;

    /// <summary>Block minutes from HHMM times, wrapping midnight; 0 when either is not a time.</summary>
    public static int Block(int dep, int arr)
    {
        if (!ValidHhmm(dep) || !ValidHhmm(arr)) return 0;
        int m = arr / 100 * 60 + arr % 100 - (dep / 100 * 60 + dep % 100);
        return m <= 0 ? m + 1440 : m;
    }

    /// <summary>The flight time the distance needs, to five minutes; 0 without a distance.</summary>
    public static int EstimateMinutes(double distanceNm) =>
        distanceNm <= 0 ? 0 : (int)(Math.Round(FsaFlyNext.MinutesFor(distanceNm) / 5.0) * 5);

    /// <summary>
    /// The flight time of a scheduled route in a given type: the schedule's when it is sound, from the distance when it
    /// is not; and, for a type slower than an airliner (<see cref="FsaAircraftRange.SlowCruiseKts"/>), always from the
    /// distance at its own speed plus 25 minutes, since the schedule's times are an airliner's. 0 when nothing is known.
    /// </summary>
    public static int FlightMinutes(FsaRoute r, string icao, double? distanceNm)
    {
        if (distanceNm is double nm && nm > 0 && FsaAircraftRange.SlowCruiseKts(icao) is int kt)
            return (int)(Math.Round((nm / kt * 60 + 25) / 5.0) * 5);
        if (r.DurationMinutes > 0 && !IsJunk(r.DepTime, r.ArrTime, distanceNm)) return r.DurationMinutes;
        return distanceNm is double d ? EstimateMinutes(d) : r.DurationMinutes;
    }

    /// <summary>The flight time the distance needs in a given type (its own speed when slower than an airliner).</summary>
    public static int EstimateMinutes(double distanceNm, string icao) =>
        distanceNm > 0 && FsaAircraftRange.SlowCruiseKts(icao) is int kt ? (int)(Math.Round((distanceNm / kt * 60 + 25) / 5.0) * 5) : EstimateMinutes(distanceNm);

    /// <summary>Not a time, or (with a distance) a block time under half or over twice what the distance needs.</summary>
    public static bool IsJunk(int dep, int arr, double? distanceNm)
    {
        if (!ValidHhmm(dep) || !ValidHhmm(arr)) return true;
        if (distanceNm is not double d) return false;
        int est = EstimateMinutes(d);
        if (est <= 0) return false;
        // FS Airlines' default slot (0930 to 1020) is a placeholder, not a schedule: trust it only on a flight that really
        // takes about 50 minutes. The half-to-twice test let EGNX to EDDM (about 100 minutes) through at exactly half.
        if (dep == DefaultDep && arr == DefaultArr) return Math.Abs(est - 50) > DefaultSlotSlackMinutes;
        double ratio = Block(dep, arr) / (double)est;
        return ratio < TooShort || ratio > TooLong;
    }

    /// <summary>
    /// The times to use: the schedule's when they are sound; else its departure (a run-together one gives its first
    /// four digits, "22300930" is 22:30; none at all leaves the schedule as it is) and an arrival from the distance.
    /// Null when nothing better can be said (no distance).
    /// </summary>
    public static (int dep, int arr)? Corrected(int dep, int arr, double? distanceNm)
    {
        if (!IsJunk(dep, arr, distanceNm) || distanceNm is not double d || d <= 0) return null;
        int depUse = ValidHhmm(dep) ? dep : FirstFourDigits(dep);
        if (!ValidHhmm(depUse)) return null;
        int total = (depUse / 100 * 60 + depUse % 100 + EstimateMinutes(d)) % 1440;
        return (depUse, total / 60 * 100 + total % 60);
    }

    private static int FirstFourDigits(int t)
    {
        string s = t.ToString(CultureInfo.InvariantCulture);
        return s.Length > 4 && int.TryParse(s[..4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : -1;
    }
}
