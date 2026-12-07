using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class SimBriefPlanTests
{
    // the shape of a real json=v2 answer (2026-11-28), trimmed: times are ISO strings, numbers are strings,
    // an empty field is {} and the weights are in the plan's units
    private const string Ofp = """
    {
      "fetch": { "userid": "1", "static_id": {}, "status": "Success" },
      "params": { "time_generated": "2026-11-23T19:52:40Z", "units": "lbs" },
      "general": { "icao_airline": "BVI", "flight_number": "2DW", "route": "NELA6A AOSTA DCT ORSUD", "route_distance": "862", "initial_altitude": "34000" },
      "origin": { "icao_code": "LIMC" },
      "destination": { "icao_code": "EIDW" },
      "aircraft": { "icaocode": "A20N", "name": "A320-251N", "reg": "G-INEO" },
      "times": { "sched_out": "2026-11-23T20:25:00Z", "sched_in": "2026-11-23T23:05:00Z", "sched_block": "02:40:00" },
      "weights": { "pax_count": "180", "cargo": "5159" }
    }
    """;

    [Fact]
    public void A_plan_is_read_with_utc_times_and_cargo_in_kilograms()
    {
        var (plan, error) = SimBriefPlans.Parse(Ofp);
        Assert.Null(error);
        Assert.NotNull(plan);
        Assert.Equal("BVI2DW", plan!.Callsign);
        Assert.Equal(("LIMC", "EIDW"), (plan.Origin, plan.Destination));
        Assert.Equal("A20N", plan.AircraftIcao);
        Assert.Equal(2025, plan.DepTimeUtc);
        Assert.Equal(2305, plan.ArrTimeUtc);
        Assert.Equal(160, plan.BlockMinutes);
        Assert.Equal(180, plan.Passengers);
        Assert.Equal(2340, plan.CargoKg);   // 5,159 lb
        Assert.Equal(862, plan.DistanceNm);
        Assert.Equal(new DateTime(2026, 11, 23, 19, 52, 40, DateTimeKind.Utc), plan.GeneratedUtc);
    }

    [Fact]
    public void Unix_times_from_the_older_format_are_read_too()
    {
        string json = Ofp.Replace("\"2026-11-23T20:25:00Z\"", "\"1795465500\"");   // 2026-11-23 20:25 UTC
        Assert.Equal(2025, SimBriefPlans.Parse(json).plan!.DepTimeUtc);
    }

    [Fact]
    public void An_unknown_username_says_so()
    {
        var (plan, error) = SimBriefPlans.Parse("""{ "fetch": { "status": "Error: Unknown UserID" } }""");
        Assert.Null(plan);
        Assert.Contains("does not know that username", error);
    }

    [Fact]
    public void Something_that_is_not_json_is_refused_politely() =>
        Assert.NotNull(SimBriefPlans.Parse("<html>down for maintenance</html>").error);
}

public class FsaPlanMatchTests
{
    private static FsaRoute R(int id, string number, string dep, string arr, int depTime) =>
        new(id, number, dep, "", arr, "", depTime, depTime + 100, 16, "1234567", 97, 0, 0, "-1");

    private static SimBriefPlan Plan(string o = "LIMC", string d = "EIDW", int dep = 2025, int pax = 180, double cargo = 2340, string icao = "A20N") =>
        new("BVI", "2DW", o, d, "", icao, "", "", dep, dep + 240, 160, pax, cargo, 862, 34000, null);

    [Fact]
    public void A_plan_matches_by_airports_never_by_its_callsign()
    {
        var routes = new[] { R(1, "BVI2DW", "LIMC", "LFPG", 900), R(2, "BVI1803", "LIMC", "EIDW", 1100), R(3, "BVI0001", "EIDW", "LIMC", 900) };
        var m = FsaPlanMatch.ScheduledFlights(Plan(), routes);
        Assert.Equal(new[] { "BVI1803" }, m.Select(r => r.Number));
    }

    [Fact]
    public void Several_flights_on_the_route_start_with_the_one_nearest_the_plans_time()
    {
        var routes = new[] { R(1, "BVI0100", "LIMC", "EIDW", 700), R(2, "BVI0200", "LIMC", "EIDW", 2100), R(3, "BVI0300", "LIMC", "EIDW", 130) };
        // 20:25: 21:00 is 35 minutes away, 01:30 is 5 h 05 across midnight, 07:00 is 10 h 35
        Assert.Equal(new[] { "BVI0200", "BVI0300", "BVI0100" }, FsaPlanMatch.ScheduledFlights(Plan(), routes).Select(r => r.Number));
    }

    [Fact]
    public void A_matching_plan_and_booking_have_no_differences()
    {
        var b = new FsaBookedFlight("BVI1803", "LIMC", "EIDW", 177, 177, 0, 0, 2100, 1, null, null);
        Assert.Empty(FsaPlanMatch.Differences(Plan(), b, "A20N"));
    }

    [Fact]
    public void Loads_and_type_that_change_the_fuel_are_differences()
    {
        var b = new FsaBookedFlight("BVI1803", "LIMC", "EIDW", 148, 148, 0, 0, 5845, 1, null, null);
        var d = FsaPlanMatch.Differences(Plan(), b, "A320");
        Assert.Equal(3, d.Count);
        Assert.Contains(d, x => x.Contains("A320"));
        Assert.Contains(d, x => x.Contains("the booking has 148."));
        Assert.Contains(d, x => x.Contains("5,845 kg"));
    }

    [Fact]
    public void A_plan_with_only_bags_says_the_baggage_is_not_freight_and_what_to_enter()
    {
        // EGLL-KLAX A35K, 2026-12-07: SimBrief's OFP said "Baggage 19,511 lbs" while the ready list said the plan had
        // no freight, which read as a contradiction; the booking had 367 passengers and 29,886 kg of freight
        var plan = Plan("EGLL", "KLAX", pax: 354, cargo: 0, icao: "A35K") with { BaggageKg = 8850 };
        var b = new FsaBookedFlight("BVI3485", "EGLL", "KLAX", 367, 367, 0, 0, 29886, 1, null, null);
        var d = FsaPlanMatch.Differences(plan, b, "A35K");
        Assert.Equal(2, d.Count);
        Assert.Equal("The SimBrief plan has 354 passengers; the booking has 367. In SimBrief, set 367 passengers.", d[0]);
        Assert.Equal("The SimBrief plan has no freight: its 8,850 kg of baggage is the passengers' bags. " +
                     "The booking has 29,886 kg of freight, packages included. In SimBrief, enter 29,886 kg in Freight.", d[1]);
    }

    [Fact]
    public void A_booking_with_no_freight_asks_for_freight_zero()
    {
        var b = new FsaBookedFlight("BVI1803", "LIMC", "EIDW", 180, 180, 0, 0, 0, 1, null, null);
        Assert.Equal(new[] { "The SimBrief plan has 2,340 kg of freight, not counting the passengers' bags. The booking has no freight. In SimBrief, set Freight to 0." },
            FsaPlanMatch.Differences(Plan(), b, "A20N"));
    }

    private const string FsaA35kLink = "http://www.simbrief.com/system/dispatch.php?airline=BVI&fltnum=3485&orig=EGLL&dest=KLAX&type=A35K&pax=367&cargo=29.886&units=KGS";

    [Fact]
    public void The_link_names_the_pilots_own_airframe_and_uses_their_units()
    {
        // 2026-12-07: "type=A35K" left passengers and freight on Auto; the pilot's airframe id filled both in,
        // and the pilot plans in pounds, which FS Airlines' "units=KGS" had switched off
        Assert.Equal("http://www.simbrief.com/system/dispatch.php?airline=BVI&fltnum=3485&orig=EGLL&dest=KLAX&type=347385_1734345584724&pax=367&cargo=65.887&units=LBS&navlog=1",
            FsaPlanMatch.WithPilotSetup(FsaA35kLink, "347385_1734345584724", true));
        Assert.Equal(FsaA35kLink.Replace("type=A35K", "type=347385_1734345584724") + "&navlog=1", FsaPlanMatch.WithPilotSetup(FsaA35kLink, "347385_1734345584724", false));
        // the navlog is asked for whatever else is known (the dispatch page's defaults turned it off)
        Assert.Equal(FsaA35kLink + "&navlog=1", FsaPlanMatch.WithPilotSetup(FsaA35kLink, null, null));
        Assert.Equal(FsaA35kLink + "&navlog=1", FsaPlanMatch.WithPilotSetup(FsaA35kLink + "&navlog=0", null, null));
    }

    [Theory]
    [InlineData("DOGAL NATB MALOT", true)]
    [InlineData("CPT L9 KENET UN14 PACOTS KATCH", true)]
    [InlineData("CPT L9 KENET UL9 STU", false)]
    [InlineData("NATAL1A DCT XYZ", false)]
    public void Routes_on_daily_tracks_are_found(string route, bool daily) => Assert.Equal(daily, FsaPlanMatch.HasDailyTrack(route));

    [Fact]
    public void A_freighter_airframe_is_never_named_for_a_passenger_booking()
    {
        var mine = new SimBriefMyAirframes();
        mine.Learn(Plan("EGLL", "EDDF", icao: "A333") with { AirframeId = "347385_9", AirframePassengers = 0 });   // the A330-300F
        Assert.Null(SimBriefMyAirframes.Pick("A333", mine, Array.Empty<SimBriefAirframeRef>()));
        Assert.Equal("347385_9", SimBriefMyAirframes.Pick("A333", mine, Array.Empty<SimBriefAirframeRef>(), freight: true));
        mine.Learn(Plan("EGLL", "EDDF", icao: "A333") with { AirframeId = "347385_5", AirframePassengers = 277 });
        Assert.Equal("347385_5", SimBriefMyAirframes.Pick("A333", mine, Array.Empty<SimBriefAirframeRef>()));
        Assert.Equal("347385_9", SimBriefMyAirframes.Pick("A333", mine, Array.Empty<SimBriefAirframeRef>(), freight: true));
        // the public list: iniBuilds' passenger and freighter A333s; a passenger booking gets the one with seats
        var none = new SimBriefMyAirframes { Accounts = { "347385" } };
        var listed = new[] { new SimBriefAirframeRef("347385_1", "A333", DateTime.MinValue, 277), new SimBriefAirframeRef("347385_2", "A333", DateTime.MinValue, 0) };
        Assert.Equal("347385_1", SimBriefMyAirframes.Pick("A333", none, listed));
        Assert.Equal("347385_2", SimBriefMyAirframes.Pick("A333", none, listed, freight: true));
    }

    [Fact]
    public void The_link_unit_follows_the_pilots_setting_over_a_kilogram_plan()
    {
        Assert.True(FsaPlanMatch.LinkPounds("lbs", false, false));    // a plan made from FS Airlines' KGS link does not win
        Assert.False(FsaPlanMatch.LinkPounds("kg", true, true));
        Assert.True(FsaPlanMatch.LinkPounds("account", true, false));
        Assert.False(FsaPlanMatch.LinkPounds("account", null, false));
    }

    [Fact]
    public void A_new_type_finds_the_pilots_airframe_from_any_earlier_plan()
    {
        // the latest plan was an A330: the A350-1000 airframe is remembered from an earlier plan, or is the one
        // A35K in SimBrief's list from an account the pilot plans with (347385 = iniBuilds, who publish G-KXWB)
        var mine = new SimBriefMyAirframes();
        Assert.True(mine.Learn(Plan("EGLL", "EDDF", icao: "A20N") with { AirframeId = "347385_42", PlansInPounds = true }));
        Assert.Equal(new[] { "347385" }, mine.Accounts);
        var listed = new[]
        {
            new SimBriefAirframeRef("347385_1734345584724", "A35K", new DateTime(2026, 10, 27)),
            new SimBriefAirframeRef("999_5", "A35K", new DateTime(2026, 12, 1)),
            new SimBriefAirframeRef("347385_10", "A333", new DateTime(2025, 1, 1)),
            new SimBriefAirframeRef("347385_11", "A333", new DateTime(2025, 1, 2)),
        };
        Assert.Equal("347385_1734345584724", SimBriefMyAirframes.Pick("A35K", mine, listed));
        Assert.Equal("347385_42", SimBriefMyAirframes.Pick("a20n", mine, listed));
        Assert.Null(SimBriefMyAirframes.Pick("A333", mine, listed));   // passenger or freighter: not guessed
        Assert.Null(SimBriefMyAirframes.Pick("B738", mine, listed));   // none of that type: SimBrief's default
        // once planned, the pilot's own choice of A330-300 is remembered
        mine.Learn(Plan("EGLL", "EDDF", icao: "A333") with { AirframeId = "347385_11" });
        Assert.Equal("347385_11", SimBriefMyAirframes.Pick("A333", mine, listed));
        Assert.Equal("", SimBriefMyAirframes.PrefixOf("A35K"));   // a SimBrief default airframe teaches no account
    }

    [Fact]
    public void The_public_list_gives_only_airframes_of_accounts_the_pilot_plans_with()
    {
        using var doc = System.Text.Json.JsonDocument.Parse("""
            {"A35K":{"airframes":[
              {"airframe_internal_id":"A35K","airframe_icao":"A35K","modified_time":"2025-02-26T20:35:59Z"},
              {"airframe_internal_id":"347385_1734345584724","airframe_icao":"A35K","modified_time":"2026-10-27T11:22:56Z"},
              {"airframe_internal_id":"12_3","airframe_icao":"A35K","modified_time":"2026-10-27T11:22:56Z"}]}}
            """);
        var found = SimBriefMyAirframes.ParseListed(doc.RootElement, new[] { "347385" });
        Assert.Equal(new SimBriefAirframeRef("347385_1734345584724", "A35K", new DateTime(2026, 10, 27, 11, 22, 56, DateTimeKind.Utc)), Assert.Single(found));
    }

    [Fact]
    public void A_plan_for_another_flight_says_only_that()
    {
        var b = new FsaBookedFlight("BVI3479", "KBOS", "CYHZ", 148, 148, 0, 0, 5845, 1, null, null);
        Assert.Equal(new[] { "Your latest SimBrief plan is LIMC to EIDW, not KBOS to CYHZ." }, FsaPlanMatch.Differences(Plan(), b, "A320"));
    }

    [Fact]
    public void A_new_route_takes_the_websites_next_number_and_the_schedules_defaults()
    {
        var r = FsaPlanMatch.NewRoute(Plan(), new FsaRouteForm("BVI3480", []));
        Assert.Equal("BVI3480", r.Number);
        Assert.Equal(("LIMC", "EIDW", 2025, 2265), (r.Dep, r.Arr, r.DepTime, r.ArrTime));
        Assert.Equal("1234567", r.Days);
        Assert.Null(r.AircraftTypeId);
        Assert.Equal(16, r.SimRate);
        Assert.Null(r.Price);
    }

    [Theory]
    [InlineData("0930", 930)]
    [InlineData("930", 930)]
    [InlineData("09:30", 930)]
    [InlineData("2359", 2359)]
    [InlineData("2400", -1)]
    [InlineData("1260", -1)]
    [InlineData("", -1)]
    [InlineData("9", -1)]
    public void Times_are_read_as_the_website_wants_them(string text, int expected) =>
        Assert.Equal(expected, FsaPlanMatch.ParseTime(text));

    [Fact]
    public void A_good_route_passes_and_each_website_limit_is_checked()
    {
        var ok = new FsaNewRoute("BVI3480", "KBOS", "CYHZ", 1500, 1610, "1234567", "", "", "", null, 16, null);
        Assert.Null(FsaPlanMatch.Validate(ok));
        Assert.NotNull(FsaPlanMatch.Validate(ok with { Number = "BVI34800" }));
        Assert.NotNull(FsaPlanMatch.Validate(ok with { Arr = "KBOS" }));
        Assert.NotNull(FsaPlanMatch.Validate(ok with { DepTime = -1 }));
        Assert.NotNull(FsaPlanMatch.Validate(ok with { Days = "" }));
        Assert.NotNull(FsaPlanMatch.Validate(ok with { Remarks = new string('x', 51) }));
        Assert.NotNull(FsaPlanMatch.Validate(ok with { Price = 0 }));
    }
}

public class FsaRouteInsertParserTests
{
    // trimmed from the live Insert Route page (2026-11-28)
    private const string Form = """
    <div id="MainText"><h2>Insert Route</h2>
    <form method="post" action="index.php?status=route_insert&status2=logged&va=47011&p=107385">
    <input type="text" name="number" size="7" maxlength="7" value="BVI3479">
    <input id="dep" type="text" name="dep" size="7" maxlength="7" value="EDDM">
    <input type='checkbox' name='aircraft[]' value='-1' id='allaircraft'
             onclick="allAircraft(this.value)"  > All Aircraft<br>
        <div id=acdb_selector  ><input type='checkbox' name='aircraft[]' value='851'  > Airbus   A220-100<br><input type='checkbox' name='aircraft[]' value='1'  > Airbus A320-200<br>
    <input type="submit" name="valider" value="Insert Route">
    </form></div>
    """;

    private const string PriceStep = """
    <div id="MainText"> <h2>Insert Route</h2> <form method="post" action="index.php?status=route_insert&status2=logged&va=47011&p=107385">
    <p class="c">Please choose a ticket price<br> <input type="text" name="price" size="3" maxlength="4" value="97">v$
    <input type="hidden" name="airline" value="BVI virtual"> <input type="hidden" name="va_id" value="47011">
    <input type="hidden" name="dep" value="KBOS"> <input type="hidden" name="arr" value="CYHZ">
    <input type="hidden" name="days" value="1234567"> <input type="hidden" name="number" value="BVI3479">
    <input type="submit" name="valider" value="Insert"> </form>
    """;

    [Fact]
    public void The_form_gives_the_next_number_and_the_aircraft_types()
    {
        var f = FsaRouteInsertParser.ParseForm(Form);
        Assert.NotNull(f);
        Assert.Equal("BVI3479", f!.SuggestedNumber);
        Assert.Equal(new[] { (851, "Airbus A220-100"), (1, "Airbus A320-200") }, f.AircraftTypes);
    }

    [Fact]
    public void A_page_without_the_form_means_the_pilot_may_not_add_routes() =>
        Assert.Null(FsaRouteInsertParser.ParseForm("<div id=\"MainText\"><h2>Access denied</h2></div>"));

    [Fact]
    public void Step_one_sends_what_the_websites_own_form_sends()
    {
        var f = FsaRouteInsertParser.Step1Fields(new FsaNewRoute("bvi3479", "kbos", "cyhz", 900, 1010, "135", "", "", "", null, 16, null));
        string Get(string k) => f.Single(x => x.Key == k).Value;
        Assert.Equal("BVI3479", Get("number"));
        Assert.Equal("KBOS", Get("dep"));
        Assert.Equal("0900", Get("deptime"));
        Assert.Equal("1010", Get("arrtime"));
        Assert.Equal(new[] { "days_mo", "days_we", "days_fr" }, f.Where(x => x.Key.StartsWith("days_")).Select(x => x.Key));
        Assert.Equal("-1", Get("aircraft[]"));
        Assert.Equal("-1", Get("fleets[]"));
        Assert.Equal("Insert Route", Get("valider"));
    }

    [Fact]
    public void No_limits_send_the_ticked_no_limit_boxes_and_limits_send_the_values()
    {
        var none = FsaRouteInsertParser.Step1Fields(new FsaNewRoute("X1", "KBOS", "CYHZ", 900, 1010, "1", "", "", "", null, 16, null));
        Assert.Contains(none, x => x.Key == "limit_pax_ch" && x.Value == "on");
        Assert.Contains(none, x => x.Key == "limit_cargo_ch" && x.Value == "on");
        Assert.DoesNotContain(none, x => x.Key is "limit_pax" or "limit_cargo");
        var limited = FsaRouteInsertParser.Step1Fields(new FsaNewRoute("X1", "KBOS", "CYHZ", 900, 1010, "1", "", "", "", null, 16, null, 300, 8000));
        Assert.Equal("300", limited.Single(x => x.Key == "limit_pax").Value);
        Assert.Equal("8000", limited.Single(x => x.Key == "limit_cargo").Value);
        Assert.DoesNotContain(limited, x => x.Key is "limit_pax_ch" or "limit_cargo_ch");
        Assert.Null(FsaPlanMatch.Validate(new FsaNewRoute("X1", "KBOS", "CYHZ", 900, 1010, "1", "", "", "", null, 16, null, 300, 8000)));
        Assert.NotNull(FsaPlanMatch.Validate(new FsaNewRoute("X1", "KBOS", "CYHZ", 900, 1010, "1", "", "", "", null, 16, null, -1)));
        Assert.NotNull(FsaPlanMatch.Validate(new FsaNewRoute("X1", "KBOS", "CYHZ", 900, 1010, "1", "", "", "", null, 16, null, 0)));   // 0 may read as no limit
    }

    [Fact]
    public void A_limit_step_2_did_not_carry_back_stops_the_insert()
    {
        var r = new FsaNewRoute("X1", "KBOS", "CYHZ", 900, 1010, "1", "", "", "", null, 16, null, 300, 8000);
        Assert.Null(FsaRouteInsertParser.EchoMismatch(r, new Dictionary<string, string> { ["dep"] = "KBOS", ["limit_pax"] = "300", ["limit_cargo"] = "8000" }));
        Assert.Equal("passenger limit", FsaRouteInsertParser.EchoMismatch(r, new Dictionary<string, string> { ["limit_pax"] = "0", ["limit_cargo"] = "8000" }));
        Assert.Equal("passenger limit and cargo limit", FsaRouteInsertParser.EchoMismatch(r, new Dictionary<string, string> { ["dep"] = "KBOS" }));
        var none = r with { PaxLimit = null, CargoLimitKg = null };
        Assert.Null(FsaRouteInsertParser.EchoMismatch(none, new Dictionary<string, string> { ["dep"] = "KBOS" }));
    }

    [Fact]
    public void One_aircraft_type_is_sent_instead_of_all() =>
        Assert.Equal("1", FsaRouteInsertParser.Step1Fields(new FsaNewRoute("X1", "KBOS", "CYHZ", 900, 1010, "1", "", "", "", 1, 16, null))
            .Single(x => x.Key == "aircraft[]").Value);

    [Fact]
    public void The_price_step_carries_every_value_and_the_standard_price()
    {
        var step = FsaRouteInsertParser.PriceStep(PriceStep);
        Assert.NotNull(step);
        Assert.Equal(97, step!.Value.standardPrice);
        Assert.Equal("KBOS", step.Value.fields["dep"]);
        Assert.Equal("BVI3479", step.Value.fields["number"]);
        Assert.False(step.Value.fields.ContainsKey("price"));
    }

    [Fact]
    public void Flight_added_is_success() =>
        Assert.True(FsaRouteInsertParser.Added("<div id=\"MainText\"><h2>Insert Route</h2> Flight added <a>continue</a></div>"));
}

public class PlanInSimBriefLinkTests
{
    private static SimBriefPlan Plan(string o, string d, string route, int dep) =>
        new("BVI", "2DW", o, d, route, "A20N", "A320neo", "G-INEO", dep, -1, 0, 180, 0, 0, 0, null);

    private const string FsaLink = "http://www.simbrief.com/system/dispatch.php?airline=BVI&fltnum=1234&orig=EIDW&dest=EGKK&deph=9&depm=0&pax=150";

    [Fact]
    public void A_matching_plan_fills_in_its_route_and_departure_time()
    {
        string url = FsaPlanMatch.WithPlanRouteAndTime(FsaLink, Plan("EIDW", "EGKK", "LIFFY UL975 WAL", 1435), "EIDW", "EGKK", out bool used);
        Assert.True(used);
        Assert.Contains("route=LIFFY%20UL975%20WAL", url);
        Assert.Contains("deph=14", url);
        Assert.Contains("depm=35", url);
        Assert.DoesNotContain("deph=9", url);
        Assert.Contains("pax=150", url);       // the booking's loads stay
        Assert.Contains("fltnum=1234", url);
    }

    [Fact]
    public void A_plan_for_another_date_gives_its_route_but_a_departure_30_minutes_from_now_with_todays_date()
    {
        var old = Plan("EIDW", "EGKK", "LIFFY UL975 WAL", 700) with
        {
            Times = new FsaPlanTimes(new DateTime(2026, 12, 1, 7, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 1, 7, 20, 0, DateTimeKind.Utc),
                new DateTime(2026, 12, 1, 8, 20, 0, DateTimeKind.Utc), new DateTime(2026, 12, 1, 8, 30, 0, DateTimeKind.Utc)),
        };
        string url = FsaPlanMatch.WithPlanRouteAndTime(FsaLink, old, "EIDW", "EGKK", out bool used, new DateTime(2026, 12, 1, 20, 2, 0, DateTimeKind.Utc));
        Assert.True(used);
        Assert.Contains("route=LIFFY%20UL975%20WAL", url);
        Assert.Contains("date=01DEC26", url);
        Assert.Contains("deph=20", url);
        Assert.Contains("depm=35", url);
        Assert.DoesNotContain("deph=7", url);
        Assert.DoesNotContain("deph=9", url);

        // the same plan seen within 12 hours keeps its own time, and no date is sent
        string same = FsaPlanMatch.WithPlanRouteAndTime(FsaLink, old, "EIDW", "EGKK", out _, new DateTime(2026, 12, 1, 6, 0, 0, DateTimeKind.Utc));
        Assert.Contains("deph=7", same);
        Assert.DoesNotContain("date=", same);
    }

    [Fact]
    public void A_new_plan_departs_30_minutes_from_now_rounded_up_to_5_minutes_even_past_midnight()
    {
        Assert.Equal(new DateTime(2026, 12, 1, 20, 35, 0), FsaPlanMatch.NewPlanDeparture(new DateTime(2026, 12, 1, 20, 2, 0, DateTimeKind.Utc)));
        Assert.Equal(new DateTime(2026, 12, 1, 20, 30, 0), FsaPlanMatch.NewPlanDeparture(new DateTime(2026, 12, 1, 20, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(new DateTime(2026, 12, 2, 0, 5, 0), FsaPlanMatch.NewPlanDeparture(new DateTime(2026, 12, 1, 23, 33, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void A_plan_for_other_airports_leaves_the_link_alone()
    {
        string url = FsaPlanMatch.WithPlanRouteAndTime(FsaLink, Plan("LIMC", "EIDW", "NELA6A", 2025), "EIDW", "EGKK", out bool used);
        Assert.False(used);
        Assert.Equal(FsaLink, url);
    }

    [Fact]
    public void No_plan_leaves_the_link_alone()
    {
        Assert.Equal(FsaLink, FsaPlanMatch.WithPlanRouteAndTime(FsaLink, null, "EIDW", "EGKK", out bool used));
        Assert.False(used);
    }

    [Fact]
    public void A_plan_without_a_route_still_gives_its_time_and_keeps_no_empty_route()
    {
        string url = FsaPlanMatch.WithPlanRouteAndTime(FsaLink, Plan("eidw", "egkk", "", 805), "EIDW", "EGKK", out bool used);
        Assert.True(used);
        Assert.DoesNotContain("route=", url);
        Assert.Contains("deph=8", url);
        Assert.Contains("depm=5", url);
    }
}
