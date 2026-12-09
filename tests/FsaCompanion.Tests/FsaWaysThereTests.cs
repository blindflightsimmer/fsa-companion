using FsaCompanion.Services;
using Xunit;

namespace FsaCompanion.Tests;

public class FsaWaysThereTests
{
    private static readonly Dictionary<string, (double lat, double lon)> Pos = new()
    {
        ["EFRO"] = (66.56, 25.83), ["EIDW"] = (53.42, -6.27), ["EGLL"] = (51.47, -0.45), ["KLAX"] = (33.94, -118.41), ["EFHK"] = (60.32, 24.96),
    };
    private static (double, double)? P(string icao) => Pos.TryGetValue(icao, out var p) ? p : null;

    private static FsaAircraft Ac(int id, string icao, string at, string status = "Free For Booking") =>
        new(id, icao, "G-" + id, "", at, 100, 0, 0, 0, null) { StatusText = status };

    [Fact]
    public void Lists_free_aircraft_with_the_range_grouped_and_nearest_the_pilot_first()
    {
        var fleet = new[]
        {
            Ac(1, "B738", "EIDW"), Ac(2, "B738", "EIDW"), Ac(3, "B738", "EGLL"),
            Ac(4, "B738", "EIDW", "Booked"),      // not free
            Ac(5, "C172", "KLAX"),                // no range for 4,500 nm
            Ac(6, "B738", "EFRO"),                // already there
            Ac(7, "B738", "ZZZZ"),                // airport not known
        };
        var options = FsaWaysThere.Aircraft(fleet, P, "EFRO", "EGLL");
        Assert.Equal(new[] { "EGLL", "EIDW" }, options.Select(o => o.Airport));
        Assert.Equal(0, options[0].AwayNm);
        Assert.Equal(2, options[1].Count);
        Assert.InRange(options[1].TripNm, 1100, 1300);
    }

    [Fact]
    public void A_destination_not_in_the_database_gives_nothing()
        => Assert.Empty(FsaWaysThere.Aircraft(new[] { Ac(1, "B738", "EIDW") }, P, "XXXX", "EGLL"));

    [Fact]
    public void The_line_says_type_place_trip_and_how_far_the_pilot_is()
    {
        var o = new FsaWaysThere.Option("EIDW", Ac(1, "B738", "EIDW"), 3, 1250.4, 420.2);
        Assert.Equal("Boeing 737-800 at Dublin, EIDW: 1,250 nautical miles to EFRO. 3 free. 420 nautical miles from you.",
            FsaWaysThere.Line(o, "Boeing 737-800", "Dublin, EIDW", "EFRO"));
        Assert.EndsWith("1 free. You are there.", FsaWaysThere.Line(o with { Count = 1, AwayNm = 0 }, "Boeing 737-800", "Dublin, EIDW", "EFRO"));
        Assert.EndsWith("1 free.", FsaWaysThere.Line(o with { Count = 1, AwayNm = null }, "Boeing 737-800", "Dublin, EIDW", "EFRO"));
        // measured from the airport in From, when that is not where the pilot is
        Assert.EndsWith("1 free. At EGNX.", FsaWaysThere.Line(o with { Count = 1, AwayNm = 0 }, "Boeing 737-800", "East Midlands, EGNX", "EFRO", "EGNX"));
        Assert.EndsWith("40 nautical miles from EGNX.", FsaWaysThere.Line(o with { Count = 1, AwayNm = 40 }, "Boeing 737-800", "Birmingham, EGBB", "EFRO", "EGNX"));
    }

    [Fact]
    public void A_training_aircraft_is_never_a_way_there()
    {
        // the training fleet flies training flights only (RA-ELL at EGLL, 2026-12-09)
        var fleet = new[] { Ac(1, "A320", "EGLL") with { FleetName = "training fleet" }, Ac(2, "B738", "EIDW") };
        Assert.Equal(new[] { "EIDW" }, FsaWaysThere.Aircraft(fleet, P, "EFRO", "EGLL").Select(o => o.Airport));
    }
}
