using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaPhaseSpeechTests
{
    private static readonly DateTime T0 = new(2026, 11, 29, 18, 59, 59, DateTimeKind.Utc);

    [Fact]
    public void The_level_approach_flicker_is_never_spoken()
    {
        // companion.log 2026-11-29 18:59:59 to 19:00:20, level at 4,000 feet on the approach
        var p = new FsaPhaseSpeech();
        p.Seed("Descent");
        Assert.Null(p.OnPhase("Cruise", T0));
        Assert.Null(p.OnPhase("Climb", T0.AddSeconds(3)));
        Assert.Null(p.OnPhase("Cruise", T0.AddSeconds(6)));
        Assert.Null(p.OnPhase("Climb", T0.AddSeconds(13)));
        Assert.Null(p.OnPhase("Cruise", T0.AddSeconds(21)));
        for (int s = 22; s < 21 + FsaPhaseSpeech.SettleSeconds; s++) Assert.Null(p.Tick(T0.AddSeconds(s)));
        Assert.Null(p.OnPhase("Descent", T0.AddSeconds(40)));   // back to what was last said: nothing to say
        Assert.Null(p.Tick(T0.AddSeconds(200)));
    }

    [Fact]
    public void A_phase_that_holds_is_spoken_once_settled()
    {
        var p = new FsaPhaseSpeech();
        Assert.Equal("Take-off", p.OnPhase("Take-off", T0));
        Assert.Null(p.OnPhase("Climb", T0.AddSeconds(20)));
        Assert.Null(p.Tick(T0.AddSeconds(49)));
        Assert.Equal("Climb", p.Tick(T0.AddSeconds(50)));
        Assert.Null(p.Tick(T0.AddSeconds(51)));
        Assert.Null(p.OnPhase("Climb", T0.AddSeconds(80)));      // the client repeats its phase every minute
        Assert.Null(p.OnPhase("Cruise", T0.AddSeconds(900)));
        Assert.Equal("Cruise", p.OnPhase("Cruise", T0.AddSeconds(960)));   // its next repeat finds it settled
    }

    [Fact]
    public void Ground_phases_are_spoken_at_once()
    {
        var p = new FsaPhaseSpeech();
        p.Seed("Descent");
        Assert.Null(p.OnPhase("Cruise", T0));
        Assert.Equal("Landed", p.OnPhase("Landed", T0.AddSeconds(5)));   // and the pending Cruise is dropped
        Assert.Null(p.Tick(T0.AddSeconds(100)));
        Assert.Equal("Taxi", p.OnPhase("Taxi", T0.AddSeconds(110)));
        Assert.Null(p.OnPhase("Taxi", T0.AddSeconds(170)));
    }
}
