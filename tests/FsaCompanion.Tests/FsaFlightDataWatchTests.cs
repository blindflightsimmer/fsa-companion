using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaFlightDataWatchTests
{
    private static readonly DateTime T0 = new(2026, 12, 7, 14, 0, 0, DateTimeKind.Utc);

    // one sample a second; pitch is the simulator's (negative = nose up)
    private static List<FsaFlightDataEvent> Run(FsaFlightDataWatch w, int seconds, double agl, double bank = 0, double pitch = -3,
        double g = 1, double vs = 0, bool gear = false, bool onGround = false, int startAt = 0)
    {
        var all = new List<FsaFlightDataEvent>();
        for (int i = 0; i < seconds; i++) all.AddRange(w.Step(T0.AddSeconds(startAt + i), onGround, agl, bank, pitch, g, vs, gear));
        return all;
    }

    [Fact]
    public void A_normal_flight_flags_nothing()
    {
        var w = new FsaFlightDataWatch();
        // his EGLL-KLAX climb-out: bank to 30, pitch to 17 nose up, g 0.88-1.17
        Assert.Empty(Run(w, 60, 5000, bank: 29.5, pitch: -17.1, g: 1.17, vs: 4200));
        Assert.Empty(Run(w, 60, 900, bank: -25, pitch: -2, g: 0.88, vs: -800, gear: true));
        Assert.Empty(Run(w, 10, 0, bank: 40, pitch: -25, g: 3, onGround: true));   // nothing on the ground
    }

    [Fact]
    public void Steep_bank_held_for_three_seconds_is_one_event_with_its_worst_value()
    {
        var w = new FsaFlightDataWatch();
        Assert.Empty(Run(w, 2, 3000, bank: 40));                      // 2 seconds: not yet
        var started = Run(w, 5, 3000, bank: 41, startAt: 2);
        Assert.Single(started);
        Assert.Equal("bank angle 41 degrees at 3,000 feet", started[0].Words);
        Run(w, 3, 3000, bank: -47, startAt: 7);                       // worse, same episode
        Run(w, FsaFlightDataWatch.ClearSeconds, 3000, bank: 10, startAt: 10);
        var ended = w.TakeEnded();
        Assert.Equal(47, Assert.Single(ended).Value);
        Assert.Equal(started[0].Utc, ended[0].Utc);
    }

    [Fact]
    public void A_one_second_bump_never_counts()
    {
        var w = new FsaFlightDataWatch();
        for (int i = 0; i < 20; i++)
            Assert.Empty(w.Step(T0.AddSeconds(i), false, 3000, i % 2 == 0 ? 45 : 5, i % 2 == 0 ? -25 : -3, i % 2 == 0 ? 1.9 : 1.0, 0, false));
    }

    [Fact]
    public void Bank_limits_are_tighter_near_the_ground()
    {
        Assert.Single(Run(new FsaFlightDataWatch(), 4, 60, bank: 12, gear: true));        // over 10 below 100 feet
        Assert.Single(Run(new FsaFlightDataWatch(), 4, 600, bank: 32));                   // over 30 below 1,000
        Assert.Empty(Run(new FsaFlightDataWatch(), 4, 2000, bank: 32));                   // 35 above
    }

    [Fact]
    public void Pitch_g_sink_and_gear_are_flagged()
    {
        Assert.Equal(FsaFlightDataWatch.PitchUp, Run(new FsaFlightDataWatch(), 4, 3000, pitch: -23)[0].Kind);
        Assert.Equal(FsaFlightDataWatch.PitchDown, Run(new FsaFlightDataWatch(), 4, 3000, pitch: 12)[0].Kind);
        Assert.Equal(FsaFlightDataWatch.HighG, Run(new FsaFlightDataWatch(), 2, 3000, g: 1.9)[0].Kind);
        Assert.Equal(FsaFlightDataWatch.HighG, Run(new FsaFlightDataWatch(), 1, 3000, g: 2.4)[0].Kind);   // once past 2.2
        Assert.Equal(FsaFlightDataWatch.LowG, Run(new FsaFlightDataWatch(), 2, 3000, g: 0.4)[0].Kind);
        var sink = Run(new FsaFlightDataWatch(), 6, 700, vs: -1400, gear: true);
        Assert.Equal("descent rate 1,400 feet per minute below 1,000 feet on the approach", Assert.Single(sink).Words);
        Assert.DoesNotContain(Run(new FsaFlightDataWatch(), 6, 700, vs: -1400, gear: false, pitch: -3), e => e.Kind == FsaFlightDataWatch.Sink);
        Assert.Equal(FsaFlightDataWatch.GearUp, Run(new FsaFlightDataWatch(), 4, 400, vs: -700)[0].Kind);
        Assert.Empty(Run(new FsaFlightDataWatch(), 4, 400, vs: 1500));   // climbing out with the gear up is normal
    }

    private static List<FsaFlightDataEvent> Taxi(FsaFlightDataWatch w, int seconds, double gs, double turnPerSecond = 0, int startAt = 0, double heading = 90)
    {
        var all = new List<FsaFlightDataEvent>();
        for (int i = 0; i < seconds; i++)
            all.AddRange(w.Step(T0.AddSeconds(startAt + i), true, 0, 0, 0, 1, 0, true, gs, (heading + i * turnPerSecond + 360) % 360));
        return all;
    }

    [Fact]
    public void Fast_taxi_and_fast_turns_are_flagged_but_not_take_off_or_landing_rolls()
    {
        Assert.Empty(Taxi(new FsaFlightDataWatch(), 120, 22));                          // normal taxi
        Assert.Empty(Taxi(new FsaFlightDataWatch(), 60, 12, turnPerSecond: 9));         // slow 90-degree turn
        Assert.Empty(Taxi(new FsaFlightDataWatch(), 10, 18, turnPerSecond: 10));        // brisk but ordinary turn
        Assert.Empty(Taxi(new FsaFlightDataWatch(), 60, 25, turnPerSecond: 4));         // gentle curve at speed
        Assert.Empty(Taxi(new FsaFlightDataWatch(), 15, 34));                           // a short burst
        var fast = Taxi(new FsaFlightDataWatch(), 22, 34);
        Assert.Equal("taxi speed 34 knots", Assert.Single(fast).Words);
        var turn = Taxi(new FsaFlightDataWatch(), 5, 24, turnPerSecond: 10, heading: 355);   // across north too
        Assert.Equal(FsaFlightDataWatch.TaxiTurn, Assert.Single(turn).Kind);
        // a landing rollout slowing through 30-45 knots, then turning off at 25 on a rapid exit: no flag
        var w = new FsaFlightDataWatch();
        var roll = Taxi(w, 10, 120);
        roll.AddRange(Taxi(w, 12, 38, startAt: 10));
        roll.AddRange(Taxi(w, 20, 25, turnPerSecond: 2, startAt: 22));
        Assert.Empty(roll);
    }

    [Fact]
    public void The_report_comment_keeps_the_pilots_words_and_replaces_its_own_block()
    {
        var events = new List<FsaFlightDataEvent> { new(FsaFlightDataWatch.Bank, 41, 2300, T0), new(FsaFlightDataWatch.HighG, 1.94, 4100, T0.AddMinutes(5)) };
        string c = FsaFlightDataWatch.Comment("Write your comment here...", events);
        Assert.Equal("Flight data (FSA Companion): bank angle 41 degrees at 2,300 feet, 14:00 UTC; 1.9 g at 4,100 feet, 14:05 UTC.", c);
        string withOwn = FsaFlightDataWatch.Comment("Great flight, thanks ATC.\r\n" + c, events.Take(1).ToList());
        Assert.Equal("Great flight, thanks ATC.\r\nFlight data (FSA Companion): bank angle 41 degrees at 2,300 feet, 14:00 UTC.", withOwn);
        Assert.Equal("Great flight", FsaFlightDataWatch.Comment("Great flight", new List<FsaFlightDataEvent>()));
        var many = Enumerable.Range(0, 9).Select(i => new FsaFlightDataEvent(FsaFlightDataWatch.Bank, 40, 3000, T0.AddMinutes(i))).ToList();
        Assert.EndsWith("; and 3 more.", FsaFlightDataWatch.Comment("", many));
    }

    [Fact]
    public void The_report_comment_carries_the_delay_reason_once()
    {
        var none = new List<FsaFlightDataEvent>();
        Assert.Null(FsaFlightDataWatch.DelayLine(null, 25));
        string delay = FsaFlightDataWatch.DelayLine("Weather", 25)!;
        Assert.Equal("Delay (FSA Companion): about 25 minutes late. Reason: Weather.", delay);
        Assert.Equal("Delay (FSA Companion): Reason: Weather.", FsaFlightDataWatch.DelayLine("Weather", null));

        // alone, with no flight data events
        string c = FsaFlightDataWatch.Comment("Write your comment here...", none, delay);
        Assert.Equal(delay, c);
        // written again over itself and the pilot's own words: still one delay line, the words kept
        Assert.Equal("Busy night.\r\n" + delay, FsaFlightDataWatch.Comment("Busy night.\r\n" + c, none, delay));
        // with flight data: the delay line first, then the block; an earlier pair is replaced, not repeated
        var events = new List<FsaFlightDataEvent> { new(FsaFlightDataWatch.Bank, 41, 2300, T0) };
        string both = FsaFlightDataWatch.Comment("Busy night.", events, delay);
        Assert.Equal("Busy night.\r\n" + delay + "\r\nFlight data (FSA Companion): bank angle 41 degrees at 2,300 feet, 14:00 UTC.", both);
        Assert.Equal(both, FsaFlightDataWatch.Comment(both, events, delay));
        // what the pilot typed AFTER the app's lines is kept too, moved above them
        Assert.Equal("Busy night.\r\nSorry for the delay.\r\n" + both["Busy night.\r\n".Length..],
            FsaFlightDataWatch.Comment(both + "\r\nSorry for the delay.", events, delay));
        // an old comment holding only the flight data block gains the delay line above it
        Assert.Equal(both, FsaFlightDataWatch.Comment(FsaFlightDataWatch.Comment("Busy night.", events), events, delay));
    }
}

public class FsaFlightDataRecordingCheck
{
    /// <summary>Runs the watch over a real flight recording (FSA_FDM_CSV=path); prints what it would flag.</summary>
    [Fact]
    public void A_real_recording()
    {
        string? path = Environment.GetEnvironmentVariable("FSA_FDM_CSV");
        if (string.IsNullOrEmpty(path)) return;
        var w = new FsaFlightDataWatch();
        int n = 0;
        foreach (var line in File.ReadLines(path))
        {
            var c = line.Split(',');
            if (c.Length < 15) continue;
            double D(int i) => double.Parse(c[i], System.Globalization.CultureInfo.InvariantCulture);
            var t = new DateTime(long.Parse(c[0]), DateTimeKind.Utc);
            foreach (var e in w.Step(t, c[12] == "1", D(4), D(8), D(14), D(13), D(7), c[11] == "1", D(6), D(9))) Console.WriteLine($"FDM {t:HH:mm:ss} {e.Words}");
            n++;
        }
        foreach (var e in w.TakeEnded(all: true)) Console.WriteLine($"FDM worst {e.Words}");
        Console.WriteLine($"FDM samples {n}");
    }
}
