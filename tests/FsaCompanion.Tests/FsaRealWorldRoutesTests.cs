using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaRealWorldRoutesTests
{
    // the nightly job's output shape (tools/realworld/build_routes.py)
    private const string File = """
    {"generated":"2026-12-01T03:31:00Z","source":"OpenSky Network","cursor":77,
     "airports":{"EGLL":{"day":"2026-11-30","routes":[
        {"to":"GCRR","n":9,"types":{"A320":4,"A21N":1,"B738":3,"B38M":1}},
        {"to":"KJFK","n":22,"types":{"B77W":10,"A35K":8,"B789":4}}]},
      "KATL":{"day":"2026-11-27","routes":[]}}}
    """;

    [Fact]
    public void The_file_reads_into_routes_by_departure_and_arrival()
    {
        var all = FsaRealWorldRoutes.Parse(File);
        Assert.Equal(2, all.Count);
        var r = all["EGLL>GCRR"];
        Assert.Equal(9, r.Flights);
        Assert.Equal("2026-11-30", r.Day);
        Assert.Empty(FsaRealWorldRoutes.Parse("{}"));
    }

    [Fact]
    public void Types_are_matched_by_family_and_described_without_any_airline()
    {
        var r = FsaRealWorldRoutes.Parse(File)["EGLL>GCRR"];
        Assert.True(FsaRealWorldRoutes.FlownBy(r, "A20N"));    // an A320neo flies with the A320 family
        Assert.True(FsaRealWorldRoutes.FlownBy(r, "B739"));
        Assert.False(FsaRealWorldRoutes.FlownBy(r, "A359"));
        Assert.Equal("Flown 9 times on 30 November in the real world, mostly A320 family and 737.", FsaRealWorldRoutes.Describe(r));
    }

    [Fact]
    public void Where_to_fly_next_offers_the_busiest_real_world_routes_with_a_type_that_flies_them()
    {
        var routes = new List<FsaRoute>
        {
            new(1, "BVI0090", "EGLL", "", "GCRR", "", 1330, 1715, 16, "1234567", 0, 0, 0, ""),
            new(2, "BVI0091", "EGLL", "", "LFPG", "", 900, 1015, 16, "1234567", 0, 0, 0, ""),
        };
        var fleet = new List<FsaAircraft>
        {
            new(10, "B744", "G-AAAA", "", "EGLL", 100, 0, 0, 0, null),
            new(11, "A20N", "G-BBBB", "", "EGLL", 99, 0, 0, 0, null),
        };
        var real = FsaRealWorldRoutes.Parse(File);
        var input = new FlyNextInput("EGLL", routes, fleet, new List<FsaAirlineFlight>(), new List<FsaAirlineFlight> { MyFlight() },
            new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc),
            icao => icao switch { "EGLL" => (51.47, -0.46), "GCRR" => (28.95, -13.61), "LFPG" => (49.01, 2.55), _ => null },
            RealWorld: (d, a) => real.TryGetValue(d + ">" + a, out var w) ? w : null);
        var options = FsaFlyNext.Suggest(input);
        var o = options.Single(x => x.Reasons.Any(r => r.Kind == FlyNextKind.RealWorld));
        Assert.Equal("BVI0090", o.Route.Number);
        Assert.Equal("G-BBBB", o.Aircraft.Registration);   // the A320neo, a type that flies it, over the 747 in better condition
        Assert.Contains("one of the types that flies it", o.Reasons.First(r => r.Kind == FlyNextKind.RealWorld).Detail);
    }

    [Fact]
    public void Closeness_prefers_the_same_type_then_the_family_then_the_next_wanted_type()
    {
        Assert.Equal(0, FsaRealWorldRoutes.Closeness("A20N", "A20N", "B738"));
        Assert.Equal(1, FsaRealWorldRoutes.Closeness("A321", "A20N", "B738"));   // same family as the first wanted
        Assert.Equal(2, FsaRealWorldRoutes.Closeness("B738", "A20N", "B738"));
        Assert.Equal(3, FsaRealWorldRoutes.Closeness("B38M", "A20N", "B738"));
        Assert.Equal(int.MaxValue, FsaRealWorldRoutes.Closeness("B744", "A20N", null));
    }

    [Fact]
    public void The_real_world_list_has_every_flight_from_here_busiest_first_with_the_closest_aircraft_or_none()
    {
        var routes = new List<FsaRoute>
        {
            new(1, "BVI0090", "EGLL", "", "GCRR", "", 1330, 1715, 16, "1234567", 0, 0, 0, ""),
            new(2, "BVI0091", "EGLL", "", "KJFK", "", 900, 1700, 16, "1234567", 0, 0, 0, ""),
            new(3, "BVI0092", "EGLL", "", "LFPG", "", 900, 1015, 16, "1234567", 0, 0, 0, ""),   // not flown in the real world: not listed
        };
        var fleet = new List<FsaAircraft>
        {
            new(10, "B744", "G-AAAA", "", "EGLL", 100, 0, 0, 0, null),
            new(11, "A321", "G-BBBB", "", "EGLL", 99, 0, 0, 0, null),
        };
        var real = FsaRealWorldRoutes.Parse(File);
        var input = new FlyNextInput("EGLL", routes, fleet, new List<FsaAirlineFlight>(), new List<FsaAirlineFlight>(),
            new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc),
            icao => icao switch { "EGLL" => (51.47, -0.46), "GCRR" => (28.95, -13.61), "KJFK" => (40.64, -73.78), "LFPG" => (49.01, 2.55), _ => null },
            RealWorld: (d, a) => real.TryGetValue(d + ">" + a, out var w) ? w : null);
        var list = FsaFlyNext.RealWorldList(input);
        Assert.Equal(new[] { "BVI0091", "BVI0090" }, list.Select(o => o.Route.Number));   // 22 flights, then 9
        Assert.Equal("G-AAAA", list[0].Aircraft!.Registration);   // no 777, A350 or 787 here: the 747, the one that can fly it
        Assert.Equal("G-BBBB", list[1].Aircraft!.Registration);   // the A321, same family as the A320s seen, over the 747
        Assert.Contains("Aircraft here: G-BBBB, A321, one of the types that flies it.", FsaFlyNext.DescribeRealWorld(list[1], i => i));
        // no aircraft of the airline here at all: listed anyway, with a move offered
        var empty = FsaFlyNext.RealWorldList(input with { Fleet = new List<FsaAircraft>() });
        Assert.All(empty, o => Assert.Null(o.Aircraft));
        Assert.Contains("Fly this one offers to move one here", FsaFlyNext.DescribeRealWorld(empty[0], i => i));
    }

    [Fact]
    public void Kept_and_way_back_routes_read_with_their_own_day_and_never_over_the_latest_reading()
    {
        var all = FsaRealWorldRoutes.Parse("""
        {"airports":{"GCLP":{"day":"2026-12-24","routes":[{"to":"GCLA","n":3,"types":{}}],"more":[
            {"to":"LEMD","n":5,"types":{"A320":5},"day":"2026-12-16"},
            {"to":"EDDP","n":1,"types":{"B752":1},"day":"2026-12-19","back":1},
            {"to":"GCLA","n":9,"types":{},"day":"2026-12-16"}]}}}
        """);
        Assert.Equal(3, all.Count);
        Assert.Equal((3, "2026-12-24"), (all["GCLP>GCLA"].Flights, all["GCLP>GCLA"].Day));
        Assert.Equal("Flown 5 times on 16 December in the real world, mostly A320 family.", FsaRealWorldRoutes.Describe(all["GCLP>LEMD"]));
        Assert.Equal("Flown the other way once on 19 December in the real world, mostly 757.", FsaRealWorldRoutes.Describe(all["GCLP>EDDP"]));
    }

    [Fact]
    public void An_empty_real_world_list_says_the_real_reason()
    {
        var real = FsaRealWorldRoutes.Parse("""{"airports":{"GCLP":{"day":"2026-12-16","routes":[{"to":"GCLA","n":3,"types":{}},{"to":"GCXO","n":2,"types":{}}]}}}""");
        FsaRoute Route(string arr, string days) => new(1, "BVI0001", "GCLP", "", arr, "", 900, 1200, 16, days, 0, 0, 0, "");
        var input = new FlyNextInput("GCLP", new List<FsaRoute> { Route("LEMD", "1234567") }, new List<FsaAircraft>(), new List<FsaAirlineFlight>(), new List<FsaAirlineFlight>(),
            new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc), _ => null,   // a Wednesday
            RealWorld: (d, a) => real.TryGetValue(d + ">" + a, out var w) ? w : null);
        Assert.StartsWith("No real-world routes are recorded from Gran Canaria.", FsaFlyNext.RealWorldEmptyReason(input, "Gran Canaria", 0));
        Assert.StartsWith("2 real-world routes are recorded from Gran Canaria, but none is in the airline's schedule.", FsaFlyNext.RealWorldEmptyReason(input, "Gran Canaria", 2));
        var mondays = input with { Routes = new List<FsaRoute> { Route("GCLA", "1") } };
        Assert.Empty(FsaFlyNext.RealWorldList(mondays));
        Assert.Contains("none of the airline's flights on them can be offered now", FsaFlyNext.RealWorldEmptyReason(mondays, "Gran Canaria", 2));
    }

    private static FsaAirlineFlight MyFlight() => new(1, 5, "Me", "BVI0001", "EGKK", "EGLL", new DateTime(2026, 11, 29, 0, 0, 0, DateTimeKind.Utc),
        "A20N", 1, 200, 100, 0, 0, 0, 1000, 95, 200);
}
