using FsaCompanion.NavData;
using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>Made-up flights onto a made-up runway: 10,000 feet long, 150 wide, heading 090 true, threshold at
/// 55 N 12 E, elevation 17 feet. Each second of the approach is built from where the aircraft is along the runway's
/// line, so heights, distances and the glidepath are exact.</summary>
public class FlightDebriefTests
{
    private const double Lat0 = 55.0, Lon0 = 12.0, Elev = 17, FtPerM = 3.28084;
    private static readonly DateTime T0 = new(2026, 11, 29, 18, 0, 0, DateTimeKind.Utc);

    private static Runway Rwy => new()
    {
        AirportICAO = "EKCH", RunwayID = "09", Heading = 90, StartLat = Lat0, StartLon = Lon0, Length = 10000, Width = 150,
        ThresholdElevation = Elev, GlideslopeAngleDeg = 3,
    };

    private static double LonAt(double alongM) => Lon0 + alongM / (111320.0 * Math.Cos(Lat0 * Math.PI / 180));
    private static double LatAt(double crossM) => Lat0 - crossM / 110540.0;   // right of a 090 runway is south

    /// <summary>
    /// A flight: a ground run and take-off far away, a cruise, then the approach from 12 miles out down the 3 degree
    /// glidepath at <paramref name="ias"/>, a flare to touchdown <paramref name="touchdownFt"/> past the threshold,
    /// and a rollout to 20 knots. Hooks change the samples.
    /// </summary>
    private static List<FlightSample> Flight(double ias = 140, double touchdownFt = 1300, double crossFt = 5,
        Func<double, FlightSample, FlightSample>? onApproach = null, bool bounce = false)
    {
        var s = new List<FlightSample>();
        var t = T0;
        FlightSample S(double lat, double lon, double alt, double agl, double kts, double vs, bool gear, double flaps, bool gnd, double bank = 0) =>
            new(t, lat, lon, alt, agl, kts, kts, vs, bank, 90, flaps, gear, gnd, 1.0, 2, 1);
        // departure: a minute on the ground, then a climb to 34,000 feet over 20 minutes, 40 minutes of cruise
        for (int i = 0; i < 60; i++, t = t.AddSeconds(1)) s.Add(S(54, 10, 100, 0, i < 30 ? 15 : 120, 0, true, 10, true));
        for (int i = 0; i < 1200; i++, t = t.AddSeconds(1)) s.Add(S(54, 10 + i * 0.0005, 100 + i * 28, 100 + i * 28, i < 350 ? 250 : 290, 1700, i < 20, 0, false));
        for (int i = 0; i < 2400; i++, t = t.AddSeconds(1)) s.Add(S(54.5, 10.6 + i * 0.0001, 34000, 34000, 280, 0, false, 0, false));
        // descent to 3,500 feet over 20 minutes, ending 12 miles out on the runway's line
        double startAlong = -12 * 1852;
        for (int i = 0; i < 1200; i++, t = t.AddSeconds(1))
            s.Add(S(Lat0, LonAt(startAlong - (1200 - i) * 100), 34000 - i * 25.4, 34000 - i * 25.4, 250, -1525, false, 0, false));
        // the approach
        double tan = Math.Tan(3 * Math.PI / 180), ms = ias * 0.514444;
        double along = startAlong;
        double cross = crossFt / FtPerM;
        while (true)
        {
            double alongFt = along * FtPerM;
            double gp = tan * (1000 - alongFt);
            // down the glidepath to 30 feet, held there (a float, for a long landing), then flared onto the runway
            double h = alongFt < touchdownFt - 600 ? Math.Max(gp, 30) : Math.Max(0, 30 * (touchdownFt - alongFt) / 600);
            h = Math.Min(h, 3400);
            bool gnd = h <= 0;
            double vs = gnd ? 0 : alongFt < touchdownFt - 600 ? -ias * 101.27 * tan : -30.0 / (600 / FtPerM / ms) * 60;
            var sample = S(LatAt(cross), LonAt(along), Elev + 10 + h, h + 10, ias, vs, h < 2500, h < 2500 ? 100 : 30, gnd);
            if (onApproach != null) sample = onApproach(h, sample);
            s.Add(sample);
            t = t.AddSeconds(1);
            along += ms;
            if (gnd) break;
        }
        if (bounce)
        {
            s.Add(s[^1] with { Utc = t, OnGround = false, AglFt = 12, AltFt = Elev + 22 }); t = t.AddSeconds(1);
            s.Add(s[^1] with { Utc = t, OnGround = false, AglFt = 5, AltFt = Elev + 15 }); t = t.AddSeconds(1);
            s.Add(s[^1] with { Utc = t, OnGround = true, AglFt = 10, AltFt = Elev + 10 }); t = t.AddSeconds(1);
        }
        // rollout: slow down at 2.5 knots a second to 20 knots
        for (double kts = ias - 5; kts > 15; kts -= 2.5, t = t.AddSeconds(1))
        {
            along += kts * 0.514444;
            s.Add(S(LatAt(cross), LonAt(along), Elev + 10, 10, kts, 0, true, 100, true));
        }
        return s;
    }

    private static FlightDebriefResult Debrief(List<FlightSample> s, int? fpm = 140, FsaAirlineFlight? report = null,
        IReadOnlyList<FsaAirlineFlight>? log = null, IReadOnlyList<string>? penalties = null) =>
        FlightDebrief.Build(new FlightDebriefInput(s, "EKCH", new[] { Rwy }, new Airport("EKCH", "Kastrup", "Copenhagen", "Denmark", Lat0, Lon0, Elev, 0),
            fpm, penalties ?? Array.Empty<string>(), report, log ?? Array.Empty<FsaAirlineFlight>()));

    private static List<string> Section(FlightDebriefResult r, string title) => r.Sections.First(x => x.Title == title).Lines;

    [Fact]
    public void A_good_ils_approach_and_landing_scores_well()
    {
        var r = Debrief(Flight());
        Assert.True(r.Score >= 90, string.Join("\n", r.Sections.SelectMany(x => x.Lines)));
        Assert.Equal("Excellent", r.Verdict);
        var landing = Section(r, "Landing");
        Assert.Contains("Touchdown at 140 feet per minute: smooth.", landing);
        Assert.Contains(landing, l => l.StartsWith("Landed on runway 09, about 1,", StringComparison.Ordinal) && l.EndsWith("past the threshold: in the touchdown zone.", StringComparison.Ordinal));
        Assert.Contains("5 feet right of the centreline, as good as on it.", landing);
        Assert.Contains("Centreline from touchdown down to 60 knots: on average 5 feet from it, at most 5 feet right: well held.", landing);
        Assert.Contains(landing, l => l.StartsWith("Down to taxi speed with", StringComparison.Ordinal));
        var approach = Section(r, "Approach");
        Assert.Contains(approach, l => l.StartsWith("At 1,000 feet:", StringComparison.Ordinal) && l.EndsWith("Stable.", StringComparison.Ordinal));
        Assert.Contains(approach, l => l.StartsWith("At 500 feet:", StringComparison.Ordinal) && l.EndsWith("Stable.", StringComparison.Ordinal));
        Assert.Contains("At 3 miles: on the glidepath, lined up with the runway.", approach);
        Assert.Contains("At 1 mile: on the glidepath, lined up with the runway.", approach);
        Assert.Contains(approach, l => l.StartsWith("You descended at about 750 feet per minute from 3,", StringComparison.Ordinal) && l.EndsWith("to touchdown.", StringComparison.Ordinal));
        var flight = Section(r, "The flight");
        Assert.Contains("Climbed to flight level 340 in 20 minutes.", flight);
        Assert.Contains(flight, l => l.StartsWith("Started down", StringComparison.Ordinal));
    }

    /// <summary>The Flight() above with its 40 minutes at 34,000 feet swapped for these levels (feet, minutes held),
    /// climbing or descending between them at 1,000 feet a minute.</summary>
    private static List<string> FlightAt(params (double ft, int minutes)[] levels)
    {
        var all = Flight();
        var s = all.Take(1260).ToList();                       // on the ground, and the climb to about 33,700 feet
        s.RemoveAll(x => x.AltFt > levels[0].ft);
        var at = s[^1];
        void Add(double alt) => s.Add(at = at with { Utc = at.Utc.AddSeconds(1), AltFt = alt, AglFt = alt, VsFpm = 0 });
        foreach (var (ft, minutes) in levels)
        {
            while (Math.Abs(at.AltFt - ft) > 20) Add(at.AltFt + Math.Sign(ft - at.AltFt) * 1000 / 60.0);
            for (int i = 0; i < minutes * 60; i++) Add(ft + (i % 7 - 3) * 10);   // never perfectly still
        }
        var rest = all.Skip(3660).Where(x => x.AltFt <= at.AltFt).ToList();
        var shift = at.Utc.AddSeconds(1) - rest[0].Utc;
        s.AddRange(rest.Select(x => x with { Utc = x.Utc + shift }));
        return Section(Debrief(s), "The flight");
    }

    [Fact]
    public void Step_climbs_are_cruise_not_climb()
    {
        var f = FlightAt((34000, 40), (36000, 200), (38000, 190), (40000, 60));
        Assert.Contains(f, l => l.StartsWith("Climbed to flight level 340 in 2", StringComparison.Ordinal) && l.EndsWith("minutes.", StringComparison.Ordinal));
        Assert.Contains(f, l => l.StartsWith("Cruised for 8 hours 16 minutes", StringComparison.Ordinal));
        Assert.Contains("Step climbs: to flight level 360 after 42 minutes of cruise, to flight level 380 after 4 hours 4 minutes, to flight level 400 after 7 hours 16 minutes.", f);
    }

    [Fact]
    public void A_step_down_is_not_the_descent()
    {
        var f = FlightAt((34000, 60), (38000, 60), (36000, 120));
        Assert.Contains(f, l => l.StartsWith("Level changes: up to flight level 380 after 1 hour 4 minutes of cruise, down to flight level 360 after 2 hours 6 minutes", StringComparison.Ordinal));
        Assert.Contains(f, l => l.StartsWith("Cruised for 4 hours 6 minutes", StringComparison.Ordinal));
        Assert.DoesNotContain(f, l => l.StartsWith("Started down", StringComparison.Ordinal) && l.Contains("hours", StringComparison.Ordinal));
    }

    [Fact]
    public void Held_down_in_the_climb_or_level_in_the_descent_is_not_a_cruise_level()
    {
        var f = FlightAt((24000, 12), (34000, 60), (15000, 25));
        Assert.Contains(f, l => l.StartsWith("Climbed to flight level 340 in ", StringComparison.Ordinal));
        Assert.Contains(f, l => l.StartsWith("Cruised for 1 hour", StringComparison.Ordinal));
        Assert.DoesNotContain(f, l => l.StartsWith("Step climb", StringComparison.Ordinal) || l.StartsWith("Level changes", StringComparison.Ordinal));
    }

    [Fact]
    public void A_hop_too_short_to_hold_a_level_still_says_how_high_it_climbed()
    {
        var f = FlightAt((22000, 3));
        Assert.Contains(f, l => l.StartsWith("Climbed to flight level 220 in ", StringComparison.Ordinal));
        Assert.Contains("Cruised for 3 minutes.", f);
    }

    [Fact]
    public void Gear_up_and_fast_at_500_feet_is_not_stable()
    {
        var s = Flight(onApproach: (h, x) => h is < 700 and > 300 ? x with { GearDown = false, IasKts = 168 } : x);
        var r = Debrief(s);
        var gate = Section(r, "Approach").First(l => l.StartsWith("At 500 feet:", StringComparison.Ordinal));
        Assert.Contains("Not stable: gear up, 28 knots fast", gate);
        Assert.Contains("unstable at 500 feet", r.Sections[0].Lines[0]);
        Assert.True(r.Score <= 85);
    }

    [Fact]
    public void A_long_landing_is_called_long()
    {
        var r = Debrief(Flight(touchdownFt: 3800));
        Assert.True(Section(r, "Landing").Any(l => l.Contains("past the threshold: long.", StringComparison.Ordinal)), string.Join(" | ", Section(r, "Landing")));
        Assert.Contains("landed long", r.Sections[0].Lines[0]);
    }

    [Fact]
    public void Off_the_centreline_and_a_bounce_are_told()
    {
        var r = Debrief(Flight(crossFt: -40, bounce: true), fpm: 520);
        var landing = Section(r, "Landing");
        Assert.True(landing.Contains("40 feet left of the centreline."), string.Join(" | ", landing));
        Assert.Contains("Touchdown at 520 feet per minute: firm.", landing);
        Assert.Contains("40 feet left of the centreline.", landing);
        Assert.Contains("You bounced once, about 2 feet high.", landing);
        Assert.Contains("Centreline from touchdown down to 60 knots: on average 40 feet from it, at most 40 feet left: it wandered.", landing);
        Assert.True(r.Score < 60);
        Assert.Equal("Needs work", r.Verdict);
    }

    [Fact]
    public void A_level_off_shows_in_the_approach_description()
    {
        // level at 1,800 feet for a while, then back down a little steeper
        var s = Flight(onApproach: (h, x) => h is < 2200 and > 1500 ? x with { VsFpm = 0 } : x);
        var words = Section(Debrief(s), "Approach").Last();
        Assert.Contains("flew level at", words);
        Assert.Contains("; then descended at about", words);
    }

    [Fact]
    public void No_runway_in_the_database_still_gives_the_landing_rate()
    {
        var r = FlightDebrief.Build(new FlightDebriefInput(Flight(), "EKCH", Array.Empty<Runway>(), null, 140,
            Array.Empty<string>(), null, Array.Empty<FsaAirlineFlight>()));
        Assert.Contains("Touchdown at 140 feet per minute: smooth.", Section(r, "Landing"));
        Assert.DoesNotContain(r.Sections, x => x.Lines.Any(l => l.Contains("glidepath", StringComparison.Ordinal)));
    }

    [Fact]
    public void Nothing_recorded_says_so()
    {
        var r = Debrief(new List<FlightSample>(), fpm: 200);
        Assert.Contains(Section(r, "Landing"), l => l.StartsWith("FSA Companion did not record this landing", StringComparison.Ordinal));
    }

    [Fact]
    public void Penalties_cost_points()
    {
        var r = Debrief(Flight(), penalties: new[] { "Taxi speed" });
        Assert.Contains("FS Airlines penalty: Taxi speed.", Section(r, "Penalties"));
        Assert.Contains("a penalty", r.Sections[0].Lines[0]);
    }

    // ---------------- race the clock ----------------

    private static FsaAirlineFlight Report(int id, string pilot, string type, int dep, int arr, string from = "EIDW", string to = "EKCH") =>
        new(id, id, pilot, "BVI0948", from, to, T0, type, 2.1, 671, 195, 682, 5000, 1911, 907800, 100, -155) { DepTime = dep, ArrTime = arr };

    [Fact]
    public void Race_the_clock_says_how_far_behind_the_record()
    {
        var me = Report(1, "Declan Webster", "B752", 1707, 1910);
        var log = new[] { me, Report(2, "Robin Kipp", "A359", 900, 1056), Report(3, "Gus Pacleb", "B752", 1200, 1358), Report(4, "X", "B752", 1000, 1300, to: "EGLL") };
        var lines = FlightRace.Lines(me, log);
        Assert.Equal("Block time 2 hours 3 minutes.", lines[0]);
        Assert.Equal("Route record: 1 hour 56 minutes by Robin Kipp in an A350-900. You were 7 minutes behind.", lines[1]);
        Assert.Equal("Fastest 757-200: 1 hour 58 minutes by Gus Pacleb, 5 minutes quicker than you.", lines[2]);
    }

    [Fact]
    public void Race_the_clock_names_a_new_record_and_wraps_midnight()
    {
        var me = Report(1, "Declan Webster", "B752", 2330, 120);   // 1 h 50 across midnight
        var lines = FlightRace.Lines(me, new[] { me, Report(2, "Robin Kipp", "A359", 900, 1056) });
        Assert.Equal("Block time 1 hour 50 minutes.", lines[0]);
        Assert.StartsWith("Route record! Fastest of 2 flights on this route, 6 minutes quicker than Robin Kipp's", lines[1]);
        Assert.Equal("Route record: 1 hour 56 minutes by Robin Kipp in an A350-900.", FlightRace.RecordLine("eidw", "ekch", new[] { Report(2, "Robin Kipp", "A359", 900, 1056) }));
        Assert.Null(FlightRace.RecordLine("EIDW", "LFPG", new[] { me }));
    }

    // ---------------- share ----------------

    [Fact]
    public void Share_my_flight_reads_like_a_group_message()
    {
        var me = Report(1, "Declan Webster", "B752", 1707, 1910);
        var r = Debrief(Flight(), report: me, log: new[] { me });
        string text = FlightShare.Text(me, r, new[] { "Route record: nobody else has flown this route" }, icao => icao == "EIDW" ? "Dublin" : "Kastrup");
        var lines = text.Split(Environment.NewLine);
        Assert.Equal("✈️ BVI0948: Dublin to Kastrup (EIDW-EKCH)", lines[0]);
        Assert.Equal("🛩️ 757-200, 671 nm, 2 hours 3 minutes", lines[1]);
        Assert.StartsWith("🛬 Landed at 155 fpm (good), debrief", lines[2]);
        Assert.Contains("💰 907,800 v$ for the airline", lines);
        Assert.Contains("🏆 Route record: nobody else has flown this route", lines);
    }

    [Fact]
    public void Money_comes_from_the_report_row()
    {
        var me = Report(1, "Declan Webster", "B752", 1707, 1910) with
        {
            PaxIncome = 38240, PaxEconomy = 163, PaxBusiness = 26, PaxFirst = 6, CargoIncome = 1003, PackagesIncome = 9273,
            CrewCost = 1241, FuelBoughtKg = 8143, FuelPrice = 1.44, FuelUsedKg = 6285, FuelTakeoffKg = 10507, FuelLandKg = 4814, Multiplier = 25,
        };
        var money = Section(Debrief(Flight(), report: me), "Money and fuel");
        Assert.Contains("Tickets 38,240 v$ (163 economy, 26 business, 6 first).", money);
        Assert.Contains(money, l => l.StartsWith("Fuel minus 14,470 v$", StringComparison.Ordinal));
        Assert.Contains("Bonus and landing fee together plus 5,418 v$.", money);   // the report page: bonus 6,370, landing fee 953
        Assert.Contains("Profit 36,312 v$, times 25: 907,800 v$ for the airline.", money);
    }
    [Fact]
    public void A_recording_resumed_in_the_air_with_a_bounce_does_not_crash()
    {
        // FSA Companion restarted in the cruise: no take-off on record, and the first liftoff is the bounce
        var s = Flight(bounce: true).Skip(2000).ToList();
        var r = Debrief(s);
        Assert.Contains(Section(r, "Landing"), l => l.StartsWith("Touchdown at", StringComparison.Ordinal));
    }

    [Fact]
    public void A_left_bank_at_touchdown_is_called_left()
    {
        // SimConnect's PLANE BANK DEGREES is positive for a LEFT bank
        var r = Debrief(Flight(onApproach: (h, x) => h < 10 ? x with { BankDeg = 8 } : x));
        Assert.Contains(Section(r, "Landing"), l => l.Contains("banked 8 degrees left", StringComparison.Ordinal));
    }

    [Fact]
    public void A_go_around_is_judged_on_the_approach_that_landed()
    {
        // the first approach comes down through 1,000 feet with the gear up and goes around; the second is stable
        var good = Flight();
        int at1000 = good.FindIndex(x => x.AltFt - (Elev + 10) <= 1000 && !x.OnGround && x.AglFt < 1100 && x.AglFt > 0 && x.VsFpm < 0 && x.AltFt < 3000);
        var first = good.Take(at1000 + 20).Select(x => x with { GearDown = false, IasKts = 190 }).ToList();
        var t = first[^1].Utc;
        var climb = Enumerable.Range(1, 60).Select(i => first[^1] with { Utc = t.AddSeconds(i), AltFt = first[^1].AltFt + i * 30, AglFt = first[^1].AglFt + i * 30, VsFpm = 1800 }).ToList();
        var shift = climb[^1].Utc.AddSeconds(1) - good[at1000 - 120].Utc;
        var again = good.Skip(at1000 - 120).Select(x => x with { Utc = x.Utc + shift }).ToList();
        var r = Debrief(first.Concat(climb).Concat(again).ToList());
        var approach = Section(r, "Approach");
        Assert.Contains(approach, l => l.StartsWith("At 1,000 feet:", StringComparison.Ordinal) && l.EndsWith("Stable.", StringComparison.Ordinal));
    }

    // ---------------- the landing report's approach line, and the passengers ----------------

    private static int TouchdownIndex(List<FlightSample> s) => FlightDebrief.FindTouchdown(s);

    [Fact]
    public void The_landing_report_says_a_stable_approach_as_the_wheels_touch()
    {
        var s = Flight();
        int t = TouchdownIndex(s);
        Assert.Equal("Approach: stable at 1,000 and 500 feet.", FlightDebrief.GatesLine(s.Take(t + 1).ToList()));
        // a frame before the wheels touch: nothing yet (the report adds it once the touchdown frame is in)
        Assert.Null(FlightDebrief.GatesLine(s.Take(t).ToList()));
    }

    [Fact]
    public void The_landing_report_names_the_gate_that_was_not_stable_as_the_debrief_does()
    {
        var s = Flight(onApproach: (h, x) => h < 1100 && h > 700 ? x with { GearDown = false } : x);
        int t = TouchdownIndex(s);
        string line = FlightDebrief.GatesLine(s.Take(t + 1).ToList())!;
        Assert.StartsWith("Approach: not stable at 1,000 feet, gear up; stable at 500 feet.", line);
        Assert.Contains(Section(Debrief(s), "Approach"), l => l.Contains("At 1,000 feet") && l.Contains("gear up"));
    }

    private static FsaAirlineFlight Report(int id, int pax = 150, double cargoIncome = 0, double packages = 0) =>
        new FsaAirlineFlight(id, 1, "Me", "BVI1", "EGLL", "EKCH", T0, "A320", 2, 500, pax, 0, 0, 100, 1000, 95, -140)
        { PaxEconomy = pax, PaxIncome = pax > 0 ? 5000 : 0, CargoIncome = cargoIncome, PackagesIncome = packages };

    [Fact]
    public void The_passengers_have_their_say_and_always_the_same_for_one_flight()
    {
        var s = Flight();
        var a = Section(Debrief(s, 140, Report(77)), "What the passengers said");
        var b = Section(Debrief(s, 140, Report(77)), "What the passengers said");
        Assert.Equal(a, b);
        Assert.InRange(a.Count, 1, 4);
        Assert.All(a, l => Assert.Matches(@"^Passenger in \d+[A-F]: "".+""$", l));
    }

    [Fact]
    public void A_very_hard_landing_gets_a_very_unhappy_cabin()
    {
        var said = FlightPassengers.Comments(new PassengerFacts(750, 1500, false, 40, 0.1, 10, null, 180, 5));
        string[] hard = { "WHAT was that? The overhead bins opened on their own.", "What's this pilot smoking? I'm writing to the airline.",
                          "I've had gentler landings falling off my bike. My mum is crying." };
        Assert.Contains(hard, h => said[0].EndsWith($"\"{h}\""));
        Assert.Contains(said, l => l.Contains("by train"));
    }

    [Fact]
    public void Lateness_a_bounce_and_bumps_are_remarked_on()
    {
        var said = FlightPassengers.Comments(new PassengerFacts(250, 1200, true, 70, 0.45, 10, 42, 180, 9));
        Assert.Contains(said, l => l.Contains("twice") || l.Contains("Boing"));
        Assert.Contains(said, l => l.Contains("42 minutes"));
        Assert.Contains(said, l => l.Contains("tomato juice"));
        Assert.True(said.Count <= 4);
    }

    [Fact]
    public void A_cargo_flight_hears_from_the_cargo_and_a_ferry_flight_from_nobody()
    {
        var cargo = Debrief(Flight(), 140, Report(5, pax: 0, cargoIncome: 3000));
        Assert.Contains(Section(cargo, "What the cargo said"), l => l.Contains("never does"));
        var ferry = Debrief(Flight(), 140, Report(6, pax: 0));
        Assert.DoesNotContain(ferry.Sections, x => x.Title.StartsWith("What the", StringComparison.Ordinal));
    }
}

/// <summary>Manual: DEBRIEF_PRINT=1 prints the made-up good flight's debrief, to read the wording.</summary>
public class FlightDebriefPrint(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public void Print()
    {
        if (Environment.GetEnvironmentVariable("DEBRIEF_PRINT") != "1") return;
        var m = typeof(FlightDebriefTests).GetMethod("Flight", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var d = typeof(FlightDebriefTests).GetMethod("Debrief", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var s = (List<FlightSample>)m.Invoke(null, new object?[] { 140.0, 1300.0, 5.0, null, false })!;
        var r = (FlightDebriefResult)d.Invoke(null, new object?[] { s, 140, null, null, null })!;
        foreach (var line in Forms.FsaDebriefDialog.Lines(r.Sections)) output.WriteLine(line);
    }

    [Theory]
    [InlineData(450, "firm")]
    [InlineData(600, "firm")]
    [InlineData(601, "hard")]
    [InlineData(733, "hard")]      // Andreas, 14 December 2026: FS Airlines' hard landing penalty, rating 95
    [InlineData(1500, "hard")]
    [InlineData(1501, "very hard")]
    public void LandingWord_follows_FS_Airlines_own_lines(int fpm, string word) =>
        Assert.Equal(word, FlightDebrief.LandingWord(fpm));
}
