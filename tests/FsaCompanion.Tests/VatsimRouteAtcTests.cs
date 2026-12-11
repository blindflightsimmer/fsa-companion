using System.Text.Json;
using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class VatsimRouteAtcTests
{
    private static DateTime At(int hour, int minute = 0) => new(2026, 12, 11, hour, minute, 0, DateTimeKind.Utc);

    private const string Vatspy = """
    [Airports]
    EGLL|Heathrow|51.4775|-0.4614|LHR|EGTT|0
    [FIRs]
    EGTT|London|LON|EGTT
    EGTT-S|London ACC (South)|LON_S|EGTT
    EGGX|Shanwick Oceanic|EGGX|EGGX
    EDYY|Maastricht|EDYY|EDYY
    EHAA|Amsterdam|EHAA|EHAA
    [UIRs]
    EURW|Eurocontrol West|EHAA,EDYY
    """;

    private static string Square(string id, double west, double east, double south, double north) =>
        $$$"""{"type":"Feature","properties":{"id":"{{{id}}}"},"geometry":{"type":"Polygon","coordinates":[[[{{{west}}},{{{south}}}],[{{{east}}},{{{south}}}],[{{{east}}},{{{north}}}],[{{{west}}},{{{north}}}],[{{{west}}},{{{south}}}]]]}}""";

    private static readonly VatsimMapData Map = VatsimMapData.Parse(Vatspy,
        $$"""{"type":"FeatureCollection","features":[{{Square("EGTT", -6, 2, 49, 55)}},{{Square("EGGX", -30, -10, 45, 61)}},{{Square("EDYY", 2, 8, 50, 51)}},{{Square("EHAA", 2, 8, 51, 55)}}]}""", null);

    /// <summary>A feed with these controllers online; a name starting "-" is logged on as an observer.</summary>
    private static JsonElement Feed(params string[] callsigns)
    {
        using var doc = JsonDocument.Parse("{\"controllers\":[" + string.Join(",", callsigns.Select(c =>
            c.StartsWith('-') ? $"{{\"callsign\":\"{c[1..]}\",\"facility\":0}}" : $"{{\"callsign\":\"{c}\",\"facility\":6}}")) + "]}");
        return doc.RootElement.Clone();
    }

    private static readonly List<(double lat, double lon, DateTime passUtc)> Westbound = new()
    {
        (51.5, -0.5, At(13)), (52.5, -8.0, At(13, 50)), (53.0, -15.0, At(14, 30)), (53.0, -25.0, At(15, 30)), (52.0, -35.0, At(16, 30)),
    };
    private static readonly List<(double lat, double lon, DateTime passUtc)> Eastbound = new()
    {
        (51.5, -0.5, At(13)), (51.5, 1.0, At(13, 10)), (50.5, 4.0, At(13, 30)), (50.5, 9.0, At(13, 50)),
    };

    private static List<VatsimBooking> Bookings(params (string callsign, int from, int to, string type)[] items) =>
        items.Select((b, i) => new VatsimBooking(i + 1, b.callsign, b.type, At(b.from), At(b.to), "", "")).ToList();

    [Fact]
    public void The_regions_crossed_and_the_centres_online_in_them_are_listed_in_route_order()
    {
        var r = VatsimRouteAtc.Along(Eastbound, Map, Feed("EDYY_CTR", "LON_S_CTR", "EGLL_N_TWR", "EGGX_FSS"), null);
        Assert.Equal(new[] { "London", "Maastricht" }, r.Regions);
        Assert.Equal(new[] { "London", "Maastricht" }, r.OnlineNow);
        Assert.Equal(new[] { "Centre online along your route now: London, Maastricht." }, r.Lines);
    }

    [Fact]
    public void An_oceanic_controller_booked_for_the_passage_is_said()
    {
        var bookings = Bookings(("EGGX_FSS", 14, 18, "booking"), ("EGGX_B_FSS", 16, 18, "booking"), ("EDYY_CTR", 13, 18, "booking"), ("EGLL_TWR", 13, 18, "booking"));
        var r = VatsimRouteAtc.Along(Westbound, Map, Feed("LON_CTR", "-EGGX_FSS", "EDYY_CTR"), bookings);
        Assert.Equal(new[] { "London", "Shanwick oceanic" }, r.Regions);
        Assert.Equal(new[] { "London" }, r.OnlineNow);   // the observer logged on as Shanwick is no controller; Maastricht is not on the route
        // Shanwick is crossed from 14:30 to 15:30: the booking from 16:00 is too late
        Assert.Equal(new[] { ("Shanwick oceanic", bookings[0]) }, r.Booked);
        Assert.Equal(new[] { "Centre online along your route now: London.", "Booked for when you pass: Shanwick oceanic from 14:00 to 18:00 UTC." }, r.Lines);
        Assert.Equal(r.Lines, VatsimRouteAtc.Lines(Westbound, Map, Feed("LON_CTR", "-EGGX_FSS", "EDYY_CTR"), bookings));
    }

    [Fact]
    public void A_booking_counts_only_while_the_route_is_in_that_airspace()
    {
        // London is crossed at 13:00 only (the 13:50 point is in no outline here)
        Assert.Single(VatsimRouteAtc.Along(Westbound, Map, null, Bookings(("LON_S_CTR", 12, 13, "booking"))).Booked);
        Assert.Single(VatsimRouteAtc.Along(Westbound, Map, null, Bookings(("LON_S_CTR", 13, 15, "booking"))).Booked);
        Assert.Empty(VatsimRouteAtc.Along(Westbound, Map, null, Bookings(("LON_S_CTR", 14, 15, "booking"))).Booked);
        Assert.Empty(VatsimRouteAtc.Along(Westbound, Map, null, Bookings(("LON_S_CTR", 10, 12, "booking"))).Booked);
        var r = VatsimRouteAtc.Along(Westbound, Map, null, Bookings(("LON_S_CTR", 12, 14, "exam"), ("EGGX_FSS", 15, 17, "booking")));
        Assert.Equal(new[] { "No centre controller online along your route now.", "Booked for when you pass: London, a trainee under examination, from 12:00 to 14:00 UTC, Shanwick oceanic from 15:00 to 17:00 UTC." }, r.Lines);
    }

    [Fact]
    public void A_region_wide_controller_covers_every_centre_it_is_made_of()
    {
        var r = VatsimRouteAtc.Along(Eastbound, Map, Feed("EURW_FSS"), null);
        Assert.Equal(new[] { "Eurocontrol West" }, r.OnlineNow);
        Assert.Equal(new[] { "Eurocontrol West" }, VatsimRouteAtc.AreasOf(Map, "EURW_FSS").Select(a => a.name).Distinct());
        Assert.Equal(new[] { "London" }, VatsimRouteAtc.AreasOf(Map, "LON_S_CTR").Select(a => a.name));
        Assert.Empty(VatsimRouteAtc.AreasOf(Map, "EGLL_TWR"));
        Assert.Empty(VatsimRouteAtc.AreasOf(Map, "ZZZZ_CTR"));
    }

    [Fact]
    public void Nothing_known_gives_no_lines_and_never_an_exception()
    {
        Assert.Empty(VatsimRouteAtc.Lines(Westbound, null, Feed("LON_CTR"), null));
        Assert.Empty(VatsimRouteAtc.Lines(null, Map, Feed("LON_CTR"), null));
        Assert.Empty(VatsimRouteAtc.Lines(new List<(double, double, DateTime)>(), Map, Feed("LON_CTR"), null));
        Assert.Empty(VatsimRouteAtc.Lines(Westbound, VatsimMapData.Parse(null, null, null), Feed("LON_CTR"), null));
        using var odd = JsonDocument.Parse("""{"controllers":[{"callsign":7},"x",{"facility":6},{"callsign":"LON_CTR"}]}""");
        Assert.Equal(new[] { "Centre online along your route now: London." }, VatsimRouteAtc.Lines(Westbound, Map, odd.RootElement, null));
        // a route over no known region: nothing is claimed either way
        Assert.Empty(VatsimRouteAtc.Lines(new[] { (10.0, 100.0, At(13)) }, Map, Feed("LON_CTR"), null));
        Assert.Equal(new[] { "No centre controller online along your route now." }, VatsimRouteAtc.Lines(Westbound, Map, Feed(), null));
    }
}
