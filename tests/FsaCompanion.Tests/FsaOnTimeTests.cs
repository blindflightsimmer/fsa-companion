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
        Assert.Null(t.Airborne(U(29, 17, 13)));   // the taxi changed nothing worth saying
        t.Landed(U(29, 18, 50));
        Assert.Equal("On blocks 4 minutes late. That still counts as on time, within 15 minutes. You made up 8 minutes after a late start.", t.OnBlocks(U(29, 18, 58)));
        var report = t.Report();
        Assert.Equal("On-time arrival: 4 minutes late.", report[0]);
        Assert.Contains("Airborne 17:13, planned 17:00: 13 minutes late. Taxi out 21 minutes, planned 20 minutes.", report);
        Assert.Contains("On blocks 18:58, planned 18:54: 4 minutes late. Block time 2 hours 6 minutes, planned 2 hours 14 minutes.", report);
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
    public void A_plan_for_other_airports_is_not_taken_and_a_plan_from_yesterday_moves_a_whole_day()
    {
        var t = FsaOnTime.For("BVI0948", "EIDW", "EKCH");
        Assert.False(t.AttachPlan(new FsaPlanTimes(U(29, 16, 40), U(29, 17, 0), U(29, 18, 46), U(29, 18, 54)), "EGLL", "EDDF", U(29, 16, 0)));
        Assert.True(t.AttachPlan(new FsaPlanTimes(U(28, 16, 40), U(28, 17, 0), U(28, 18, 46), U(28, 18, 54)), "EIDW", "EKCH", U(29, 16, 30)));
        Assert.Equal(U(29, 16, 40), t.Plan!.OutUtc);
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
    public void Freight_matching_the_cargo_and_packages_together_is_a_match()
    {
        var (plan, _) = SimBriefPlans.Parse(Ofp.Replace("\"800\"", "\"4409\""));   // 2,000 kg of freight
        Assert.Empty(FsaPlanMatch.Differences(plan!, Booking(1200), "", packagesKg: 800));
        Assert.Empty(FsaPlanMatch.Differences(plan!, Booking(2000), "", packagesKg: 800));
        var d = FsaPlanMatch.Differences(plan!, Booking(500), "", packagesKg: 300);
        Assert.Single(d);
        Assert.Contains("of packages", d[0]);
    }

    [Fact]
    public void The_link_adds_the_packages_to_fs_airlines_cargo_and_fills_what_ours_lacks()
    {
        const string fsa = "http://www.simbrief.com/system/dispatch.php?orig=EIDW&dest=EGKK&pax=161&cargo=3.238&units=KGS";
        Assert.Equal(fsa, FsaPlanMatch.WithLoad(fsa, 161, 3238, 0));
        Assert.Equal("http://www.simbrief.com/system/dispatch.php?orig=EIDW&dest=EGKK&pax=161&cargo=3.438&units=KGS",
            FsaPlanMatch.WithLoad(fsa, 161, 3238, 200));
        Assert.Equal("https://www.simbrief.com/system/dispatch.php?orig=EIDW&dest=EGKK&pax=150&cargo=2.5&units=KGS",
            FsaPlanMatch.WithLoad("https://www.simbrief.com/system/dispatch.php?orig=EIDW&dest=EGKK", 150, 2500, 0));
    }
}
