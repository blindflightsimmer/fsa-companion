using FsaCompanion.Services;
using Xunit;

namespace FsaCompanion.Tests;

public class FsaAutobrakeTests
{
    [Fact]
    public void A_long_runway_gets_the_lowest_setting()
    {
        // the real EGLL-KLAX plan: A35K, Vref 144, max manual 5,161 dry, runway 25R 11,095 available
        var s = FsaAutobrake.Suggest("A35K", 144, 10, 5161, 6194, 11095, false)!;
        Assert.Equal("LO", s.Setting);
        Assert.True(s.Fits);
        Assert.InRange(s.DistanceFt, 7000, 8000);   // about 2,300 feet more than maximum braking
        Assert.Equal(11095 - s.DistanceFt, s.LeftFt);
    }

    [Fact]
    public void A_shorter_runway_steps_the_setting_up()
    {
        var lo = FsaAutobrake.Suggest("B738", 145, 0, 4400, 5200, 12000, false)!;
        var tight = FsaAutobrake.Suggest("B738", 145, 0, 4400, 5200, 6800, false)!;
        Assert.Equal("1", lo.Setting);
        Assert.NotEqual("1", tight.Setting);
        Assert.True(tight.Fits);
    }

    [Fact]
    public void No_setting_is_shorter_than_maximum_manual_braking()
    {
        foreach (var t in new[] { "A20N", "A359", "B77W", "B738", "MD11" })
        {
            var s = FsaAutobrake.Suggest(t, 140, 0, 5000, 6000, 5900, false);
            if (s != null) Assert.True(s.DistanceFt >= 5000, t);
        }
    }

    [Fact]
    public void A_runway_too_short_for_the_margin_still_names_the_highest_setting_that_stops()
    {
        var s = FsaAutobrake.Suggest("A320", 135, 0, 4000, 4800, 4700, false)!;
        Assert.False(s.Fits);
        Assert.Equal("MED", s.Setting);
        Assert.Contains("15 percent margin", FsaAcars.AutobrakeLine("A320", 135, 0, 4000, 4800, 4700, false));
    }

    [Fact]
    public void Unknown_types_and_missing_figures_give_nothing()
    {
        Assert.Null(FsaAutobrake.Suggest("C172", 60, 0, 1200, 1500, 3000, false));
        Assert.Null(FsaAutobrake.Suggest("A320", 0, 0, 4000, 4800, 9000, false));
        Assert.Null(FsaAutobrake.Suggest("A320", 135, 0, 0, 0, 9000, false));
        Assert.Null(FsaAcars.AutobrakeLine(null, 135, 0, 4000, 4800, 9000, false));
    }

    [Fact]
    public void A_wet_runway_is_longer_and_limits_the_higher_settings()
    {
        var dry = FsaAutobrake.Suggest("A35K", 144, 10, 5161, 6194, 30000, false)!;
        var wet = FsaAutobrake.Suggest("A35K", 144, 10, 5161, 6194, 30000, true)!;
        Assert.True(wet.DistanceFt >= 6194);
        Assert.True(wet.DistanceFt >= dry.DistanceFt);
        // on the wet runway, 4 and HI cannot beat the friction: both are SimBrief's wet maximum-braking distance
        var tight = FsaAutobrake.Suggest("A35K", 144, 10, 5161, 6194, 6194, true)!;
        Assert.Equal(6190, tight.DistanceFt / 10 * 10);
    }

    [Fact]
    public void A_tailwind_lengthens_the_distance()
    {
        var head = FsaAutobrake.Suggest("A320", 135, 10, 4000, 4800, 20000, false)!;
        var tail = FsaAutobrake.Suggest("A320", 135, -10, 4000, 4800, 20000, false)!;
        Assert.True(tail.DistanceFt > head.DistanceFt);
    }

    [Fact]
    public void The_landing_data_message_suggests_the_autobrake_first()
    {
        var tlr = new FsaTlr(
            new FsaTlrConditions("EKCH", "22L", 70000, 220, 10, 8, "1013", "dry", "1+F"), new List<FsaTakeoffRunway>(),
            new FsaTlrConditions("EKCH", "22L", 60000, 220, 10, 8, "1013", "dry", "FULL"),
            new List<FsaLandingRunway> { new("22L", 10800, 9, 3, 221, "109.90") },
            "FULL", 136, "MAX MAN", true, 4200, 5300, 4800, 6100);
        var m = FsaAcars.LandingData(tlr, null, i => i, new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc), aircraftIcao: "A20N")!;
        int ab = m.Lines.FindIndex(l => l.StartsWith("Suggested autobrake: LO"));
        int max = m.Lines.FindIndex(l => l.StartsWith("Landing distance with maximum manual braking"));
        Assert.True(ab > 0 && ab < max);
        Assert.Contains("estimated from SimBrief's figures", m.Lines[ab]);
        Assert.DoesNotContain(m.Lines, l => l.StartsWith("Suggested autobrake") && l.Contains("wet"));
        Assert.DoesNotContain(FsaAcars.LandingData(tlr, null, i => i, DateTime.UtcNow)!.Lines, l => l.StartsWith("Suggested"));
    }
}
