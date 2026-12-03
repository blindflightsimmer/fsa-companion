using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>
/// Pure: the wind against the plan, for the fuel checks, as a dispatcher would send it. The plan's forecast wind is
/// the one at the navlog waypoint nearest where the aircraft is (by its distance to the destination, as the fuel check
/// finds its plan figure); the wind now is the simulator's at the aircraft. Both are turned into a head or tailwind
/// along the track (the plan's track there, the aircraft's own track now), so the difference is what changes the
/// ground speed. When the difference is 10 knots or more and there is cruise still to fly, it says what holding it to
/// the top of descent would mean: minutes against the plan and fuel at landing against the check's own estimate (the
/// plan's ground speed and fuel flow there). Nothing is compared when the aircraft is more than 4,000 feet from the
/// plan's level there, when the plan has no winds, or when no waypoint is within 150 miles.
/// </summary>
public static class FsaWindCheck
{
    public const double LevelToleranceFt = 4000, NearestFixNm = 150;
    public const int SignificantKts = 10;

    /// <summary>The wind lines for a fuel check; empty when there is nothing to compare.</summary>
    /// <param name="cruiseLeftNm">Cruise still to fly before the top of descent, nautical miles (0 at or after it).</param>
    public static List<string> Lines(IReadOnlyList<FsaNavFix> navlog, double destLat, double destLon, double toGoNm,
        double altitudeFt, double windFromDeg, double windKts, double trackTrueDeg, double cruiseLeftNm)
    {
        var l = new List<string>();
        var withWind = navlog.Where(f => f.WindKts > 0 || f.WindDir > 0).ToList();
        if (withWind.Count == 0 || windKts < 0 || double.IsNaN(windKts)) return l;
        var fix = withWind.MinBy(f => Math.Abs(FsaFuelCheck.Nm(f.Lat, f.Lon, destLat, destLon) - toGoNm))!;
        if (Math.Abs(FsaFuelCheck.Nm(fix.Lat, fix.Lon, destLat, destLon) - toGoNm) > NearestFixNm) return l;
        if (fix.AltitudeFt > 0 && Math.Abs(altitudeFt - fix.AltitudeFt) > LevelToleranceFt)
        {
            l.Add($"Winds not compared: you are at {FlightDebrief.Level(altitudeFt)}, and the plan's forecast here is for {FlightDebrief.Level(fix.AltitudeFt)}.");
            return l;
        }
        int now = (int)Math.Round(Tailwind(windFromDeg, windKts, trackTrueDeg));
        int plan = (int)Math.Round(Tailwind(fix.WindDir, fix.WindKts, fix.TrackTrue));
        l.Add($"Wind now {Dir(windFromDeg)} at {Math.Round(windKts):0} knots, {Component(now)}. The plan's forecast here: {Dir(fix.WindDir)} at {fix.WindKts} knots, {Component(plan)}.");
        int diff = now - plan;
        if (Math.Abs(diff) < SignificantKts)
        {
            l.Add("Winds as forecast.");
            return l;
        }
        l.Add(diff < 0 ? $"That is {-diff} knots more against you than planned." : $"That is {diff} knots more in your favour than planned.");
        if (cruiseLeftNm >= 50 && fix.GroundSpeedKts >= 150)
        {
            double gs = fix.GroundSpeedKts, newGs = Math.Max(100, gs + diff);
            double minutes = cruiseLeftNm / newGs * 60 - cruiseLeftNm / gs * 60;
            int m = (int)Math.Round(minutes);
            if (Math.Abs(m) >= 2)
            {
                string time = $"about {Math.Abs(m)} minutes {(m > 0 ? "later" : "earlier")} than planned";
                double kg = fix.FuelFlowKgH > 0 ? Math.Round(Math.Abs(minutes) / 60 * fix.FuelFlowKgH / 10) * 10 : 0;
                string fuel = kg >= 50 ? $", with about {FsaWeight.Text(kg)} {(m > 0 ? "less" : "more")} fuel at landing than this check expects" : "";
                l.Add($"If it stays like this to the top of descent: {time}{fuel}.");
            }
        }
        return l;
    }

    /// <summary>The wind's component along a track: positive a tailwind, negative a headwind (knots).</summary>
    public static double Tailwind(double windFromDeg, double windKts, double trackTrueDeg) =>
        -windKts * Math.Cos((windFromDeg - trackTrueDeg) * Math.PI / 180);

    private static string Component(int tail) =>
        Math.Abs(tail) < 3 ? "no headwind or tailwind to speak of" : tail > 0 ? $"a tailwind of {tail} knots" : $"a headwind of {-tail} knots";

    private static string Dir(double deg)
    {
        int d = (int)Math.Round(((deg % 360) + 360) % 360);
        return (d == 0 ? 360 : d).ToString("000", CultureInfo.InvariantCulture);
    }
}
