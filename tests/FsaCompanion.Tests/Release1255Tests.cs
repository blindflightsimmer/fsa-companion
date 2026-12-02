using System.Text.Json;
using FsaCompanion.NavData;
using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>1.25.5: schedule updates spaced and averaged, the ATC runway first, packages within the maximum zero
/// fuel weight, and the earnings estimate.</summary>
public class ScheduleUpdateSpacingTests
{
    private static DateTime U(int day, int h, int m) => new(2026, 11, day, h, m, 0, DateTimeKind.Utc);

    private static FsaOnTime Flight()
    {
        var t = FsaOnTime.For("BVI0948", "EIDW", "EKCH");
        Assert.True(t.AttachPlan(new FsaPlanTimes(U(29, 16, 40), U(29, 17, 0), U(29, 18, 46), U(29, 18, 54)), "EIDW", "EKCH", U(29, 16, 0)));
        t.OffBlocks(U(29, 16, 40));
        t.Airborne(U(29, 17, 0));
        return t;
    }

    [Fact]
    public void A_held_back_update_is_not_lost_it_is_said_once_the_spacing_allows()
    {
        var t = Flight();
        Assert.Null(t.Progress(U(29, 18, 0), 480, 400, mayAnnounce: false));   // first check: a candidate
        Assert.Null(t.Progress(U(29, 18, 1), 473, 400, mayAnnounce: false));   // confirmed, but held back
        Assert.Null(t.Progress(U(29, 18, 2), 466, 400, mayAnnounce: false));
        Assert.Equal("You are about 15 minutes behind schedule. Expected on blocks 19:20 UTC.", t.Progress(U(29, 18, 3), 459, 400, mayAnnounce: true));
        Assert.Null(t.Progress(U(29, 18, 4), 452, 400, mayAnnounce: true));    // said once
    }

    [Fact]
    public void Spacing_counts_real_minutes_and_zero_is_off()
    {
        var at = new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);
        Assert.True(FsaScheduleSpacing.MayAnnounce(null, at, 30));
        Assert.False(FsaScheduleSpacing.MayAnnounce(at, at.AddMinutes(29), 30));
        Assert.True(FsaScheduleSpacing.MayAnnounce(at, at.AddMinutes(30), 30));
        Assert.False(FsaScheduleSpacing.MayAnnounce(at, at.AddMinutes(45), 60));
        Assert.False(FsaScheduleSpacing.MayAnnounce(null, at, 0));
    }

    [Fact]
    public void Ground_speed_is_averaged_over_minutes_and_a_gust_barely_moves_it()
    {
        var s = new FsaAveragedSpeed();
        var at = new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);
        Assert.Null(s.Add(at, 480));
        for (int m = 1; m < 5; m++) Assert.Null(s.Add(at.AddMinutes(m), 480));   // under 5 minutes of samples
        Assert.Equal(480, s.Add(at.AddMinutes(5), 480));
        double? withGust = s.Add(at.AddMinutes(6), 540);
        Assert.InRange(withGust!.Value, 480, 490);                                 // one 60-knot gust: under 10 knots
        Assert.Equal(withGust, s.Add(at.AddMinutes(6.5), null));                   // a missing sample is not a zero
        // samples older than 10 minutes drop out: at 12 minutes only those from 2 minutes on count
        double? later = s.Add(at.AddMinutes(12), 500);
        Assert.NotNull(later);
        Assert.InRange(later!.Value, 480, 500);
        // after a gap longer than the window, the average starts again
        Assert.Null(s.Add(at.AddMinutes(25), 500));
        s.Clear();
        Assert.Null(s.Add(at.AddMinutes(18), 500));
    }
}

public class AtcRunwayTests
{
    [Theory]
    [InlineData("16R", "16R")]
    [InlineData("06L", "6L")]
    [InlineData("RWY 06 LEFT", "6L")]
    [InlineData("27", "27")]
    [InlineData("36C", "36C")]
    [InlineData("37", "")]
    [InlineData("0", "")]
    [InlineData("ILS", "")]
    public void Designators_are_cleaned(string raw, string clean) => Assert.Equal(clean, FsaAtcRunways.Clean(raw));

    [Fact]
    public void SayIntentions_arrival_runways_are_read_for_the_airport_asked_for()
    {
        var root = JsonDocument.Parse("""
        { "flight_details": {
            "departure_wx": { "airport": "EGLL", "active_runways_arriving": "27L", "active_runways_departing": "27R" },
            "arrival_wx": { "airport": "LSZH", "active_runways_arriving": "14,16", "active_runways_departing": "28" },
            "api_key": "never read" } }
        """).RootElement;
        Assert.Equal(new[] { "14", "16" }, FsaAtcRunways.FromSayIntentions(root, "LSZH"));
        Assert.Equal(new[] { "27L" }, FsaAtcRunways.FromSayIntentions(root, "egll"));
        Assert.Empty(FsaAtcRunways.FromSayIntentions(root, "KSEA"));
        Assert.Equal(new[] { "16L", "16R" }, FsaAtcRunways.SplitList("16L / 16R"));
        Assert.Equal(new[] { "4R", "4L" }, FsaAtcRunways.SplitList("04R and 04L"));
    }

    [Theory]
    [InlineData("KSEA ATIS INFO B. ILS RWY 16R APCH IN USE. DEPTG RWY 16L.", "", "16R")]
    [InlineData("DEP RWY 34L ARR RWY 34R", "", "34R")]
    [InlineData("LANDING RUNWAY 27L, DEPARTING RUNWAY 27R. QNH 1013", "", "27L")]
    [InlineData("RWY 22 IN USE. RWY 22 5/5/5.", "", "22")]
    [InlineData("SIMUL ILS APCHS IN USE RWYS 27L AND 28R.", "", "27L,28R")]
    [InlineData("EXPECT ILS APPROACH RUNWAY 22 LEFT. TRANSITION LEVEL 70", "", "22L")]
    [InlineData("RWY 25C IN USE", "arrival", "25C")]
    [InlineData("RWY 25C IN USE", "departure", "")]
    [InlineData("VISIBILITY 10 KM. TEMPERATURE 12. QNH 1013", "", "")]
    public void A_VATSIM_ATIS_gives_its_arrival_runways(string text, string kind, string expected)
    {
        var want = expected.Length == 0 ? Array.Empty<string>() : expected.Split(',');
        Assert.Equal(want, FsaAtcRunways.FromAtisText(text, kind));
    }

    [Fact]
    public void Only_runways_the_airport_has_are_used_and_the_wind_chooses_between_parallels()
    {
        static Runway R(string id, double hdg, double len, bool ils = true) => new() { RunwayID = id, Heading = hdg, Length = len, ILSFreq = ils ? 110.3 : 0, ILSHasGlideslope = ils };
        var runways = new List<Runway> { R("16L", 163, 11900), R("16C", 163, 9400), R("16R", 163, 8500), R("34R", 343, 11900) };
        var atc = FsaAtcRunways.Match(runways, new[] { "16R", "17" });   // 17 is not there
        Assert.Single(atc);
        Assert.Equal("16R", atc[0].RunwayID);
        // the wind alone would take the longest ILS runway of the parallels, 16L: the reason the ATIS comes first
        Assert.Equal("16L", FsaRunwayPicker.Pick(runways, (160, 12))!.Value.runway.RunwayID);
    }
}

public class PackageRoomTests
{
    private static readonly FsaAirframeWeights A20N = new("A20N", 44340, 64300, 104, "SimBrief's A20N");

    [Fact]
    public void The_room_is_the_maximum_less_the_bookings_zero_fuel_weight_and_a_margin()
    {
        Assert.Equal(64300 - 61000 - FsaPayloadRoom.MarginKg, FsaPayloadRoom.Room(A20N, 61000, 180, 2000));
        Assert.Equal(-FsaPayloadRoom.MarginKg - 400, FsaPayloadRoom.Room(A20N, 64700, 180, 2000));   // already over
        // no briefing: SimBrief's own sum, empty + passengers with bags + the booking's cargo
        Assert.Equal(64300 - (44340 + 150 * 104 + 3000) - FsaPayloadRoom.MarginKg, FsaPayloadRoom.Room(A20N, null, 150, 3000));
        Assert.Null(FsaPayloadRoom.Room(null, 61000, 180, 0));
        Assert.Null(FsaPayloadRoom.Room(A20N with { OewKg = 0 }, null, 180, 0));
    }

    [Fact]
    public void Over_the_maximum_is_said_with_by_how_much_and_within_it_nothing()
    {
        Assert.Null(FsaPayloadRoom.OverLine(A20N, 64300));
        Assert.Null(FsaPayloadRoom.OverLine(A20N, null));
        string line = FsaPayloadRoom.OverLine(A20N, 65500)!;
        Assert.Contains("over the maximum zero fuel weight", line);
        Assert.Contains("SimBrief's A20N", line);
    }

    [Fact]
    public void Over_the_maximum_says_how_much_is_packages_and_offers_unloading_only_when_it_helps()
    {
        // B752 2026-12-02: 1,814 kg over with one 181 kg package; unloading cannot fix it
        string small = FsaPayloadRoom.OverLine(A20N, 65500, 181)!;
        Assert.Contains("only", small);
        Assert.Contains("still leave it", small);
        Assert.Contains("Load the aircraft to its maximum", small);
        Assert.DoesNotContain("brings it within", small);
        string enough = FsaPayloadRoom.OverLine(A20N, 65500, 2000)!;
        Assert.Contains("brings it within the maximum", enough);
        string none = FsaPayloadRoom.OverLine(A20N, 65500, 0)!;
        Assert.Contains("None of it is packages", none);
        Assert.DoesNotContain("Unload my packages", none);
    }

    [Fact]
    public void The_plan_counts_only_for_its_own_type_and_its_weights_are_read_in_kilograms()
    {
        string json = """
        {
          "fetch": { "status": "Success" }, "params": { "units": "lbs" },
          "origin": { "icao_code": "EGLL" }, "destination": { "icao_code": "GCRR" }, "aircraft": { "icaocode": "B738" },
          "weights": { "oew": "91300", "pax_weight": "190", "bag_weight": "35", "pax_count": "152",
                       "est_zfw": "138000", "max_zfw": "138300", "cargo": "5000" }
        }
        """;
        var plan = SimBriefPlans.Parse(json).plan!;
        Assert.Equal(Math.Round(138300 * 0.45359237), plan.MzfwKg);
        Assert.Equal(Math.Round(91300 * 0.45359237), plan.OewKg);
        Assert.Equal(Math.Round(225 * 0.45359237), plan.PaxKg);
        Assert.NotNull(FsaPayloadRoom.FromPlan(plan, "B738"));
        Assert.Null(FsaPayloadRoom.FromPlan(plan, "A20N"));
    }

    [Fact]
    public void SimBriefs_aircraft_list_gives_each_types_default_weights()
    {
        var root = JsonDocument.Parse("""
        {
          "A20N": { "aircraft_icao": "A20N", "airframes": [
              { "airframe_options": { "wgtunits": "LBS", "oew": 97751, "mzfw": 141757, "paxwgt": 175, "bagwgt": 55 } } ] },
          "A20N_ALT": { "aircraft_icao": "A20N", "airframes": [
              { "airframe_options": { "wgtunits": "KGS", "oew": 1, "mzfw": 2, "paxwgt": 1, "bagwgt": 1 } } ] },
          "B738": { "aircraft_icao": "B738", "airframes": [
              { "airframe_options": { "wgtunits": "KGS", "oew": false, "mzfw": 62732 } },
              { "airframe_options": { "wgtunits": "KGS", "oew": "41413", "mzfw": "62732", "paxwgt": "84", "bagwgt": "16" } } ] },
          "XXXX": { "aircraft_icao": "XXXX", "airframes": [] }
        }
        """).RootElement;
        var map = SimBriefAirframes.Parse(root);
        Assert.Equal(Math.Round(141757 * 0.45359237), map["A20N"].MzfwKg);   // its own entry, not the variant
        Assert.Equal(Math.Round(230 * 0.45359237), map["A20N"].PaxKg);
        Assert.Equal(41413, map["B738"].OewKg);                              // the first airframe WITH weights
        Assert.Equal(100, map["B738"].PaxKg);
        Assert.False(map.ContainsKey("XXXX"));
    }

    private static FsaPackage P(long id, int kg, double pay, bool priority = false) => new(id, "LSZH", kg, priority, pay, "");

    [Fact]
    public void The_best_paying_set_that_fits_is_chosen_not_just_the_best_paying_first()
    {
        // filling by pay takes the 300 kg one and then nothing else fits; the two 250 kg ones pay more together
        var pick = FsaPackagePicker.Pick(new[] { P(1, 300, 600), P(2, 250, 400), P(3, 250, 400) }, 500, 0);
        Assert.Equal(new long[] { 2, 3 }, pick.Select(p => p.Id).OrderBy(x => x).ToArray());
        // priority packages still go first, even paying less
        pick = FsaPackagePicker.Pick(new[] { P(1, 300, 600), P(2, 250, 100, priority: true), P(3, 250, 400) }, 500, 0);
        Assert.Equal(new long[] { 2, 3 }, pick.Select(p => p.Id).OrderBy(x => x).ToArray());
    }

    [Fact]
    public void However_big_the_room_the_chosen_set_never_weighs_more_than_it()
    {
        var rnd = new Random(7);
        var pk = Enumerable.Range(1, 300).Select(i => P(i, rnd.Next(1, 5000), rnd.Next(10, 20000))).ToList();
        foreach (double room in new[] { 0.0, 1, 999.5, 12345, 250_000, 2_000_000 })
        {
            var pick = FsaPackagePicker.Pick(pk, room, 0);
            Assert.True(pick.Sum(p => p.SizeKg) <= room, $"room {room}");
            Assert.Equal(pick.Count, pick.Select(p => p.Id).Distinct().Count());
        }
        Assert.Equal(300, FsaPackagePicker.Pick(pk, 2_000_000, 0).Count);   // everything fits: everything goes
        Assert.All(FsaPackagePicker.Pick(pk, 50_000, 1000), p => Assert.True(p.SizeKg <= 1000));
    }
}

public class EarningsTests
{
    /// <summary>A flight as the airline's log has it: the fare decides the passenger income (business 2, first 4),
    /// costs come off before the multiplier.</summary>
    private static FsaAirlineFlight F(int id, string dep, string arr, double nm, double fare, int eco, int bus, int first,
        int acId = 1, string type = "A320", double cost = 3000, int mult = 25, int pilot = 9, double hours = 2, double salary = 2000)
    {
        double pax = fare * FsaEarnings.Weighted(eco, bus, first);
        return new FsaAirlineFlight(id, pilot, "P", "BVI" + id, dep, arr, new DateTime(2026, 11, 1).AddHours(id), type, hours, nm,
            eco + bus + first, 0, 0, salary, (pax + 500 - cost) * mult, 100, -200)
        { AircraftId = acId, PaxEconomy = eco, PaxBusiness = bus, PaxFirst = first, PaxIncome = pax, CargoIncome = 500, Multiplier = mult };
    }

    private static List<FsaAirlineFlight> Log()
    {
        // aircraft 1: 124 economy, 20 business, 4 first (weighted 180); full at ordinary fares, 70 % at twice the fare
        var log = new List<FsaAirlineFlight>();
        int id = 1;
        foreach (double nm in new[] { 300.0, 600, 900, 1500, 2500 })
        {
            double typical = 4.65 * Math.Pow(nm, 0.6);
            for (int i = 0; i < 12; i++) log.Add(F(id++, "AAAA", "BBBB" + (i % 3), nm, typical * 0.95, 124, 20, 4));
            for (int i = 0; i < 6; i++) log.Add(F(id++, "AAAA", "CCCC", nm, typical * 2.1, 87, 14, 3));
        }
        return log;
    }

    [Fact]
    public void Weighted_seats_count_business_twice_and_first_four_times() =>
        Assert.Equal(124 + 40 + 16, FsaEarnings.Weighted(124, 20, 4));

    [Fact]
    public void An_ordinary_fare_fills_the_aircraft_and_the_income_follows_the_airlines_own_sum()
    {
        var m = FsaEarnings.Learn(Log());
        Assert.Equal(25, m.Multiplier);
        double nm = 900, fare = Math.Round(0.95 * 4.65 * Math.Pow(nm, 0.6));   // the ordinary fare the log flew
        var e = m.Estimate(new FsaEarningsQuery("XXXX", "YYYY", fare, nm, 1, "A320", 120, 9))!;
        Assert.Equal(148, e.Seats);
        Assert.InRange(e.LoadFactor, 0.97, 1.0);
        Assert.Equal(fare * 180 * e.LoadFactor, e.PassengerRevenue, 3);
        Assert.Equal((e.PassengerRevenue + e.CargoRevenue - e.Costs) * 25, e.AirlineIncome, 3);
        Assert.Equal(2000.0, e.PilotPay!.Value, 3);   // 1,000 v$ an hour, two hours
        Assert.StartsWith("earns the airline about ", e.Short);
    }

    [Fact]
    public void A_high_fare_sells_fewer_seats_and_the_load_never_rises_with_the_fare()
    {
        var m = FsaEarnings.Learn(Log());
        Assert.True(m.LoadAt(2.1) < m.LoadAt(1.0));
        double last = 2;
        for (double r = 0.5; r < 4; r += 0.1) { Assert.True(m.LoadAt(r) <= last + 1e-9); last = m.LoadAt(r); }
    }

    [Fact]
    public void Flights_on_the_same_airports_correct_the_estimate_and_are_named_in_its_basis()
    {
        var log = Log();
        // DDDD-EEEE always flew half empty at an ordinary fare: a small airport
        double fare = 0.95 * 4.65 * Math.Pow(900, 0.6);
        for (int i = 0; i < 6; i++) log.Add(F(500 + i, "DDDD", "EEEE", 900, fare, 62, 10, 2));
        var m = FsaEarnings.Learn(log);
        var small = m.Estimate(new FsaEarningsQuery("DDDD", "EEEE", fare, 900, 1, "A320", 120, 9))!;
        var other = m.Estimate(new FsaEarningsQuery("XXXX", "YYYY", fare, 900, 1, "A320", 120, 9))!;
        Assert.True(small.LoadFactor < 0.8);
        Assert.True(other.LoadFactor > 0.9);
        Assert.Contains("6 earlier flights on this route", small.Basis);
        Assert.Contains("none on this route", other.Basis);
    }

    [Fact]
    public void No_estimate_for_an_aircraft_nobody_has_flown_with_passengers()
    {
        var m = FsaEarnings.Learn(Log());
        Assert.Null(m.Estimate(new FsaEarningsQuery("AAAA", "BBBB", 300, 900, 777, "B744", 120, 9)));
        Assert.NotNull(m.Estimate(new FsaEarningsQuery("AAAA", "BBBB", 300, 900, 777, "A320", 120, 9)));   // its type's seats
    }

    [Fact]
    public void Money_is_rounded_so_it_sounds_like_an_estimate()
    {
        Assert.Equal("1.3 million v$", FsaEarningsEstimate.Money(1_284_000));
        Assert.Equal("18 million v$", FsaEarningsEstimate.Money(17_834_525));
        Assert.Equal("640,000 v$", FsaEarningsEstimate.Money(639_700));
        Assert.Equal("4,600 v$", FsaEarningsEstimate.Money(4_592));
        Assert.Equal("minus 2,000 v$", FsaEarningsEstimate.Money(-2_040));
    }

    [Fact]
    public void Fare_advice_says_which_way_and_by_how_full()
    {
        var up = FsaEarningsReport.FareLines(new FsaFareAdvice(400, 445, 780, 0.98, 0.79, 1));
        Assert.Contains("400 v$ is typical", up[0]);
        Assert.Contains("about 780 v$ would earn the most", up[1]);
        var same = FsaEarningsReport.FareLines(new FsaFareAdvice(400, 445, 450, 0.98, 0.97, 1));
        Assert.Equal("That is about the fare that earns the most.", same[1]);
        var down = FsaEarningsReport.FareLines(new FsaFareAdvice(400, 900, 600, 0.6, 0.9, 1));
        Assert.Contains("would earn more: fuller flights", down[1]);
    }

    [Fact]
    public void The_estimate_window_says_why_when_it_cannot_estimate()
    {
        var route = new FsaRoute(1, "BVI1", "AAAA", "", "BBBB", "", 900, 1100, 1, "1234567", 0, 0, 0, "-1");
        Assert.Contains("no fare set", FsaEarningsReport.Lines(route, 900, null, null, 9, a => a.Icao)[0]);
        var priced = route with { Price = 300 };
        Assert.Contains("not in your navigation database", FsaEarningsReport.Lines(priced, null, null, null, 9, a => a.Icao)[0]);
        Assert.Contains("could not be read", FsaEarningsReport.Lines(priced, 900, null, null, 9, a => a.Icao)[1]);
        var m = FsaEarnings.Learn(Log());
        var fleet = new List<FsaAircraft> { new(1, "A320", "G-ABCD", "", "AAAA", 99, 1, 5000, 0, null) };
        var lines = FsaEarningsReport.Lines(priced, 900, m, fleet, 9, a => "Airbus A320");
        Assert.StartsWith("Airbus A320, G-ABCD: about ", lines[1]);
        Assert.Contains("earns the airline about", lines[1]);
        Assert.Contains(lines, l => l.StartsWith("An estimate:"));
        // nothing free at the departure: the aircraft last flown on the route
        var away = FsaEarningsReport.Lines(priced with { Dep = "BBBB0", Arr = "AAAA" }, 900, m, fleet, 9, a => "Airbus A320");
        Assert.Contains(away, l => l.Contains("last flown on it"));
    }
}
