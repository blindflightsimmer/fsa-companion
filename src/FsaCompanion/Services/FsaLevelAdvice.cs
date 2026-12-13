using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>The forecast wind at one height over a waypoint (feet; true, blowing from; knots).</summary>
public sealed record FsaLevelWind(int AltitudeFt, int Dir, int Kts);

/// <summary>One of the plan's "impacts": what SimBrief says the flight becomes at another level or cost index, against
/// the plan (minutes and kilograms; positive is longer or more).</summary>
public sealed record FsaImpact(string Kind, int InitialFt, int TasKts, string CostIndex, double Minutes, double BurnKg);

/// <summary>One thing the pilot could do to arrive sooner: the words, the minutes saved and the extra fuel (kg, negative
/// when it saves fuel as well). <see cref="ToFt"/> is its level, 0 for one that is not a level.</summary>
public sealed record FsaTimeSaver(string Text, double SavesMinutes, double ExtraKg, int ToFt, bool Stay)
{
    /// <summary>What it is remembered by: the level ("290"), or the first words ("fly faster", "ask for a direct to TERTO").</summary>
    public string Key => ToFt > 0 ? (ToFt / 100).ToString(CultureInfo.InvariantCulture) : Text.Split(',')[0];
}

/// <summary>
/// Pure: what another level, another speed or a direct routing would do to the cruise still ahead, from the SimBrief
/// plan alone (its winds at every height over each waypoint, and its own figures for other levels and speeds).
/// <para>
/// The minutes are worked out leg by leg for the plan's levels and for the other level with the same sums, so what they
/// leave out is left out of both. Measured 2026-12-13 on LEMD-GCLP against SimBrief's own figures for the whole flight:
/// 2,000 feet lower -4.6 minutes (SimBrief -4.2), 4,000 lower -5.1 (-3.9), 2,000 higher +4.1 (+5.0). The fuel is an
/// estimate, fitted to what SimBrief gives for 2,000 feet up and down.
/// </para>
/// A level is only ever offered within the range SimBrief worked out for the aircraft on this flight.
/// </summary>
public sealed class FsaLevelAdvice
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private const double Rad = Math.PI / 180;

    /// <summary>Late enough (minutes) to be told how to arrive sooner.</summary>
    public const int AdviseFromMinutes = 10;
    /// <summary>The least a suggestion must save, and the least a lower or higher level must save over staying.</summary>
    public const double MinSaving = 2, MinBetterThanStaying = 2;
    /// <summary>Less cruise than this left is not worth changing anything for (nautical miles).</summary>
    public const double MinCruiseNm = 150;
    /// <summary>A direct routing is looked for no further ahead than this, and must cut this much.</summary>
    public const double DirectWithinNm = 600, MinDirectNm = 15;
    /// <summary>A fuel difference under this is called about the same: the estimate is no finer than that (kg).</summary>
    public const double SameFuelKg = 50;
    /// <summary>Extra fuel per 1,000 feet lower when the plan does not let it be worked out.</summary>
    private const double DefaultFuelPer1000Ft = 0.024;

    private sealed record Leg(double Lat, double Lon, double Nm, double Track, int PlanFt, double FlowKgH, IReadOnlyList<FsaLevelWind> Winds, int Fix);

    private readonly SimBriefPlan _plan;
    private readonly double _destLat, _destLon;
    private readonly SortedDictionary<int, double> _tas = new();
    private readonly double _fuelPer1000;

    /// <summary>The lowest and highest levels SimBrief worked the flight out at, or the plan's own.</summary>
    public int LowestFt { get; }
    public int HighestFt { get; }

    private FsaLevelAdvice(SimBriefPlan plan, double destLat, double destLon)
    {
        (_plan, _destLat, _destLon) = (plan, destLat, destLon);
        _tas[plan.CruiseAltitudeFt] = plan.CruiseTasKts;
        foreach (var i in plan.Impacts.Where(i => i.Kind.EndsWith("ft", StringComparison.Ordinal) && i.TasKts > 100 && i.InitialFt > 0))
            _tas[i.InitialFt] = i.TasKts;
        LowestFt = _tas.Keys.First();
        HighestFt = Math.Max(_tas.Keys.Last(), plan.Navlog.Where(Cruise).Select(f => f.AltitudeFt).DefaultIfEmpty(0).Max());
        _fuelPer1000 = FitFuel();
    }

    /// <summary>The advice for a plan, or null when it lacks what is needed (winds by height, other levels).</summary>
    public static FsaLevelAdvice? For(SimBriefPlan? plan, double destLat, double destLon)
    {
        if (plan is not { CruiseTasKts: > 100, CruiseAltitudeFt: > 0 }) return null;
        if (!plan.Impacts.Any(i => i.Kind.EndsWith("ft", StringComparison.Ordinal))) return null;
        var cruise = plan.Navlog.Where(Cruise).ToList();
        return cruise.Count < 2 || cruise.Any(f => f.Winds.Count < 2) ? null : new FsaLevelAdvice(plan, destLat, destLon);
    }

    private static bool Cruise(FsaNavFix f) => f.Stage == "CRZ" && f.AltitudeFt > 0;

    // ---------------- the sums ----------------

    /// <summary>The fuel 1,000 feet lower costs: where the plan itself steps up, from its fuel flow before and after
    /// (the aircraft's own performance at this weight), else from SimBrief's figures for 2,000 feet up and down.</summary>
    private double FitFuel()
    {
        var cruise = _plan.Navlog.Where(f => Cruise(f) && f.FuelFlowKgH > 0).ToList();
        if (cruise.Count < 2) return DefaultFuelPer1000Ft;
        for (int i = 1; i < cruise.Count; i++)
        {
            double up = (cruise[i].AltitudeFt - cruise[i - 1].AltitudeFt) / 1000.0, ratio = cruise[i - 1].FuelFlowKgH / cruise[i].FuelFlowKgH - 1;
            if (up is >= 1 and <= 6 && ratio is > 0 and < 0.3) return Math.Clamp(ratio / up, 0, 0.05);
        }
        double flow = cruise.Average(f => f.FuelFlowKgH) / 60, minutes = cruise[^1].ElapsedMinutes - cruise[0].ElapsedMinutes;
        var found = new List<double>();
        foreach (var i in _plan.Impacts.Where(i => i.Kind is "minus_2000ft" or "plus_2000ft"))
        {
            double lower = (_plan.CruiseAltitudeFt - i.InitialFt) / 1000.0;
            if (lower != 0 && minutes > 30) found.Add((i.BurnKg - i.Minutes * flow) / (flow * minutes * lower));
        }
        return found.Count == 0 ? DefaultFuelPer1000Ft : Math.Clamp(found.Average(), 0, 0.05);
    }

    private double Tas(int ft)
    {
        int below = _tas.Keys.LastOrDefault(k => k <= ft), above = _tas.Keys.FirstOrDefault(k => k >= ft);
        if (below == 0) return _tas[above];
        if (above == 0 || above == below) return _tas[below];
        return _tas[below] + (_tas[above] - _tas[below]) * (ft - below) / (above - below);
    }

    /// <summary>The wind along the track at a height, knots: positive helps.</summary>
    private static (double along, double across) Wind(Leg l, int ft)
    {
        var w = l.Winds;
        int i = 0;
        while (i < w.Count - 2 && w[i + 1].AltitudeFt < ft) i++;
        var (dir, kts) = FsaRouteWinds.Interpolate(FsaRouteWinds.PressureHpa(w[i].AltitudeFt), w[i].Dir, w[i].Kts,
            FsaRouteWinds.PressureHpa(w[i + 1].AltitudeFt), w[i + 1].Dir, w[i + 1].Kts, FsaRouteWinds.PressureHpa(ft));
        double a = (dir - l.Track) * Rad;
        return (-kts * Math.Cos(a), kts * Math.Sin(a));
    }

    private double Minutes(Leg l, int ft)
    {
        double tas = Tas(ft);
        var (along, across) = Wind(l, ft);
        return l.Nm / Math.Max(100, Math.Sqrt(Math.Max(0, tas * tas - across * across)) + along) * 60;
    }

    /// <summary>Minutes and fuel of flying the legs at a level instead of the plan's: positive is longer, more.</summary>
    private (double minutes, double kg) Against(IEnumerable<Leg> legs, int ft)
    {
        double dm = 0, dkg = 0;
        foreach (var l in legs)
        {
            double planned = Minutes(l, l.PlanFt), other = Minutes(l, ft);
            dm += other - planned;
            dkg += l.FlowKgH / 60 * (other * (1 + _fuelPer1000 * (l.PlanFt - ft) / 1000.0) - planned);
        }
        return (dm, dkg);
    }

    private static double Headwind(IReadOnlyCollection<Leg> legs, Func<Leg, int> level) =>
        -legs.Sum(l => Wind(l, level(l)).along * l.Nm) / Math.Max(1, legs.Sum(l => l.Nm));

    /// <summary>The cruise still ahead, in pieces of at most 15 miles.</summary>
    private List<Leg> Ahead(double lat, double lon)
    {
        double toGo = FsaFuelCheck.Nm(lat, lon, _destLat, _destLon);
        var legs = new List<Leg>();
        var (fromLat, fromLon) = (lat, lon);
        for (int i = 0; i < _plan.Navlog.Count; i++)
        {
            var f = _plan.Navlog[i];
            if (!Cruise(f) || FsaFuelCheck.Nm(f.Lat, f.Lon, _destLat, _destLon) >= toGo) continue;
            double nm = FsaFuelCheck.Nm(fromLat, fromLon, f.Lat, f.Lon);
            double track = nm < 1 ? f.TrackTrue : FsaRouteWinds.Bearing(fromLat, fromLon, f.Lat, f.Lon);
            int parts = Math.Max(1, (int)Math.Ceiling(nm / 15));
            for (int k = 1; k <= parts; k++)
            {
                double at = (k - 0.5) / parts;
                legs.Add(new Leg(fromLat + (f.Lat - fromLat) * at, Lon(fromLon, f.Lon, at), nm / parts, track, f.AltitudeFt, f.FuelFlowKgH, f.Winds, i));
            }
            (fromLat, fromLon) = (f.Lat, f.Lon);
        }
        return legs;
    }

    private static double Lon(double a, double b, double at)
    {
        double d = ((b - a + 540) % 360 + 360) % 360 - 180;
        return ((a + d * at + 540) % 360 + 360) % 360 - 180;
    }

    private static int Round(double ft) => (int)Math.Round(ft / 1000) * 1000;

    // ---------------- arriving sooner ----------------

    /// <summary>
    /// What would save time from here: staying at this level where the plan climbs or descends, another level, a higher
    /// speed, a direct routing; the biggest saving first. A level that would meet severe weather the plan's levels do
    /// not (<paramref name="badWeather"/>: what it would meet at a level) is left out, and so is anything there is not
    /// the fuel for (<paramref name="spareKg"/>: what may be burned on top of the plan).
    /// </summary>
    public List<FsaTimeSaver> Savers(double lat, double lon, double altitudeFt, double spareKg, Func<int, bool>? badWeather = null)
    {
        var list = new List<FsaTimeSaver>();
        var legs = Ahead(lat, lon);
        double cruiseNm = legs.Sum(l => l.Nm);
        if (cruiseNm < MinCruiseNm) return list;
        int now = Round(altitudeFt);

        FsaTimeSaver? Level(int ft)
        {
            if (ft < LowestFt || ft > HighestFt || ft > 41000 || badWeather?.Invoke(ft) == true) return null;
            var (minutes, kg) = Against(legs, ft);
            if (-minutes < MinSaving || kg > spareKg) return null;
            double there = Headwind(legs, _ => ft), planned = Headwind(legs, l => l.PlanFt);
            string what = ft == now ? $"stay at {FsaStepClimb.Level(ft)}" : $"{(ft > now ? "climb" : "descend")} to {FsaStepClimb.Level(ft)}";
            string why = Math.Abs(there - planned) >= 5
                ? $" Average wind there: {WindWords(there)}. On your plan's levels: {WindWords(planned)}." : "";
            return new FsaTimeSaver($"{what} for the rest of the cruise. It {Cost(-minutes, kg)}.{why}{(ft > now ? " Only if the aircraft is light enough to climb." : "")}", -minutes, kg, ft, ft == now);
        }

        var stay = legs.Any(l => Math.Abs(l.PlanFt - now) >= 1000) ? Level(now) : null;
        if (stay != null) list.Add(stay);
        var other = new[] { now - 4000, now - 2000, now + 2000, now + 4000 }.Select(Level).OfType<FsaTimeSaver>()
            .Where(o => o.SavesMinutes >= (stay?.SavesMinutes ?? 0) + MinBetterThanStaying)
            .OrderByDescending(o => o.SavesMinutes).ThenBy(o => o.ExtraKg).FirstOrDefault();
        if (other != null) list.Add(other);

        // a higher cost index: SimBrief's own figures, shared out over the cruise left
        double all = _plan.Navlog.Where(Cruise).Zip(_plan.Navlog.Where(Cruise).Skip(1), (a, b) => FsaFuelCheck.Nm(a.Lat, a.Lon, b.Lat, b.Lon)).Sum();
        if (_plan.Impacts.FirstOrDefault(i => i.Kind == "higher_ci") is { Minutes: < 0 } fast && all > 0)
        {
            double share = Math.Min(1, cruiseNm / all), saves = -fast.Minutes * share, kg = fast.BurnKg * share;
            if (saves >= MinSaving && kg <= spareKg)
                list.Add(new FsaTimeSaver($"fly faster, at cost index {fast.CostIndex}. It {Cost(saves, kg)}.", saves, kg, 0, false));
        }

        if (Direct(lat, lon, legs) is { } direct) list.Add(direct);
        return list.OrderByDescending(o => o.SavesMinutes).ToList();
    }

    private FsaTimeSaver? Direct(double lat, double lon, List<Leg> legs)
    {
        FsaTimeSaver? best = null;
        foreach (var upTo in legs.GroupBy(l => l.Fix))
        {
            var f = _plan.Navlog[upTo.Key];
            if (f.Procedure || f.Ident is "TOD" or "TOC" or "") continue;
            double straight = FsaFuelCheck.Nm(lat, lon, f.Lat, f.Lon);
            if (straight > DirectWithinNm) break;
            var flown = legs.Where(l => l.Fix <= upTo.Key).ToList();
            double nm = flown.Sum(l => l.Nm), cut = nm - straight, minutes = flown.Sum(l => Minutes(l, l.PlanFt)) * cut / Math.Max(1, nm);
            if (cut < MinDirectNm || minutes < MinSaving || minutes <= (best?.SavesMinutes ?? 0)) continue;
            double kg = -minutes * flown.Average(l => l.FlowKgH) / 60;
            best = new FsaTimeSaver($"ask for a direct to {f.Ident}, if the airspace allows it. It cuts about {Math.Round(cut / 5) * 5:0} nautical miles and {Cost(minutes, kg)}.", minutes, kg, 0, false);
        }
        return best;
    }

    /// <summary>"saves about 4 minutes for about 120 pounds more fuel".</summary>
    private static string Cost(double saves, double kg) =>
        $"saves about {Span(saves)}" + (kg >= SameFuelKg ? $" for about {Fuel(kg)} more fuel" : kg <= -SameFuelKg ? $" and about {Fuel(-kg)} of fuel" : ", for about the same fuel");

    private static string Fuel(double kg)
    {
        double v = FsaWeight.Pounds ? kg * FsaWeight.PoundsPerKg : kg;
        double step = v >= 1000 ? 100 : v >= 200 ? 50 : 10;
        return $"{(Math.Round(v / step) * step).ToString("N0", Inv)} {(FsaWeight.Pounds ? "pounds" : "kg")}";
    }

    private static string Span(double minutes) => $"{Math.Max(1, Math.Round(minutes)):0} minute{(Math.Round(minutes) <= 1 ? "" : "s")}";

    private static string WindWords(double head) =>
        Math.Abs(head) < 3 ? "almost none" : $"{Math.Abs(head):0} knots {(head > 0 ? "headwind" : "tailwind")}";

    /// <summary>
    /// What dispatch recommends to a flight this late, or null when it recommends no change. Up to
    /// <see cref="FsaOnTime.OnTimeMinutes"/> late still counts as on time, so it is the choice that costs the least fuel
    /// among those that get back within it; when none does, the one that saves the most.
    /// </summary>
    public static FsaTimeSaver? Recommended(int lateMinutes, IReadOnlyList<FsaTimeSaver> savers)
    {
        int over = lateMinutes - FsaOnTime.OnTimeMinutes;
        if (over <= 0 || savers.Count == 0) return null;
        return savers.Where(s => s.SavesMinutes >= over).OrderBy(s => s.ExtraKg).FirstOrDefault() ?? savers.MaxBy(s => s.SavesMinutes);
    }

    /// <summary>Dispatch's lines for a flight running late, the recommendation first and the other choices after it;
    /// none when it is not late enough for advice.</summary>
    public List<string> LateLines(int lateMinutes, IReadOnlyList<FsaTimeSaver> savers, bool withAtc)
    {
        var l = new List<string>();
        if (lateMinutes < AdviseFromMinutes) return l;
        int over = lateMinutes - FsaOnTime.OnTimeMinutes;
        var pick = Recommended(lateMinutes, savers);
        if (savers.Count == 0)
        {
            l.Add("Dispatch advises: keep to your plan. Nothing in it would save time from here: its levels and speed are already the quickest, within the fuel and the weather.");
            return l;
        }
        if (pick == null)
            l.Add($"Dispatch advises: no change needed. Up to {FsaOnTime.OnTimeMinutes} minutes late still counts as on time.");
        else
        {
            l.Add($"Dispatch advises: {pick.Text}");
            double left = lateMinutes - pick.SavesMinutes;
            l.Add(pick.SavesMinutes >= over
                ? $"That gets you back within {FsaOnTime.OnTimeMinutes} minutes of your plan, which counts as on time."
                : $"You would still be about {Span(left)} late; up to {FsaOnTime.OnTimeMinutes} counts as on time.");
        }
        var rest = savers.Where(s => !ReferenceEquals(s, pick)).ToList();
        if (rest.Count > 0)
        {
            l.Add(pick == null ? "If you want some margin:" : rest.Count == 1 ? "Another choice:" : "Other choices:");
            l.AddRange(rest.Select(s => char.ToUpperInvariant(s.Text[0]) + s.Text[1..]));
        }
        // said only where more time is wanted than anything here gives
        if (pick != null && pick.SavesMinutes < over && _plan.Impacts.Any(i => i.Kind == "higher_ci" && i.Minutes >= 0)) l.Add("Flying faster is not a choice: SimBrief has no higher speed for this aircraft than your plan's.");
        if (withAtc && (pick != null || rest.Count > 0)) l.Add("Ask ATC before you change level or route.");
        return l;
    }

    // ---------------- keeping clear of turbulence ----------------

    /// <summary>A level this much lower or higher is a small change; further is only for when the ride is bad.</summary>
    public const int EasyChangeFt = 4000;

    /// <summary>
    /// Dispatch's advice for a turbulence or icing warning ahead: a level near enough that keeps clear of it, with what
    /// it costs for that stretch; one a long way off only if the ride gets bad; else the seat belt signs. Empty for
    /// other weather (a thunderstorm is gone round, not under) and when the cruise does not go through it.
    /// </summary>
    public List<string> AvoidLines(FsaSigmet s, double lat, double lon, double altitudeFt, double spareKg, bool withAtc)
    {
        var l = new List<string>();
        bool ice = s.Hazard.Contains("ICE", StringComparison.OrdinalIgnoreCase);
        if (!ice && !s.Hazard.Contains("TURB", StringComparison.OrdinalIgnoreCase)) return l;
        var inside = Ahead(lat, lon).Where(x => s.Area ? FsaSigmets.Inside(s.Coords, x.Lat, x.Lon) : FsaSigmets.NearLine(s.Coords, x.Lat, x.Lon, FsaSigmets.LineBufferNm)).ToList();
        if (inside.Count == 0) return l;
        bool Clear(int ft) => ft < s.BaseFt - FsaSigmets.LevelMarginFt || ft > s.TopFt + FsaSigmets.LevelMarginFt;
        int now = Round(altitudeFt);
        var found = new List<(int ft, double minutes, double kg)>();
        for (int step = -2000; step <= 2000; step += 4000)
            for (int ft = now; ft >= LowestFt && ft <= Math.Min(HighestFt, 41000); ft += step)
            {
                if (!Clear(ft)) continue;
                var (minutes, kg) = Against(inside, ft);
                if (kg <= spareKg && found.All(x => x.ft != ft)) found.Add((ft, minutes, kg));
                break;
            }
        string Costs((int ft, double minutes, double kg) x) =>
            (Math.Abs(x.minutes) < 1 ? "about the same time" : $"about {Span(Math.Abs(x.minutes))} {(x.minutes > 0 ? "longer" : "quicker")}") + ", " +
            (Math.Abs(x.kg) < SameFuelKg ? "about the same fuel" : $"about {Fuel(Math.Abs(x.kg))} {(x.kg > 0 ? "more" : "less")} fuel");
        string there = $"Your cruise is in the area for about {Span(inside.Sum(x => Minutes(x, x.PlanFt)))}.";
        string word = ice ? "icing" : "turbulence";
        if (found.Count == 0)
            l.Add(ice ? "Dispatch advises: anti-ice on before it. No level within reach on this flight keeps clear of it."
                      : "Dispatch advises: seat belt signs on before it, and turbulence speed if it gets rough. No level within reach on this flight keeps clear of it.");
        else
        {
            var best = found.OrderBy(x => Math.Abs(x.ft - now)).ThenBy(x => x.kg).First();
            int change = best.ft - now;
            string level = FsaStepClimb.Level(best.ft);
            if (change == 0) l.Add($"Dispatch advises: stay at {level} until you are past it, which keeps you clear of the {word}: {Costs(best)} compared with your plan.");
            else if (Math.Abs(change) <= EasyChangeFt)
                l.Add($"Dispatch advises: {(change > 0 ? "climb" : "descend")} to {level} before it, which keeps you clear of the {word}: {Costs(best)} for that stretch.");
            else
                l.Add((ice ? "Dispatch advises: anti-ice on before it. " : "Dispatch advises: seat belt signs on before it, and stay level if the ride is fine. ") +
                      $"If it gets bad, {level} is clear of it: {Costs(best)} for that stretch.");
            if (withAtc && change != 0) l.Add("Ask ATC for the level in good time.");
        }
        l.Add(there);
        return l;
    }
}
