using System.Text.Json;
using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaOnTimeTests
{
    private static DateTime U(int day, int h, int m) => new(2026, 11, day, h, m, 0, DateTimeKind.Utc);

    // a real plan's times block (2026-11-29, EIDW-EKCH): est_* is SimBrief's own estimate, sched_* the booking's
    // (here a bogus 10-hour schedule, the reason the estimate is used)
    private const string Ofp = """
    {
      "fetch": { "status": "Success" },
      "origin": { "icao_code": "EIDW" }, "destination": { "icao_code": "EKCH" },
      "times": { "sched_out": "2026-11-29T16:40:00Z", "sched_off": "2026-11-29T17:00:00Z", "sched_on": "2026-11-30T02:52:00Z",
                 "sched_in": "2026-11-30T03:00:00Z", "est_out": "2026-11-29T16:40:00Z", "est_off": "2026-11-29T17:00:00Z",
                 "est_on": "2026-11-29T18:46:26Z", "est_in": "2026-11-29T18:54:26Z", "taxi_out": "00:20:00", "taxi_in": "00:08:00" }
    }
    """;

    [Fact]
    public void The_plan_uses_simbriefs_estimate_not_the_bookings_schedule()
    {
        var (plan, _) = SimBriefPlans.Parse(Ofp);
        var t = plan!.Times!;
        Assert.Equal(U(29, 16, 40), t.OutUtc);
        Assert.Equal(U(29, 17, 0), t.OffUtc);
        Assert.Equal(new DateTime(2026, 11, 29, 18, 54, 26, DateTimeKind.Utc), t.InUtc);
    }

    [Fact]
    public void Missing_takeoff_and_onblock_times_come_from_the_taxi_times()
    {
        var (plan, _) = SimBriefPlans.Parse(Ofp.Replace("\"est_off\": \"2026-11-29T17:00:00Z\",", "").Replace("\"sched_off\": \"2026-11-29T17:00:00Z\",", "")
            .Replace("\"est_in\": \"2026-11-29T18:54:26Z\",", "").Replace("\"sched_in\": \"2026-11-30T03:00:00Z\",", ""));
        Assert.Equal(U(29, 17, 0), plan!.Times!.OffUtc);
        Assert.Equal(new DateTime(2026, 11, 29, 18, 54, 26, DateTimeKind.Utc), plan.Times.InUtc);
    }

    private static FsaOnTime Flight()
    {
        var t = FsaOnTime.For("BVI0948", "EIDW", "EKCH");
        Assert.True(t.AttachPlan(new FsaPlanTimes(U(29, 16, 40), U(29, 17, 0), U(29, 18, 46), U(29, 18, 54)), "EIDW", "EKCH", U(29, 16, 0)));
        return t;
    }

    [Fact]
    public void A_late_start_made_up_in_the_air_is_on_time_and_says_so()
    {
        var t = Flight();
        Assert.Equal("Off blocks 12 minutes late.", t.OffBlocks(U(29, 16, 52)));
        t.Airborne(U(29, 17, 13));
        // reaching cruise: 17:35, 640 nm to go at 400 knots, landing 19:11 (off blocks was said, so not again)
        Assert.Equal("Schedule: airborne 13 minutes late. Expected on blocks 19:19 UTC, about 25 minutes behind schedule.",
            t.CruiseSummary(U(29, 17, 35), 640, 400));
        Assert.Null(t.CruiseSummary(U(29, 17, 50), 540, 400));   // once
        Assert.Equal(1, t.SpokenBand);       // the en-route word counts on from there
        t.Landed(U(29, 18, 50));
        // End flight at 19:06; the aircraft stopped with the brake set at 18:58: that is on blocks
        Assert.Equal("On blocks 4 minutes late. That still counts as on time, within 15 minutes. You made up 8 minutes after a late start.",
            t.OnBlocks(U(29, 19, 6), parkedSince: U(29, 18, 58)));
        var report = t.Report();
        Assert.Equal("On-time arrival: 4 minutes late.", report[0]);
        Assert.Contains("Airborne 17:13, planned 17:00: 13 minutes late. Taxi out 21 minutes, planned 20 minutes.", report);
        Assert.Contains("On blocks 18:58, planned 18:54: 4 minutes late. Block time 2 hours 6 minutes, planned 2 hours 14 minutes.", report);
    }

    [Fact]
    public void Off_blocks_before_the_plan_arrived_is_said_in_the_cruise_summary()
    {
        var t = FsaOnTime.For("BVI0948", "EIDW", "EKCH");
        Assert.Null(t.OffBlocks(U(29, 16, 52)));   // no plan yet: nothing to measure against
        t.AttachPlan(new FsaPlanTimes(U(29, 16, 40), U(29, 17, 0), U(29, 18, 46), U(29, 18, 54)), "EIDW", "EKCH", U(29, 16, 53));
        t.Airborne(U(29, 17, 13));
        Assert.StartsWith("Schedule: off blocks 12 minutes late, airborne 13 minutes late.", t.CruiseSummary(U(29, 17, 35), null, null));
    }

    [Fact]
    public void A_pause_in_the_air_is_not_counted_and_is_said_beside_the_verdict()
    {
        var t = Flight();
        t.OffBlocks(U(29, 16, 41));
        t.Airborne(U(29, 17, 1));
        // two hours five minutes paused in the air: the flight's clock stands still and the time is kept
        var c = new FsaFlightClock();
        c.Step(U(29, 17, 30), 1000, 1);
        var stood = c.Step(U(29, 18, 0), 1000, 1, frozen: true);
        c.Step(U(29, 19, 35), 1000, 1, frozen: true);
        Assert.Equal(U(29, 17, 30), stood);
        Assert.Equal(125 * 60.0, c.PausedSeconds);
        t.Clock = c;
        // the verdict is still against the SimBrief plan (on blocks planned 18:54), by the flight's own clock
        Assert.Equal("On blocks 31 minutes late, not counting 2 hours 5 minutes paused. A late arrival.", t.OnBlocks(U(29, 19, 25)));
        Assert.Contains(t.Report(), l => l.StartsWith("On blocks 19:25, planned 18:54: 31 minutes late, not counting 2 hours 5 minutes paused.", StringComparison.Ordinal));
    }

    [Fact]
    public void Without_a_pause_the_verdict_says_nothing_about_one()
    {
        var t = Flight();
        t.Clock.PausedSeconds = 4 * 60;   // under five minutes: not worth a mention
        t.OffBlocks(U(29, 16, 41));
        t.Airborne(U(29, 17, 1));
        Assert.Equal("On blocks 31 minutes late. A late arrival.", t.OnBlocks(U(29, 19, 25)));
    }

    [Fact]
    public void A_late_arrival_is_late_and_a_close_one_is_right_on_time()
    {
        var t = Flight();
        t.OffBlocks(U(29, 16, 41));
        t.Airborne(U(29, 17, 1));
        Assert.Equal("On blocks 31 minutes late. A late arrival.", t.OnBlocks(U(29, 19, 25)));
        Assert.Equal("Late arrival: 31 minutes late.", t.Report()[0]);
        Assert.Equal("right on time", FsaOnTime.Delay(-2));
        Assert.Equal("1 hour 5 minutes early", FsaOnTime.Delay(-65));
    }

    [Fact]
    public void A_plan_for_other_airports_is_not_taken_and_a_plan_from_yesterday_is_not_moved_to_today()
    {
        var t = FsaOnTime.For("BVI0948", "EIDW", "EKCH");
        Assert.False(t.AttachPlan(new FsaPlanTimes(U(29, 16, 40), U(29, 17, 0), U(29, 18, 46), U(29, 18, 54)), "EGLL", "EDDF", U(29, 16, 0)));
        Assert.Null(t.WrongDatePlanOut);
        Assert.False(t.AttachPlan(new FsaPlanTimes(U(28, 16, 40), U(28, 17, 0), U(28, 18, 46), U(28, 18, 54)), "EIDW", "EKCH", U(29, 16, 30)));
        Assert.Null(t.Plan);
        Assert.Equal(U(28, 16, 40), t.WrongDatePlanOut);
        // a new plan for today is taken, and the note goes
        Assert.True(t.AttachPlan(new FsaPlanTimes(U(29, 16, 40), U(29, 17, 0), U(29, 18, 46), U(29, 18, 54)), "EIDW", "EKCH", U(29, 16, 33)));
        Assert.Null(t.WrongDatePlanOut);
    }

    [Fact]
    public void A_plan_13_hours_away_is_not_guessed_at_but_the_pilot_is_asked_for_a_new_one()
    {
        // Andreus, 2026-12-01: planned 07:00, at 20:00 the same day. 13 hours late or 11 hours early for tomorrow's
        // cannot be told, so neither is said: the plan is left out and a new one asked for
        var t = FsaOnTime.For("BVI0948", "EIDW", "EKCH");
        Assert.False(t.AttachPlan(new FsaPlanTimes(U(29, 7, 0), U(29, 7, 20), U(29, 9, 6), U(29, 9, 14)), "EIDW", "EKCH", U(29, 20, 0)));
        Assert.Null(t.Plan);
        Assert.Equal("Your SimBrief plan departs 07:00 UTC on 29 November, 13 hours ago. For timings, generate a new SimBrief plan " +
                     "for when you are flying. Your FS Airlines booking is not affected.", FsaOnTime.WrongDateLine(t.WrongDatePlanOut!.Value, U(29, 20, 0)));
    }

    [Fact]
    public void A_plan_within_12_hours_keeps_its_own_date_either_way()
    {
        // planned for tomorrow morning, the evening before: ahead, not moved back to this morning
        var u = FsaOnTime.For("BVI0948", "EIDW", "EKCH");
        Assert.True(u.AttachPlan(new FsaPlanTimes(U(30, 7, 0), U(30, 7, 20), U(30, 9, 6), U(30, 9, 14)), "EIDW", "EKCH", U(29, 20, 0)));
        Assert.Equal("Schedule: planned off blocks 07:00 UTC, in 11 hours.", u.StatusLine(U(29, 20, 0), null, null));
        // 11 hours after this morning's plan: behind it, not moved to tomorrow
        var v = FsaOnTime.For("BVI0948", "EIDW", "EKCH");
        Assert.True(v.AttachPlan(new FsaPlanTimes(U(29, 7, 0), U(29, 7, 20), U(29, 9, 6), U(29, 9, 14)), "EIDW", "EKCH", U(29, 18, 0)));
        Assert.Equal("Schedule: planned off blocks 07:00 UTC, 11 hours ago.", v.StatusLine(U(29, 18, 0), null, null));
    }

    [Fact]
    public void En_route_a_delay_is_said_once_it_holds_for_two_checks_then_once_back_on_schedule()
    {
        var t = Flight();
        t.OffBlocks(U(29, 16, 40));
        t.Airborne(U(29, 17, 0));
        // 18:00, 480 nm to go at 400 knots: landing 19:12, 26 minutes behind the 18:46 plan
        Assert.Null(t.Progress(U(29, 18, 0), 480, 400));
        Assert.Equal("You are about 15 minutes behind schedule. Expected on blocks 19:20 UTC.", t.Progress(U(29, 18, 1), 473, 400));
        Assert.Null(t.Progress(U(29, 18, 2), 466, 400));
        // a tailwind: 18:10, 300 nm at 600 knots, landing 18:40
        Assert.Null(t.Progress(U(29, 18, 10), 300, 600));
        Assert.StartsWith("Back on schedule.", t.Progress(U(29, 18, 11), 290, 600));
        // inside 30 miles, or slow, nothing
        Assert.Null(t.Progress(U(29, 18, 40), 20, 200));
    }

    [Theory]
    [InlineData(14, 0, 0)]
    [InlineData(16, 0, 1)]
    [InlineData(12, 1, 1)]   // a 15-minute delay easing to 12 is still said as 15 (5 minutes of hysteresis)
    [InlineData(9, 1, 0)]
    [InlineData(27, 2, 2)]
    [InlineData(24, 2, 1)]
    [InlineData(-16, 0, -1)]
    public void Bands_have_hysteresis(int late, int current, int expected) => Assert.Equal(expected, FsaOnTime.BandOf(late, current));

    [Fact]
    public void The_clock_runs_with_the_sim_rate_stops_in_a_pause_and_ignores_a_jump()
    {
        var c = new FsaFlightClock();
        var start = U(29, 16, 0);
        c.Step(start, 1000, 1);
        Assert.Equal(start.AddSeconds(4), c.Step(start.AddSeconds(1), 1004, 4));       // 4 times
        Assert.Equal(start.AddSeconds(4), c.Step(start.AddSeconds(31), 1004, 1));      // paused 30 s
        Assert.Equal(start.AddSeconds(5), c.Step(start.AddSeconds(32), 90000, 1));     // the sim's time was changed
        Assert.Equal(start.AddSeconds(15), c.Step(start.AddSeconds(42), null, 1));     // no sim: real time
    }

    [Fact]
    public void The_clock_stands_still_while_the_sim_is_frozen_in_the_air_even_when_the_sim_clock_runs()
    {
        // live 2026-12-07: the A350's sim clock ran through a five-hour pause over the Atlantic
        var c = new FsaFlightClock();
        var start = U(29, 16, 0);
        c.Step(start, 1000, 1);
        Assert.Equal(start.AddSeconds(10), c.Step(start.AddSeconds(10), 1010, 1));
        Assert.Equal(start.AddSeconds(10), c.Step(start.AddSeconds(3610), 4610, 1, frozen: true));   // an hour paused
        Assert.Equal(start.AddSeconds(14), c.Step(start.AddSeconds(3611), 4614, 4));                 // moving again at 4x
    }

    [Fact]
    public void The_brief_says_where_the_flight_stands_in_a_few_words()
    {
        var t = Flight();
        Assert.Equal("off blocks planned in 10 minutes", t.Brief(U(29, 16, 30), null, null));
        t.OffBlocks(U(29, 16, 52));
        Assert.Equal("off blocks 12 minutes late", t.Brief(U(29, 16, 55), null, null));
        t.Airborne(U(29, 17, 12));
        Assert.Equal("12 minutes behind schedule", t.Brief(U(29, 18, 0), 386, 400));   // landing 18:58
        Assert.Equal("on schedule", t.Brief(U(29, 18, 0), 307, 400));                  // landing 18:46
        t.Landed(U(29, 18, 50));
        t.OnBlocks(U(29, 18, 58));
        Assert.Equal("on blocks 4 minutes late, on time", t.Brief(U(29, 19, 0), null, null));
    }

    [Fact]
    public void The_timings_list_shows_planned_against_actual_and_expected()
    {
        var t = Flight();
        Assert.Equal("Off blocks: planned 16:40, in 10 minutes", t.TimingLines(U(29, 16, 30), null, null)[0]);
        t.OffBlocks(U(29, 16, 52));
        t.Airborne(U(29, 17, 13));
        var air = t.TimingLines(U(29, 18, 0), 386, 400);   // landing 18:58
        Assert.Equal(new[]
        {
            "Off blocks: planned 16:40, actual 16:52, 12 minutes late",
            "Airborne: planned 17:00, actual 17:13, 13 minutes late",
            "Landed: planned 18:46, expected 18:58, 12 minutes late",
            "On blocks: planned 18:54, expected 19:06, 12 minutes late",
            "Taxi out: 21 minutes, planned 20 minutes",
            "Times are UTC, against your SimBrief plan.",
        }, air);
        t.Landed(U(29, 18, 50));
        t.OnBlocks(U(29, 19, 6), parkedSince: U(29, 18, 58));
        var done = t.TimingLines(U(29, 19, 10), null, null);
        Assert.Contains("On blocks: planned 18:54, actual 18:58, 4 minutes late. That still counts as on time, within 15 minutes.", done);
        Assert.Contains("Block time: 2 hours 6 minutes, planned 2 hours 14 minutes", done);
    }

    [Fact]
    public void It_survives_a_restart_as_json()
    {
        var t = Flight();
        t.OffBlocks(U(29, 16, 50));
        t.Clock.Step(U(29, 16, 50), 500, 1);
        var back = JsonSerializer.Deserialize<FsaOnTime>(JsonSerializer.Serialize(t))!;
        Assert.True(back.IsFor("BVI0948", "eidw", "EKCH"));
        Assert.Equal(t.Plan, back.Plan);
        Assert.Equal(U(29, 16, 50), back.Out);
        Assert.Equal(DateTimeKind.Utc, back.Out!.Value.Kind);
        Assert.Equal(500, back.Clock.LastSim);
    }

    [Fact]
    public void The_debrief_gets_an_on_time_section_and_an_on_time_arrival_is_a_highlight()
    {
        var r = FlightDebrief.Build(new FlightDebriefInput(Array.Empty<FlightSample>(), "EKCH", Array.Empty<NavData.Runway>(), null, null,
            Array.Empty<string>(), null, Array.Empty<FsaAirlineFlight>(), OnTime: new[] { "On-time arrival: right on time.", "Times are UTC, against your SimBrief plan." }));
        Assert.Contains(r.Sections, s => s.Title == "On time");
        Assert.Contains("On-time arrival: right on time.", r.Highlights);
    }
}

public class PlanLoadTests
{
    // the weights block of a real plan (2026-12-01, lbs): SimBrief's cargo 5,770 = 142 bags of 35 lb + 800 lb of freight
    private const string Ofp = """
    {
      "fetch": { "status": "Success" }, "params": { "units": "lbs" },
      "origin": { "icao_code": "EIDW" }, "destination": { "icao_code": "EKCH" },
      "weights": { "pax_count": "142", "bag_count": "142", "bag_weight": "35", "freight_added": "800", "cargo": "5770" }
    }
    """;

    [Fact]
    public void The_plans_cargo_is_its_freight_without_the_bags()
    {
        var (plan, _) = SimBriefPlans.Parse(Ofp);
        Assert.Equal(363, plan!.CargoKg);            // 800 lb
        Assert.Equal(2254, plan.BaggageKg);          // 4,970 lb
        var (noFreightField, _) = SimBriefPlans.Parse(Ofp.Replace("\"freight_added\": \"800\", ", ""));
        Assert.Equal(363, noFreightField!.CargoKg);  // cargo less the bags
    }

    private static FsaBookedFlight Booking(double cargoKg) => new FsaBookedFlight(
        "BVI0948", "EIDW", "EKCH", 142, 142, 0, 0, cargoKg, 1, null, null);

    [Fact]
    public void The_bookings_cargo_holds_the_packages_and_a_plan_cut_to_its_mzfw_is_said_to_be_fine()
    {
        // BVI0090 (2026-12-01): booking cargo 5,475 = cargo 75 + packages 5,400; FS Airlines' link sends 5.815 (plus 340 crew)
        var (full, _) = SimBriefPlans.Parse(Ofp.Replace("\"800\"", "\"12820\""));   // 5,815 kg of freight
        Assert.Empty(FsaPlanMatch.Differences(full!, Booking(5475), ""));
        // SimBrief trimmed it to 4,400 kg to stay at the 737-800's 62,732 kg maximum zero fuel weight
        var trimmed = SimBriefPlans.Parse(Ofp.Replace("\"800\"", "\"9700\"").Replace("\"cargo\": \"5770\"",
            "\"cargo\": \"5770\", \"est_zfw\": \"138300\", \"max_zfw\": \"138300\"")).plan!;
        Assert.True(trimmed.LimitedByMzfw);
        Assert.Empty(FsaPlanMatch.Differences(trimmed, Booking(5475), ""));   // not a mismatch: nothing to fix
        Assert.Contains("because it kept the aircraft within its maximum zero fuel weight. That is fine", FsaPlanMatch.LoadNote(trimmed, Booking(5475)));
        Assert.Null(FsaPlanMatch.LoadNote(full!, Booking(5475)));
    }

    /// <summary>
    /// BVI0090 as flown 2026-12-01 (PMDG 737-800, EGLL-GCRR): the real booking, briefing and SimBrief totals through
    /// every check. SimBrief: 152 passengers, 7.4 t of bags and freight, ZFW 62,732 kg at its 62,732 maximum. Its OFP
    /// does not split bags from freight, so both usual bag weights are tried.
    /// </summary>
    [Theory]
    [InlineData(15.9)]   // 35 lb a bag: 2,417 kg of bags, 4,983 kg of freight
    [InlineData(22.7)]   // 50 lb a bag: 3,450 kg of bags, 3,950 kg of freight
    public void Bvi0090_shows_no_discrepancy(double bagKg)
    {
        double bags = 152 * bagKg, freight = 7400 - bags;
        string json = $$"""
        {
          "fetch": { "status": "Success" }, "params": { "units": "kgs" },
          "origin": { "icao_code": "EGLL" }, "destination": { "icao_code": "GCRR" }, "aircraft": { "icaocode": "B738" },
          "weights": { "pax_count": "152", "bag_count": "152", "bag_weight": "{{bagKg.ToString(System.Globalization.CultureInfo.InvariantCulture)}}",
                       "freight_added": "{{Math.Round(freight).ToString(System.Globalization.CultureInfo.InvariantCulture)}}", "cargo": "7400",
                       "est_zfw": "62732", "max_zfw": "62732" }
        }
        """;
        var plan = SimBriefPlans.Parse(json).plan!;
        var booking = new FsaBookedFlight("BVI0090", "EGLL", "GCRR", 152, 128, 20, 4, 5475, 166017, null, null);
        Assert.Empty(FsaPlanMatch.Differences(plan, booking, "B738"));
        // a note only when SimBrief trimmed it noticeably (over 500 kg); 35 lb bags leave it within the tolerance
        Assert.Equal(Math.Abs(freight - 5475) > 500, FsaPlanMatch.LoadNote(plan, booking) != null);
        // the simulator loaded to SimBrief's 62.7 t, against the briefing's 62,732 (DOW 41,413): nothing to say
        var ready = new FsaReadyInputs("B738", "Boeing 737-800 (B738)", "B738", 0.2, "EGLL", 13400, 9860, 62700, 62732, 76100, 79016)
        { SimEmptyKg = 41413, ExpectedDowKg = 41413 };
        Assert.Empty(FsaReadyCheck.Evaluate(ready));
        // and the old way (before 1.18.0) was the 7,368 kg "cargo": bags and freight together against 5,475
        Assert.True(Math.Abs(7368 - 5475) > 500);
    }

    [Fact]
    public void Fs_airlines_link_is_left_alone_and_ours_gets_the_bookings_load()
    {
        const string fsa = "http://www.simbrief.com/system/dispatch.php?orig=EGLL&dest=GCRR&pax=152&cargo=5.815&units=KGS";
        Assert.Equal(fsa, FsaPlanMatch.WithLoad(fsa, 152, 5475));
        Assert.Equal("https://www.simbrief.com/system/dispatch.php?orig=EIDW&dest=EGKK&pax=150&cargo=2.5&units=KGS",
            FsaPlanMatch.WithLoad("https://www.simbrief.com/system/dispatch.php?orig=EIDW&dest=EGKK", 150, 2500));
    }
}
