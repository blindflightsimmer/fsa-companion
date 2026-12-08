using FsaCompanion.Services;
using Xunit;

namespace FsaCompanion.Tests;

public class FsaJourneyTests
{
    private static FsaRoute R(string dep, string arr, int type = 0) => new(0, "BVI1", dep, "", arr, "", 0, 0, 1, "", 0, type, 0, "");
    private static readonly Dictionary<string, double> D = new()
    {
        ["EGBB-EGLL"] = 90, ["EGLL-LFPG"] = 190, ["EGBB-EHAM"] = 240, ["EHAM-LFPG"] = 220, ["LFPG-LEMD"] = 570, ["EGBB-LEMD"] = 700, ["EGLL-KJFK"] = 3000,
    };
    private static double? Dist(string a, string b) => D.TryGetValue($"{a}-{b}", out var d) ? d : null;

    [Fact]
    public void A_direct_flight_wins_over_a_connection()
    {
        var legs = FsaJourney.Find(new[] { R("EGBB", "EGLL"), R("EGLL", "LFPG"), R("LFPG", "LEMD"), R("EGBB", "LEMD") }, "EGBB", "LEMD", Dist);
        Assert.Single(legs);
    }

    [Fact]
    public void Among_connections_of_the_same_length_the_shorter_way_round_is_taken()
    {
        var legs = FsaJourney.Find(new[] { R("EGBB", "EHAM"), R("EHAM", "LFPG"), R("EGBB", "EGLL"), R("EGLL", "LFPG") }, "egbb", "lfpg", Dist);
        Assert.Equal(new[] { "EGBB", "EGLL" }, legs.Select(l => l.Dep));
        Assert.Equal("LFPG", legs[^1].Arr);
    }

    [Fact]
    public void Training_flights_and_unreachable_airports_give_no_journey()
    {
        Assert.Empty(FsaJourney.Find(new[] { R("EGBB", "EGLL", type: 1) }, "EGBB", "EGLL", Dist));
        Assert.Empty(FsaJourney.Find(new[] { R("EGBB", "EGLL") }, "EGBB", "KJFK", Dist));
        Assert.Empty(FsaJourney.Find(new[] { R("EGBB", "EGLL") }, "EGBB", "EGBB", Dist));
    }

    [Fact]
    public void The_lines_give_the_total_and_each_flight()
    {
        var legs = FsaJourney.Find(new[] { R("EGBB", "EGLL"), R("EGLL", "LFPG") }, "EGBB", "LFPG", Dist);
        var lines = FsaJourney.Lines(legs, c => c);
        Assert.Equal("2 flights, 280 nautical miles in all.", lines[0]);
        Assert.Equal("Flight 1: EGBB to EGLL, 90 nautical miles.", lines[1]);
    }
}
