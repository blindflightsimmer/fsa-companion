using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>Dispatch's advice to a late flight and before turbulence, on a real plan: Madrid to Gran Canaria, 13
/// December 2026, flight level 310 then 330 into a headwind that grows with height (trimmed to what is read).</summary>
public class FsaLevelAdviceTests
{
    private const double DestLat = 27.9319, DestLon = -15.3866;
    // where the aircraft was in cruise, about 200 miles before the plan climbs at IBALU
    private const double Lat = 37.9373, Lon = -5.4523;

    private static SimBriefPlan Plan() => SimBriefPlans.Parse(Ofp).plan!;
    private static FsaLevelAdvice Advice(SimBriefPlan? p = null) => FsaLevelAdvice.For(p ?? Plan(), DestLat, DestLon)!;

    [Fact]
    public void The_plan_gives_its_winds_by_height_and_its_other_levels()
    {
        var p = Plan();
        Assert.Equal(462, p.CruiseTasKts);
        Assert.Equal(10, p.Navlog[0].Winds.Count);
        Assert.DoesNotContain(p.Impacts, i => i.Kind == "plus_6000ft");   // an empty list: the aircraft cannot
        var lower = p.Impacts.Single(i => i.Kind == "minus_2000ft");
        Assert.Equal(29000, lower.InitialFt);
        Assert.Equal(-4.15, lower.Minutes, 2);
        Assert.Equal(68.5, lower.BurnKg, 1);
        Assert.Equal((25000, 35000), (Advice().LowestFt, Advice().HighestFt));
    }

    [Fact]
    public void Staying_below_the_planned_climb_saves_time_against_a_growing_headwind()
    {
        var savers = Advice().Savers(Lat, Lon, 31001, 800);
        var stay = Assert.Single(savers, s => s.Stay);
        Assert.Equal(31000, stay.ToFt);
        Assert.InRange(stay.SavesMinutes, 2.5, 5.5);
        Assert.Contains("for about the same fuel", stay.Text);   // the plan's own step burns 5.5 percent less up there
        var lower = Assert.Single(savers, s => s.ToFt == 29000);
        Assert.InRange(lower.SavesMinutes, 5, 9);
        Assert.True(lower.ExtraKg > stay.ExtraKg);
        Assert.DoesNotContain(savers, s => s.ToFt > 31000);   // climbing is slower here
        Assert.DoesNotContain(savers, s => s.Text.StartsWith("fly faster"));   // SimBrief had nothing quicker
    }

    [Fact]
    public void Dispatch_recommends_the_cheapest_that_gets_back_on_time_first()
    {
        var a = Advice();
        var savers = a.Savers(Lat, Lon, 31001, 800);
        var lines = a.LateLines(17, savers, withAtc: true);
        Assert.StartsWith("Dispatch advises: ", lines[0]);
        var pick = FsaLevelAdvice.Recommended(17, savers)!;
        Assert.Contains(pick.Text, lines[0]);
        Assert.Equal(savers.Where(s => s.SavesMinutes >= 2).Min(s => s.ExtraKg), pick.ExtraKg);
        Assert.Contains("counts as on time", lines[1]);
        Assert.DoesNotContain(lines, x => x.StartsWith("Flying faster"));
        Assert.Equal("Ask ATC before you change level or route.", lines[^1]);
        // too late for any of them to bring it back: the one that saves the most
        Assert.Equal(savers.Max(s => s.SavesMinutes), FsaLevelAdvice.Recommended(60, savers)!.SavesMinutes);
        var late = a.LateLines(60, savers, false);
        Assert.Contains("You would still be about", late[1]);
        Assert.Contains(late, x => x.StartsWith("Flying faster is not a choice"));
    }

    [Fact]
    public void Within_the_on_time_limit_no_change_is_recommended_and_early_nothing_is_said()
    {
        var a = Advice();
        var savers = a.Savers(Lat, Lon, 31001, 800);
        Assert.Null(FsaLevelAdvice.Recommended(12, savers));
        Assert.StartsWith("Dispatch advises: no change needed", a.LateLines(12, savers, false)[0]);
        Assert.Empty(a.LateLines(9, savers, false));
        Assert.Empty(a.LateLines(-20, savers, false));
    }

    [Fact]
    public void Nothing_is_offered_without_the_fuel_or_into_weather_the_plan_avoids_or_near_the_descent()
    {
        var a = Advice();
        Assert.DoesNotContain(a.Savers(Lat, Lon, 31001, 0), s => s.ExtraKg > 0);
        Assert.DoesNotContain(a.Savers(Lat, Lon, 31001, 800, ft => ft <= 29000), s => s.ToFt == 29000);
        Assert.Empty(a.Savers(29.2, -13.6, 33000, 800));
    }

    [Fact]
    public void A_plan_without_winds_by_height_or_other_levels_gives_no_advice()
    {
        var p = Plan();
        Assert.Null(FsaLevelAdvice.For(null, 0, 0));
        Assert.Null(FsaLevelAdvice.For(p with { Impacts = new() }, DestLat, DestLon));
        Assert.Null(FsaLevelAdvice.For(p with { Navlog = p.Navlog.Select(f => f with { Winds = Array.Empty<FsaLevelWind>() }).ToList() }, DestLat, DestLon));
    }

    private static FsaSigmet Canaries(int baseFt, int topFt, string hazard = "TURB") => new("GCCC/19", hazard, "SEV", "the Canarias region (GCCC)", baseFt, topFt,
        new DateTime(2026, 12, 13, 18, 23, 0, DateTimeKind.Utc), new DateTime(2026, 12, 13, 22, 0, 0, DateTimeKind.Utc),
        new() { (29.95, -12.62), (28.17, -15.92), (20.9, -20.78), (19.07, -18.95), (25.53, -13.83), (29.95, -12.62) }, true, "");

    [Fact]
    public void Turbulence_with_a_level_close_by_gets_that_level()
    {
        var lines = Advice().AvoidLines(Canaries(32000, 40000), Lat, Lon, 33000, 800, withAtc: true);
        Assert.StartsWith("Dispatch advises: descend to flight level 290 before it", lines[0]);
        Assert.Contains("Ask ATC for the level in good time.", lines);
        // already at a level below it: staying there is the advice
        Assert.StartsWith("Dispatch advises: stay at flight level 290", Advice().AvoidLines(Canaries(32000, 40000), Lat, Lon, 29000, 800, true)[0]);
    }

    [Fact]
    public void Turbulence_far_deeper_than_that_keeps_the_level_unless_it_gets_bad()
    {
        // the real one: flight level 270 to 400, with the aircraft at 310 and able to go to 350
        var lines = Advice().AvoidLines(Canaries(27000, 40000), Lat, Lon, 31001, 800, withAtc: false);
        Assert.StartsWith("Dispatch advises: seat belt signs on before it", lines[0]);
        Assert.Contains("flight level 250 is clear of it", lines[0]);
        // nothing within reach at all
        Assert.Contains("No level within reach", Advice().AvoidLines(Canaries(20000, 45000), Lat, Lon, 31001, 800, false)[0]);
    }

    [Fact]
    public void Weather_only_the_descent_goes_through_gets_no_cruise_level()
    {
        // the shape of CYVR-ZSPD on 25 December 2026: icing from 5,000 feet to flight level 200 round the destination,
        // the cruise passing over its edge far above it. "Stay at flight level 380 until you are past it" was the advice.
        var lines = Advice().AvoidLines(Canaries(5000, 20000, "ICE"), Lat, Lon, 31001, 800, withAtc: true);
        Assert.StartsWith("Dispatch advises: anti-ice on before you descend into it.", lines[0]);
        Assert.StartsWith("Your descent is in the area for about", lines[1]);
        Assert.Equal(2, lines.Count);
        Assert.StartsWith("Dispatch advises: seat belt signs on before you descend into it.", Advice().AvoidLines(Canaries(5000, 20000), Lat, Lon, 31001, 800, true)[0]);
        // above everything the flight does
        Assert.Empty(Advice().AvoidLines(Canaries(42000, 45000), Lat, Lon, 31001, 800, true));
    }

    [Fact]
    public void A_level_above_the_weather_says_the_descent_still_goes_through_it()
    {
        // the plan's 31,000 feet is in it, 35,000 is over it, and the way down to Gran Canaria is through it
        var lines = Advice().AvoidLines(Canaries(5000, 32000), Lat, Lon, 35000, 5000, withAtc: true);
        Assert.StartsWith("Dispatch advises: stay at flight level 350 until your descent", lines[0]);
        Assert.Contains("You still go through it on your descent, so seat belt signs on before that.", lines);
        // under it, the descent is clear of it
        Assert.DoesNotContain(Advice().AvoidLines(Canaries(32000, 40000), Lat, Lon, 29000, 800, true), x => x.Contains("descent"));
    }

    [Fact]
    public void Other_weather_and_areas_off_the_cruise_get_no_level()
    {
        Assert.Empty(Advice().AvoidLines(Canaries(27000, 40000, "TS"), Lat, Lon, 31001, 800, false));
        var far = Canaries(27000, 40000) with { Coords = new() { (50, 10), (52, 10), (52, 14), (50, 14), (50, 10) } };
        Assert.Empty(Advice().AvoidLines(far, Lat, Lon, 31001, 800, false));
    }

    [Fact]
    public void Half_the_fuel_above_the_minimums_stays_in_hand()
    {
        var p = Plan();
        var check = new FsaFuelCheck(p.Navlog, DestLat, DestLon, p.Summary!.LandingKg, p.Summary.AlternateKg, p.Summary.ReserveKg);
        double toGo = FsaFuelCheck.Nm(Lat, Lon, DestLat, DestLon);
        var (plan, min) = check.PlannedAt(toGo);
        Assert.Equal((plan - min) / 2, check.SpareKg(plan, toGo), 0);
        Assert.Equal(0, check.SpareKg(min - 100, toGo));
    }

    [Fact]
    public void Winds_that_change_fast_with_height_are_told_as_a_bumpy_ride_with_a_smoother_level()
    {
        // SimBrief's own shear for the plan: 1 to 3 as far as IBALU, then 7 to 12 to the descent
        var b = Advice().BumpsAhead(Lat, Lon, 31001, 800, withAtc: true)!;
        Assert.InRange(b.Minutes, 20, 50);
        Assert.Equal("ERMED", b.Fixes[0]);
        Assert.InRange(b.Shear, 11, 13);   // SimBrief says 12 at VEDOD
        Assert.Equal(29000, b.ToFt);
        Assert.StartsWith("The ride may get rough in about", b.Lines[0]);
        Assert.Contains("until your descent", b.Lines[0]);
        Assert.Contains("not an official warning", b.Lines[1]);
        Assert.StartsWith("Dispatch advises: descend to flight level 290 before it", b.Lines[2]);
        Assert.Equal("Ask ATC for the level in good time.", b.Lines[3]);
    }

    [Fact]
    public void A_bumpy_ride_offers_no_level_into_worse_weather_or_for_a_short_stretch_and_none_is_told_on_calm_winds()
    {
        var a = Advice();
        var b = a.BumpsAhead(Lat, Lon, 31001, 800, true, _ => true)!;
        Assert.Equal(0, b.ToFt);
        Assert.Contains("No level close by looks clearly smoother", b.Lines[^1]);
        // already down at 290, where the wind changes less: nothing to say there
        Assert.True(a.BumpsAhead(33.73, -9.47, 29000, 800, true) is not { } low || low.Shear < b.Shear);
        // the last quarter of an hour before the descent: signs, not a new level
        var lzr = Plan().Navlog.Single(f => f.Ident == "LZR");
        Assert.Contains("too short to be worth another level", a.BumpsAhead(lzr.Lat, lzr.Lon, 33000, 800, false)!.Lines[^1]);
        var p = Plan();
        var calm = p with { Navlog = p.Navlog.Select(f => f with { Winds = f.Winds.Select(w => w with { Dir = 250, Kts = 30 }).ToList() }).ToList() };
        Assert.Null(Advice(calm).BumpsAhead(Lat, Lon, 31001, 800, false));
    }

    [Fact]
    public void A_warning_too_deep_to_leave_names_the_level_inside_it_that_looks_smoother()
    {
        var lines = Advice().AvoidLines(Canaries(27000, 40000), Lat, Lon, 31001, 800, withAtc: true);
        Assert.Contains(lines, x => x.StartsWith("Inside the area, flight level 290 looks smoother"));
        Assert.Contains("It may be a smoother ride as well.", Advice().Savers(Lat, Lon, 31001, 800).Single(s => s.ToFt == 29000).Text);
    }

    private const string Ofp = """
{
"fetch": {"status":"Success"},
"params": {"units":"lbs"},
"general": {"route":"VTB2X VTB N10 SVL N857 KORNO UN857 TERTO TERT1C","route_distance":"1058","initial_altitude":"31000","stepclimb_string":"LEMD/0310/IBALU/0330","cruise_profile":"CI 50","cruise_tas":"462","avg_wind_comp":"-32"},
"origin": {"icao_code":"LEMD"},
"destination": {"icao_code":"GCLP"},
"aircraft": {"icaocode":"A319"},
"times": {"est_time_enroute":"02:38:53","est_out":"2026-12-13T18:00:00Z","est_off":"2026-12-13T18:20:00Z","est_on":"2026-12-13T20:58:53Z","est_in":"2026-12-13T21:06:53Z","est_block":"03:06:53"},
"weights": {"est_zfw":"128298"},
"fuel": {"taxi":"440","enroute_burn":"15356","contingency":"1450","alternate_burn":"2199","reserve":"2323","plan_takeoff":"21328","plan_landing":"5972","plan_ramp":"21768"},
"impacts": {"minus_6000ft":{"time_enroute":"02:37:43","time_difference":"-00:01:10","enroute_burn":"15749","burn_difference":"+393","ramp_fuel":"22209","initial_fl":"250","initial_tas":"435","initial_mach":"0.72","cost_index":"50"},"minus_4000ft":{"time_enroute":"02:34:59","time_difference":"-00:03:54","enroute_burn":"15679","burn_difference":"+323","ramp_fuel":"22158","initial_fl":"270","initial_tas":"448","initial_mach":"0.75","cost_index":"50"},"minus_2000ft":{"time_enroute":"02:34:44","time_difference":"-00:04:09","enroute_burn":"15507","burn_difference":"+151","ramp_fuel":"21972","initial_fl":"290","initial_tas":"466","initial_mach":"0.79","cost_index":"50"},"plus_2000ft":{"time_enroute":"02:43:54","time_difference":"+00:05:01","enroute_burn":"15291","burn_difference":"-65","ramp_fuel":"21652","initial_fl":"330","initial_tas":"457","initial_mach":"0.79","cost_index":"50"},"plus_4000ft":{"time_enroute":"02:48:51","time_difference":"+00:09:58","enroute_burn":"15278","burn_difference":"-78","ramp_fuel":"21597","initial_fl":"350","initial_tas":"457","initial_mach":"0.79","cost_index":"50"},"plus_6000ft":[],"higher_ci":{"time_enroute":"02:38:53","time_difference":"+00:00:00","enroute_burn":"15356","burn_difference":"+0","ramp_fuel":"21768","initial_fl":"310","initial_tas":"462","initial_mach":"0.79","cost_index":"50"},"lower_ci":{"time_enroute":"02:49:31","time_difference":"+00:10:38","enroute_burn":"14781","burn_difference":"-575","ramp_fuel":"21051","initial_fl":"310","initial_tas":"418","initial_mach":"0.72","cost_index":"0"},"zfw_plus_1000":{"time_enroute":"02:39:40","time_difference":"+00:00:47","enroute_burn":"15411","burn_difference":"+55","ramp_fuel":"21821","initial_fl":"310","initial_tas":"462","initial_mach":"0.79","cost_index":"50"},"zfw_minus_1000":{"time_enroute":"02:39:25","time_difference":"+00:00:32","enroute_burn":"15259","burn_difference":"-97","ramp_fuel":"21657","initial_fl":"310","initial_tas":"462","initial_mach":"0.79","cost_index":"50"}},
"navlog": [
{"ident":"MD016","pos_lat":"40.600139","pos_long":"-3.575222","stage":"CLB","via_airway":"VTB2X","is_sid_star":"1","distance":"8","track_true":"355","altitude_feet":"6100","mach":"0.42","groundspeed":"269","time_total":"00:02:26","fuel_flow":"14952","fuel_plan_onboard":"20678","fuel_min_onboard":"19228","wind_dir":"318","wind_spd":"06","wind_data":[{"altitude":"0","wind_dir":"47","wind_spd":"0"},{"altitude":"5000","wind_dir":"323","wind_spd":"3"},{"altitude":"10000","wind_dir":"331","wind_spd":"15"},{"altitude":"14000","wind_dir":"311","wind_spd":"14"},{"altitude":"18000","wind_dir":"326","wind_spd":"14"},{"altitude":"24000","wind_dir":"339","wind_spd":"21"},{"altitude":"30000","wind_dir":"59","wind_spd":"53"},{"altitude":"34000","wind_dir":"62","wind_spd":"59"},{"altitude":"39000","wind_dir":"42","wind_spd":"47"},{"altitude":"45000","wind_dir":"14","wind_spd":"19"}]},
{"ident":"MD017","pos_lat":"40.629056","pos_long":"-3.557528","stage":"CLB","via_airway":"VTB2X","is_sid_star":"1","distance":"2","track_true":"024","altitude_feet":"7100","mach":"0.43","groundspeed":"275","time_total":"00:02:43","fuel_flow":"14977","fuel_plan_onboard":"20609","fuel_min_onboard":"19159","wind_dir":"320","wind_spd":"09","wind_data":[{"altitude":"0","wind_dir":"47","wind_spd":"0"},{"altitude":"5000","wind_dir":"324","wind_spd":"3"},{"altitude":"10000","wind_dir":"331","wind_spd":"15"},{"altitude":"14000","wind_dir":"311","wind_spd":"14"},{"altitude":"18000","wind_dir":"326","wind_spd":"14"},{"altitude":"24000","wind_dir":"339","wind_spd":"21"},{"altitude":"30000","wind_dir":"59","wind_spd":"53"},{"altitude":"34000","wind_dir":"62","wind_spd":"59"},{"altitude":"39000","wind_dir":"42","wind_spd":"47"},{"altitude":"45000","wind_dir":"14","wind_spd":"19"}]},
{"ident":"MD040","pos_lat":"40.800694","pos_long":"-3.557647","stage":"CLB","via_airway":"VTB2X","is_sid_star":"1","distance":"10","track_true":"359","altitude_feet":"11900","mach":"0.56","groundspeed":"351","time_total":"00:04:28","fuel_flow":"15057","fuel_plan_onboard":"20217","fuel_min_onboard":"18767","wind_dir":"327","wind_spd":"14","wind_data":[{"altitude":"0","wind_dir":"47","wind_spd":"0"},{"altitude":"5000","wind_dir":"324","wind_spd":"3"},{"altitude":"10000","wind_dir":"331","wind_spd":"15"},{"altitude":"14000","wind_dir":"311","wind_spd":"14"},{"altitude":"18000","wind_dir":"326","wind_spd":"14"},{"altitude":"24000","wind_dir":"339","wind_spd":"21"},{"altitude":"30000","wind_dir":"59","wind_spd":"53"},{"altitude":"34000","wind_dir":"62","wind_spd":"59"},{"altitude":"39000","wind_dir":"42","wind_spd":"47"},{"altitude":"45000","wind_dir":"14","wind_spd":"19"}]},
{"ident":"MD042","pos_lat":"40.753217","pos_long":"-3.830497","stage":"CLB","via_airway":"VTB2X","is_sid_star":"1","distance":"13","track_true":"257","altitude_feet":"16100","mach":"0.61","groundspeed":"380","time_total":"00:06:42","fuel_flow":"14932","fuel_plan_onboard":"19797","fuel_min_onboard":"18347","wind_dir":"310","wind_spd":"13","wind_data":[{"altitude":"0","wind_dir":"47","wind_spd":"0"},{"altitude":"5000","wind_dir":"324","wind_spd":"3"},{"altitude":"10000","wind_dir":"331","wind_spd":"15"},{"altitude":"14000","wind_dir":"311","wind_spd":"14"},{"altitude":"18000","wind_dir":"326","wind_spd":"14"},{"altitude":"24000","wind_dir":"339","wind_spd":"21"},{"altitude":"30000","wind_dir":"59","wind_spd":"53"},{"altitude":"34000","wind_dir":"62","wind_spd":"59"},{"altitude":"39000","wind_dir":"42","wind_spd":"47"},{"altitude":"45000","wind_dir":"14","wind_spd":"19"}]},
{"ident":"MD043","pos_lat":"40.589692","pos_long":"-3.768017","stage":"CLB","via_airway":"VTB2X","is_sid_star":"1","distance":"10","track_true":"163","altitude_feet":"19200","mach":"0.65","groundspeed":"422","time_total":"00:08:26","fuel_flow":"14752","fuel_plan_onboard":"19486","fuel_min_onboard":"18036","wind_dir":"334","wind_spd":"15","wind_data":[{"altitude":"0","wind_dir":"47","wind_spd":"0"},{"altitude":"5000","wind_dir":"324","wind_spd":"3"},{"altitude":"10000","wind_dir":"331","wind_spd":"15"},{"altitude":"14000","wind_dir":"311","wind_spd":"14"},{"altitude":"18000","wind_dir":"326","wind_spd":"14"},{"altitude":"24000","wind_dir":"339","wind_spd":"21"},{"altitude":"30000","wind_dir":"59","wind_spd":"53"},{"altitude":"34000","wind_dir":"62","wind_spd":"59"},{"altitude":"39000","wind_dir":"42","wind_spd":"47"},{"altitude":"45000","wind_dir":"14","wind_spd":"19"}]},
{"ident":"BRA","pos_lat":"40.469139","pos_long":"-3.557528","stage":"CLB","via_airway":"VTB2X","is_sid_star":"1","distance":"12","track_true":"126","altitude_feet":"22000","mach":"0.69","groundspeed":"442","time_total":"00:10:06","fuel_flow":"14642","fuel_plan_onboard":"19206","fuel_min_onboard":"17756","wind_dir":"334","wind_spd":"17","wind_data":[{"altitude":"0","wind_dir":"262","wind_spd":"3"},{"altitude":"5000","wind_dir":"321","wind_spd":"8"},{"altitude":"10000","wind_dir":"339","wind_spd":"11"},{"altitude":"14000","wind_dir":"339","wind_spd":"8"},{"altitude":"18000","wind_dir":"336","wind_spd":"9"},{"altitude":"24000","wind_dir":"331","wind_spd":"19"},{"altitude":"30000","wind_dir":"341","wind_spd":"26"},{"altitude":"34000","wind_dir":"40","wind_spd":"32"},{"altitude":"39000","wind_dir":"30","wind_spd":"28"},{"altitude":"45000","wind_dir":"357","wind_spd":"18"}]},
{"ident":"VTB","pos_lat":"39.780750","pos_long":"-3.464028","stage":"CLB","via_airway":"VTB2X","is_sid_star":"0","distance":"42","track_true":"174","altitude_feet":"29300","mach":"0.78","groundspeed":"484","time_total":"00:15:23","fuel_flow":"13795","fuel_plan_onboard":"18469","fuel_min_onboard":"17019","wind_dir":"338","wind_spd":"27","wind_data":[{"altitude":"0","wind_dir":"304","wind_spd":"2"},{"altitude":"5000","wind_dir":"326","wind_spd":"7"},{"altitude":"10000","wind_dir":"328","wind_spd":"12"},{"altitude":"14000","wind_dir":"331","wind_spd":"11"},{"altitude":"18000","wind_dir":"327","wind_spd":"13"},{"altitude":"24000","wind_dir":"332","wind_spd":"22"},{"altitude":"30000","wind_dir":"343","wind_spd":"28"},{"altitude":"34000","wind_dir":"24","wind_spd":"27"},{"altitude":"39000","wind_dir":"19","wind_spd":"25"},{"altitude":"45000","wind_dir":"348","wind_spd":"19"}]},
{"ident":"TOC","pos_lat":"39.628599","pos_long":"-3.664261","stage":"CLB","via_airway":"N10","is_sid_star":"0","distance":"13","track_true":"225","altitude_feet":"31000","mach":"0.78","groundspeed":"471","time_total":"00:16:56","fuel_flow":"13320","fuel_plan_onboard":"18272","fuel_min_onboard":"16822","wind_dir":"358","wind_spd":"25","wind_data":[{"altitude":"0","wind_dir":"262","wind_spd":"3"},{"altitude":"5000","wind_dir":"321","wind_spd":"8"},{"altitude":"10000","wind_dir":"339","wind_spd":"11"},{"altitude":"14000","wind_dir":"338","wind_spd":"8"},{"altitude":"18000","wind_dir":"336","wind_spd":"9"},{"altitude":"24000","wind_dir":"332","wind_spd":"19"},{"altitude":"30000","wind_dir":"343","wind_spd":"25"},{"altitude":"34000","wind_dir":"41","wind_spd":"32"},{"altitude":"39000","wind_dir":"30","wind_spd":"29"},{"altitude":"45000","wind_dir":"358","wind_spd":"18"}]},
{"ident":"INPAN","pos_lat":"39.566111","pos_long":"-3.746111","stage":"CRZ","via_airway":"N10","is_sid_star":"0","distance":"5","track_true":"225","altitude_feet":"31000","mach":"0.79","groundspeed":"478","time_total":"00:17:33","fuel_flow":"5883","fuel_plan_onboard":"18212","fuel_min_onboard":"16762","wind_dir":"359","wind_spd":"24","wind_data":[{"altitude":"0","wind_dir":"262","wind_spd":"3"},{"altitude":"5000","wind_dir":"321","wind_spd":"8"},{"altitude":"10000","wind_dir":"339","wind_spd":"11"},{"altitude":"14000","wind_dir":"338","wind_spd":"8"},{"altitude":"18000","wind_dir":"336","wind_spd":"9"},{"altitude":"24000","wind_dir":"332","wind_spd":"19"},{"altitude":"30000","wind_dir":"343","wind_spd":"25"},{"altitude":"34000","wind_dir":"41","wind_spd":"32"},{"altitude":"39000","wind_dir":"30","wind_spd":"29"},{"altitude":"45000","wind_dir":"358","wind_spd":"18"}]},
{"ident":"CRISA","pos_lat":"38.938611","pos_long":"-4.556389","stage":"CRZ","via_airway":"N10","is_sid_star":"0","distance":"53","track_true":"225","altitude_feet":"31000","mach":"0.79","groundspeed":"469","time_total":"00:24:19","fuel_flow":"5901","fuel_plan_onboard":"17547","fuel_min_onboard":"16097","wind_dir":"339","wind_spd":"15","wind_data":[{"altitude":"0","wind_dir":"338","wind_spd":"2"},{"altitude":"5000","wind_dir":"326","wind_spd":"2"},{"altitude":"10000","wind_dir":"347","wind_spd":"5"},{"altitude":"14000","wind_dir":"20","wind_spd":"7"},{"altitude":"18000","wind_dir":"353","wind_spd":"11"},{"altitude":"24000","wind_dir":"325","wind_spd":"11"},{"altitude":"30000","wind_dir":"347","wind_spd":"14"},{"altitude":"34000","wind_dir":"334","wind_spd":"15"},{"altitude":"39000","wind_dir":"350","wind_spd":"17"},{"altitude":"45000","wind_dir":"339","wind_spd":"12"}]},
{"ident":"HIJ","pos_lat":"38.508139","pos_long":"-5.099694","stage":"CRZ","via_airway":"N10","is_sid_star":"0","distance":"36","track_true":"224","altitude_feet":"31000","mach":"0.79","groundspeed":"470","time_total":"00:28:54","fuel_flow":"5890","fuel_plan_onboard":"17097","fuel_min_onboard":"15647","wind_dir":"343","wind_spd":"14","wind_data":[{"altitude":"0","wind_dir":"339","wind_spd":"2"},{"altitude":"5000","wind_dir":"327","wind_spd":"2"},{"altitude":"10000","wind_dir":"347","wind_spd":"5"},{"altitude":"14000","wind_dir":"20","wind_spd":"7"},{"altitude":"18000","wind_dir":"353","wind_spd":"11"},{"altitude":"24000","wind_dir":"325","wind_spd":"11"},{"altitude":"30000","wind_dir":"349","wind_spd":"14"},{"altitude":"34000","wind_dir":"336","wind_spd":"14"},{"altitude":"39000","wind_dir":"352","wind_spd":"17"},{"altitude":"45000","wind_dir":"339","wind_spd":"12"}]},
{"ident":"SVL","pos_lat":"37.427611","pos_long":"-5.762222","stage":"CRZ","via_airway":"N10","is_sid_star":"0","distance":"72","track_true":"206","altitude_feet":"31000","mach":"0.79","groundspeed":"457","time_total":"00:38:21","fuel_flow":"5903","fuel_plan_onboard":"16167","fuel_min_onboard":"14717","wind_dir":"269","wind_spd":"18","wind_data":[{"altitude":"0","wind_dir":"16","wind_spd":"7"},{"altitude":"5000","wind_dir":"63","wind_spd":"8"},{"altitude":"10000","wind_dir":"350","wind_spd":"4"},{"altitude":"14000","wind_dir":"301","wind_spd":"14"},{"altitude":"18000","wind_dir":"314","wind_spd":"10"},{"altitude":"24000","wind_dir":"285","wind_spd":"10"},{"altitude":"30000","wind_dir":"271","wind_spd":"17"},{"altitude":"34000","wind_dir":"266","wind_spd":"20"},{"altitude":"39000","wind_dir":"283","wind_spd":"16"},{"altitude":"45000","wind_dir":"278","wind_spd":"20"}]},
{"ident":"CLANA","pos_lat":"36.508889","pos_long":"-6.726972","stage":"CRZ","via_airway":"N857","is_sid_star":"0","distance":"72","track_true":"220","altitude_feet":"31000","mach":"0.79","groundspeed":"456","time_total":"00:47:49","fuel_flow":"5865","fuel_plan_onboard":"15242","fuel_min_onboard":"13792","wind_dir":"272","wind_spd":"13","wind_data":[{"altitude":"0","wind_dir":"10","wind_spd":"5"},{"altitude":"5000","wind_dir":"84","wind_spd":"9"},{"altitude":"10000","wind_dir":"352","wind_spd":"2"},{"altitude":"14000","wind_dir":"307","wind_spd":"10"},{"altitude":"18000","wind_dir":"318","wind_spd":"10"},{"altitude":"24000","wind_dir":"297","wind_spd":"8"},{"altitude":"30000","wind_dir":"266","wind_spd":"13"},{"altitude":"34000","wind_dir":"297","wind_spd":"11"},{"altitude":"39000","wind_dir":"290","wind_spd":"13"},{"altitude":"45000","wind_dir":"280","wind_spd":"17"}]},
{"ident":"KORNO","pos_lat":"35.833333","pos_long":"-7.416667","stage":"CRZ","via_airway":"N857","is_sid_star":"0","distance":"53","track_true":"219","altitude_feet":"31000","mach":"0.8","groundspeed":"442","time_total":"00:55:00","fuel_flow":"5855","fuel_plan_onboard":"14541","fuel_min_onboard":"13091","wind_dir":"268","wind_spd":"33","wind_data":[{"altitude":"0","wind_dir":"25","wind_spd":"7"},{"altitude":"5000","wind_dir":"89","wind_spd":"8"},{"altitude":"10000","wind_dir":"130","wind_spd":"1"},{"altitude":"14000","wind_dir":"296","wind_spd":"2"},{"altitude":"18000","wind_dir":"301","wind_spd":"6"},{"altitude":"24000","wind_dir":"273","wind_spd":"13"},{"altitude":"30000","wind_dir":"270","wind_spd":"32"},{"altitude":"34000","wind_dir":"265","wind_spd":"38"},{"altitude":"39000","wind_dir":"265","wind_spd":"29"},{"altitude":"45000","wind_dir":"269","wind_spd":"24"}]},
{"ident":"ABODA","pos_lat":"35.413889","pos_long":"-7.833333","stage":"CRZ","via_airway":"UN857","is_sid_star":"0","distance":"32","track_true":"219","altitude_feet":"31000","mach":"0.79","groundspeed":"446","time_total":"00:59:18","fuel_flow":"5859","fuel_plan_onboard":"14121","fuel_min_onboard":"12671","wind_dir":"268","wind_spd":"28","wind_data":[{"altitude":"0","wind_dir":"43","wind_spd":"6"},{"altitude":"5000","wind_dir":"127","wind_spd":"6"},{"altitude":"10000","wind_dir":"168","wind_spd":"3"},{"altitude":"14000","wind_dir":"272","wind_spd":"4"},{"altitude":"18000","wind_dir":"270","wind_spd":"5"},{"altitude":"24000","wind_dir":"269","wind_spd":"16"},{"altitude":"30000","wind_dir":"271","wind_spd":"24"},{"altitude":"34000","wind_dir":"263","wind_spd":"39"},{"altitude":"39000","wind_dir":"258","wind_spd":"49"},{"altitude":"45000","wind_dir":"268","wind_spd":"28"}]},
{"ident":"IBALU","pos_lat":"34.444444","pos_long":"-8.789167","stage":"CRZ","via_airway":"UN857","is_sid_star":"0","distance":"75","track_true":"219","altitude_feet":"31000","mach":"0.79","groundspeed":"446","time_total":"01:09:23","fuel_flow":"5864","fuel_plan_onboard":"13136","fuel_min_onboard":"11686","wind_dir":"256","wind_spd":"25","wind_data":[{"altitude":"0","wind_dir":"51","wind_spd":"6"},{"altitude":"5000","wind_dir":"172","wind_spd":"5"},{"altitude":"10000","wind_dir":"157","wind_spd":"6"},{"altitude":"14000","wind_dir":"160","wind_spd":"7"},{"altitude":"18000","wind_dir":"246","wind_spd":"10"},{"altitude":"24000","wind_dir":"263","wind_spd":"19"},{"altitude":"30000","wind_dir":"260","wind_spd":"22"},{"altitude":"34000","wind_dir":"251","wind_spd":"35"},{"altitude":"39000","wind_dir":"255","wind_spd":"62"},{"altitude":"45000","wind_dir":"255","wind_spd":"36"}]},
{"ident":"ERMED","pos_lat":"33.015278","pos_long":"-10.136389","stage":"CRZ","via_airway":"UN857","is_sid_star":"0","distance":"109","track_true":"218","altitude_feet":"33000","mach":"0.8","groundspeed":"431","time_total":"01:24:26","fuel_flow":"5539","fuel_plan_onboard":"11681","fuel_min_onboard":"10231","wind_dir":"252","wind_spd":"34","wind_data":[{"altitude":"0","wind_dir":"46","wind_spd":"6"},{"altitude":"5000","wind_dir":"171","wind_spd":"4"},{"altitude":"10000","wind_dir":"174","wind_spd":"4"},{"altitude":"14000","wind_dir":"202","wind_spd":"7"},{"altitude":"18000","wind_dir":"249","wind_spd":"12"},{"altitude":"24000","wind_dir":"254","wind_spd":"20"},{"altitude":"30000","wind_dir":"257","wind_spd":"25"},{"altitude":"34000","wind_dir":"249","wind_spd":"45"},{"altitude":"39000","wind_dir":"248","wind_spd":"96"},{"altitude":"45000","wind_dir":"251","wind_spd":"40"}]},
{"ident":"TOVRA","pos_lat":"31.753889","pos_long":"-11.277500","stage":"CRZ","via_airway":"UN857","is_sid_star":"0","distance":"95","track_true":"217","altitude_feet":"33000","mach":"0.8","groundspeed":"413","time_total":"01:38:14","fuel_flow":"5554","fuel_plan_onboard":"10404","fuel_min_onboard":"8954","wind_dir":"246","wind_spd":"55","wind_data":[{"altitude":"0","wind_dir":"36","wind_spd":"10"},{"altitude":"5000","wind_dir":"108","wind_spd":"4"},{"altitude":"10000","wind_dir":"223","wind_spd":"4"},{"altitude":"14000","wind_dir":"240","wind_spd":"6"},{"altitude":"18000","wind_dir":"243","wind_spd":"11"},{"altitude":"24000","wind_dir":"251","wind_spd":"21"},{"altitude":"30000","wind_dir":"251","wind_spd":"32"},{"altitude":"34000","wind_dir":"245","wind_spd":"64"},{"altitude":"39000","wind_dir":"239","wind_spd":"125"},{"altitude":"45000","wind_dir":"252","wind_spd":"46"}]},
{"ident":"VEDOD","pos_lat":"30.505833","pos_long":"-12.373333","stage":"CRZ","via_airway":"UN857","is_sid_star":"0","distance":"94","track_true":"217","altitude_feet":"33000","mach":"0.8","groundspeed":"390","time_total":"01:52:41","fuel_flow":"5574","fuel_plan_onboard":"9062","fuel_min_onboard":"7612","wind_dir":"242","wind_spd":"81","wind_data":[{"altitude":"0","wind_dir":"30","wind_spd":"8"},{"altitude":"5000","wind_dir":"322","wind_spd":"8"},{"altitude":"10000","wind_dir":"283","wind_spd":"9"},{"altitude":"14000","wind_dir":"249","wind_spd":"10"},{"altitude":"18000","wind_dir":"244","wind_spd":"14"},{"altitude":"24000","wind_dir":"249","wind_spd":"23"},{"altitude":"30000","wind_dir":"250","wind_spd":"45"},{"altitude":"34000","wind_dir":"240","wind_spd":"94"},{"altitude":"39000","wind_dir":"233","wind_spd":"134"},{"altitude":"45000","wind_dir":"249","wind_spd":"49"}]},
{"ident":"TERTO","pos_lat":"30.104167","pos_long":"-12.717222","stage":"CRZ","via_airway":"UN857","is_sid_star":"0","distance":"30","track_true":"216","altitude_feet":"33000","mach":"0.8","groundspeed":"385","time_total":"01:57:21","fuel_flow":"5574","fuel_plan_onboard":"8628","fuel_min_onboard":"7178","wind_dir":"240","wind_spd":"87","wind_data":[{"altitude":"0","wind_dir":"44","wind_spd":"9"},{"altitude":"5000","wind_dir":"317","wind_spd":"6"},{"altitude":"10000","wind_dir":"269","wind_spd":"8"},{"altitude":"14000","wind_dir":"237","wind_spd":"12"},{"altitude":"18000","wind_dir":"242","wind_spd":"18"},{"altitude":"24000","wind_dir":"241","wind_spd":"32"},{"altitude":"30000","wind_dir":"246","wind_spd":"68"},{"altitude":"34000","wind_dir":"239","wind_spd":"93"},{"altitude":"39000","wind_dir":"231","wind_spd":"133"},{"altitude":"45000","wind_dir":"243","wind_spd":"58"}]},
{"ident":"LZR","pos_lat":"29.166000","pos_long":"-13.510722","stage":"CRZ","via_airway":"TERT1C","is_sid_star":"1","distance":"70","track_true":"216","altitude_feet":"33000","mach":"0.8","groundspeed":"383","time_total":"02:08:18","fuel_flow":"5579","fuel_plan_onboard":"7610","fuel_min_onboard":"6160","wind_dir":"232","wind_spd":"87","wind_data":[{"altitude":"0","wind_dir":"59","wind_spd":"9"},{"altitude":"5000","wind_dir":"277","wind_spd":"3"},{"altitude":"10000","wind_dir":"246","wind_spd":"7"},{"altitude":"14000","wind_dir":"221","wind_spd":"14"},{"altitude":"18000","wind_dir":"240","wind_spd":"22"},{"altitude":"24000","wind_dir":"238","wind_spd":"34"},{"altitude":"30000","wind_dir":"243","wind_spd":"63"},{"altitude":"34000","wind_dir":"229","wind_spd":"96"},{"altitude":"39000","wind_dir":"229","wind_spd":"129"},{"altitude":"45000","wind_dir":"245","wind_spd":"64"}]},
{"ident":"BETAN","pos_lat":"28.410250","pos_long":"-14.251889","stage":"CRZ","via_airway":"TERT1C","is_sid_star":"1","distance":"60","track_true":"220","altitude_feet":"33000","mach":"0.8","groundspeed":"376","time_total":"02:17:52","fuel_flow":"5600","fuel_plan_onboard":"6717","fuel_min_onboard":"5267","wind_dir":"238","wind_spd":"98","wind_data":[{"altitude":"0","wind_dir":"57","wind_spd":"13"},{"altitude":"5000","wind_dir":"281","wind_spd":"2"},{"altitude":"10000","wind_dir":"229","wind_spd":"3"},{"altitude":"14000","wind_dir":"228","wind_spd":"9"},{"altitude":"18000","wind_dir":"233","wind_spd":"19"},{"altitude":"24000","wind_dir":"237","wind_spd":"39"},{"altitude":"30000","wind_dir":"242","wind_spd":"61"},{"altitude":"34000","wind_dir":"237","wind_spd":"110"},{"altitude":"39000","wind_dir":"229","wind_spd":"122"},{"altitude":"45000","wind_dir":"243","wind_spd":"75"}]},
{"ident":"TOD","pos_lat":"28.334228","pos_long":"-14.325606","stage":"CRZ","via_airway":"TERT1C","is_sid_star":"1","distance":"6","track_true":"220","altitude_feet":"33000","mach":"0.8","groundspeed":"375","time_total":"02:18:49","fuel_flow":"5698","fuel_plan_onboard":"6627","fuel_min_onboard":"5177","wind_dir":"237","wind_spd":"98","wind_data":[{"altitude":"0","wind_dir":"57","wind_spd":"13"},{"altitude":"5000","wind_dir":"281","wind_spd":"2"},{"altitude":"10000","wind_dir":"229","wind_spd":"3"},{"altitude":"14000","wind_dir":"228","wind_spd":"9"},{"altitude":"18000","wind_dir":"233","wind_spd":"19"},{"altitude":"24000","wind_dir":"237","wind_spd":"38"},{"altitude":"30000","wind_dir":"241","wind_spd":"61"},{"altitude":"34000","wind_dir":"237","wind_spd":"110"},{"altitude":"39000","wind_dir":"229","wind_spd":"122"},{"altitude":"45000","wind_dir":"243","wind_spd":"75"}]},
{"ident":"CANIS","pos_lat":"27.999833","pos_long":"-14.648167","stage":"DSC","via_airway":"TERT1C","is_sid_star":"1","distance":"26","track_true":"220","altitude_feet":"22400","mach":"0.7","groundspeed":"398","time_total":"02:23:48","fuel_flow":"3047","fuel_plan_onboard":"6512","fuel_min_onboard":"5062","wind_dir":"239","wind_spd":"37","wind_data":[{"altitude":"0","wind_dir":"67","wind_spd":"8"},{"altitude":"5000","wind_dir":"309","wind_spd":"2"},{"altitude":"10000","wind_dir":"238","wind_spd":"5"},{"altitude":"14000","wind_dir":"219","wind_spd":"12"},{"altitude":"18000","wind_dir":"236","wind_spd":"23"},{"altitude":"24000","wind_dir":"238","wind_spd":"37"},{"altitude":"30000","wind_dir":"242","wind_spd":"61"},{"altitude":"34000","wind_dir":"235","wind_spd":"108"},{"altitude":"39000","wind_dir":"227","wind_spd":"123"},{"altitude":"45000","wind_dir":"247","wind_spd":"67"}]},
{"ident":"LALTO","pos_lat":"27.698111","pos_long":"-15.003972","stage":"DSC","via_airway":"TERT1C","is_sid_star":"1","distance":"26","track_true":"226","altitude_feet":"12600","mach":"0.57","groundspeed":"360","time_total":"02:28:47","fuel_flow":"3096","fuel_plan_onboard":"6397","fuel_min_onboard":"4947","wind_dir":"218","wind_spd":"08","wind_data":[{"altitude":"0","wind_dir":"67","wind_spd":"8"},{"altitude":"5000","wind_dir":"307","wind_spd":"2"},{"altitude":"10000","wind_dir":"237","wind_spd":"5"},{"altitude":"14000","wind_dir":"218","wind_spd":"12"},{"altitude":"18000","wind_dir":"237","wind_spd":"23"},{"altitude":"24000","wind_dir":"238","wind_spd":"37"},{"altitude":"30000","wind_dir":"242","wind_spd":"61"},{"altitude":"34000","wind_dir":"235","wind_spd":"108"},{"altitude":"39000","wind_dir":"227","wind_spd":"123"},{"altitude":"45000","wind_dir":"247","wind_spd":"67"}]},
{"ident":"GCLP","pos_lat":"27.931944","pos_long":"-15.386667","stage":"DSC","via_airway":"TERT1C","is_sid_star":"1","distance":"34","track_true":"304","altitude_feet":"2600","mach":"0.39","groundspeed":"265","time_total":"02:38:53","fuel_flow":"3073","fuel_plan_onboard":"5972","fuel_min_onboard":"4522","wind_dir":"068","wind_spd":"07","wind_data":[{"altitude":"0","wind_dir":"68","wind_spd":"8"},{"altitude":"5000","wind_dir":"303","wind_spd":"2"},{"altitude":"10000","wind_dir":"236","wind_spd":"5"},{"altitude":"14000","wind_dir":"217","wind_spd":"12"},{"altitude":"18000","wind_dir":"237","wind_spd":"23"},{"altitude":"24000","wind_dir":"238","wind_spd":"37"},{"altitude":"30000","wind_dir":"241","wind_spd":"61"},{"altitude":"34000","wind_dir":"234","wind_spd":"108"},{"altitude":"39000","wind_dir":"227","wind_spd":"123"},{"altitude":"45000","wind_dir":"247","wind_spd":"68"}]}
]
}
""";
}
