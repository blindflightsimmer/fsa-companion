using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaWeightTests
{
    [Theory]
    [InlineData("kg", false)]        // what pilotLogin sends for a kilogram account (measured)
    [InlineData("lbs", true)]
    [InlineData("lb", true)]
    [InlineData(" LBS ", true)]
    [InlineData("pounds", true)]
    [InlineData("", false)]          // unknown: kilograms, as before
    [InlineData(null, false)]
    public void The_account_unit_is_read(string? unit, bool pounds) => Assert.Equal(pounds, FsaWeight.IsPounds(unit));

    [Fact]
    public void Kilograms_and_pounds_are_written_out()
    {
        Assert.Equal("10,218 kg", FsaWeight.Text(10218, pounds: false));
        Assert.Equal("22,527 pounds", FsaWeight.Text(10218, pounds: true));
        Assert.Equal("0 pounds", FsaWeight.Text(0, pounds: true));
    }
}
