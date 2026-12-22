using System.Text.Json;
using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>The All flights window's years, months and lines.</summary>
public class FsaFlightHistoryTests
{
    private static FsaAirlineFlight F(int id, string dep, string arr, DateTime? when, int vs = -235, string planned = "") =>
        new(id, 1, "Declan Webster", "CHARTER", dep, arr, when, "B737", 1.5, 517, 120, 0, 0, 1000, 500_000, 100, vs) { PlannedArr = planned };

    // midday, so the local date is the same in any time zone the tests run in
    private static DateTime Day(int y, int m, int d) => new(y, m, d, 12, 0, 0, DateTimeKind.Utc);

    private static readonly List<FsaAirlineFlight> History = new()
    {
        F(4, "EHAM", "EGPH", Day(2026, 1, 2)),
        F(1, "EDDM", "EDDK", Day(2025, 12, 23)),
        F(2, "EDDK", "EIDW", Day(2025, 12, 31)),
        F(3, "EGKK", "BIKF", Day(2025, 11, 18)),
        F(5, "EGLL", "EGCC", null),
    };

    private static string Name(string icao) => icao;

    [Fact]
    public void Years_and_months_carry_their_number_of_flights()
    {
        Assert.Equal(new[] { (2026, 1), (2025, 3) }, FsaFlightHistory.Years(History));
        Assert.Equal(new[] { (11, 1), (12, 2) }, FsaFlightHistory.Months(History, 2025));
    }

    [Fact]
    public void A_month_or_a_whole_year_is_listed_newest_first()
    {
        Assert.Equal(new[] { 2, 1 }, FsaFlightHistory.In(History, 2025, 12).Select(f => f.Id));
        Assert.Equal(new[] { 2, 1, 3 }, FsaFlightHistory.In(History, 2025, null).Select(f => f.Id));
        Assert.Empty(FsaFlightHistory.In(History, 2024, null));
    }

    [Fact]
    public void A_line_says_the_flight_and_leaves_out_a_touchdown_not_recorded()
    {
        Assert.Equal("31 December: CHARTER, EDDK to EIDW, 737-700, 1.5 hours, touchdown 235 feet per minute, rating 100 percent",
            FsaFlightHistory.Line(History[2], Name, FsaLiveTracker.ShortTypeName));
        Assert.DoesNotContain("touchdown", FsaFlightHistory.Line(F(6, "EGLL", "EGCC", Day(2020, 9, 1), vs: 0), Name, Name));
    }

    [Fact]
    public void A_diversion_says_where_it_was_planned_to_and_the_plan_is_read_from_the_report()
    {
        Assert.Contains("ENTC to EKBI (planned EKCH)", FsaFlightHistory.Line(F(7, "ENTC", "EKBI", Day(2025, 12, 22), planned: "EKCH"), Name, Name));
        Assert.DoesNotContain("planned", FsaFlightHistory.Line(F(8, "ENTC", "EKBI", Day(2025, 12, 22), planned: "EKBI"), Name, Name));
        using var doc = JsonDocument.Parse("""{"id":7,"dep":"ENTC","arr":"EKBI","pln_arr":"EKCH","ts":1766440080}""");
        Assert.Equal("EKCH", FsaApiClient.ParseAirlineFlight(doc.RootElement).PlannedArr);
    }
}
