using FsaCompanion.Services;
using Xunit;

namespace FsaCompanion.Tests;

public class FsaSharedCorrectionsTests
{
    private static FsaAirlineFlight F(int id, int pilot, double hours) =>
        new(id, pilot, "P", "BVI1", "EGLL", "KLAX", new DateTime(2026, 12, 7), "A359", hours, 4735, 0, 0, 0, 0, 0, 100, -200);

    [Fact]
    public void A_shared_correction_fixes_any_pilots_flight_by_report_id()
    {
        var map = FsaFlightTimes.ParseShared("{\"reports\":[{\"id\":4741568,\"minutes\":643}]}");
        var list = FsaFlightTimes.ApplyShared(new[] { F(4741568, 107385, 16.1), F(5, 9, 2.0) }, map);
        Assert.Equal(643 / 60.0, list[0].Hours, 3);
        Assert.Equal(2.0, list[1].Hours);
    }

    [Fact]
    public void A_broken_file_corrects_nothing()
    {
        Assert.Empty(FsaFlightTimes.ParseShared("<html>"));
        Assert.Empty(FsaFlightTimes.ParseShared("{\"reports\":[{\"id\":1,\"minutes\":-5}]}"));
    }
}
