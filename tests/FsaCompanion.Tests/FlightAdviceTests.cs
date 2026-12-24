using FsaCompanion.NavData;
using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>The wind against the plan, the runway change, the network the pilot flies on, diversion fuel, the ocean
/// crossing and Wrapped.</summary>
public class FlightAdviceTests
{
    private static readonly DateTime Now = new(2026, 12, 3, 14, 0, 0, DateTimeKind.Utc);

    // ---------------- wind against the plan ----------------

    private static FsaNavFix Fix(string id, double lat, double lon, int alt, int windDir, int windKts, int track, int gs = 450, double ff = 2500) =>
        new(id, lat, lon, alt, "CRZ", 60, 8000, 6000) { WindDir = windDir, WindKts = windKts, TrackTrue = track, GroundSpeedKts = gs, FuelFlowKgH = ff };

    [Fact]
    public void Tailwind_and_headwind_have_the_right_sign()
    {
        Assert.Equal(36, FsaWindCheck.Tailwind(242, 40, 88), 0);    // SimBrief's own figure for this fix
        Assert.Equal(-50, FsaWindCheck.Tailwind(270, 50, 270), 0);  // straight on the nose
        Assert.Equal(0, FsaWindCheck.Tailwind(0, 30, 90), 0);       // straight across
    }

    [Fact]
    public void A_stronger_headwind_than_forecast_says_what_it_costs_if_it_holds()
    {
        // destination 55N 12E; the fix 300 miles out on a westbound track with a forecast 20 knot headwind
        var nav = new[] { Fix("ABC", 55, 3.3, 37000, 270, 20, 270) };
        double toGo = FsaFuelCheck.Nm(55, 3.3, 55, 12);
        var l = FsaWindCheck.Lines(nav, 55, 12, toGo, 37000, 270, 60, 270, 250);
        Assert.Equal("Wind now 270 at 60 knots, a headwind of 60 knots. The plan's forecast here: 270 at 20 knots, a headwind of 20 knots.", l[0]);
        Assert.Equal("That is 40 knots more against you than planned.", l[1]);
        // 250 miles at 410 knots instead of 450: about 3 minutes, 3 x 2500/60 = 120 kg
        Assert.Equal("If it stays like this to the top of descent: about 3 minutes later than planned, with about 140 kg less fuel at landing than this check expects.", l[2]);
    }

    [Fact]
    public void Winds_close_to_the_forecast_say_so_and_another_level_is_not_compared()
    {
        var nav = new[] { Fix("ABC", 55, 3.3, 37000, 270, 20, 90) };
        double toGo = FsaFuelCheck.Nm(55, 3.3, 55, 12);
        Assert.Equal("Winds as forecast.", FsaWindCheck.Lines(nav, 55, 12, toGo, 37000, 275, 25, 90, 250)[^1]);
        var other = FsaWindCheck.Lines(nav, 55, 12, toGo, 31000, 275, 25, 90, 250);
        Assert.Single(other);
        Assert.StartsWith("Winds not compared: you are at flight level 310", other[0]);
        Assert.Empty(FsaWindCheck.Lines(new[] { Fix("ABC", 55, 3.3, 37000, 0, 0, 90) }, 55, 12, toGo, 37000, 275, 25, 90, 250));
    }

    // ---------------- the network ----------------

    [Fact]
    public void The_network_follows_the_pilot_from_vatsim_to_sayintentions_and_back()
    {
        // VATSIM for the departure
        Assert.Equal("VATSIM", FsaAtcNetwork.Choose(false, true, true, null));
        // SayIntentions started while VATSIM's last look still saw the aircraft: it stays VATSIM until the next look
        Assert.Equal("VATSIM", FsaAtcNetwork.Choose(true, true, true, "VATSIM"));
        // the next look misses the aircraft (still "held" for two more misses): SayIntentions wins
        Assert.Equal("SayIntentions", FsaAtcNetwork.Choose(true, false, true, "VATSIM"));
        // SayIntentions closed, back on VATSIM
        Assert.Equal("VATSIM", FsaAtcNetwork.Choose(false, true, true, "SayIntentions"));
        // VATSIM held through a missed look, nothing else: still VATSIM; then offline
        Assert.Equal("VATSIM", FsaAtcNetwork.Choose(false, false, true, "VATSIM"));
        Assert.Null(FsaAtcNetwork.Choose(false, false, false, "VATSIM"));
        // both at once from the start: SayIntentions, and no flipping between looks
        Assert.Equal("SayIntentions", FsaAtcNetwork.Choose(true, true, true, null));
        Assert.Equal("SayIntentions", FsaAtcNetwork.Choose(true, true, true, "SayIntentions"));
    }

    [Fact]
    public void SayIntentions_counts_as_running_only_while_its_program_runs_or_the_file_is_brand_new()
    {
        Assert.True(SayIntentionsStand.IsRunning(Now.AddMinutes(-5), programRunning: true, Now));
        Assert.False(SayIntentionsStand.IsRunning(Now.AddMinutes(-5), programRunning: false, Now));   // closed a few minutes ago
        Assert.True(SayIntentionsStand.IsRunning(Now.AddSeconds(-30), programRunning: false, Now));   // just written, name not found
        Assert.False(SayIntentionsStand.IsRunning(Now.AddMinutes(-11), programRunning: true, Now));   // a session long over
        Assert.False(SayIntentionsStand.IsRunning(null, programRunning: true, Now));
    }

    // ---------------- runway change ----------------

    private static readonly RunwayWatchState Fresh = new(null, null, false, null);

    [Fact]
    public void The_planned_runway_still_named_sends_nothing_and_is_remembered()
    {
        var r = FsaRunwayWatch.Step(Fresh, "EKCH", "22L", new[] { "22L", "22R" }, "22R");
        Assert.False(r.Send);
        Assert.Equal(new RunwayWatchState("22L", "EKCH", true, null), r.State);
    }

    [Fact]
    public void A_runway_change_is_sent_on_the_second_look_and_names_the_plan()
    {
        var first = FsaRunwayWatch.Step(Fresh, "EKCH", "22L", new[] { "4R" }, "4R");
        Assert.False(first.Send);
        Assert.NotNull(first.State.Seen);
        var second = FsaRunwayWatch.Step(first.State, "EKCH", "22L", new[] { "4R" }, "4R");
        Assert.True(second.Send);
        Assert.Equal("22L", second.From);
        Assert.True(second.FromPlan);
        Assert.Equal(new RunwayWatchState("4R", "EKCH", false, null), second.State);
        // and nothing more while the ATIS keeps giving 4R
        Assert.False(FsaRunwayWatch.Step(second.State, "EKCH", "22L", new[] { "4R" }, "4R").Send);
    }

    [Fact]
    public void An_atis_changing_over_for_one_look_is_not_a_runway_change()
    {
        var once = FsaRunwayWatch.Step(new("22L", "EKCH", true, null), "EKCH", "22L", new[] { "4R" }, "4R");
        var back = FsaRunwayWatch.Step(once.State, "EKCH", "22L", new[] { "22L" }, "22L");
        Assert.False(back.Send);
        Assert.Null(back.State.Seen);
        // no ATIS at all: nothing changes
        Assert.Equal(back.State, FsaRunwayWatch.Step(back.State, "EKCH", "22L", Array.Empty<string>(), "").State);
    }

    [Fact]
    public void Moving_from_vatsim_to_sayintentions_with_another_runway_is_a_runway_change_from_the_last_advised()
    {
        // VATSIM's ATIS gave 22R (a change from the plan's 22L), then the pilot moved to SayIntentions, which gives 4L
        var told = new RunwayWatchState("22R", "EKCH", false, null);
        var a = FsaRunwayWatch.Step(told, "EKCH", "22L", new[] { "4L" }, "4L");
        var b = FsaRunwayWatch.Step(a.State, "EKCH", "22L", new[] { "4L" }, "4L");
        Assert.True(b.Send);
        Assert.Equal("22R", b.From);
        Assert.False(b.FromPlan);
    }

    [Fact]
    public void A_diversion_with_nothing_given_notes_the_atis_runway_quietly()
    {
        var r = FsaRunwayWatch.Step(new("22L", "EKCH", true, null), "ESMS", null, new[] { "17" }, "17");
        Assert.False(r.Send);
        Assert.Equal(new RunwayWatchState("17", "ESMS", false, null), r.State);
    }

    private static FsaTlr Tlr(int ldaFt = 11800) => new(
        new FsaTlrConditions("EKCH", "22L", 70000, 220, 10, 8, "1013", "dry", "1+F"), new List<FsaTakeoffRunway>(),
        new FsaTlrConditions("EKCH", "22L", 60000, 220, 10, 8, "1013", "dry", "FULL"),
        new List<FsaLandingRunway> { new("22L", 10800, 9, 3, 221, "109.90"), new("04R", ldaFt, -9, 3, 41, "110.50") },
        "FULL", 136, "MED", true, 4200, 5300, 4800, 6100);

    [Fact]
    public void The_runway_change_message_gives_the_new_runways_figures_only()
    {
        var m = FsaAcars.RunwayChange("Copenhagen Kastrup", "VATSIM ATIS", "22L", true, new[] { "4R" }, "4R", Tlr(), null, "EKCH 031350Z 05012KT 9999 FEW030 08/02 Q1020", Now)!;
        Assert.Equal("Runway change", m.Title);
        Assert.Equal("Runway change at Copenhagen Kastrup: the VATSIM ATIS now gives runway 4R for arrivals, not runway 22L, the one in your plan.", m.Lines[0]);
        Assert.Contains(m.Lines, l => l.StartsWith("Runway 4R: 11,800 feet (3,597 metres) available for landing") && l.Contains("ILS 110.50"));
        Assert.Contains("Flaps FULL, Vref 136 knots, as planned.", m.Lines);
        Assert.Contains(m.Lines, l => l.StartsWith("Wind now (latest report, 050 at 12 knots): headwind 12 knots"));
        Assert.DoesNotContain(m.Lines, l => l.Contains("22L:"));
        Assert.Equal("Brief and set up the approach for runway 4R.", m.Lines[^1]);
    }

    [Fact]
    public void A_runway_too_short_for_the_landing_distance_is_said_first()
    {
        var m = FsaAcars.RunwayChange("Kastrup", "SayIntentions ATIS", "22L", false, new[] { "4R" }, "4R", Tlr(ldaFt: 5800), null, null, Now)!;
        Assert.StartsWith("Caution: runway 4R is shorter than the wet landing distance with its margin", m.Lines[1]);
        Assert.Contains("the one last advised", m.Lines[0]);
    }

    [Fact]
    public void Without_simbrief_figures_the_navigation_database_runway_is_used()
    {
        var db = new Runway { RunwayID = "04R", Heading = 41, Length = 11800, ThresholdOffset = 800, ILSFreq = 110.5 };
        var m = FsaAcars.RunwayChange("Kastrup", "VATSIM ATIS", "22L", true, new[] { "4R", "4L" }, "4R", null, db, null, Now)!;
        Assert.Contains("runways 4R and 4L", m.Lines[0]);
        Assert.Contains("Figures for runway 4R, the most into the wind of them.", m.Lines);
        Assert.Contains(m.Lines, l => l.StartsWith("Runway 4R: 11,000 feet (3,353 metres) available for landing") && l.Contains("navigation database") && l.Contains("ILS 110.50"));
    }

    [Fact]
    public void The_landing_data_leads_with_the_runway_a_change_already_gave()
    {
        var m = FsaAcars.LandingData(Tlr(), null, i => i, Now, atisRunway: "4R")!;
        Assert.StartsWith("Runway 04R (the runway the ATIS gives): flaps FULL", m.Lines[1]);
        Assert.Contains(m.Lines, l => l.StartsWith("Runway 22L:"));
        Assert.StartsWith("Runway 22L (planned)", FsaAcars.LandingData(Tlr(), null, i => i, Now)!.Lines[1]);
        Assert.True(FsaAtcRunways.NoLongerNamed("04R", new[] { "22L" }));
        Assert.False(FsaAtcRunways.NoLongerNamed("04R", new[] { "4R" }));
        Assert.False(FsaAtcRunways.NoLongerNamed("04R", Array.Empty<string>()));
    }

    // ---------------- diversion fuel ----------------

    [Fact]
    public void Landing_fuel_at_an_alternate_counts_the_way_there_a_missed_approach_and_the_diversion()
    {
        // 6,000 kg on board, 100 miles to go at 5 kg a mile, then 15 + 80 miles at the alternate rate of 8 kg a mile
        double? kg = FsaDiversionAdvice.LandingFuelKg(6000, 100, 80, 5000, 1000, 800, 100);
        Assert.Equal(6000 - 500 - 95 * 8, kg!.Value, 1);
        Assert.Null(FsaDiversionAdvice.LandingFuelKg(6000, 100, 80, 0, 1000, 800, 100));
        // no alternate figures: the cruise rate and a third
        Assert.Equal(6000 - 500 - 95 * 5 * 1.33, FsaDiversionAdvice.LandingFuelKg(6000, 100, 80, 5000, 1000, 0, 0)!.Value, 1);
    }

    [Fact]
    public void The_weather_warning_names_the_fuel_the_type_and_what_is_beyond_reach()
    {
        var good = FsaWeatherCheck.Assess("EKBI 031350Z 24008KT 9999 FEW030 08/02 Q1020")!;
        var bad = FsaWeatherCheck.Assess("EKCH 031350Z 24008KT 0300 FG VV001 05/05 Q1020")!;
        string s = FsaDiversionAdvice.Spoken("Copenhagen", bad, new[] { new FsaAlternate("EKBI", "Billund", 130, 10000, good, 3260) }, "A320", new[] { "Hamburg" });
        Assert.Contains("Billund, EKBI, 130 miles from it, visibility 10 kilometres or more, no low cloud, wind 240 at 8 knots, landing there with about 3,300 kg after a missed approach.", s);
        Assert.Contains("Its runway is long enough for your A320.", s);
        Assert.Contains("Better weather at Hamburg too, but beyond your fuel after a missed approach, keeping the final reserve.", s);
        Assert.EndsWith("To divert, press Divert on the Flight tab.", s);
        Assert.Contains("No nearer airport with better weather was found.", FsaDiversionAdvice.Spoken("Copenhagen", bad, Array.Empty<FsaAlternate>(), null, new[] { "Hamburg" }));
    }

    // ---------------- the ocean ----------------

    private static FsaNavFix N(string id, double lat, double lon, string fir, string via = "DCT", int min = 0) =>
        new(id, lat, lon, 36000, "CRZ", min, 50000, 40000) { Fir = fir, Via = via, Mach = 0.83, GroundSpeedKts = 480 };

    private static List<FsaNavFix> Atlantic(string via = "NATB") => new()
    {
        N("BAKUR", 57, -10, "EGPX", "DCT", 60), N("57N020W", 57, -20, "EGGX", via, 100), N("57N030W", 57, -30, "EGGX", via, 140),
        N("57N040W", 57, -40, "CZQX", via, 180), N("57N050W", 57, -50, "CZQX", via, 220), N("PRAWN", 56.5, -57, "CZUL", "DCT", 250),
    };

    [Fact]
    public void An_atlantic_crossing_is_found_with_its_entry_exit_track_and_points()
    {
        var leg = FsaOceanic.Find(Atlantic())!;
        Assert.Equal("Shanwick", leg.Unit);
        Assert.Equal("BAKUR", leg.Entry.Ident);
        Assert.Equal("PRAWN", leg.Exit.Ident);
        Assert.Equal("B", leg.Track);
        Assert.Equal(6, leg.Points.Count);
        Assert.True(leg.NeedsRcl);
        Assert.Equal("57 north 20 west", FsaOceanic.Name(leg.Points[1]));
        Assert.Null(FsaOceanic.Find(new[] { N("BAKUR", 57, -10, "EGPX"), N("XYZ", 58, -3, "EGPX") }));
        Assert.Null(FsaOceanic.Find(Atlantic("DCT"))!.Track);
    }

    /// <summary>LFPG to CYVR, 24 December 2026, as SimBrief gave it: Shanwick is crossed between two waypoints and is
    /// neither one's own region. It was called Reykjavik from GOMUP on.</summary>
    [Fact]
    public void An_area_crossed_between_two_waypoints_is_the_one_entered_first()
    {
        const string json = """
            {"navlog":{"fix":[
            {"ident":"MAGEE","pos_lat":"54.791536","pos_long":"-5.608339","fir":"EGPX","fir_crossing":{"fir":{"fir_icao":"EGPX","pos_lat_entry":"54.65776","pos_long_entry":"-5.5"}}},
            {"ident":"GOMUP","pos_lat":"57.000000","pos_long":"-10.000000","fir":"EGPX","fir_crossing":{}},
            {"ident":"6220N","pos_lat":"62.000000","pos_long":"-20.000000","fir":"BIRD","fir_crossing":{"fir":[{"fir_icao":"EGGX","pos_lat_entry":"56.99964","pos_long_entry":"-10"},{"fir_icao":"BIRD","pos_lat_entry":"61","pos_long_entry":"-17.60991"}]}},
            {"ident":"6530N","pos_lat":"65.000000","pos_long":"-30.000000","fir":"BIRD","fir_crossing":{}},
            {"ident":"6740N","pos_lat":"67.000000","pos_long":"-40.000000","fir":"BGGL","fir_crossing":{"fir":{"fir_icao":"BGGL","pos_lat_entry":"65.82656","pos_long_entry":"-33.57506"}}},
            {"ident":"CANEL","pos_lat":"67.983856","pos_long":"-60.764025","fir":"BGGL","fir_crossing":{}},
            {"ident":"6780N","pos_lat":"67.000000","pos_long":"-80.000000","fir":"CZEG","fir_crossing":{"fir":{"fir_icao":"CZEG","pos_lat_entry":"67.98911","pos_long_entry":"-62.70921"}}}
            ]}}
            """;
        var leg = FsaOceanic.Find(SimBriefPlans.ParseNavlog(System.Text.Json.JsonDocument.Parse(json).RootElement, false))!;
        Assert.Equal(("Shanwick", "EGGX", "GOMUP", "CANEL", true), (leg.Unit, leg.Fir, leg.Entry.Ident, leg.Exit.Ident, leg.NeedsRcl));
        Assert.Equal(new[] { "Shanwick", "Reykjavik" }, leg.UnitsInOrder);
        // GOMUP to Shanwick; the rest to Reykjavik, over Greenland too at these levels
        Assert.Equal(new[] { "Shanwick", "Reykjavik", "Reykjavik", "Reykjavik", "Reykjavik" }, Enumerable.Range(0, leg.Points.Count).Select(leg.UnitAt));
        Assert.StartsWith("This flight crosses the ocean: Shanwick, then Reykjavik oceanic, by a random route.", FsaOceanic.PlanLines(leg, "SayIntentions", null, "BVI2DW", Now)[0]);
        var entry = FsaOceanic.EntryLines(leg, "SayIntentions");
        Assert.Equal("Entering Shanwick oceanic at GOMUP in about 10 minutes.", entry[0]);
        Assert.Equal("Later on the crossing you pass to Reykjavik: change when your controller tells you.", entry[1]);
    }

    [Fact]
    public void Without_the_crossings_each_waypoint_still_goes_to_its_own_area()
    {
        var leg = FsaOceanic.Find(Atlantic())!;
        Assert.Equal(new[] { "Shanwick", "Gander" }, leg.UnitsInOrder);
        Assert.Equal(new[] { "Shanwick", "Shanwick", "Shanwick", "Gander", "Gander", "Gander" }, Enumerable.Range(0, 6).Select(leg.UnitAt));
    }

    [Fact]
    public void A_waypoint_on_the_boundary_is_reported_to_the_unit_being_entered()
    {
        var a = Atlantic();
        a[3] = a[3] with { FirsEntered = new[] { new FsaFirEntry("CZQX", 57, -30) } };
        Assert.Equal("Gander", FsaOceanic.Find(a)!.UnitAt(2));   // 57 north 30 west
    }

    [Fact]
    public void Over_southern_greenland_the_upper_airspace_is_Ganders()
    {
        var leg = FsaOceanic.Find(new[] { N("GOMUP", 57, -10, "EGPX"), N("61N030W", 61, -30, "BIRD"), N("61N045W", 61, -45, "BGGL"), N("60N050W", 60, -50, "CZQX"), N("PRAWN", 56.5, -57, "CZUL") })!;
        Assert.Equal(new[] { "Reykjavik", "Gander" }, leg.UnitsInOrder);
    }

    [Fact]
    public void The_track_letter_is_read_from_the_route_when_the_navlog_does_not_name_it()
    {
        // the route regex once held literal backspace characters where \b belongs, so this never matched
        Assert.Equal("C", FsaOceanic.Find(Atlantic("DCT"), "EGLL DCT BAKUR NATC PRAWN DCT KJFK")!.Track);
        Assert.Null(FsaOceanic.Find(Atlantic("DCT"), "EGLL DCT SIGNATURE DCT KJFK")!.Track);
    }

    [Fact]
    public void On_vatsim_the_plan_explains_natTrak_and_never_mentions_a_clearance_to_wait_for()
    {
        var leg = FsaOceanic.Find(Atlantic())!;
        var l = FsaOceanic.PlanLines(leg, "VATSIM", Now.AddHours(1), "BVI123", Now);
        Assert.Contains(l, x => x.Contains("North Atlantic track Bravo"));
        Assert.Contains(l, x => x.Contains("natTrak, at nattrak.vatsim.net") && x.Contains("30 to 90 minutes"));
        Assert.Contains(l, x => x.Contains("Mach 083") && x.Contains("track B") && x.Contains("TMI") && x.Contains("337"));
        var si = FsaOceanic.PlanLines(leg, "SayIntentions", null, "BVI123", Now);
        Assert.DoesNotContain(si, x => x.Contains("natTrak"));
        Assert.Contains(si, x => x.Contains("SayIntentions"));
    }

    [Fact]
    public void The_plan_promises_the_request_reminder_only_where_it_will_come()
    {
        var leg = FsaOceanic.Find(Atlantic())!;
        const string promise = "You will be reminded when it is time to send the request.";
        Assert.Contains(promise, FsaOceanic.PlanLines(leg, "VATSIM", Now.AddHours(1), "BVI123", Now));
        Assert.Contains(promise, FsaOceanic.PlanLines(leg, "SayIntentions", null, "BVI123", Now));
        // flying offline there is no request reminder, so no promise of one (and none of the entry or exit reminders)
        var offline = FsaOceanic.PlanLines(leg, null, null, "BVI123", Now);
        Assert.DoesNotContain(offline, x => x.Contains("reminded"));
    }

    [Fact]
    public void The_request_reminder_fits_the_time_left()
    {
        var leg = FsaOceanic.Find(Atlantic())!;
        var early = FsaOceanic.RclLines(leg, "VATSIM", 70, Now.AddMinutes(70), "BVI123", Now);
        Assert.Contains(early, x => x.StartsWith("Time to send your oceanic request"));
        Assert.Contains(early, x => x.StartsWith("Callsign BVI123, entry BAKUR at 1510, flight level 360, Mach 083, track B"));
        Assert.Contains(FsaOceanic.RclLines(leg, "VATSIM", 20, Now.AddMinutes(20), "BVI123", Now), x => x.StartsWith("Send your oceanic request (RCL) in natTrak now"));
        Assert.Contains(FsaOceanic.RclLines(leg, "VATSIM", 12, Now.AddMinutes(12), "BVI123", Now), x => x.StartsWith("It is too late for natTrak"));
    }

    [Fact]
    public void A_position_report_is_ready_to_read()
    {
        var leg = FsaOceanic.Find(Atlantic())!;
        var l = FsaOceanic.PositionReport("Shanwick", "BVI123", leg.Points[1], new DateTime(2026, 12, 3, 12, 35, 0, DateTimeKind.Utc), 36020,
            leg.Points[2], new DateTime(2026, 12, 3, 13, 10, 0, DateTimeKind.Utc), leg.Points[3]);
        Assert.Equal("Shanwick Radio, BVI123, position 57 north 20 west at 1235, flight level 360, estimating 57 north 30 west at 1310, next 57 north 40 west.", l[1]);
    }

    [Fact]
    public void A_waypoint_is_passed_once_the_aircraft_is_beyond_it_along_the_route()
    {
        var pts = FsaOceanic.Find(Atlantic())!.Points;
        Assert.False(FsaOceanicPass.IsPast(pts, 1, 57, -19));   // a degree before 20W, flying west
        Assert.True(FsaOceanicPass.IsPast(pts, 1, 57, -21));    // a degree after
        Assert.False(FsaOceanicPass.IsPast(pts, 5, 56.6, -56)); // short of the exit
        Assert.True(FsaOceanicPass.IsPast(pts, 5, 56.4, -58));  // past it
    }

    // ---------------- wrapped ----------------

    private static FsaAirlineFlight F(int id, string dep, string arr, DateTime when, double hours, int vs = -150, string type = "A320", int pilot = 1) =>
        new(id, pilot, pilot == 1 ? "Me" : "Other", $"BVI{id}", dep, arr, when, type, hours, hours * 450, 150, 0, 0, 200, 2000, 95, vs);

    [Fact]
    public void A_month_wrapped_tells_the_story_of_the_pilots_month()
    {
        var nov = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
        var history = new List<FsaAirlineFlight>
        {
            F(1, "EGLL", "EKCH", nov.AddMonths(-2), 2),                                     // long before
            F(2, "EGLL", "EKCH", nov.AddMonths(-1).AddDays(3), 2),                          // October
            F(3, "EGLL", "EKCH", nov.AddDays(2), 2, -95), F(4, "EKCH", "EGLL", nov.AddDays(2).AddHours(4), 2, -420),
            F(5, "EGLL", "KJFK", nov.AddDays(10), 7.5, -180, "A333"), F(6, "KJFK", "EGLL", nov.AddDays(12), 6.5, -200, "A333"),
            F(7, "EGLL", "EKCH", nov.AddDays(20), 2, -130),
        };
        var (from, to, name) = FsaWrapped.Month(2026, 11);
        var l = FsaWrapped.Build(history, from, to, name, FsaWrapped.Month(2026, 10).from, "October 2026", null, 1, i => i, i => i[..2], t => t);
        Assert.Equal("Your November 2026, wrapped.", l[0]);
        Assert.StartsWith("You flew 5 flights and 20 hours, covering 9,000 nautical miles", l[1]);
        Assert.Contains(l, x => x == "Your aircraft of the month: the A333, 2 flights and 14 hours. You flew 2 types in all.");
        Assert.Contains(l, x => x.StartsWith("New to you: 1 airport, KJFK"));
        Assert.Contains(l, x => x.StartsWith("New countries: KJ"));
        Assert.Contains(l, x => x.StartsWith("Your longest flight: EGLL to KJFK, 7 hours 30 minutes"));
        Assert.Contains(l, x => x.StartsWith("Your smoothest landing: 95 feet per minute at EKCH."));
        Assert.Contains(l, x => x == "And the one we don't talk about: 420 feet per minute at EGLL.");
        Assert.Contains(l, x => x.StartsWith("Your busiest day: Tuesday 3 November, 2 flights."));
        Assert.Contains(l, x => x.StartsWith("Your title: "));
        Assert.Contains(l, x => x == "18 hours more than October 2026.");
        Assert.Empty(FsaWrapped.Build(history, FsaWrapped.Month(2026, 8).from, FsaWrapped.Month(2026, 8).to, "August 2026",
            FsaWrapped.Month(2026, 7).from, "July 2026", null, 1, i => i, i => null, t => t));
    }

    [Fact]
    public void Wrapped_ranks_the_pilot_when_the_airline_log_covers_the_month()
    {
        var nov = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
        var mine = new List<FsaAirlineFlight> { F(1, "EGLL", "EKCH", nov.AddDays(1), 2) };
        var log = new List<FsaAirlineFlight>
        {
            F(1, "EGLL", "EKCH", nov.AddDays(1), 2), F(10, "EGLL", "KJFK", nov.AddDays(2), 8, pilot: 2),
            F(11, "EGLL", "EDDF", nov.AddDays(3), 1, pilot: 3), F(12, "EGLL", "EDDF", nov.AddDays(-5), 1, pilot: 3),
        };
        var (from, to, name) = FsaWrapped.Month(2026, 11);
        var l = FsaWrapped.Build(mine, from, to, name, FsaWrapped.Month(2026, 10).from, "October 2026", log, 1, i => i, i => null, t => t);
        Assert.Contains("You came 2nd of 3 pilots by hours flown.", l);
        Assert.Contains("Your first flights with the airline. Welcome aboard.", l);
        // a log that starts after the month began cannot rank it
        var late = FsaWrapped.Build(mine, from, to, name, FsaWrapped.Month(2026, 10).from, "October 2026", log.Take(3).ToList(), 1, i => i, i => null, t => t);
        Assert.DoesNotContain(late, x => x.Contains("pilots by hours"));
    }

    // ---------------- wrapped goals ----------------

    private static List<FsaAirlineFlight> GoalHistory()
    {
        var oct = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc);
        var nov = oct.AddMonths(1);
        return new List<FsaAirlineFlight>
        {
            F(1, "EGLL", "EKCH", oct.AddDays(-20), 2),
            // October: 20 hours, landings averaging 260, one new airport (LFPG), longest 4 hours, A320 only
            F(2, "EGLL", "EKCH", oct.AddDays(2), 4, -240), F(3, "EKCH", "EGLL", oct.AddDays(3), 4, -260),
            F(4, "EGLL", "LFPG", oct.AddDays(5), 4, -280), F(5, "LFPG", "EGLL", oct.AddDays(6), 4, -260), F(6, "EGLL", "EKCH", oct.AddDays(9), 4, -260),
            // November: 23 hours, landings averaging 180, two new airports in a new country (LEMD, LEBL), an A333
            F(7, "EGLL", "LEMD", nov.AddDays(1), 5, -170, "A333"), F(8, "LEMD", "LEBL", nov.AddDays(2), 2, -190),
            F(9, "LEBL", "EGLL", nov.AddDays(3), 4, -180), F(10, "EGLL", "EKCH", nov.AddDays(8), 12, -180),
        };
    }

    [Fact]
    public void A_month_sets_three_goals_for_the_next_one_from_its_own_figures()
    {
        var oct = FsaWrapped.Month(2026, 10);
        var g = FsaWrapped.Goals(GoalHistory(), oct.from, oct.to, i => i[..2]);
        Assert.Equal(3, g.Count);
        Assert.Equal(new FsaWrapped.WrappedGoal(FsaWrapped.GoalHours, 22), g[0]);           // 20 hours + 10 %
        Assert.Equal(new FsaWrapped.WrappedGoal(FsaWrapped.GoalLanding, 250, "bring"), g[1]); // average 260
        // October (month 10) picks the explore goal 10 % 4 = 2: a longer flight than its 4 hours
        Assert.Equal(new FsaWrapped.WrappedGoal(FsaWrapped.GoalLongFlight, 5), g[2]);
        Assert.Empty(FsaWrapped.Goals(GoalHistory(), FsaWrapped.Month(2026, 8).from, FsaWrapped.Month(2026, 8).to, i => null));
    }

    [Fact]
    public void The_next_wrapped_says_how_the_goals_went_and_sets_new_ones()
    {
        var nov = FsaWrapped.Month(2026, 11);
        var l = FsaWrapped.GoalLines(GoalHistory(), nov.from, nov.to, nov.name, FsaWrapped.Month(2026, 10).from, "October 2026",
            new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc), i => i[..2], t => t);
        Assert.Equal("Your goals for November 2026: all 3 met. Brilliant.", l[0]);
        Assert.Equal("Met: fly 22 hours, beating October's 20 hours. You: 23 hours.", l[1]);
        Assert.Equal("Met: bring your average landing under 250 feet per minute; it was 260 in October. You: an average of 180 feet per minute.", l[2]);
        Assert.Equal("Met: fly one flight of 5 hours or more; your longest in October was 4 hours. You: your longest was 12 hours.", l[3]);
        Assert.Equal("Your goals for December, if you are up for it:", l[4]);
        Assert.StartsWith("1. Fly 26 hours, beating November's 23 hours.", l[5]);
        Assert.StartsWith("2. Keep your average landing under 190 feet per minute", l[6]);
        Assert.Equal("Your next Wrapped will say how you did.", l[^1]);
    }

    [Fact]
    public void This_month_so_far_shows_progress_and_sets_nothing_new()
    {
        var nov = FsaWrapped.Month(2026, 11);
        var l = FsaWrapped.GoalLines(GoalHistory(), nov.from, nov.to, nov.name, FsaWrapped.Month(2026, 10).from, "October 2026",
            new DateTime(2026, 11, 4, 0, 0, 0, DateTimeKind.Utc), i => i[..2], t => t);
        // by the 5th only the first three November flights count: 11 hours, landings averaging 180, longest 5 hours
        var cut = new DateTime(2026, 11, 5, 0, 0, 0, DateTimeKind.Utc);
        var sofar = FsaWrapped.GoalLines(GoalHistory().Where(f => f.When < cut).ToList(),
            nov.from, nov.to, nov.name, FsaWrapped.Month(2026, 10).from, "October 2026", cut, i => i[..2], t => t);
        Assert.Equal("Your goals for November 2026, so far: 2 of 3 met.", sofar[0]);
        Assert.Equal("Not yet: fly 22 hours, beating October's 20 hours. You: 11 hours.", sofar[1]);
        Assert.DoesNotContain(sofar, x => x.Contains("December"));
        Assert.DoesNotContain(l, x => x.Contains("December"));
    }

    [Fact]
    public void Missed_goals_are_said_plainly()
    {
        var oct = FsaWrapped.Month(2026, 10);
        var g = new FsaWrapped.WrappedGoal(FsaWrapped.GoalNewAirports, 3);
        var (met, fig) = FsaWrapped.GoalProgress(g, GoalHistory(), FsaWrapped.Month(2026, 11).from, FsaWrapped.Month(2026, 11).to, i => i[..2]);
        Assert.False(met);
        Assert.Equal("2 new airports", fig);
        var country = FsaWrapped.GoalProgress(new FsaWrapped.WrappedGoal(FsaWrapped.GoalNewCountry, 1), GoalHistory(),
            FsaWrapped.Month(2026, 11).from, FsaWrapped.Month(2026, 11).to, i => i[..2]);
        Assert.Equal((true, "LE"), country);
        var type = FsaWrapped.GoalProgress(new FsaWrapped.WrappedGoal(FsaWrapped.GoalNewType, 1, "A320"), GoalHistory(),
            FsaWrapped.Month(2026, 11).from, FsaWrapped.Month(2026, 11).to, i => i);
        Assert.Equal((true, "A333"), type);
        Assert.Equal("Fly something other than the A320.", FsaWrapped.GoalText(new FsaWrapped.WrappedGoal(FsaWrapped.GoalNewType, 1, "A320"),
            GoalHistory(), oct.from, oct.to, "October", t => t));
    }

    [Fact]
    public void A_year_wrapped_has_no_monthly_goals()
    {
        var y = FsaWrapped.Year(2026);
        var l = FsaWrapped.Build(GoalHistory(), y.from, y.to, y.name, FsaWrapped.Year(2025).from, "2025", null, 1, i => i, i => null, t => t,
            new DateTime(2027, 1, 2, 0, 0, 0, DateTimeKind.Utc));
        Assert.DoesNotContain(l, x => x.Contains("goals"));
    }
}
