using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaPilotLocationTests
{
    [Fact]
    public void The_filed_flight_moves_the_pilot_to_its_destination() =>
        Assert.Equal("EKCH", FsaPilotLocation.AfterReport("EKCH", null, "EIDW"));   // 2026-11-29, EIDW to EKCH

    [Fact]
    public void The_destination_wins_over_the_sim() =>
        Assert.Equal("EKCH", FsaPilotLocation.AfterReport("ekch", "EKRK", "EIDW"));

    [Fact]
    public void Without_a_known_booking_the_sim_says_where() =>
        Assert.Equal("EKCH", FsaPilotLocation.AfterReport(null, "EKCH", "EIDW"));

    [Fact]
    public void Nothing_known_or_no_change_keeps_the_location()
    {
        Assert.Null(FsaPilotLocation.AfterReport(null, null, "EIDW"));
        Assert.Null(FsaPilotLocation.AfterReport("EIDW", null, "EIDW"));
    }
}
