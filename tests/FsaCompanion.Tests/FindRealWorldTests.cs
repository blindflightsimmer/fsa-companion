using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FindRealWorldTests
{
    // EGNX, EGLL, LFPG, KJFK roughly where they are
    private static readonly Dictionary<string, (double lat, double lon)> Pos = new()
    {
        ["EGNX"] = (52.83, -1.33), ["EGLL"] = (51.47, -0.45), ["LFPG"] = (49.01, 2.55), ["KJFK"] = (40.64, -73.78), ["EIDW"] = (53.42, -6.27),
    };

    private static (double lat, double lon)? P(string icao) => Pos.TryGetValue(icao, out var p) ? p : null;

    private static FsaAircraft Ac(int id, string icao, string loc, double condition = 100, int status = 0, int typeId = 1) =>
        new(id, icao, $"G-{id}", "", loc, condition, 1, 0, status, null, typeId);

    private static FsaRoute R(string number, string dep, string arr, string types = "-1", string days = "1234567") =>
        new(1, number, dep, "United Kingdom", arr, "France", 900, 1030, 1, days, 0, 0, 0, types);

    private static FsaRealWorldRoute W(string dep, string arr, int n, string type = "A320") =>
        new(dep, arr, n, new Dictionary<string, int> { [type] = n }, "2026-12-07");

    private static Dictionary<string, FsaRealWorldRoute> Real(params FsaRealWorldRoute[] r) =>
        r.ToDictionary(x => x.Dep + ">" + x.Arr, StringComparer.OrdinalIgnoreCase);

    private static readonly FindRealWorldFilter Any = new(null, null, null, 0, false);

    private static List<FindRealWorldEntry> Run(Dictionary<string, FsaRealWorldRoute> real, List<FsaRoute> schedule, List<FsaAircraft> fleet,
        FindRealWorldFilter? f = null) =>
        FsaFindRealWorld.List(real, schedule, schedule, fleet, P, _ => "France", f ?? Any, '1', out _);

    [Fact]
    public void A_training_aircraft_is_never_offered()
    {
        // RA-ELL at EGLL (training fleet) was offered for the real-world EGLL-EDDM route
        var real = Real(W("EGNX", "LFPG", 10));
        var schedule = new List<FsaRoute> { R("BVI1", "EGNX", "LFPG") };
        Assert.Empty(Run(real, schedule, new() { Ac(1, "A320", "EGNX") with { FleetName = "training fleet" } }));
        Assert.Empty(Run(real, new(), new() { Ac(1, "A320", "EGNX") with { FleetName = "training fleet" } }));
        Assert.Single(Run(real, new(), new() { Ac(1, "A320", "EGNX") with { FleetName = "European domestics" } }));
    }

    [Fact]
    public void A_scheduled_route_needs_an_aircraft_there_that_may_fly_it()
    {
        var real = Real(W("EGNX", "LFPG", 10));
        var schedule = new List<FsaRoute> { R("BVI1", "EGNX", "LFPG") };
        Assert.Empty(Run(real, schedule, new() { Ac(1, "A320", "EGLL") }));          // aircraft elsewhere
        var e = Assert.Single(Run(real, schedule, new() { Ac(1, "A320", "EGNX") }));
        Assert.True(e.Scheduled);
        Assert.Equal("BVI1", e.Route!.Number);
        Assert.Equal(1, e.Aircraft!.Id);
    }

    [Fact]
    public void A_scheduled_route_keeps_to_its_own_aircraft_types()
    {
        var real = Real(W("EGNX", "LFPG", 10));
        var schedule = new List<FsaRoute> { R("BVI1", "EGNX", "LFPG", types: "7") };
        Assert.Empty(Run(real, schedule, new() { Ac(1, "A320", "EGNX", typeId: 3) }));
        Assert.Single(Run(real, schedule, new() { Ac(1, "A320", "EGNX", typeId: 7) }));
    }

    [Fact]
    public void A_route_not_in_the_schedule_is_offered_only_with_an_aircraft_there_that_can_fly_it()
    {
        var real = Real(W("EGNX", "LFPG", 12), W("EGNX", "KJFK", 3, "B77W"));
        var fleet = new List<FsaAircraft> { Ac(1, "DH8D", "EGNX") };   // a Dash 8 reaches Paris, not New York
        var e = Assert.Single(Run(real, new(), fleet));
        Assert.False(e.Scheduled);
        Assert.Equal("LFPG", e.Arr);
        Assert.Equal(1, e.Aircraft!.Id);
        Assert.Empty(Run(real, new(), new() { Ac(2, "A320", "EIDW") }));   // nothing at the departure
    }

    [Fact]
    public void Busy_tired_or_poor_aircraft_do_not_count()
    {
        var real = Real(W("EGNX", "LFPG", 12));
        Assert.Empty(Run(real, new(), new() { Ac(1, "A320", "EGNX", status: 1) }));
        Assert.Empty(Run(real, new(), new() { Ac(1, "A320", "EGNX", condition: 40) }));
    }

    [Fact]
    public void A_pair_in_the_schedule_is_never_also_offered_as_not_in_it()
    {
        var real = Real(W("EGNX", "LFPG", 12));
        var schedule = new List<FsaRoute> { R("BVI1", "EGNX", "LFPG", types: "7") };
        // its only aircraft may not fly the scheduled flight: the pair is left out, not shown as unscheduled
        Assert.Empty(FsaFindRealWorld.List(real, new List<FsaRoute>(), schedule, new List<FsaAircraft> { Ac(1, "A320", "EGNX", typeId: 3) }, P, _ => null, Any, '1', out _));
    }

    [Fact]
    public void From_and_to_narrow_both_kinds_and_busiest_comes_first()
    {
        var real = Real(W("EGNX", "LFPG", 5), W("EGNX", "EGLL", 9), W("EIDW", "LFPG", 20));
        var fleet = new List<FsaAircraft> { Ac(1, "A320", "EGNX"), Ac(2, "A320", "EIDW") };
        var list = Run(real, new() { R("BVI1", "EGNX", "LFPG") }, fleet, new(From: "EGNX", To: null, Country: null, LengthIndex: 0, TodayOnly: false));
        Assert.Equal(new[] { "EGLL", "LFPG" }, list.Select(e => e.Arr));
        Assert.Equal(new[] { "LFPG" }, Run(real, new(), fleet, new(null, "LFPG", null, 0, false)).Where(e => e.Dep == "EGNX").Select(e => e.Arr));
        Assert.Equal("EIDW", Run(real, new(), fleet).First().Dep);
    }

    [Fact]
    public void The_closest_type_to_what_really_flies_it_is_named()
    {
        var real = Real(W("EGNX", "LFPG", 12, "A20N"));
        var fleet = new List<FsaAircraft> { Ac(1, "B738", "EGNX"), Ac(2, "A321", "EGNX", condition: 70) };
        Assert.Equal(2, Assert.Single(Run(real, new(), fleet)).Aircraft!.Id);   // A320 family beats condition
    }

    [Fact]
    public void Lines_say_in_the_schedule_or_not()
    {
        var real = W("EGNX", "LFPG", 12);
        var un = new FindRealWorldEntry(real, null, Ac(1, "A320", "EGNX"), 80, 400);
        string line = FsaFindRealWorld.Line(un, i => i, r => r.Number, t => t, canAdd: true);
        Assert.StartsWith("Not in the schedule: EGNX to LFPG, about 1 hour 20 minutes.", line);
        Assert.EndsWith("Add it to the schedule, or book it as a charter.", line);
        Assert.EndsWith("Book it as a charter.", FsaFindRealWorld.Line(un, i => i, r => r.Number, t => t, canAdd: false));
        var sch = new FindRealWorldEntry(real, R("BVI1", "EGNX", "LFPG"), Ac(1, "A320", "EGNX"), 90, 400);
        Assert.StartsWith("BVI1. Flown 12 times on 7 December in the real world", FsaFindRealWorld.Line(sch, i => i, r => r.Number, t => t, true));
    }
}

public class FindRealWorldMatchingTests
{
    private static readonly Dictionary<string, (double lat, double lon)> Pos = new()
    {
        ["EGNX"] = (52.83, -1.33), ["EGAA"] = (54.66, -6.22), ["LPMA"] = (32.70, -16.77), ["EDDK"] = (50.87, 7.14), ["EGLL"] = (51.47, -0.45),
        ["EGJB"] = (49.43, -2.60), ["OMDW"] = (24.90, 55.16),
    };

    private static FsaAircraft Ac(int id, string icao, string loc, double condition = 100) => new(id, icao, $"G-{id}", "", loc, condition, 1, 0, 0, null, 1);

    private static FsaAircraft Pick(string dep, string arr, Dictionary<string, int> types, params FsaAircraft[] fleet)
    {
        var real = new Dictionary<string, FsaRealWorldRoute>(StringComparer.OrdinalIgnoreCase) { [dep + ">" + arr] = new(dep, arr, 9, types, "2026-12-07") };
        return Assert.Single(FsaFindRealWorld.List(real, new List<FsaRoute>(), new List<FsaRoute>(), fleet.ToList(),
            i => Pos.TryGetValue(i, out var p) ? p : null, _ => null, new FindRealWorldFilter(null, null, null, 0, false), '1', out _)).Aircraft!;
    }

    [Fact]
    public void A_turboprop_route_gets_the_narrow_body_not_the_md11_even_in_worse_condition() =>
        Assert.Equal("A20N", Pick("EGNX", "EGAA", new() { ["AT76"] = 5, ["DH8D"] = 3 }, Ac(1, "MD11", "EGNX", 100), Ac(2, "A20N", "EGNX", 70)).Icao);

    [Fact]
    public void A_737_route_to_madeira_gets_the_a320neo() =>
        Assert.Equal("A20N", Pick("EGNX", "LPMA", new() { ["B738"] = 6, ["A321"] = 2 }, Ac(1, "MD11", "EGNX"), Ac(2, "A20N", "EGNX", 65)).Icao);

    [Fact]
    public void A_cargo_767_route_gets_the_md11() =>
        Assert.Equal("MD11", Pick("EGNX", "EDDK", new() { ["B763"] = 4 }, Ac(1, "MD11", "EGNX", 70), Ac(2, "A20N", "EGNX")).Icao);

    private static FindRealWorldEntry One(string dep, string arr, Dictionary<string, int> types, Func<string, FsaRunwayInfo?>? runways, params FsaAircraft[] fleet)
    {
        var real = new Dictionary<string, FsaRealWorldRoute>(StringComparer.OrdinalIgnoreCase) { [dep + ">" + arr] = new(dep, arr, 2, types, "2026-12-07") };
        return Assert.Single(FsaFindRealWorld.List(real, new List<FsaRoute>(), new List<FsaRoute>(), fleet.ToList(),
            i => Pos.TryGetValue(i, out var p) ? p : null, _ => null, new FindRealWorldFilter(null, null, null, 0, false), '1', out _, runwayOf: runways));
    }

    [Fact]
    public void With_no_type_recorded_a_short_hop_gets_the_narrow_body_and_a_long_one_the_wide_body()
    {
        Assert.Equal("A20N", One("EGNX", "EGJB", new(), null, Ac(1, "MD11", "EGNX"), Ac(2, "A20N", "EGNX", 70)).Aircraft!.Icao);
        Assert.Equal("MD11", One("EGNX", "OMDW", new(), null, Ac(1, "MD11", "EGNX", 70), Ac(2, "A20N", "EGNX")).Aircraft!.Icao);   // the A320neo cannot reach anyway
    }

    [Fact]
    public void An_aircraft_too_big_for_the_runway_comes_last_and_the_line_says_so()
    {
        Func<string, FsaRunwayInfo?> rwy = i => i == "EGJB" ? new FsaRunwayInfo(4800, 150, "A") : new FsaRunwayInfo(9500, 150, "A");
        // the MD-11 would even be the family match; the runway still decides
        var e = One("EGNX", "EGJB", new() { ["B763"] = 2 }, rwy, Ac(1, "MD11", "EGNX"), Ac(2, "AT76", "EGNX", 60));
        Assert.Equal("AT76", e.Aircraft!.Icao);
        Assert.False(e.RunwayShort);
        var only = One("EGNX", "EGJB", new(), rwy, Ac(1, "MD11", "EGNX"));   // nothing else there: still offered, with the warning
        Assert.True(only.RunwayShort);
        Assert.Contains("EGJB's longest runway, 4,800 feet, is short for it.", FsaFindRealWorld.Line(only, i => i, r => r.Number, t => t, true));
    }

    [Fact]
    public void Size_classes()
    {
        Assert.Equal(2, FsaRealWorldRoutes.Size("AT76"));
        Assert.Equal(3, FsaRealWorldRoutes.Size("E195"));
        Assert.Equal(4, FsaRealWorldRoutes.Size("A20N"));
        Assert.Equal(5, FsaRealWorldRoutes.Size("MD11"));
        Assert.Equal(6, FsaRealWorldRoutes.Size("B744"));
        Assert.Equal(1, FsaRealWorldRoutes.Size("C172"));
        Assert.Null(FsaRealWorldRoutes.Size("ZZZZ"));
    }

    [Fact]
    public void A_flight_leaving_now_heads_the_list_and_takes_its_routes_figures()
    {
        var real = new Dictionary<string, FsaRealWorldRoute>(StringComparer.OrdinalIgnoreCase)
        {
            ["EGNX>LPMA"] = new("EGNX", "LPMA", 3, new Dictionary<string, int> { ["B738"] = 3 }, "2026-12-07"),
            ["EGNX>EGAA"] = new("EGNX", "EGAA", 20, new Dictionary<string, int> { ["A320"] = 20 }, "2026-12-07"),
        };
        var live = new List<LiveDeparture> { new("EXS123", "B738", "G-JZHA", "Jet2", "EGNX", "LPMA", LivePhase.Taxiing) };
        var list = FsaFindRealWorld.List(real, new List<FsaRoute>(), new List<FsaRoute>(), new List<FsaAircraft> { Ac(1, "A20N", "EGNX") },
            i => Pos.TryGetValue(i, out var p) ? p : null, _ => null, new FindRealWorldFilter("EGNX", null, null, 0, false), '1', out int total, live);
        Assert.Equal(2, total);
        Assert.Equal("LPMA", list[0].Arr);
        Assert.NotNull(list[0].Live);
        Assert.Equal(3, list[0].Real!.Flights);   // the file's line for the pair folded into the live one
        Assert.Equal("EGAA", list[1].Arr);
        string line = FsaFindRealWorld.Line(list[0], i => i, r => r.Number, t => t, true);
        Assert.StartsWith("Leaving now in the real world: EXS123, Jet2, B738, taxiing, to LPMA. Not in the schedule", line);
    }

    [Fact]
    public void With_only_To_a_flight_arriving_now_offers_its_route_from_where_it_came()
    {
        var real = new Dictionary<string, FsaRealWorldRoute>(StringComparer.OrdinalIgnoreCase)
        {
            ["EGNX>LPMA"] = new("EGNX", "LPMA", 3, new Dictionary<string, int> { ["B738"] = 3 }, "2026-12-07"),
        };
        var live = new List<LiveDeparture>
        {
            new("EXS124", "B738", "G-JZHB", "Jet2", "EGNX", "LPMA", LivePhase.Landing),
            new("EXS126", "B738", "G-JZHC", "Jet2", "EGNX", "LPMA", LivePhase.Arrived),
            new("TAP1680", "A20N", "CS-TVA", "TAP Air Portugal", "LPPT", "LPMA", LivePhase.TaxiingIn),   // no airline aircraft at LPPT
        };
        var list = FsaFindRealWorld.List(real, new List<FsaRoute>(), new List<FsaRoute>(), new List<FsaAircraft> { Ac(1, "A20N", "EGNX") },
            i => Pos.TryGetValue(i, out var p) ? p : null, _ => null, new FindRealWorldFilter(null, "LPMA", null, 0, false), '1', out int total, live);
        Assert.Equal(1, total);   // one line per origin; the file's EGNX>LPMA line folded in
        Assert.Equal(("EGNX", "LPMA", 1), (list[0].Dep, list[0].Arr, list[0].AlsoLeaving));
        string line = FsaFindRealWorld.Line(list[0], i => i, r => r.Number, t => t, true);
        Assert.StartsWith("Arriving now in the real world: EXS124, Jet2, B738, landing, from EGNX, and 1 more flight from there. Not in the schedule", line);
        Assert.Contains("Aircraft at EGNX: ", line);
    }
}

public class LiveDeparturesTests
{
    private const string Point = """
    {"ac":[
      {"flight":"BAW81   ","t":"A35K","r":"G-XWBB","alt_baro":"ground","gs":12.2,"seen":0.2},
      {"flight":"EIN164  ","t":"A20N","r":"EI-NSB","alt_baro":"ground","gs":12.8,"seen":0.3},
      {"flight":"SHT2J   ","t":"A320","r":"G-EUYS","alt_baro":5375,"gs":257.9,"baro_rate":1472,"seen":0.0},
      {"flight":"BAW484C ","t":"A20N","r":"G-TTNC","alt_baro":3000,"gs":200,"baro_rate":-900,"seen":0.0},
      {"flight":"AAL109  ","t":"B772","r":"N753AN","alt_baro":"ground","gs":0.2,"seen":0.0},
      {"flight":"VIR165  ","t":"A339","r":"G-VEYR","alt_baro":"ground","gs":7.8,"seen":90},
      {"flight":"AOPS    ","t":"SERV","alt_baro":"ground","gs":0,"seen":1},
      {"flight":"GCMRC   ","t":"C152","alt_baro":650,"gs":57,"baro_rate":600,"seen":0}
    ]}
    """;

    [Fact]
    public void Departures_are_airline_flights_leaving_here_on_the_ground_or_climbing()
    {
        var cands = FsaLiveDepartures.Candidates(FsaLiveDepartures.ParseAircraft(Point));
        Assert.Equal(new[] { "BAW81", "EIN164", "SHT2J", "AAL109" }, cands.Select(c => c.Callsign));   // descending, stale, service and GA dropped
        var routes = new Dictionary<string, LiveRoute>
        {
            ["BAW81"] = new("EGLL", "DGAA", "British Airways"), ["EIN164"] = new("EIDW", "EGLL", "Aer Lingus"),   // arriving: not a departure
            ["SHT2J"] = new("EGLL", "EGPH", "British Airways"), ["AAL109"] = new("EGLL", "KBOS", "American Airlines"),
        };
        var deps = FsaLiveDepartures.Departures(cands, cs => routes.TryGetValue(cs, out var r) ? r : null, "EGLL");
        Assert.Equal(new[] { ("BAW81", LivePhase.Taxiing), ("AAL109", LivePhase.AtStand), ("SHT2J", LivePhase.JustDeparted) },
            deps.Select(d => (d.Callsign, d.Phase)));
    }

    [Fact]
    public void Arrivals_are_airline_flights_ending_here_landing_taxiing_in_or_on_the_stand()
    {
        var cands = FsaLiveDepartures.ArrivalCandidates(FsaLiveDepartures.ParseAircraft(Point));
        Assert.Equal(new[] { "BAW81", "EIN164", "BAW484C", "AAL109" }, cands.Select(c => c.Callsign));   // climbing, stale, service and GA dropped
        var routes = new Dictionary<string, LiveRoute>
        {
            ["BAW81"] = new("EGLL", "DGAA", "British Airways"),   // leaving: not an arrival
            ["EIN164"] = new("EIDW", "EGLL", "Aer Lingus"), ["BAW484C"] = new("LEBL", "EGLL", "British Airways"),
            ["AAL109"] = new("KJFK", "EGLL", "American Airlines"),
        };
        var arr = FsaLiveDepartures.Arrivals(cands, cs => routes.TryGetValue(cs, out var r) ? r : null, "EGLL");
        Assert.Equal(new[] { ("BAW484C", LivePhase.Landing), ("EIN164", LivePhase.TaxiingIn), ("AAL109", LivePhase.Arrived) },
            arr.Select(d => (d.Callsign, d.Phase)));
        Assert.All(arr, d => Assert.True(d.Arriving));
        Assert.Equal("just arrived at the stand", FsaLiveDepartures.PhaseWords(LivePhase.Arrived));
    }

    [Fact]
    public void Route_answers()
    {
        var r = FsaLiveDepartures.ParseRoute("""{"response":{"flightroute":{"callsign":"BAW81","origin":{"icao_code":"EGLL"},"destination":{"icao_code":"DGAA"},"airline":{"name":"British Airways"}}}}""");
        Assert.Equal(new LiveRoute("EGLL", "DGAA", "British Airways"), r);
        Assert.Null(FsaLiveDepartures.ParseRoute("""{"response":"unknown callsign"}"""));
        Assert.Null(FsaLiveDepartures.ParseRoute("not json"));
        Assert.Empty(FsaLiveDepartures.ParseAircraft("<html>"));
    }

    [Fact]
    public void Point_url_is_invariant() =>
        Assert.Equal("https://api.adsb.lol/v2/point/51.4706/-0.4619/8", FsaLiveDepartures.PointUrl(51.4706, -0.4619, 8));
}

public class FindRealWorldEmptyReasonTests
{
    [Fact]
    public void An_empty_list_says_why()
    {
        string none = FsaFindRealWorld.EmptyReason("ZSPD", 0, 3, 3);
        Assert.StartsWith("No real-world routes are recorded from ZSPD. The figures come from volunteers' receivers", none);
        Assert.DoesNotContain("yet", none);
        Assert.StartsWith("ESSA has 81 real-world routes, but none of the airline's aircraft is free there", FsaFindRealWorld.EmptyReason("ESSA", 81, 0, 0));
        Assert.StartsWith("ESSA has 81 real-world routes, but the airline's aircraft there are below 60 percent", FsaFindRealWorld.EmptyReason("ESSA", 81, 2, 0));
        Assert.StartsWith("ESSA has 81 real-world routes and the airline has aircraft there, but none", FsaFindRealWorld.EmptyReason("ESSA", 81, 2, 1));
    }
}
