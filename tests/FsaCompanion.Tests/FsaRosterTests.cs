using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>The roster builder: chained, inside the time, no repeats, only flights this aircraft may fly.</summary>
public class FsaRosterTests
{
    private static readonly DateTime Wed = new(2026, 12, 2, 8, 0, 0, DateTimeKind.Utc);   // a Wednesday (day 3)

    private static int _id;
    private static FsaRoute R(string dep, string arr, int dep4, int arr4, string days = "1234567", string types = "", int flightType = 0, int state = 0, int aircraftId = 0) =>
        new(++_id, "BVI" + _id.ToString("0000"), dep, "", arr, "", dep4, arr4, 1, days, 0, flightType, aircraftId, types) { State = state };

    private static FsaAircraft Ac(int id, string icao, int typeId, string at = "EKCH") => new(id, icao, "OY-" + id, "", at, 95, 1, 5000, 0, null, typeId);

    // every airport 300 nm from every other: distances never exclude anything in these tests
    private static double? Nm(string a, string b) => a == b ? 0 : 300;

    private static FsaRosterRequest Q(IReadOnlyList<FsaRoute> routes, int flights, int minutes, bool home = false, IReadOnlyList<FsaAircraft>? ac = null,
        IReadOnlyCollection<string>? booked = null, IReadOnlyDictionary<string, FsaRealWorldRoute>? rw = null, IReadOnlyCollection<string>? avoid = null) =>
        new("EKCH", flights, minutes, home, ac ?? new[] { Ac(1, "B752", 7) }, routes, booked ?? Array.Empty<string>(), Wed, Nm, rw, avoid);

    private static List<FsaRoute> Network() => new()
    {
        R("EKCH", "ESSA", 800, 910),   // 70
        R("EKCH", "EGLL", 900, 1100),  // 120
        R("ESSA", "EKCH", 1000, 1110), // 70
        R("ESSA", "EFHK", 1000, 1100), // 60
        R("EGLL", "EKCH", 1200, 1400), // 120
        R("EGLL", "LFPG", 1200, 1310), // 70
        R("EFHK", "EKCH", 1300, 1440), // 100
        R("LFPG", "EKCH", 1400, 1550), // 110
    };

    private static void AssertChained(FsaRosterPlan p, string start)
    {
        Assert.Equal(start, p.Legs[0].Dep);
        for (int i = 1; i < p.Legs.Count; i++) Assert.Equal(p.Legs[i - 1].Arr, p.Legs[i].Dep);
    }

    [Fact]
    public void Each_flight_leaves_from_where_the_last_one_landed_and_the_day_fits_the_time()
    {
        var r = FsaRoster.Build(Q(Network(), 3, 8 * 60));
        var p = r.Plan!;
        Assert.Equal(3, p.Legs.Count);
        Assert.Null(r.Note);
        AssertChained(p, "EKCH");
        Assert.True(p.DutyMinutes <= 8 * 60, $"{p.DutyMinutes} minutes");
    }

    [Fact]
    public void The_bookable_list_decides_only_the_first_flight()
    {
        // FS Airlines' bookable list holds only flights from where the pilot is (2026-12-03: EKCH, 3 flights in 12
        // hours came out as one): the rest of the day still comes from the whole schedule
        var net = Network();
        var fromHere = net.Where(x => x.Dep == "EKCH").Select(x => x.Id).ToList();
        var r = FsaRoster.Build(Q(net, 3, 8 * 60) with { FirstLegIds = fromHere });
        Assert.Equal(3, r.Plan!.Legs.Count);
        Assert.Null(r.Note);
        // and a first flight it does not list is never chosen
        int london = net.Single(x => x.Dep == "EKCH" && x.Arr == "EGLL").Id;
        var p = FsaRoster.Build(Q(net, 3, 8 * 60) with { FirstLegIds = new[] { london } }).Plan!;
        Assert.Equal("EGLL", p.Legs[0].Arr);
        Assert.Equal(3, p.Legs.Count);
    }

    [Fact]
    public void Light_aircraft_never_fly_a_roster()
    {
        var cessna = Ac(2, "C172", 9);
        var r = FsaRoster.Build(Q(Network(), 2, 8 * 60, ac: new[] { cessna }));
        Assert.Null(r.Plan);
        Assert.StartsWith("Rosters are flown in the airline's airliners", r.Note);
        // the airline's general aviation fleet, whatever the type
        var gaFleet = Ac(3, "B350", 9) with { FleetName = "general aviation" };
        Assert.True(FsaRoster.IsGeneralAviation(gaFleet));
        Assert.False(FsaRoster.IsGeneralAviation(Ac(4, "B738", 10)));
        // with an airliner beside it, the airliner flies
        Assert.Equal(1, FsaRoster.Build(Q(Network(), 2, 8 * 60, ac: new[] { cessna, Ac(1, "B752", 7) })).Plan!.AircraftId);
    }

    [Fact]
    public void Any_aircraft_takes_one_sized_for_the_day()
    {
        // short hops: a 737 rather than a 747
        var r = FsaRoster.Build(Q(Network(), 3, 8 * 60, ac: new[] { Ac(1, "B744", 7), Ac(2, "B738", 8) }));
        Assert.Equal("B738", r.Plan!.AircraftIcao);
        // and an airliner rather than a business jet, which flies only when picked
        Assert.Equal("A320", FsaRoster.Build(Q(Network(), 3, 8 * 60, ac: new[] { Ac(1, "C25C", 7), Ac(2, "A320", 8) })).Plan!.AircraftIcao);
        Assert.Equal("C25C", FsaRoster.Build(Q(Network(), 3, 8 * 60, ac: new[] { Ac(1, "C25C", 7) })).Plan!.AircraftIcao);
    }

    [Fact]
    public void Of_two_numbers_for_one_route_the_one_flying_today_is_taken()
    {
        var net = Network();
        var notToday = R("EKCH", "EGLL", 900, 1100) with { Id = 900, Number = "BVI0900", Days = "0000000" };
        net.Insert(0, notToday);
        var p = FsaRoster.Build(Q(net, 3, 8 * 60)).Plan!;
        Assert.DoesNotContain(p.Legs, l => l.RouteId == 900);
    }

    [Fact]
    public void Airports_suit_the_aircraft()
    {
        // London City's 4,951 feet: an A220-100 or E190 yes, an A321 or A380 no; grass never for a jet
        var city = new FsaRunwayInfo(4951, 98, "A");
        Assert.True(FsaAirportFit.Suits("BCS1", city));
        Assert.True(FsaAirportFit.Suits("E190", city));
        Assert.False(FsaAirportFit.Suits("A321", city));
        Assert.False(FsaAirportFit.Suits("A388", new FsaRunwayInfo(8000, 148, "A")));
        Assert.False(FsaAirportFit.Suits("A388", new FsaRunwayInfo(12000, 130, "A")));   // too narrow
        Assert.True(FsaAirportFit.Suits("A388", new FsaRunwayInfo(12000, 197, "A")));
        Assert.False(FsaAirportFit.Suits("B738", new FsaRunwayInfo(8000, 100, "G")));
        Assert.True(FsaAirportFit.Suits("ZZZZ", new FsaRunwayInfo(1000, 30, "G")));   // a type not listed is not judged
        Assert.True(FsaAirportFit.Suits("A321", null));                              // nor an airport with no data
        // in a roster: with Stockholm's runway too short for the aircraft, no flight goes there
        Func<string, FsaRunwayInfo?> rwy = icao => icao == "ESSA" ? city : new FsaRunwayInfo(11000, 150, "A");
        var p = FsaRoster.Build(Q(Network(), 2, 8 * 60, ac: new[] { Ac(1, "A321", 7) }) with { Runway = rwy }).Plan!;
        Assert.DoesNotContain(p.Legs, l => l.Arr == "ESSA");
    }

    [Fact]
    public void A_diversion_offers_the_flight_on_to_where_it_was_going()
    {
        var plan = FsaRoster.Build(Q(Network(), 3, 8 * 60)).Plan!;
        var s = FsaRosterState.From(plan, "EKCH", false, 480, Wed);
        var first = s.Next!;
        // diverted: the flight on is offered, and the roster is not finished while it is
        var (moved, _) = s.AfterFlight(first.Dep, "EDDH");
        Assert.True(moved);
        Assert.Equal(new FsaCarryOn("EDDH", first.Arr), s.CarryOn);
        // accepted: it is the next roster flight, and flying it moves the roster on to the planned second flight
        var second = s.Next!;
        s.AcceptCarryOn(new FsaRosterLeg("EDDH", first.Arr, 60, 0, "", Charter: true));
        Assert.Null(s.CarryOn);
        Assert.True(s.Next!.Charter);
        Assert.False(s.Next!.IsNew);
        Assert.True(s.AfterFlight("EDDH", first.Arr).advanced);
        Assert.Equal(second, s.Next);
        // a diversion on the last flight keeps the roster until the flight on is answered
        var last = FsaRosterState.From(plan with { Legs = plan.Legs.Take(1).ToList() }, "EKCH", false, 480, Wed);
        last.AfterFlight(first.Dep, "EDDH");
        Assert.False(last.Finished);
        last.DeclineCarryOn();
        Assert.True(last.Finished);
        // diverted to where the next flight leaves from anyway: nothing to offer
        var chain = new FsaRosterState { Legs = new() { new("EKCH", "ESSA", 70, 1, "BVI0001"), new("EFHK", "EKCH", 100, 3, "BVI0003") } };
        Assert.True(chain.AfterFlight("EKCH", "EFHK").advanced);
        Assert.Null(chain.CarryOn);
    }

    [Fact]
    public void A_short_roster_says_which_flight_would_not_fit()
    {
        // one long flight out, and the only way on takes longer than the time left
        var net = new List<FsaRoute> { R("EKCH", "OTHH", 900, 1500), R("OTHH", "EKCH", 1600, 2200) };
        Func<string, string, double?> far = (a, b) => a == b ? 0 : 2_700;   // a 6-hour flight is believable at this distance
        var r = FsaRoster.Build(Q(net, 3, 12 * 60) with { DistanceNm = far });
        Assert.Single(r.Plan!.Legs);
        Assert.EndsWith("The shortest flight on from OTHH, to EKCH (6 hours), would make the day 12 hours 45 minutes, over the 12 hours you have.", r.Note);
        var none = FsaRoster.Build(Q(new List<FsaRoute> { R("EKCH", "OTHH", 900, 1500) }, 3, 12 * 60) with { DistanceNm = far });
        Assert.EndsWith("The airline's schedule has no flight on from OTHH that this aircraft can fly.", none.Note);
    }

    [Fact]
    public void Ending_back_home_ends_back_home()
    {
        var p = FsaRoster.Build(Q(Network(), 3, 8 * 60, home: true)).Plan!;
        AssertChained(p, "EKCH");
        Assert.Equal("EKCH", p.Legs[^1].Arr);
    }

    [Fact]
    public void No_route_is_flown_twice_in_a_day()
    {
        var p = FsaRoster.Build(Q(Network(), 4, 12 * 60)).Plan!;
        Assert.Equal(p.Legs.Count, p.Legs.Select(l => l.Dep + l.Arr).Distinct().Count());
    }

    [Fact]
    public void Too_little_time_for_the_flights_asked_gives_fewer_and_says_so()
    {
        // 3 hours: two short flights and a turnaround fit, three cannot
        var r = FsaRoster.Build(Q(Network(), 3, 180));
        Assert.Equal(2, r.Plan!.Legs.Count);
        Assert.Contains("Only 2 flights fit", r.Note);
        Assert.True(r.Plan.DutyMinutes <= 180);
    }

    [Fact]
    public void Training_flights_flights_booked_by_others_and_taken_flights_are_never_used()
    {
        var routes = new List<FsaRoute>
        {
            R("EKCH", "ESSA", 800, 910, flightType: 1),
            R("EKCH", "EGLL", 900, 1100, state: 2),
            R("EKCH", "LFPG", 900, 1050),
            R("EKCH", "EDDF", 900, 1030),
        };
        string booked = routes[3].Number;
        var r = FsaRoster.Build(Q(routes, 1, 300, booked: new[] { booked }));
        Assert.Equal("LFPG", r.Plan!.Legs.Single().Arr);
    }

    [Fact]
    public void A_route_that_does_not_allow_the_aircraft_type_is_not_used()
    {
        var routes = new List<FsaRoute> { R("EKCH", "ESSA", 800, 910, types: "12,13"), R("EKCH", "EGLL", 900, 1100, types: "7") };
        Assert.Equal("EGLL", FsaRoster.Build(Q(routes, 1, 300)).Plan!.Legs.Single().Arr);
    }

    [Fact]
    public void A_route_out_of_the_aircrafts_range_is_not_used()
    {
        var routes = new List<FsaRoute> { R("EKCH", "KJFK", 900, 1700), R("EKCH", "ESSA", 800, 910) };
        var q = Q(routes, 1, 12 * 60, ac: new[] { Ac(1, "DH8D", 0) }) with { DistanceNm = (a, b) => b == "KJFK" ? 3300 : 300 };
        Assert.Equal("ESSA", FsaRoster.Build(q).Plan!.Legs.Single().Arr);
    }

    [Fact]
    public void A_route_tied_to_another_aircraft_is_not_used()
    {
        var routes = new List<FsaRoute> { R("EKCH", "ESSA", 800, 910, aircraftId: 99), R("EKCH", "EGLL", 900, 1100) };
        Assert.Equal("EGLL", FsaRoster.Build(Q(routes, 1, 300)).Plan!.Legs.Single().Arr);
    }

    [Fact]
    public void No_aircraft_no_roster_with_the_reason()
    {
        var r = FsaRoster.Build(Q(Network(), 2, 300, ac: Array.Empty<FsaAircraft>()));
        Assert.Null(r.Plan);
        Assert.Contains("No aircraft", r.Note);
    }

    [Fact]
    public void Nothing_from_here_no_roster_with_the_reason()
    {
        var r = FsaRoster.Build(Q(new List<FsaRoute> { R("ESSA", "EFHK", 800, 900) }, 2, 300));
        Assert.Null(r.Plan);
        Assert.Contains("No roster", r.Note);
    }

    [Fact]
    public void Show_another_never_gives_the_same_roster_again()
    {
        var first = FsaRoster.Build(Q(Network(), 2, 6 * 60)).Plan!;
        var second = FsaRoster.Build(Q(Network(), 2, 6 * 60, avoid: new[] { first.Signature })).Plan!;
        Assert.NotEqual(first.Signature, second.Signature);
        AssertChained(second, "EKCH");
    }

    [Fact]
    public void Flights_the_schedule_does_not_run_today_are_still_possible_but_todays_come_first()
    {
        var routes = new List<FsaRoute> { R("EKCH", "ESSA", 800, 910, days: "1"), R("EKCH", "EGLL", 800, 910, days: "3") };
        Assert.Equal("EGLL", FsaRoster.Build(Q(routes, 1, 300)).Plan!.Legs.Single().Arr);
        var mondayOnly = new List<FsaRoute> { R("EKCH", "ESSA", 800, 910, days: "1") };
        Assert.Equal("ESSA", FsaRoster.Build(Q(mondayOnly, 1, 300)).Plan!.Legs.Single().Arr);
    }

    [Fact]
    public void A_real_world_route_fills_a_gap_in_the_schedule_and_is_marked_new()
    {
        var routes = new List<FsaRoute> { R("EKCH", "ESSA", 800, 910) };   // nothing back from Stockholm
        var rw = new Dictionary<string, FsaRealWorldRoute>
        {
            ["ESSA>EKCH"] = new("ESSA", "EKCH", 20, new Dictionary<string, int>(), "2026-12-01"),
            ["EKCH>ESSA"] = new("EKCH", "ESSA", 20, new Dictionary<string, int>(), "2026-12-01"),   // the airline flies it: not new
        };
        var p = FsaRoster.Build(Q(routes, 2, 6 * 60, home: true, rw: rw)).Plan!;
        Assert.False(p.Legs[0].IsNew);
        Assert.True(p.Legs[1].IsNew);
        Assert.Equal(("ESSA", "EKCH"), (p.Legs[1].Dep, p.Legs[1].Arr));
    }

    [Fact]
    public void The_schedule_is_preferred_over_new_routes()
    {
        var routes = new List<FsaRoute> { R("EKCH", "ESSA", 800, 910) };
        var rw = new Dictionary<string, FsaRealWorldRoute> { ["EKCH>EGLL"] = new("EKCH", "EGLL", 50, new Dictionary<string, int>(), "") };
        Assert.False(FsaRoster.Build(Q(routes, 1, 300, rw: rw)).Plan!.Legs.Single().IsNew);
    }

    [Fact]
    public void Never_more_than_eight_flights()
    {
        var p = FsaRoster.Build(Q(Network(), 20, 24 * 60)).Plan;
        Assert.True(p == null || p.Legs.Count <= FsaRoster.MaxFlights);
    }

    [Fact]
    public void After_flight_moves_on_for_the_next_flight_and_not_for_another()
    {
        var s = new FsaRosterState
        {
            Legs = new() { new("EKCH", "ESSA", 70, 1, "BVI0001"), new("ESSA", "EFHK", 60, 2, "BVI0002"), new("EFHK", "EKCH", 100, 3, "BVI0003") },
        };
        var (moved, note) = s.AfterFlight("EGLL", "LFPG");
        Assert.False(moved);
        Assert.Contains("was not on your roster", note);
        Assert.Equal(0, s.Done);
        Assert.True(s.AfterFlight("EKCH", "ESSA").advanced);
        Assert.Equal(1, s.Done);
        // diverted: flown from the right airport, landed elsewhere — counted, and the next leg's move is mentioned
        var (div, why) = s.AfterFlight("ESSA", "ENGM");
        Assert.True(div);
        Assert.Contains("leaves from EFHK", why);
        Assert.Equal(new FsaCarryOn("ENGM", "EFHK"), s.CarryOn);   // the flight on to Helsinki is offered
        s.DeclineCarryOn();
        Assert.True(s.AfterFlight("EFHK", "EKCH").advanced);
        Assert.True(s.Finished);
        Assert.Null(s.Next);
    }

    [Fact]
    public void A_new_route_once_added_keeps_its_place_with_its_number()
    {
        var s = new FsaRosterState { Legs = new() { new("EKCH", "ESSA", 70, 1, "BVI0001"), new("ESSA", "EKCH", 70, 0, "") } };
        Assert.True(s.Legs[1].IsNew);
        s.Scheduled(1, 55, "BVI0055");
        Assert.Equal(new FsaRosterLeg("ESSA", "EKCH", 70, 55, "BVI0055"), s.Legs[1]);
    }

    [Fact]
    public void Lines_give_times_and_mark_flown_and_next()
    {
        var plan = new FsaRosterPlan(1, "B752", "OY-1", 7, new[] { new FsaRosterLeg("EKCH", "ESSA", 70, 1, "BVI0001"), new FsaRosterLeg("ESSA", "EKCH", 70, 0, "") }, 0);
        var lines = FsaRoster.Lines(plan, Wed, x => x, _ => "757-200", done: 1);
        Assert.StartsWith("2 flights in 757-200 OY-1: 2 hours 20 minutes flying, 3 hours 5 minutes with turnarounds, ending at EKCH.", lines[0]);
        Assert.Equal("1. BVI0001, EKCH to ESSA, 1 hour 10 minutes. Flown.", lines[1]);
        Assert.Equal("2. New route (you add it to the schedule), ESSA to EKCH, 1 hour 10 minutes, off about 08:00, landing about 09:10 UTC. Next.", lines[2]);
        Assert.Contains("add it to the schedule", lines[3]);
    }

    [Fact]
    public void A_schedule_the_size_of_the_airlines_is_rostered_quickly()
    {
        var rnd = new Random(7);
        var airports = Enumerable.Range(0, 200).Select(i => i == 0 ? "EKCH" : $"X{i:000}").ToArray();
        var routes = new List<FsaRoute>();
        for (int i = 0; i < 5000; i++)
        {
            string a = airports[rnd.Next(airports.Length)], b = airports[rnd.Next(airports.Length)];
            if (a == b) continue;
            int dep = rnd.Next(0, 23) * 100, mins = rnd.Next(40, 400);
            int arr = (dep / 100 * 60 + mins) % 1440;
            routes.Add(R(a, b, dep, arr / 60 * 100 + arr % 60));
        }
        var aircraft = new[] { Ac(1, "B752", 7), Ac(2, "A320", 8), Ac(3, "B738", 9) };
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = FsaRoster.Build(Q(routes, 8, 16 * 60, home: true, ac: aircraft));
        Assert.True(sw.ElapsedMilliseconds < 3000, $"{sw.ElapsedMilliseconds} ms");
        if (r.Plan is { } p)
        {
            AssertChained(p, "EKCH");
            Assert.Equal("EKCH", p.Legs[^1].Arr);
            Assert.True(p.DutyMinutes <= 16 * 60);
        }
    }

    [Fact]
    public void A_replacement_partway_through_ends_at_the_days_home_and_avoids_places_already_visited()
    {
        var routes = new List<FsaRoute>
        {
            R("ESSA", "EKCH", 1000, 1110), R("ESSA", "EFHK", 1000, 1100), R("ESSA", "ENGM", 1000, 1100),
            R("EFHK", "EKCH", 1300, 1410), R("ENGM", "EKCH", 1300, 1410),
        };
        var q = new FsaRosterRequest("ESSA", 2, 5 * 60, true, new[] { Ac(1, "B752", 7, "ESSA") }, routes, Array.Empty<string>(), Wed, Nm,
            EndAt: "EKCH", AlreadyVisited: new[] { "EKCH", "EFHK" });
        var p = FsaRoster.Build(q).Plan!;
        Assert.Equal(new[] { "ENGM", "EKCH" }, p.Legs.Select(l => l.Arr));
    }

    private static FsaAirlineFlight F(int id, string dep, string arr, DateTime when) =>
        new(id, 1, "me", "BVI", dep, arr, when, "B752", 1, 300, 100, 0, 0, 0, 0, 90, 150);

    [Fact]
    public void Flights_filed_while_closed_are_caught_up_once_and_only_when_away_from_the_next_departure()
    {
        var made = new DateTime(2026, 12, 3, 8, 0, 0, DateTimeKind.Utc);
        var s = new FsaRosterState
        {
            CreatedUtc = made,
            Legs = new() { new("EKCH", "ESSA", 70, 1, "BVI0001"), new("ESSA", "EFHK", 60, 2, "BVI0002"), new("EFHK", "EKCH", 100, 3, "BVI0003") },
        };
        var mine = new[] { F(5, "EGLL", "EKCH", made.AddDays(-1)), F(6, "EKCH", "ESSA", made.AddHours(2)), F(7, "ESSA", "EFHK", made.AddHours(4)) };
        Assert.Equal(0, s.CatchUp(mine, "EKCH"));   // standing at the next departure: nothing flown yet
        Assert.Equal(2, s.CatchUp(mine, "EFHK"));
        Assert.Equal(2, s.Done);
        Assert.Equal(0, s.CatchUp(mine, "ESSA"));   // the same reports never count twice
        Assert.True(s.Counted(7));
    }

    [Fact]
    public void A_roster_made_by_hand_starts_empty_and_is_not_finished_until_its_flights_are_flown()
    {
        var s = new FsaRosterState { Manual = true };
        Assert.False(s.Finished);
        Assert.Null(s.Next);
        s.Append(new("EKCH", "ESSA", 70, 1, "BVI0001"));
        s.Append(new("ESSA", "EKCH", 70, 2, "BVI0002"));
        Assert.Equal("BVI0001", s.Next!.Number);
        Assert.True(s.AfterFlight("EKCH", "ESSA").advanced);
        Assert.False(s.Remove(0));   // flown: stays
        Assert.True(s.Remove(1));
        Assert.True(s.Finished);
        Assert.False(s.Remove(5));
    }

    [Fact]
    public void Lines_without_an_aircraft_leave_it_out()
    {
        var plan = new FsaRosterPlan(0, "", "", 0, new[] { new FsaRosterLeg("EKCH", "ESSA", 70, 1, "BVI0001") }, 0);
        Assert.StartsWith("1 flight: 1 hour 10 minutes flying", FsaRoster.Lines(plan, Wed, x => x, x => x)[0]);
    }
}
