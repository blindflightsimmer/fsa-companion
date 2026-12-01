using FsaCompanion.NavData;
using FsaCompanion.Services;
using Xunit;

namespace FsaCompanion.Tests;

public class RunwayAreaTests
{
    // a 3,600 m by 45 m runway heading 040 true, like Kastrup's 04L
    private static readonly Runway R = new() { RunwayID = "04L", StartLat = 55.6, StartLon = 12.6, Heading = 40, Length = 11811, Width = 148 };

    /// <summary>The position <paramref name="along"/> metres down the runway and <paramref name="cross"/> to its right.</summary>
    private static (double lat, double lon) At(double along, double cross)
    {
        double h = 40 * Math.PI / 180;
        double north = along * Math.Cos(h) - cross * Math.Sin(h), east = along * Math.Sin(h) + cross * Math.Cos(h);
        return (55.6 + north / 111_320, 12.6 + east / (111_320 * Math.Cos(55.6 * Math.PI / 180)));
    }

    [Theory]
    [InlineData(1000, 0, true, false)]       // on the centreline
    [InlineData(1000, -20, true, false)]     // near the left edge (half-width 22.6 m)
    [InlineData(1000, 30, false, false)]     // just off the edge, turning off: neither on nor yet clear
    [InlineData(1000, 45, false, true)]      // on the taxiway beside it
    [InlineData(3700, 0, false, true)]       // beyond the far end
    [InlineData(-30, 0, false, true)]        // behind the start
    public void A_position_is_on_the_runway_clear_of_it_or_in_between(double along, double cross, bool on, bool clear)
    {
        var (lat, lon) = At(along, cross);
        Assert.Equal(on, RunwayArea.On(new[] { R }, lat, lon));
        Assert.Equal(clear, RunwayArea.Clear(new[] { R }, lat, lon));
    }

    [Fact]
    public void A_runway_with_no_width_is_taken_as_45_metres_and_one_with_no_position_is_ignored()
    {
        var (lat, lon) = At(1000, 20);
        Assert.True(RunwayArea.On(new[] { new Runway { StartLat = 55.6, StartLon = 12.6, Heading = 40, Length = 11811 } }, lat, lon));
        Assert.True(RunwayArea.Clear(new[] { new Runway { Heading = 40, Length = 11811, Width = 148 } }, lat, lon));
    }
}
