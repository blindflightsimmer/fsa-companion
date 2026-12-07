using System.Text.Json;
using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaReportDetailTests
{
    // report 4729787 as the API gave it (getReportDetail, 2026-11-29)
    private const string Report = """
        {"id": 4729787, "ac_type": "B752", "ac_id": 231998, "pic": "P", "pilot_id": 1, "number": "BVI0948", "dep": "EIDW", "pln_arr": "EKCH", "arr": "EKCH",
         "deptime": 1707, "loc_deptime": 1707, "arrtime": 1910, "loc_arrtime": 2010, "hours": 2.1, "ts": 1795979440, "flightstate": "On Block", "rating": 100,
         "ratingreasons": "", "distance": 671, "pax": 195, "ticket": 160, "crew": 1241, "salary": 1911, "fuelprice": 1.44, "fuel_bought": 8143, "fuel_used": 6285,
         "profit": 36312, "version": "v2.6.2", "simrate": 1, "multiplier": 25, "bonus": 6370, "cargo": 1003, "cargo_kg": 682, "packages": 9273, "packages_kg": 5000,
         "flighttype": 0, "comment": "", "cheat": 0, "vs": -155, "pax_economy": 163, "pax_business": 26, "pax_first": 6, "ticket_business": 320, "ticket_first": 640,
         "fuel_start": 2911, "fuel_dep": 11054, "fuel_takeoff": 10507, "fuel_land": 4814, "fuel_finish": 4769, "ticket_factor": 1, "interface": "SimConnect",
         "simversion": "FS2024", "os": "Win64", "landing_fee": 953}
        """;

    [Fact]
    public void Income_is_not_read_as_cargo_and_raw_figures_are_not_read_out()
    {
        var d = FsaApiClient.ParseReport(JsonDocument.Parse(Report).RootElement);
        var lines = d.Extra.Select(e => $"{e.label}: {e.value}").ToList();
        Assert.DoesNotContain(lines, l => l.StartsWith("Cargo:") || l.StartsWith("Ts:") || l.StartsWith("Packages kg") || l.StartsWith("Fuel dep"));
        Assert.Contains("Income: cargo 1,003 v$, packages 9,273 v$, bonus 6,370 v$", lines);
        Assert.Contains("Costs: crew 1,241 v$, landing fee 953 v$", lines);
        Assert.Contains("Passengers by class: economy 163, business 26, first 6", lines);
        Assert.Contains(lines, l => l.StartsWith("Packages: 5,000"));
        Assert.Contains(lines, l => l.StartsWith("Fuel on board: at the start 2,911") && l.Contains("on blocks 4,769"));
    }

    [Theory]
    [InlineData("18.816v$", 18816)]
    [InlineData("1,234,567 v$", 1234567)]
    [InlineData("-2.000.000v$", -2000000)]
    [InlineData("- 10.760 v$", -10760)]
    [InlineData("−10.760v$", -10760)]
    public void Website_money_keeps_its_sign(string text, long expected) =>
        Assert.Equal(expected, FsaAircraftTransferParser.Money(text));

    [Theory]
    [InlineData("141,096 kg", false, 141096.0)]
    [InlineData(" 141,096 lbs", false, 64000.0)]
    [InlineData("64,000", false, 64000.0)]
    [InlineData("64,000", true, null)]
    [InlineData("150 m3", false, null)]
    public void Type_page_weights_follow_their_unit(string text, bool pounds, double? kg)
    {
        double? got = FsaTypeSpecs.Kg(text, pounds);
        if (kg == null) Assert.Null(got); else Assert.Equal(kg.Value, got!.Value, 0);
    }

    [Fact]
    public void Only_a_crew_centre_page_can_say_no_permission()
    {
        Assert.True(FsaWebsite.IsCrewCentrePage("<a href='index.php?status=logout'>Logout</a><div id='MainText'>x</div>"));
        Assert.False(FsaWebsite.IsCrewCentrePage("<h1>Site under maintenance</h1>"));
        Assert.Contains("could not be reached", FsaWebsite.NotCrewCentre);   // the repair latch skips that wording
    }
}
