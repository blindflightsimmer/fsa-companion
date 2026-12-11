using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaRouteWindsTests
{
    private const double EgllLat = 51.47, EgllLon = -0.46, KjfkLat = 40.64, KjfkLon = -73.78;

    [Fact]
    public void Pressure_matches_the_standard_levels()
    {
        Assert.InRange(FsaRouteWinds.PressureHpa(18000), 492, 508);
        Assert.InRange(FsaRouteWinds.PressureHpa(24000), 392, 408);
        Assert.InRange(FsaRouteWinds.PressureHpa(30000), 296, 304);
        Assert.InRange(FsaRouteWinds.PressureHpa(34000), 246, 254);
        Assert.InRange(FsaRouteWinds.PressureHpa(39000), 194, 204);
        Assert.InRange(FsaRouteWinds.PressureHpa(45000), 144, 154);
    }

    [Fact]
    public void True_airspeed_comes_from_mach_and_temperature()
    {
        Assert.Equal(661.47 * 0.8, FsaRouteWinds.TasKts(0.8, 15), 3);
        Assert.InRange(FsaRouteWinds.TasKts(0.78, -56.5), 446, 449);
        Assert.Equal(-56.5, FsaRouteWinds.IsaTempC(39000));
    }

    [Fact]
    public void Winds_either_side_of_north_interpolate_through_north_not_south()
    {
        double half = Math.Sqrt(300.0 * 200.0); // half way in the logarithm of pressure
        var (dir, kts) = FsaRouteWinds.Interpolate(300, 350, 100, 200, 10, 100, half);
        Assert.True(Math.Min(dir, 360 - dir) < 0.01, $"direction {dir}");
        Assert.Equal(100 * Math.Cos(10 * Math.PI / 180), kts, 3);
    }

    [Fact]
    public void Interpolation_is_clamped_to_the_two_levels()
    {
        var (dir, kts) = FsaRouteWinds.Interpolate(300, 270, 80, 250, 290, 100, 200);
        Assert.Equal(290, dir, 3);
        Assert.Equal(100, kts, 3);
        var same = FsaRouteWinds.Interpolate(250, 270, 80, 250, 270, 80, 250);
        Assert.Equal(270, same.DirFromTrue, 3);
        Assert.Equal(80, same.Kts, 3);
    }

    [Fact]
    public void A_short_route_gives_its_midpoint_alone()
    {
        var pts = FsaRouteWinds.GreatCircle(51.47, -0.46, 53.35, -2.27); // Heathrow to Manchester
        double total = FsaFuelCheck.Nm(51.47, -0.46, 53.35, -2.27);
        var p = Assert.Single(pts);
        Assert.Equal(total / 2, p.FromStartNm, 3);
        Assert.Equal(total / 2, FsaFuelCheck.Nm(51.47, -0.46, p.Lat, p.Lon), 1);
        Assert.InRange(p.TrackTrue, 320, 340);
    }

    [Fact]
    public void A_medium_route_gives_three_points_and_skips_both_ends()
    {
        var pts = FsaRouteWinds.GreatCircle(EgllLat, EgllLon, 40.47, -3.56); // Heathrow to Madrid
        double total = FsaFuelCheck.Nm(EgllLat, EgllLon, 40.47, -3.56);
        Assert.Equal(3, pts.Count);
        Assert.Equal(100, pts[0].FromStartNm, 3);
        Assert.Equal(total - 100, pts[^1].FromStartNm, 3);
        Assert.InRange(pts[1].FromStartNm - pts[0].FromStartNm, 150, 250);
        Assert.All(pts, p => Assert.InRange(p.TrackTrue, 180, 200));
    }

    [Fact]
    public void A_route_just_over_300_miles_still_gives_three_points()
    {
        var pts = FsaRouteWinds.GreatCircle(50, 0, 50, 8.5);
        Assert.InRange(FsaFuelCheck.Nm(50, 0, 50, 8.5), 300, 340);
        Assert.Equal(3, pts.Count);
    }

    [Fact]
    public void A_transatlantic_route_is_sampled_every_150_to_250_miles_with_a_turning_track()
    {
        var pts = FsaRouteWinds.GreatCircle(EgllLat, EgllLon, KjfkLat, KjfkLon);
        double total = FsaFuelCheck.Nm(EgllLat, EgllLon, KjfkLat, KjfkLon);
        Assert.Equal(13, pts.Count);
        Assert.Equal(100, pts[0].FromStartNm, 3);
        Assert.Equal(total - 100, pts[^1].FromStartNm, 3);
        for (int i = 1; i < pts.Count; i++)
        {
            Assert.InRange(pts[i].FromStartNm - pts[i - 1].FromStartNm, 150, 250);
            Assert.True(pts[i].TrackTrue < pts[i - 1].TrackTrue, "the track turns left all the way");
        }
        Assert.All(pts, p => Assert.Equal(p.FromStartNm, FsaFuelCheck.Nm(EgllLat, EgllLon, p.Lat, p.Lon), 0));
        Assert.InRange(pts[0].TrackTrue, 280, 295);
        Assert.InRange(pts[^1].TrackTrue, 225, 245);
    }

    [Fact]
    public void A_very_long_route_never_gives_more_than_the_most_points()
    {
        var pts = FsaRouteWinds.GreatCircle(EgllLat, EgllLon, 1.36, 103.99); // Heathrow to Singapore
        Assert.Equal(16, pts.Count);
        Assert.Equal(8, FsaRouteWinds.GreatCircle(EgllLat, EgllLon, 1.36, 103.99, 8).Count);
    }

    [Fact]
    public void Headwind_is_positive_tailwind_negative_and_a_crosswind_nothing()
    {
        Assert.Equal(50, FsaRouteWinds.Headwind(270, 50, 270), 6);
        Assert.Equal(-50, FsaRouteWinds.Headwind(270, 50, 90), 6);
        Assert.Equal(0, FsaRouteWinds.Headwind(270, 50, 360), 6);
        Assert.Equal(-FsaWindCheck.Tailwind(300, 80, 250), FsaRouteWinds.Headwind(300, 80, 250), 6);
    }

    [Fact]
    public void A_headwind_half_way_and_an_equal_tailwind_the_other_half_is_longer_than_still_air()
    {
        var legs = new List<FsaWindLeg>
        {
            new(50, -10, 100, 270, 270, 100),
            new(50, -20, 100, 270, 90, 100),
        };
        var e = FsaRouteWinds.Estimate(legs, 400, 200)!;
        Assert.Equal(0, e.AverageHeadwindKts, 6);
        Assert.Equal(30, e.StillAirMinutes, 6);
        Assert.Equal(32, e.CruiseMinutes, 6); // 100 miles at 300 knots, 100 at 500
        Assert.Equal(2, e.DifferenceMinutes, 6);
    }

    [Fact]
    public void Legs_are_weighted_by_their_miles_and_the_strongest_wind_is_kept()
    {
        var legs = new List<FsaWindLeg>
        {
            new(52, -30, 300, 270, 270, 140),
            new(50, -50, 100, 270, 270, 20),
        };
        var e = FsaRouteWinds.Estimate(legs, 480, 800)!;
        Assert.Equal(110, e.AverageHeadwindKts, 6);
        Assert.Equal(600 / 340.0 * 60 + 200 / 460.0 * 60, e.CruiseMinutes, 6);
        Assert.Equal(140, e.StrongestKts);
        Assert.Equal(52, e.StrongestLat);
        Assert.Equal(-30, e.StrongestLon);
        Assert.Null(FsaRouteWinds.Estimate([], 480, 800));
    }

    [Fact]
    public void Briefing_says_a_headwind_and_the_longer_time()
    {
        var e = new FsaWindEstimate(45, 173, 161, 1300, 450, 80, 50, -20);
        Assert.Equal(["Winds on the way: an average 45 knot headwind at flight level 360. About 12 minutes longer than in still air: about 3 hours 5 minutes in the air."],
            FsaRouteWinds.BriefingLines(e, 36000, 12));
    }

    [Fact]
    public void Briefing_says_a_tailwind_and_the_shorter_time()
    {
        var e = new FsaWindEstimate(-60, 150, 159, 1300, 450, 90, 50, -20);
        Assert.Equal(["Winds on the way: an average 60 knot tailwind at flight level 370. About 9 minutes shorter than in still air: about 2 hours 42 minutes in the air."],
            FsaRouteWinds.BriefingLines(e, 37000, 12));
    }

    [Fact]
    public void Briefing_says_light_winds_under_10_knots()
    {
        var e = new FsaWindEstimate(4, 174, 173, 1300, 450, 30, 50, -20);
        Assert.Equal(["Light winds on the way, no real effect on flight time. About 3 hours 6 minutes in the air."],
            FsaRouteWinds.BriefingLines(e, 36000, 12));
    }

    [Fact]
    public void Briefing_names_the_strongest_wind_over_120_knots_and_leaves_out_an_unknown_level()
    {
        var e = new FsaWindEstimate(-95, 300, 372, 2800, 480, 145, 52.3, -29.8);
        Assert.Equal(
        [
            "Winds on the way: an average 95 knot tailwind. About 1 hour 12 minutes shorter than in still air: about 5 hours in the air.",
            "Strongest wind 145 knots near 52 north 30 west.",
        ], FsaRouteWinds.BriefingLines(e));
        Assert.Single(FsaRouteWinds.BriefingLines(e with { StrongestKts = 120 }));
    }

    [Fact]
    public void Briefing_says_hardly_any_difference_when_the_wind_changes_nothing()
    {
        var e = new FsaWindEstimate(12, 60.2, 60, 450, 450, 40, 50, -20);
        Assert.Equal(["Winds on the way: an average 12 knot headwind at flight level 350. Hardly any difference from still air: about 1 hour in the air."],
            FsaRouteWinds.BriefingLines(e, 35000));
    }

    private static List<FsaPlannedWind> Planned(double windFrom, double windKts, double legNm = 400, double fuelFlow = 2400) =>
    [
        new("AAA", 50, -10, 36000, 60, legNm, 270, windFrom, windKts, fuelFlow, 0.78),
        new("BBB", 50, -20, 36000, 110, legNm, 270, windFrom, windKts, fuelFlow, 0.78),
        new("CCC", 50, -30, 36000, 160, legNm, 270, windFrom, windKts, fuelFlow, 0.78),
    ];

    private static List<WindAloft> Forecast(double windFrom, double windKts) =>
    [
        new(50, -10, DateTime.UnixEpoch, windFrom, windKts, -55),
        new(50, -20, DateTime.UnixEpoch, windFrom, windKts, -55),
        new(50, -30, DateTime.UnixEpoch, windFrom, windKts, -55),
    ];

    [Fact]
    public void Against_plan_says_more_headwind_than_planned_and_the_minutes_late()
    {
        var r = FsaRouteWinds.AgainstPlan(Planned(270, 30), Forecast(270, 45), 450)!;
        Assert.Equal("Next 1,200 miles: 45 knot headwind, 15 more than planned. About 6 minutes late overall.", r.Line);
        Assert.True(r.Matters);
        Assert.Equal(15, r.AverageDifferenceKts, 6);
        Assert.Equal(1200 / 405.0 * 60 - 1200 / 420.0 * 60, r.Minutes, 6);
        Assert.Equal(r.Minutes / 60 * 2400, r.ExtraFuelKg, 6);
        Assert.Equal(1200, r.DistanceNm, 6);
        Assert.Equal(45, r.ForecastHeadwindKts, 6);
        Assert.Equal(30, r.PlannedHeadwindKts, 6);
    }

    [Fact]
    public void Against_plan_says_less_headwind_than_planned_and_the_minutes_early()
    {
        var r = FsaRouteWinds.AgainstPlan(Planned(270, 45), Forecast(270, 30), 450)!;
        Assert.Equal("Next 1,200 miles: 30 knot headwind, 15 less than planned. About 6 minutes early overall.", r.Line);
        Assert.True(r.ExtraFuelKg < 0);
    }

    [Fact]
    public void Against_plan_says_less_tailwind_than_planned()
    {
        var r = FsaRouteWinds.AgainstPlan(Planned(90, 60), Forecast(90, 40), 450)!;
        Assert.Equal("Next 1,200 miles: 40 knot tailwind, 20 less than planned. About 6 minutes late overall.", r.Line);
    }

    [Fact]
    public void Against_plan_says_more_tailwind_than_planned()
    {
        var r = FsaRouteWinds.AgainstPlan(Planned(90, 40), Forecast(90, 60), 450)!;
        Assert.Equal("Next 1,200 miles: 60 knot tailwind, 20 more than planned. About 6 minutes early overall.", r.Line);
    }

    [Fact]
    public void Against_plan_says_a_headwind_where_the_plan_had_a_tailwind()
    {
        var r = FsaRouteWinds.AgainstPlan(Planned(90, 20), Forecast(270, 10), 450)!;
        Assert.Equal("Next 1,200 miles: 10 knot headwind, where the plan had a 20 knot tailwind. About 10 minutes late overall.", r.Line);
        var calm = FsaRouteWinds.AgainstPlan(Planned(90, 30), Forecast(360, 40), 450)!;
        Assert.Equal("Next 1,200 miles: no headwind or tailwind to speak of, where the plan had a 30 knot tailwind. About 10 minutes late overall.", calm.Line);
    }

    [Fact]
    public void Against_plan_says_the_winds_match_when_the_difference_is_small_or_costs_under_3_minutes()
    {
        var small = FsaRouteWinds.AgainstPlan(Planned(270, 30), Forecast(270, 38), 450)!;
        Assert.Equal("Winds ahead match the plan.", small.Line);
        Assert.False(small.Matters);
        Assert.Equal(8, small.AverageDifferenceKts, 6);
        var shortWay = FsaRouteWinds.AgainstPlan(Planned(270, 30, legNm: 100), Forecast(270, 45), 450)!;
        Assert.Equal("Winds ahead match the plan.", shortWay.Line);
        Assert.False(shortWay.Matters);
        Assert.InRange(shortWay.Minutes, 1.5, 1.7);
    }

    [Fact]
    public void Against_plan_has_no_fuel_figure_without_a_fuel_flow_and_nothing_without_matching_winds()
    {
        var r = FsaRouteWinds.AgainstPlan(Planned(270, 30, fuelFlow: 0), Forecast(270, 45), 450)!;
        Assert.Equal(0, r.ExtraFuelKg);
        Assert.Null(FsaRouteWinds.AgainstPlan(Planned(270, 30), [new WindAloft(10, 10, DateTime.UnixEpoch, 270, 45, -55)], 450));
        Assert.Null(FsaRouteWinds.AgainstPlan([], Forecast(270, 45), 450));
    }

    private static List<FsaNavFix> Navlog(int cruiseFixes)
    {
        var log = new List<FsaNavFix> { new("CLIMB", 50, 1, 20000, "CLB", 10, 9000, 0) { WindDir = 250, WindKts = 30, TrackTrue = 270 } };
        for (int i = 0; i < cruiseFixes; i++)
            log.Add(new FsaNavFix($"F{i:00}", 50, -i, 36000, "CRZ", 20 + i * 5, 8000 - i * 100, 0)
            { WindDir = 270, WindKts = 40 + i, TrackTrue = 268, FuelFlowKgH = 2400, Mach = 0.78 });
        log.Add(new FsaNavFix("DESC", 50, -cruiseFixes, 15000, "DSC", 200, 3000, 0) { WindDir = 260, WindKts = 20, TrackTrue = 270 });
        return log;
    }

    [Fact]
    public void Navlog_points_are_the_cruise_waypoints_with_the_plans_wind_and_track()
    {
        var pts = FsaRouteWinds.FromNavlog(Navlog(5), 50, -6);
        Assert.Equal(["F00", "F01", "F02", "F03", "F04"], pts.Select(p => p.Ident));
        Assert.Equal(270, pts[0].WindFromDeg);
        Assert.Equal(41, pts[1].WindKts);
        Assert.Equal(268, pts[1].TrackTrue);
        Assert.Equal(2400, pts[1].FuelFlowKgH);
        Assert.Equal(0.78, pts[1].Mach);
        Assert.Equal(25, pts[1].ElapsedMinutes);
        Assert.Equal(FsaFuelCheck.Nm(50, 0, 50, -1), pts[1].LegNm, 6);
        Assert.Equal(FsaFuelCheck.Nm(50, 1, 50, 0), pts[0].LegNm, 6);
    }

    [Fact]
    public void Navlog_points_leave_out_the_waypoints_already_behind()
    {
        double toGo = FsaFuelCheck.Nm(50, -2.5, 50, -6);
        var pts = FsaRouteWinds.FromNavlog(Navlog(5), 50, -6, toGo);
        Assert.Equal(["F03", "F04"], pts.Select(p => p.Ident));
    }

    [Fact]
    public void Navlog_points_are_thinned_to_20_keeping_the_total_distance()
    {
        var pts = FsaRouteWinds.FromNavlog(Navlog(45), 50, -46);
        Assert.Equal(20, pts.Count);
        Assert.Equal("F00", pts[0].Ident);
        Assert.Equal("F44", pts[^1].Ident);
        Assert.Equal(45 * FsaFuelCheck.Nm(50, 0, 50, -1), pts.Sum(p => p.LegNm), 3);
    }

    [Fact]
    public void Navlog_points_are_empty_when_the_plan_has_no_winds()
    {
        var log = new List<FsaNavFix> { new("A", 50, 0, 36000, "CRZ", 10, 5000, 0), new("B", 50, -1, 36000, "CRZ", 15, 4900, 0) };
        Assert.Empty(FsaRouteWinds.FromNavlog(log, 50, -6));
    }

    [Fact]
    public void Samples_with_winds_share_the_whole_distance_and_drop_a_point_with_no_wind()
    {
        var samples = new List<FsaRouteSample> { new(50, -5, 100, 270), new(50, -10, 300, 268), new(50, -15, 500, 266) };
        var winds = new List<WindAloft> { new(50, -5, DateTime.UnixEpoch, 280, 60, -50), new(50, -15, DateTime.UnixEpoch, 290, 70, -50) };
        var legs = FsaRouteWinds.WithWinds(samples, winds, 600);
        Assert.Equal(2, legs.Count);
        Assert.Equal(new FsaWindLeg(50, -5, 200, 270, 280, 60), legs[0]);
        Assert.Equal(new FsaWindLeg(50, -15, 200, 266, 290, 70), legs[1]);
    }

    [Fact]
    public void Timed_points_pass_each_sample_at_take_off_plus_climb_plus_its_distance()
    {
        var off = new DateTime(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc);
        var pts = FsaRouteWinds.TimedPoints([new FsaRouteSample(50, -5, 450, 270)], off, 450, 12);
        Assert.Equal(new WindPoint(50, -5, off.AddMinutes(72)), Assert.Single(pts));
        var planned = FsaRouteWinds.TimedPoints([new FsaPlannedWind("A", 50, -5, 36000, 95, 100, 270, 270, 40, 0, 0)], off);
        Assert.Equal(off.AddMinutes(95), planned[0].WhenUtc);
    }

    [Fact]
    public void Durations_and_places_are_said_in_full_words()
    {
        Assert.Equal("45 minutes", FsaRouteWinds.Duration(45));
        Assert.Equal("1 hour", FsaRouteWinds.Duration(60));
        Assert.Equal("1 hour 1 minute", FsaRouteWinds.Duration(61));
        Assert.Equal("3 hours 5 minutes", FsaRouteWinds.Duration(185.2));
        Assert.Equal("12 south 45 east", FsaRouteWinds.Place(-12.4, 44.6));
    }
}
