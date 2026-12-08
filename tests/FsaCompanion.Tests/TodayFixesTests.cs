using System.Text.Json;
using FsaCompanion.NavData;
using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>2026-11-30 friend reports: direct-only SimBrief routes, the training-aircraft refusal, SayIntentions stands.</summary>
public class TodayFixesTests
{
    private static SimBriefPlan Plan(string route) =>
        new("BVI", "103", "EGLL", "EDDF", route, "A320", "A320", "N1", 1100, -1, 0, 180, 0, 0, 0, null);

    private const string Link = "http://www.simbrief.com/system/dispatch.php?airline=BVI&fltnum=0103&orig=EGLL&dest=EDDF&deph=9&depm=0";

    [Theory]
    [InlineData("", false)]
    [InlineData("DCT", false)]
    [InlineData(" dct  DCT ", false)]
    [InlineData("DCT CPT UL9 KONAN", true)]
    [InlineData("MODMI2J MODMI L9 KONAN", true)]
    public void A_direct_only_route_is_no_route(string route, bool real) => Assert.Equal(real, FsaPlanMatch.IsRealRoute(route));

    [Fact]
    public void A_direct_plan_is_not_copied_into_the_next_dispatch_link()
    {
        string url = FsaPlanMatch.WithPlanRouteAndTime(Link, Plan("DCT"), "EGLL", "EDDF", out bool used);
        Assert.True(used);                         // the time still comes across
        Assert.DoesNotContain("route=", url);
        Assert.Equal("", FsaPlanMatch.RouteInLink(url));
    }

    [Fact]
    public void A_real_plan_route_reads_back_out_of_the_link()
    {
        string url = FsaPlanMatch.WithPlanRouteAndTime(Link, Plan("CPT UL9 KONAN"), "EGLL", "EDDF", out _);
        Assert.Equal("CPT UL9 KONAN", FsaPlanMatch.RouteInLink(url));
    }

    [Fact]
    public void A_direct_plan_never_becomes_the_schedule_route() =>
        Assert.Null(FsaPlanEdit.FromPlan("DCT", 900, 1030).Route);

    private static FsaAircraft Ac(int id, int fleetId = 0, string fleetName = "") =>
        new(id, "B738", "N" + id, "", "EGLL", 99, fleetId, 5000, 0, null) { FleetName = fleetName };

    [Fact]
    public void A_bookable_aircraft_without_a_fleet_is_judged_by_the_fleet_list()
    {
        var names = new Dictionary<int, string> { [7] = "training fleet", [8] = "European regional" };
        // what getBookableAircraft gave Andreas: no fleet on the row; the fleet list knows it is a training jet
        Assert.True(FsaTraining.IsTrainingAircraft(Ac(1), Ac(1, fleetName: "training fleet"), names));
        Assert.False(FsaTraining.IsTrainingAircraft(Ac(2), Ac(2, fleetId: 8), names));
        Assert.True(FsaTraining.IsTrainingAircraft(Ac(3, fleetId: 7), null, names));
        Assert.Null(FsaTraining.IsTrainingAircraft(Ac(4), null, names));   // nothing says: not "not training"
    }

    [Theory]
    [InlineData("Terminal 3 Gate J1", "J1")]
    [InlineData("Gate B06", "B6")]
    [InlineData("B 6", "B6")]
    [InlineData("A-9", "A9")]
    [InlineData("100", "100")]
    [InlineData("Stand 205L", "205L")]
    public void Stand_names_reduce_to_their_identity(string name, string key) => Assert.Equal(key, SayIntentionsStand.Key(name));

    private static NavStand Stand(string raw, int number, string suffix, double lat, double lon) =>
        new(raw, number, suffix, "GM", lat, lon, 0, 60, true, "");

    [Fact]
    public void SayIntentions_gate_is_found_by_name_then_by_position()
    {
        var stands = new List<NavStand> { Stand("GJ", 1, "", 50.0500, 8.5700), Stand("GF", 223, "", 50.0400, 8.5800) };
        var byName = SayIntentionsStand.Resolve(new("EDDF", "Terminal 3 Gate J1", null, null), stands, out bool n1);
        Assert.Equal("J 1", byName!.Identity);
        Assert.True(n1);
        // a name this scenery does not have: the stand at SI's published position (nose stop ~20 m out)
        var byPos = SayIntentionsStand.Resolve(new("EDDF", "Gate Z99", 50.04015, 8.5800), stands, out bool n2);
        Assert.Equal("F 223", byPos!.Identity);
        Assert.False(n2);
        Assert.Null(SayIntentionsStand.Resolve(new("EDDF", "Gate Z99", 50.0600, 8.6000), stands, out _));
    }

    [Fact]
    public void Flight_json_gives_the_arrival_gate_and_drops_null_island()
    {
        using var doc = JsonDocument.Parse("""
            {"flight_details":{"api_key":"x","current_flight":{"flight_destination":"eddf","assigned_gate":"Terminal 3 Gate J1",
             "assigned_gate_lat":"50.05","assigned_gate_lon":"8.57"}}}
            """);
        var si = SayIntentionsStand.Parse(doc.RootElement);
        Assert.Equal("EDDF", si.Destination);
        Assert.Equal("Terminal 3 Gate J1", si.Gate);
        Assert.Equal(50.05, si.GateLatitude);
        using var zero = JsonDocument.Parse("""{"flight_details":{"current_flight":{"flight_destination":"EDDF","assigned_gate_lat":0,"assigned_gate_lon":0}}}""");
        Assert.Null(SayIntentionsStand.Parse(zero.RootElement).GateLatitude);
    }

    [Fact]
    public void A_departure_already_past_or_minutes_away_becomes_half_an_hour_from_now()
    {
        var now = new DateTime(2026, 12, 8, 18, 29, 0, DateTimeKind.Utc);
        const string charter = "http://www.simbrief.com/system/dispatch.php?orig=EGNX&dest=EFRO&deph=18&depm=26&steh=21&stem=16&pax=161";
        string url = FsaPlanMatch.WithSetupTime(charter, now);
        Assert.Contains("deph=19&depm=0", url);
        Assert.Contains("date=08DEC26", url);
        Assert.DoesNotContain("depm=26", url);
        Assert.Contains("steh=21&stem=16&pax=161", url);
        // ten minutes away is not time to set up either; a link with no time gets one
        Assert.Contains("deph=19&depm=0", FsaPlanMatch.WithSetupTime(charter.Replace("depm=26", "depm=39"), now));
        Assert.Contains("deph=19&depm=0", FsaPlanMatch.WithSetupTime("https://x/dispatch.php?orig=EGNX&dest=EFRO", now));
        // planned for later today, or just after midnight: kept as it is
        string later = charter.Replace("deph=18&depm=26", "deph=21&depm=0");
        Assert.Equal(later, FsaPlanMatch.WithSetupTime(later, now));
        string night = charter.Replace("deph=18&depm=26", "deph=0&depm=30");
        Assert.Equal(night, FsaPlanMatch.WithSetupTime(night, new DateTime(2026, 12, 8, 23, 40, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void Package_destinations_are_found_by_code_or_city()
    {
        Assert.True(FsaCompanion.Forms.FsaPackageFind.Matches("EFKT", "Kittila", "efk"));
        Assert.True(FsaCompanion.Forms.FsaPackageFind.Matches("EFKT", "Kittila", "kitt"));
        Assert.True(FsaCompanion.Forms.FsaPackageFind.Matches("EFKT", "Kittila", ""));
        Assert.False(FsaCompanion.Forms.FsaPackageFind.Matches("EFKT", "Kittila", "EFRO"));
    }
}
