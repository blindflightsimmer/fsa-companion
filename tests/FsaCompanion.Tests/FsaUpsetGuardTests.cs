using FsaCompanion.Services;
using Xunit;

namespace FsaCompanion.Tests;

public class FsaUpsetGuardTests
{
    private static readonly DateTime T0 = new(2026, 12, 7, 13, 0, 0, DateTimeKind.Utc);

    /// <summary>One frame a second from <paramref name="at"/>: bank, pitch (negative nose up), vertical speed.</summary>
    private static string? Frame(FsaUpsetGuard g, int at, double bank = 0, double pitch = -2, double vs = 0, double agl = 34000,
        bool stall = false, bool moved = true, bool ground = false) =>
        g.Step(T0.AddSeconds(at), ground, agl, bank, pitch, vs, stall, moved);

    [Fact]
    public void Quiet_cruise_and_turbulence_bumps_never_pause()
    {
        var g = new FsaUpsetGuard();
        for (int i = 0; i < 600; i++)
            Assert.Null(Frame(g, i, bank: i % 60 == 0 ? 45 : 5, vs: i % 90 == 0 ? -9000 : 0));   // one-second spikes
    }

    [Fact]
    public void A_held_bank_pauses_once()
    {
        var g = new FsaUpsetGuard();
        for (int i = 0; i < FsaUpsetGuard.HeldSeconds - 1; i++) Assert.Null(Frame(g, i, bank: 47));   // a few samples are not an upset
        Assert.Equal("bank 47 degrees", Frame(g, FsaUpsetGuard.HeldSeconds - 1, bank: -47));
        Assert.True(g.Paused);
        Assert.Null(Frame(g, FsaUpsetGuard.HeldSeconds, bank: 60));
    }

    [Theory]
    [InlineData(-30, "pitch 30 degrees nose up")]
    [InlineData(20, "pitch 20 degrees nose down")]
    public void A_held_steep_pitch_pauses(double pitch, string why)
    {
        var g = new FsaUpsetGuard();
        for (int i = 0; i < FsaUpsetGuard.HeldSeconds - 1; i++) Assert.Null(Frame(g, i, pitch: pitch));
        Assert.Equal(why, Frame(g, FsaUpsetGuard.HeldSeconds - 1, pitch: pitch));
    }

    [Fact]
    public void A_dive_and_the_stall_warning_pause()
    {
        var g = new FsaUpsetGuard();
        for (int i = 0; i < 30; i++) Assert.Null(Frame(new FsaUpsetGuard(), i, vs: -7000));   // an emergency descent
        Frame(g, 0, vs: -9000);
        Frame(g, 1, vs: -9000);
        Assert.Equal("descending 9,000 feet a minute", Frame(g, 2, vs: -9000));
        // two frames running, like bank and pitch: one stray sample does not pause the simulator
        var s = new FsaUpsetGuard();
        Assert.Null(Frame(s, 0, stall: true));
        Assert.Null(Frame(s, 1));
        Assert.Null(Frame(s, 2, stall: true));
        Assert.Equal("stall warning", Frame(s, 3, stall: true));
    }

    [Fact]
    public void Nothing_below_10000_feet_on_the_ground_or_while_paused()
    {
        var g = new FsaUpsetGuard();
        for (int i = 0; i < 10; i++)
        {
            Assert.Null(Frame(g, i, bank: 50, agl: 3000));
            Assert.Null(Frame(g, 100 + i, bank: 50, ground: true));
            Assert.Null(Frame(g, 200 + i, bank: 50, moved: false));
        }
    }

    [Fact]
    public void After_the_pilot_unpauses_a_recovery_is_never_paused_until_a_calm_minute()
    {
        var g = new FsaUpsetGuard();
        for (int i = 0; i < FsaUpsetGuard.HeldSeconds - 1; i++) Frame(g, i, bank: 50);
        Assert.NotNull(Frame(g, FsaUpsetGuard.HeldSeconds - 1, bank: 50));
        for (int i = FsaUpsetGuard.HeldSeconds; i < 300; i++) Assert.Null(Frame(g, i, bank: 50, moved: false));   // paused for minutes
        Assert.True(g.Paused);
        // unpaused: still banked and diving through the recovery
        for (int i = 300; i < 330; i++) Assert.Null(Frame(g, i, bank: 60, vs: -9000, stall: true));
        Assert.False(g.Paused);
        for (int i = 330; i < 330 + FsaUpsetGuard.CalmSeconds - 1; i++) Assert.Null(Frame(g, i));
        Assert.Null(Frame(g, 400, bank: 45));        // not yet a calm minute: still recovering
        for (int i = 401; i < 401 + FsaUpsetGuard.CalmSeconds; i++) Assert.Null(Frame(g, i));
        for (int i = 0; i < FsaUpsetGuard.HeldSeconds - 1; i++) Frame(g, 500 + i, bank: 45);
        Assert.NotNull(Frame(g, 500 + FsaUpsetGuard.HeldSeconds - 1, bank: 45));   // armed again
    }

    [Fact]
    public void Wings_rocking_while_the_speed_bleeds_pauses_before_any_held_bank()
    {
        var g = new FsaUpsetGuard();
        string? why = null;
        for (int i = 0; i < 120 && why == null; i++)
        {
            double ias = i < 60 ? 297 : 297 - (i - 60) * 0.6;            // bleeding from the 60th second
            double bank = i < 60 ? 1 : (i % 2 == 0 ? 20 : -20);          // rocking side to side every second
            why = g.Step(T0.AddSeconds(i), false, 34000, bank, -3, 0, false, true, ias, 34000);
        }
        Assert.NotNull(why);
        Assert.StartsWith("the wings rocking and the speed falling", why);
    }

    [Fact]
    public void Rocking_in_turbulence_with_the_speed_held_does_not_pause()
    {
        var g = new FsaUpsetGuard();
        for (int i = 0; i < 300; i++)
            Assert.Null(g.Step(T0.AddSeconds(i), false, 34000, i % 2 == 0 ? 20 : -20, -3, 0, false, true, 290 + (i % 7) - 3, 34000));
    }

    [Fact]
    public void Slowing_down_at_a_held_level_or_in_a_descent_never_pauses()
    {
        var g = new FsaUpsetGuard();
        for (int i = 0; i < 180; i++)   // 300 down to 210 knots at FL120 for a hold
            Assert.Null(g.Step(T0.AddSeconds(i), false, 12000, i % 40 < 20 ? 25 : 0, -3, 0, false, true, Math.Max(210, 300 - i), 12000));
        var d = new FsaUpsetGuard();
        for (int i = 0; i < 120; i++)
            Assert.Null(d.Step(T0.AddSeconds(i), false, 34000 - i * 30, 0, -3, -1800, false, true, 300 - i * 0.5, 34000 - i * 30));
    }

    /// <summary>Runs the guard over a real recording (FSA_FDM_CSV=path); prints when it would have paused.</summary>
    [Fact]
    public void A_real_recording()
    {
        string? path = Environment.GetEnvironmentVariable("FSA_FDM_CSV");
        if (string.IsNullOrEmpty(path)) return;
        var g = new FsaUpsetGuard();
        string? last = null;
        foreach (var line in File.ReadLines(path))
        {
            var c = line.Split(',');
            if (c.Length < 15) continue;
            double D(int i) => double.Parse(c[i], System.Globalization.CultureInfo.InvariantCulture);
            var t = new DateTime(long.Parse(c[0]), DateTimeKind.Utc);
            string pos = c[1] + c[2];
            if (g.Step(t, c[12] == "1", D(4), D(8), D(14), D(7), false, pos != last, D(5), D(3)) is { } why)
                Console.WriteLine($"UPSET {t:HH:mm:ss} {why}, {D(5):0} kt");
            last = pos;
        }
    }
}
