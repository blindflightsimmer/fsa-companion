using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>The wind on the landing runway as the wheels touched: where it blew from (true) and how hard, split into
/// the part across the runway (and which side it came from) and the part along it (positive a headwind), with the
/// strongest wind of the last half minute when that was well above it.</summary>
public sealed record TouchdownWind(double FromDeg, double Kts, double CrosswindKts, bool FromRight, double HeadwindKts, double? PeakKts);

/// <summary>What the landing-conditions record keeps of one landing (<see cref="FsaLandingRecord"/>): null where the
/// recording could not say.</summary>
public sealed record LandingFacts(DateTime TouchdownUtc, double? CrosswindKts, bool? Night, int GoArounds);

/// <summary>
/// Pure: the conditions a landing was made in, from FSA Companion's own recording. The wind is the simulator's at the
/// aircraft (the mean of the last 5 airborne seconds), against the true heading of the runway landed on. Night is the
/// aviation one: the sun more than 6 degrees below the horizon (the end of civil twilight), by the simulator's own date
/// and time. A go-around is a descent to within 1,500 feet of the landing elevation, inside 15 miles of the touchdown,
/// followed by a climb of 800 feet or more from the lowest point, without touching the ground.
/// </summary>
public static class LandingConditions
{
    /// <summary>Under this the wind, or one of its parts, is not worth a number.</summary>
    public const double CalmKts = 3;
    /// <summary>A crosswind landing worth praise has at least this much across.</summary>
    public const double PraiseCrosswindKts = 10;
    /// <summary>Praise needs a touchdown no harder than this (the debrief's "good") and no further off the centreline than this.</summary>
    public const int PraiseMaxFpm = 300;
    public const double PraiseMaxOffFt = 25;
    /// <summary>The last half minute's strongest wind is told when it beat the wind at touchdown by this much.</summary>
    public const double PeakMarginKts = 5;
    public const double NightSunDeg = -6;
    public const double GoAroundBelowFt = 1500, GoAroundClimbFt = 800, GoAroundWithinNm = 15, DescentBeginsFt = 300;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The wind at touchdown <paramref name="t"/> on a runway of this true heading; null when the recording
    /// carries no wind there (an older recording).</summary>
    public static TouchdownWind? Wind(IReadOnlyList<FlightSample> s, int t, double runwayHeadingDeg)
    {
        if (t <= 0 || t >= s.Count) return null;
        // the mean of the last airborne seconds, as a vector (350 and 010 average to 360, not 180)
        double x = 0, y = 0;
        int n = 0;
        for (int i = t - 1; i >= Math.Max(0, t - 5); i--)
        {
            if (s[i].WindDirDeg is not double d || s[i].WindKts is not double k) continue;
            x += k * Math.Sin(d * Math.PI / 180);
            y += k * Math.Cos(d * Math.PI / 180);
            n++;
        }
        if (n == 0) return null;
        x /= n; y /= n;
        double kts = Math.Sqrt(x * x + y * y);
        double from = (Math.Atan2(x, y) * 180 / Math.PI + 360) % 360;
        // the angle from the runway's heading round to where the wind comes from: clockwise (positive) is from the right
        double rel = ((from - runwayHeadingDeg) % 360 + 540) % 360 - 180;
        double cross = kts * Math.Sin(rel * Math.PI / 180), head = kts * Math.Cos(rel * Math.PI / 180);
        // the strongest of the last half minute, near the ground only (the wind higher up is another wind)
        double tdAlt = s[t].AltFt;
        double peak = Enumerable.Range(Math.Max(0, t - 30), t - Math.Max(0, t - 30))
            .Where(i => s[i].WindKts != null && s[i].AltFt - tdAlt <= 200).Select(i => s[i].WindKts!.Value).DefaultIfEmpty(0).Max();
        return new TouchdownWind(from, kts, Math.Abs(cross), cross > 0, head, peak >= kts + PeakMarginKts ? peak : null);
    }

    /// <summary>"Wind at touchdown: 240 at 18 knots, a crosswind of 14 knots from the left and a headwind of 11 knots."</summary>
    public static string WindLine(TouchdownWind w)
    {
        if (w.Kts < CalmKts) return "Wind at touchdown: calm.";
        var parts = new List<string>();
        if (w.CrosswindKts >= CalmKts) parts.Add($"a crosswind of {Whole(w.CrosswindKts)} knots from the {(w.FromRight ? "right" : "left")}");
        if (Math.Abs(w.HeadwindKts) >= CalmKts) parts.Add($"a {(w.HeadwindKts > 0 ? "headwind" : "tailwind")} of {Whole(Math.Abs(w.HeadwindKts))} knots");
        int dir = (int)Math.Round(w.FromDeg) % 360;
        string line = $"Wind at touchdown: {(dir == 0 ? 360 : dir).ToString("000", Inv)} at {Whole(w.Kts)} knots"
                      + (parts.Count > 0 ? ", " + string.Join(" and ", parts) : "") + ".";
        if (w.PeakKts is double p) line += $" It reached {Whole(p)} knots in the last half minute.";
        return line;
    }

    /// <summary>
    /// Praise for a crosswind landing, or null when it was not earned: at least <see cref="PraiseCrosswindKts"/> across,
    /// a touchdown rate that was recorded (0 is "not recorded", never a landing rate) and no more than
    /// <see cref="PraiseMaxFpm"/>, within <see cref="PraiseMaxOffFt"/> feet of the centreline, on the runway and not
    /// long (the debrief's own 3,000 feet), and no bounce.
    /// </summary>
    public static string? Praise(TouchdownWind? w, int? fpm, double? offCentreFt, double? alongFt, bool bounced)
    {
        if (w == null || w.CrosswindKts < PraiseCrosswindKts) return null;
        if (fpm is not int rate || rate <= 0 || rate > PraiseMaxFpm) return null;
        if (offCentreFt is not double off || off > PraiseMaxOffFt) return null;
        if (alongFt is not double along || along < 0 || along > 3000 || bounced) return null;
        string where = off <= 10 ? "on the centreline" : $"{off.ToString("0", Inv)} feet from the centreline";
        return $"A great crosswind landing: {Whole(w.CrosswindKts)} knots across, touched down at {rate.ToString("N0", Inv)} feet per minute {where}.";
    }

    /// <summary>
    /// Go-arounds before the landing at <paramref name="t"/>. The lowest point of a descent counts only below
    /// <see cref="GoAroundBelowFt"/> above the touchdown's altitude and within <see cref="GoAroundWithinNm"/> miles of
    /// it; a climb of <see cref="GoAroundClimbFt"/> from there is one go-around. After a go-around, a take-off, a
    /// touch-and-go or the start of the recording, nothing counts until the aircraft has come down
    /// <see cref="DescentBeginsFt"/> feet from its highest point since: so a take-off's own climb, a climb still going
    /// on, and height wandering in level flight are never a go-around.
    /// </summary>
    public static int GoArounds(IReadOnlyList<FlightSample> s, int t)
    {
        if (t <= 0 || t >= s.Count) return 0;
        double tdAlt = s[t].AltFt;
        int count = 0;
        bool descending = false;
        double peak = double.MinValue, low = double.MaxValue;
        for (int i = 0; i < t; i++)
        {
            double h = s[i].AltFt - tdAlt;
            if (s[i].OnGround) { descending = false; peak = double.MinValue; low = double.MaxValue; continue; }
            if (!descending)
            {
                peak = Math.Max(peak, h);
                if (h > peak - DescentBeginsFt) continue;
                descending = true;
                low = double.MaxValue;
            }
            if (h <= GoAroundBelowFt && h < low
                && FlightDebrief.Metres(s[i].Lat, s[i].Lon, s[t].Lat, s[t].Lon) <= GoAroundWithinNm * 1852) low = h;
            if (low < double.MaxValue && h >= low + GoAroundClimbFt)
            {
                count++;
                descending = false;
                peak = h;
            }
        }
        return count;
    }

    /// <summary>"One go-around before this landing."; null for none.</summary>
    public static string? GoAroundLine(int count) => count switch
    {
        <= 0 => null,
        1 => "One go-around before this landing.",
        2 => "Two go-arounds before this landing.",
        3 => "Three go-arounds before this landing.",
        _ => $"{count.ToString(Inv)} go-arounds before this landing.",
    };

    /// <summary>Dark at this sample: null when the recording does not know where the sun was.</summary>
    public static bool? IsNight(FlightSample x) => x.SunDeg is double sun ? sun < NightSunDeg : null;

    /// <summary>
    /// The sun's height above the horizon in degrees (negative below it), to about half a degree: the usual short
    /// formulas for its declination and the equation of time from the day of the year, and the hour angle from the
    /// time in UTC and the longitude.
    /// </summary>
    public static double SunElevationDeg(int dayOfYear, double utcSecondsOfDay, double latDeg, double lonDeg)
    {
        double b = 2 * Math.PI * (dayOfYear - 81) / 364.0;
        double eotMinutes = 9.87 * Math.Sin(2 * b) - 7.53 * Math.Cos(b) - 1.5 * Math.Sin(b);
        double decl = -23.44 * Math.Cos(2 * Math.PI / 365.0 * (dayOfYear + 10)) * Math.PI / 180;
        double solarHours = utcSecondsOfDay / 3600.0 + lonDeg / 15.0 + eotMinutes / 60.0;
        double hourAngle = (solarHours - 12) * 15 * Math.PI / 180;
        double lat = latDeg * Math.PI / 180;
        double sinEl = Math.Sin(lat) * Math.Sin(decl) + Math.Cos(lat) * Math.Cos(decl) * Math.Cos(hourAngle);
        return Math.Asin(Math.Clamp(sinEl, -1, 1)) * 180 / Math.PI;
    }

    private static string Whole(double v) => Math.Round(v, MidpointRounding.AwayFromZero).ToString("0", Inv);
}
