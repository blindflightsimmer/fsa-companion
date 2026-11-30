using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>Gus's client, 2026-11-29: writing every second in the cruise, then nothing from 16:52:30 to 17:03:41
/// while the sim flew on. The watch notes the silence once at 15 s, again each minute, and its end.</summary>
public class StallDetectorTests
{
    private static readonly DateTime T0 = new(2026, 11, 29, 16, 52, 30, DateTimeKind.Utc);

    [Fact]
    public void A_freeze_in_flight_is_noted_at_start_each_minute_and_at_its_end()
    {
        var d = new FsaStallDetector();
        Assert.Null(d.Step(T0, flightActive: true, gotLines: true));
        for (int s = 1; s < 15; s++) Assert.Null(d.Step(T0.AddSeconds(s), true, false));   // a few quiet seconds are normal

        var start = d.Step(T0.AddSeconds(15), true, false);
        Assert.Equal(FsaStallDetector.Kind.Started, start?.Kind);
        Assert.Equal(T0, start?.SinceUtc);
        Assert.Equal(15, start?.Seconds);

        for (int s = 16; s < 75; s++) Assert.Null(d.Step(T0.AddSeconds(s), true, false));
        var again = d.Step(T0.AddSeconds(75), true, false);
        Assert.Equal(FsaStallDetector.Kind.Continuing, again?.Kind);
        Assert.Equal(75, again?.Seconds);

        var end = d.Step(T0.AddSeconds(671), true, true);
        Assert.Equal(FsaStallDetector.Kind.Ended, end?.Kind);
        Assert.Equal(671, end?.Seconds);
        Assert.False(d.Stalled);
    }

    [Fact]
    public void The_idle_client_before_a_flight_is_never_a_freeze()
    {
        // before Fly! the client writes one line every five minutes
        var d = new FsaStallDetector();
        d.Step(T0, flightActive: false, gotLines: true);
        for (int s = 1; s <= 300; s++) Assert.Null(d.Step(T0.AddSeconds(s), false, false));
    }

    [Fact]
    public void Silence_is_measured_from_a_line_seen_in_flight_not_from_before_it()
    {
        // Fly! pressed after a long idle quiet: the old quiet does not count
        var d = new FsaStallDetector();
        d.Step(T0, flightActive: false, gotLines: true);
        d.Step(T0.AddSeconds(200), flightActive: false, gotLines: false);
        Assert.Null(d.Step(T0.AddSeconds(201), flightActive: true, gotLines: false));
        Assert.Null(d.Step(T0.AddSeconds(202), flightActive: true, gotLines: true));
        Assert.Equal(FsaStallDetector.Kind.Started, d.Step(T0.AddSeconds(217), true, false)?.Kind);
    }
}
