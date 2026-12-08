using FsaCompanion.Services;
using Xunit;

namespace FsaCompanion.Tests;

public class FsaLightRangeTests
{
    [Theory]
    [InlineData("M20T")]
    [InlineData("BE58")]
    [InlineData("TBM9")]
    [InlineData("C172")]
    public void A_light_aircraft_is_not_sent_1150_miles(string type) => Assert.False(FsaAircraftRange.CanFly(type, 1147));

    [Fact]
    public void An_airliner_and_a_short_hop_still_are()
    {
        Assert.True(FsaAircraftRange.CanFly("A320", 1147));
        Assert.True(FsaAircraftRange.CanFly("BE58", 400));
    }
}
