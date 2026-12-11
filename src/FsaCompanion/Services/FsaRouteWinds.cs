using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>A point sampled along a route: where it is, how far from the start (nautical miles) and the true track
/// from it towards the next point (the track changes along a great circle).</summary>
public sealed record FsaRouteSample(double Lat, double Lon, double FromStartNm, double TrackTrue);

/// <summary>One stretch of the route with a wind on it: the point the wind is for, the miles it stands for, the true
/// track there, and the wind (true, blowing from; knots).</summary>
public sealed record FsaWindLeg(double Lat, double Lon, double LegNm, double TrackTrue, double WindFromDeg, double WindKts);

/// <summary>A cruise waypoint of the SimBrief plan still ahead, with the wind and track the plan used there, the miles
/// flown to reach it from the point before, and the plan's fuel flow (kg an hour) and Mach number (0 when not given).</summary>
public sealed record FsaPlannedWind(string Ident, double Lat, double Lon, int AltitudeFt, int ElapsedMinutes, double LegNm,
    double TrackTrue, double WindFromDeg, double WindKts, double FuelFlowKgH, double Mach);

/// <summary>What the winds do to the cruise. <see cref="AverageHeadwindKts"/> is positive for a headwind and negative
/// for a tailwind (the opposite sign to <see cref="FsaWindCheck.Tailwind"/>). Minutes are for
/// <see cref="DistanceNm"/> at <see cref="TasKts"/>, with the wind and in still air. The strongest wind met and where.</summary>
public sealed record FsaWindEstimate(double AverageHeadwindKts, double CruiseMinutes, double StillAirMinutes, double DistanceNm,
    double TasKts, double StrongestKts, double StrongestLat, double StrongestLon)
{
    /// <summary>Minutes the wind adds (positive) or saves (negative) against still air.</summary>
    public double DifferenceMinutes => CruiseMinutes - StillAirMinutes;
}

/// <summary>The forecast winds against the SimBrief plan's winds over the cruise still ahead.
/// <see cref="AverageDifferenceKts"/> is positive when the forecast is more against the aircraft than the plan;
/// <see cref="Minutes"/> is positive when that makes the flight late; <see cref="ExtraFuelKg"/> is the fuel those
/// minutes burn at the plan's cruise fuel flow (negative when saved, 0 when the plan gives no fuel flow).
/// <see cref="Matters"/> is true when the difference is worth a warning.</summary>
public sealed record FsaWindsAgainstPlan(string Line, bool Matters, double AverageDifferenceKts, double Minutes, double ExtraFuelKg,
    double DistanceNm, double ForecastHeadwindKts, double PlannedHeadwindKts);

/// <summary>
/// Pure: the winds along a route, for the briefing room. Samples a great circle or the SimBrief navlog, turns winds
/// into a headwind or tailwind along the track, and adds the flight time leg by leg (never from the average wind: a
/// headwind costs more time than an equal tailwind saves). Headwinds are POSITIVE here, the opposite sign to
/// <see cref="FsaWindCheck.Tailwind"/>; the words say "headwind" and "tailwind" as that check does. No turbulence
/// is worked out from these winds.
/// </summary>
public static class FsaRouteWinds
{
    /// <summary>An average wind under this is "light winds" in the briefing (knots).</summary>
    public const int LightKts = 10;
    /// <summary>A wind over this at any point is named as the strongest wind, a jet stream core (knots).</summary>
    public const int JetCoreKts = 120;
    /// <summary>Forecast against plan is said only from this average difference (knots) and this many minutes.</summary>
    public const int SignificantKts = 10, SignificantMinutes = 3;
    /// <summary>The ends of a great circle left unsampled, climb and descent (nautical miles).</summary>
    public const double EndSkipNm = 100;
    /// <summary>The most points one wind request may carry.</summary>
    public const int MaxNavlogPoints = 20;

    private const double Rad = Math.PI / 180;

    // ---------------- the atmosphere ----------------

    /// <summary>The standard atmosphere's pressure at a flight level, hectopascals.</summary>
    public static double PressureHpa(double flightLevelFeet) => flightLevelFeet < 36089
        ? 1013.25 * Math.Pow(1 - 6.87559e-6 * flightLevelFeet, 5.25588)
        : 226.32 * Math.Exp(-(flightLevelFeet - 36089) / 20806);

    /// <summary>The standard atmosphere's temperature at a flight level, Celsius.</summary>
    public static double IsaTempC(double flightLevelFeet) => Math.Max(-56.5, 15 - 1.9812 * flightLevelFeet / 1000);

    /// <summary>True airspeed in knots from a Mach number and the outside air temperature (Celsius).</summary>
    public static double TasKts(double mach, double oatC) => 661.47 * mach * Math.Sqrt((273.15 + oatC) / 288.15);

    /// <summary>
    /// The wind at a pressure between two levels: linear in the logarithm of pressure, on the wind's east and north
    /// components (never on direction and speed, which goes wrong across north). The target is clamped between the
    /// two levels. Direction comes back 0 to 359.99, true, blowing from.
    /// </summary>
    public static (double DirFromTrue, double Kts) Interpolate(double hpaA, double dirA, double ktsA, double hpaB, double dirB, double ktsB, double targetHpa)
    {
        double f = Fraction(hpaA, hpaB, targetHpa);
        double uA = -ktsA * Math.Sin(dirA * Rad), vA = -ktsA * Math.Cos(dirA * Rad);
        double uB = -ktsB * Math.Sin(dirB * Rad), vB = -ktsB * Math.Cos(dirB * Rad);
        double u = uA + (uB - uA) * f, v = vA + (vB - vA) * f;
        double kts = Math.Sqrt(u * u + v * v);
        double dir = kts < 1e-9 ? 0 : (Math.Atan2(-u, -v) / Rad + 360) % 360;
        return (dir, kts);
    }

    /// <summary>How far a pressure is from level A towards level B, 0 to 1, in the logarithm of pressure.</summary>
    public static double Fraction(double hpaA, double hpaB, double targetHpa)
    {
        if (Math.Abs(hpaA - hpaB) < 1e-9) return 0;
        return Math.Clamp((Math.Log(targetHpa) - Math.Log(hpaA)) / (Math.Log(hpaB) - Math.Log(hpaA)), 0, 1);
    }

    // ---------------- sampling ----------------

    /// <summary>
    /// Points along the great circle between two places, for asking the winds: one every 150 to 250 nautical miles,
    /// leaving out the first and last 100 (climb and descent), at least three when the route is over 300 miles and
    /// never more than <paramref name="maxPoints"/> (then they are further apart). A route under 250 miles gives its
    /// midpoint alone. Each point has its distance from the start and the true track to the next point (the last
    /// one's is to the destination).
    /// </summary>
    public static List<FsaRouteSample> GreatCircle(double lat1, double lon1, double lat2, double lon2, int maxPoints = 16)
    {
        var pts = new List<FsaRouteSample>();
        double total = FsaFuelCheck.Nm(lat1, lon1, lat2, lon2);
        if (total < 1) return pts;
        var at = new List<double>();
        if (total < 250 || maxPoints <= 1) at.Add(total / 2);
        else
        {
            double span = total - 2 * EndSkipNm;
            int n = Math.Max(total > 300 ? 3 : 2, (int)Math.Ceiling(span / 250) + 1);
            n = Math.Min(n, Math.Max(2, maxPoints));
            for (int i = 0; i < n; i++) at.Add(EndSkipNm + span * i / (n - 1));
        }
        var pos = at.Select(d => Along(lat1, lon1, lat2, lon2, d / total)).ToList();
        for (int i = 0; i < pos.Count; i++)
        {
            var (toLat, toLon) = i + 1 < pos.Count ? pos[i + 1] : (lat2, lon2);
            pts.Add(new FsaRouteSample(pos[i].lat, pos[i].lon, at[i], Bearing(pos[i].lat, pos[i].lon, toLat, toLon)));
        }
        return pts;
    }

    /// <summary>The true track from one place towards another at the start, degrees 0 to 359.99.</summary>
    public static double Bearing(double lat1, double lon1, double lat2, double lon2)
    {
        double p1 = lat1 * Rad, p2 = lat2 * Rad, dl = (lon2 - lon1) * Rad;
        double y = Math.Sin(dl) * Math.Cos(p2), x = Math.Cos(p1) * Math.Sin(p2) - Math.Sin(p1) * Math.Cos(p2) * Math.Cos(dl);
        return (Math.Atan2(y, x) / Rad + 360) % 360;
    }

    private static (double lat, double lon) Along(double lat1, double lon1, double lat2, double lon2, double f)
    {
        double p1 = lat1 * Rad, l1 = lon1 * Rad, p2 = lat2 * Rad, l2 = lon2 * Rad;
        double d = FsaFuelCheck.Nm(lat1, lon1, lat2, lon2) / 3440.065;
        if (d < 1e-9) return (lat1, lon1);
        double a = Math.Sin((1 - f) * d) / Math.Sin(d), b = Math.Sin(f * d) / Math.Sin(d);
        double x = a * Math.Cos(p1) * Math.Cos(l1) + b * Math.Cos(p2) * Math.Cos(l2);
        double y = a * Math.Cos(p1) * Math.Sin(l1) + b * Math.Cos(p2) * Math.Sin(l2);
        double z = a * Math.Sin(p1) + b * Math.Sin(p2);
        return (Math.Atan2(z, Math.Sqrt(x * x + y * y)) / Rad, Math.Atan2(y, x) / Rad);
    }

    /// <summary>
    /// The plan's cruise waypoints still ahead of an aircraft <paramref name="toGoNm"/> from the destination (leave it
    /// out before departure for all of them), each with the plan's wind and track there, thinned to at most
    /// <paramref name="maxPoints"/>. A waypoint's miles are those from the waypoint before it in the plan; a thinned-out
    /// waypoint's miles pass to the next one kept, so the total is unchanged. Empty when the plan has no winds.
    /// </summary>
    public static List<FsaPlannedWind> FromNavlog(IReadOnlyList<FsaNavFix> navlog, double destLat, double destLon,
        double toGoNm = double.MaxValue, int maxPoints = MaxNavlogPoints)
    {
        var all = new List<FsaPlannedWind>();
        if (!navlog.Any(f => f.WindKts > 0 || f.WindDir > 0)) return all;
        for (int i = 0; i < navlog.Count; i++)
        {
            var f = navlog[i];
            if (!string.Equals(f.Stage, "CRZ", StringComparison.OrdinalIgnoreCase)) continue;
            if (FsaFuelCheck.Nm(f.Lat, f.Lon, destLat, destLon) >= toGoNm) continue;
            double leg = i > 0 ? FsaFuelCheck.Nm(navlog[i - 1].Lat, navlog[i - 1].Lon, f.Lat, f.Lon) : 0;
            all.Add(new FsaPlannedWind(f.Ident, f.Lat, f.Lon, f.AltitudeFt, f.ElapsedMinutes, leg, f.TrackTrue, f.WindDir, f.WindKts, f.FuelFlowKgH, f.Mach));
        }
        maxPoints = Math.Max(1, maxPoints);
        if (all.Count <= maxPoints) return all;
        var kept = new List<FsaPlannedWind>();
        int last = -1;
        for (int k = 0; k < maxPoints; k++)
        {
            int idx = maxPoints == 1 ? all.Count - 1 : (int)Math.Round((double)k * (all.Count - 1) / (maxPoints - 1));
            double leg = 0;
            for (int j = last + 1; j <= idx; j++) leg += all[j].LegNm;
            kept.Add(all[idx] with { LegNm = leg });
            last = idx;
        }
        return kept;
    }

    /// <summary>Where and when to ask the winds for great-circle samples: each point's time is the take-off time plus
    /// the minutes before the cruise (climb) plus its distance at the true airspeed.</summary>
    public static List<WindPoint> TimedPoints(IReadOnlyList<FsaRouteSample> samples, DateTime takeOffUtc, double tasKts, double minutesBeforeCruise = 0) =>
        samples.Select(s => new WindPoint(s.Lat, s.Lon, takeOffUtc.AddMinutes(minutesBeforeCruise + (tasKts > 0 ? s.FromStartNm / tasKts * 60 : 0)))).ToList();

    /// <summary>Where and when to ask the winds for the plan's waypoints: each at its planned minutes after take-off.</summary>
    public static List<WindPoint> TimedPoints(IReadOnlyList<FsaPlannedWind> planned, DateTime takeOffUtc) =>
        planned.Select(p => new WindPoint(p.Lat, p.Lon, takeOffUtc.AddMinutes(p.ElapsedMinutes))).ToList();

    /// <summary>
    /// Great-circle samples joined with the forecast winds for them (matched by position; a sample with no wind is
    /// left out). Each stands for the miles half way back to the sample before and half way on to the next, the first
    /// from the start and the last to the end of <paramref name="totalNm"/>.
    /// </summary>
    public static List<FsaWindLeg> WithWinds(IReadOnlyList<FsaRouteSample> samples, IReadOnlyList<WindAloft> winds, double totalNm)
    {
        var legs = new List<FsaWindLeg>();
        for (int i = 0; i < samples.Count; i++)
        {
            var s = samples[i];
            if (Match(winds, s.Lat, s.Lon) is not { } w) continue;
            double from = i == 0 ? 0 : (samples[i - 1].FromStartNm + s.FromStartNm) / 2;
            double to = i == samples.Count - 1 ? Math.Max(totalNm, s.FromStartNm) : (s.FromStartNm + samples[i + 1].FromStartNm) / 2;
            legs.Add(new FsaWindLeg(s.Lat, s.Lon, to - from, s.TrackTrue, w.DirFromTrue, w.Kts));
        }
        return legs;
    }

    /// <summary>The plan's own winds as legs, for <see cref="Estimate"/>.</summary>
    public static List<FsaWindLeg> PlannedLegs(IReadOnlyList<FsaPlannedWind> planned) =>
        planned.Select(p => new FsaWindLeg(p.Lat, p.Lon, p.LegNm, p.TrackTrue, p.WindFromDeg, p.WindKts)).ToList();

    private static WindAloft? Match(IReadOnlyList<WindAloft> winds, double lat, double lon) =>
        winds.FirstOrDefault(w => Math.Abs(w.Lat - lat) < 0.01 && Math.Abs(w.Lon - lon) < 0.01);

    // ---------------- the sums ----------------

    /// <summary>The wind's component along a track: POSITIVE a headwind, negative a tailwind (knots). The opposite
    /// sign to <see cref="FsaWindCheck.Tailwind"/>.</summary>
    public static double Headwind(double windFromDeg, double windKts, double trackTrueDeg) =>
        windKts * Math.Cos((windFromDeg - trackTrueDeg) * Rad);

    /// <summary>
    /// What the winds do to <paramref name="distanceNm"/> flown at <paramref name="tasKts"/>: each leg's share of the
    /// distance (by its miles; equal shares when none have miles) is flown at the true airspeed less its own headwind
    /// (never under 50 knots over the ground), and the times are added. Null when there are no legs or no speed.
    /// </summary>
    public static FsaWindEstimate? Estimate(IReadOnlyList<FsaWindLeg> legs, double tasKts, double distanceNm)
    {
        if (legs.Count == 0 || tasKts <= 0 || distanceNm <= 0) return null;
        double weightSum = legs.Sum(l => Math.Max(0, l.LegNm));
        bool equal = weightSum <= 0;
        double hours = 0, average = 0;
        var strongest = legs[0];
        foreach (var l in legs)
        {
            double share = equal ? 1.0 / legs.Count : Math.Max(0, l.LegNm) / weightSum;
            double head = Headwind(l.WindFromDeg, l.WindKts, l.TrackTrue);
            hours += distanceNm * share / Math.Max(50, tasKts - head);
            average += head * share;
            if (l.WindKts > strongest.WindKts) strongest = l;
        }
        return new FsaWindEstimate(average, hours * 60, distanceNm / tasKts * 60, distanceNm, tasKts, strongest.WindKts, strongest.Lat, strongest.Lon);
    }

    // ---------------- the words ----------------

    /// <summary>
    /// The briefing's lines for an estimate. <paramref name="cruiseFt"/> names the level when given;
    /// <paramref name="otherMinutes"/> (climb and descent allowance) is added to the time in the air that is said.
    /// </summary>
    public static List<string> BriefingLines(FsaWindEstimate e, int cruiseFt = 0, int otherMinutes = 0)
    {
        var l = new List<string>();
        int average = (int)Math.Round(Math.Abs(e.AverageHeadwindKts));
        string inTheAir = $"about {Duration(e.CruiseMinutes + otherMinutes)} in the air";
        if (average < LightKts)
            l.Add($"Light winds on the way, no real effect on flight time. {Capital(inTheAir)}.");
        else
        {
            string level = cruiseFt > 0 ? $" at {FlightDebrief.Level(cruiseFt)}" : "";
            int diff = (int)Math.Round(e.DifferenceMinutes);
            string effect = diff == 0 ? "Hardly any difference from still air"
                : $"About {Duration(Math.Abs(diff))} {(diff > 0 ? "longer" : "shorter")} than in still air";
            l.Add($"Winds on the way: an average {average} knot {(e.AverageHeadwindKts > 0 ? "headwind" : "tailwind")}{level}. {effect}: {inTheAir}.");
        }
        if (e.StrongestKts > JetCoreKts)
            l.Add($"Strongest wind {Math.Round(e.StrongestKts):0} knots near {Place(e.StrongestLat, e.StrongestLon)}.");
        return l;
    }

    /// <summary>
    /// The forecast winds against the plan's over the cruise still ahead. The forecast winds are matched to the
    /// plan's points by position; only points that have both are compared. The line names a difference only when it
    /// averages <see cref="SignificantKts"/> knots or more AND changes the time by <see cref="SignificantMinutes"/>
    /// minutes or more; otherwise "Winds ahead match the plan." Null when nothing can be compared.
    /// </summary>
    public static FsaWindsAgainstPlan? AgainstPlan(IReadOnlyList<FsaPlannedWind> planned, IReadOnlyList<WindAloft> forecast, double tasKts)
    {
        var plan = new List<FsaWindLeg>();
        var now = new List<FsaWindLeg>();
        var flows = new List<double>();
        foreach (var p in planned)
        {
            if (Match(forecast, p.Lat, p.Lon) is not { } w) continue;
            plan.Add(new FsaWindLeg(p.Lat, p.Lon, p.LegNm, p.TrackTrue, p.WindFromDeg, p.WindKts));
            now.Add(new FsaWindLeg(p.Lat, p.Lon, p.LegNm, p.TrackTrue, w.DirFromTrue, w.Kts));
            if (p.FuelFlowKgH > 0) flows.Add(p.FuelFlowKgH);
        }
        double distance = plan.Sum(p => Math.Max(0, p.LegNm));
        if (Estimate(plan, tasKts, distance) is not { } ep || Estimate(now, tasKts, distance) is not { } en) return null;
        double diffKts = en.AverageHeadwindKts - ep.AverageHeadwindKts;
        double minutes = en.CruiseMinutes - ep.CruiseMinutes;
        double fuel = flows.Count > 0 ? minutes / 60 * flows.Average() : 0;
        bool matters = Math.Abs(diffKts) >= SignificantKts && Math.Abs(minutes) >= SignificantMinutes;
        string line = "Winds ahead match the plan.";
        if (matters)
        {
            int f = (int)Math.Round(en.AverageHeadwindKts), p = (int)Math.Round(ep.AverageHeadwindKts), d = Math.Abs(f - p);
            string wind;
            if (Math.Abs(f) < 3) wind = $"no headwind or tailwind to speak of, where the plan had a {Kind(p)}";
            else if (Math.Abs(p) >= 3 && (f > 0) != (p > 0)) wind = $"{Kind(f)}, where the plan had a {Kind(p)}";
            else wind = $"{Kind(f)}, {d} {((f > 0) == (f > p) ? "more" : "less")} than planned";
            int m = (int)Math.Round(Math.Abs(minutes));
            line = string.Create(CultureInfo.InvariantCulture, $"Next {Math.Round(distance / 10) * 10:N0} miles: {wind}. About {Minutes(m)} {(minutes > 0 ? "late" : "early")} overall.");
        }
        return new FsaWindsAgainstPlan(line, matters, diffKts, minutes, fuel, distance, en.AverageHeadwindKts, ep.AverageHeadwindKts);
    }

    private static string Kind(int headwind) => $"{Math.Abs(headwind)} knot {(headwind > 0 ? "headwind" : "tailwind")}";

    private static string Minutes(int m) => m == 1 ? "1 minute" : $"{m} minutes";

    private static string Capital(string s) => char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>"3 hours 5 minutes", "1 hour", "45 minutes".</summary>
    public static string Duration(double minutes)
    {
        int m = Math.Max(0, (int)Math.Round(minutes));
        if (m < 60) return Minutes(m);
        int h = m / 60;
        m %= 60;
        string hours = h == 1 ? "1 hour" : $"{h} hours";
        return m == 0 ? hours : $"{hours} {Minutes(m)}";
    }

    /// <summary>"52 north 30 west", to the whole degree.</summary>
    public static string Place(double lat, double lon)
    {
        int la = (int)Math.Round(Math.Abs(lat)), lo = (int)Math.Round(Math.Abs(lon));
        return string.Create(CultureInfo.InvariantCulture, $"{la} {(lat >= 0 ? "north" : "south")} {lo} {(lon >= 0 ? "east" : "west")}");
    }
}
