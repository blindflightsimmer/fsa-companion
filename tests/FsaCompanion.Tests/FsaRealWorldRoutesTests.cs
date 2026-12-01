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

    private static FsaAirlineFlight MyFlight() => new(1, 5, "Me", "BVI0001", "EGKK", "EGLL", new DateTime(2026, 11, 29, 0, 0, 0, DateTimeKind.Utc),
        "A20N", 1, 200, 100, 0, 0, 0, 1000, 95, 200);
}
