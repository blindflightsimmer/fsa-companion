using FsaCompanion.Services;
using Xunit;

namespace FsaCompanion.Tests;

public class FsaHoldTests
{
    /// <summary>Flies a path of (seconds, turn rate deg/s) segments at a ground speed, 2 s steps; returns the events.</summary>
    private sealed class Flight
    {
        public readonly FsaHoldDetector D = new();
        public double T, Lat = 50, Lon = 8, Track = 90, Fuel = 9000, Kts = 220, BurnKgH = 2400;
        public readonly List<(double t, FsaHoldEvent e)> Events = new();

        public Flight Fly(double seconds, double rate, bool eligible = true, double step = 2)
        {
            for (double done = 0; done < seconds; done += step)
            {
                Track = (Track + rate * step + 360) % 360;
                double nm = Kts / 3600 * step, r = Track * Math.PI / 180;
                Lat += nm * Math.Cos(r) / 60;
                Lon += nm * Math.Sin(r) / (60 * Math.Cos(Lat * Math.PI / 180));
                T += step;
                Fuel -= BurnKgH / 3600 * step;
                var e = D.Step(T, Lat, Lon, Track, Kts, Fuel, eligible);
                if (e != FsaHoldEvent.None) Events.Add((T, e));
            }
            return this;
        }

        public Flight Lap(double legSeconds = 60, double rate = 3) => Fly(180 / Math.Abs(rate), rate).Fly(legSeconds, 0).Fly(180 / Math.Abs(rate), rate).Fly(legSeconds, 0);
    }

    [Fact]
    public void A_racetrack_is_found_early_in_its_second_lap_and_left_when_flown_away_from()
    {
        var f = new Flight().Fly(300, 0).Lap().Lap().Lap();
        var entered = Assert.Single(f.Events);
        Assert.Equal(FsaHoldEvent.Entered, entered.e);
        Assert.InRange(entered.t - 300, 240, 400);   // after the first lap closes, within the second
        Assert.True(f.D.Holding);
        f.Fly(600, 0);
        Assert.Equal(FsaHoldEvent.Left, f.Events[^1].e);
        Assert.False(f.D.Holding);
        Assert.InRange(f.D.LastHoldSeconds, 600, 800);   // three four-minute laps
    }

    [Theory]
    [InlineData(-3, 60, 220)]    // left-hand
    [InlineData(3, 90, 250)]     // minute-and-a-half legs, higher up
    [InlineData(2, 60, 280)]     // a slow turn
    [InlineData(3, 60, 170)]
    public void Holds_of_every_ordinary_shape_are_found(double rate, double leg, double kts)
    {
        var f = new Flight { Kts = kts }.Fly(200, 0).Lap(leg, rate).Lap(leg, rate).Lap(leg, rate);
        Assert.Contains(f.Events, e => e.e == FsaHoldEvent.Entered);
    }

    [Fact]
    public void Repeated_orbits_are_a_hold()
    {
        var f = new Flight().Fly(200, 0).Fly(600, 2);
        Assert.Contains(f.Events, e => e.e == FsaHoldEvent.Entered);
    }

    [Theory]
    [InlineData(3)]     // a two-minute orbit
    [InlineData(2)]     // a three-minute orbit
    [InlineData(1.5)]
    public void One_orbit_for_spacing_is_not_a_hold(double rate)
    {
        var f = new Flight().Fly(300, 0).Fly(360 / rate, rate).Fly(900, 0);
        Assert.Empty(f.Events);
    }

    [Fact]
    public void Straight_flight_vectors_a_course_reversal_and_s_turns_are_not_a_hold()
    {
        Assert.Empty(new Flight().Fly(3600, 0).Events);
        // vectors: a box of 90 degree turns with three-minute sides
        var box = new Flight();
        for (int i = 0; i < 6; i++) box.Fly(180, 0).Fly(30, 3);
        Assert.Empty(box.Events);
        // a small box with one-minute sides IS a closed lap flown over and over: a hold
        // a course reversal (procedure turn): out, 180, back along the same track, on past the start
        Assert.Empty(new Flight().Fly(300, 0).Fly(60, 3).Fly(900, 0).Events);
        // a teardrop: 30 degrees off, a minute, then 210 back the other way and on
        Assert.Empty(new Flight().Fly(300, 0).Fly(10, 3).Fly(60, 0).Fly(70, -3).Fly(900, 0).Events);
        // S-turns for spacing
        var s = new Flight().Fly(200, 0);
        for (int i = 0; i < 8; i++) s.Fly(40, 3).Fly(40, -3);
        Assert.Empty(s.Fly(600, 0).Events);
    }

    [Fact]
    public void A_go_around_circuit_to_a_long_final_is_not_a_hold()
    {
        // downwind 4 minutes, base, final 4 minutes, twice round: closes, but far too wide and too slow a lap
        var f = new Flight { Kts = 200 };
        for (int i = 0; i < 2; i++) f.Fly(240, 0).Fly(60, 3).Fly(240, 0).Fly(60, 3);
        Assert.Empty(f.Events);
    }

    [Fact]
    public void Nothing_is_found_while_not_eligible_and_a_hold_ends_when_it_stops_being()
    {
        var f = new Flight().Fly(200, 0, eligible: false);
        for (int i = 0; i < 3; i++)
            f.Fly(60, 3, false).Fly(60, 0, false).Fly(60, 3, false).Fly(60, 0, false);
        Assert.Empty(f.Events);
        var g = new Flight().Fly(200, 0).Lap().Lap();
        Assert.True(g.D.Holding);
        g.Fly(4, 0, eligible: false);
        Assert.Equal(FsaHoldEvent.Left, g.Events[^1].e);
    }

    [Fact]
    public void A_jump_in_time_or_position_starts_afresh_and_a_paused_sim_adds_nothing()
    {
        var f = new Flight().Fly(200, 0).Lap();
        f.T += 500;                       // the clock jumps (sim time changed)
        f.Lap(); 
        Assert.Empty(f.Events);           // one lap each side of the jump: no hold
        // paused: the same position over and over, the clock running, is no sample at all
        var g = new Flight().Fly(200, 0);
        for (int i = 0; i < 10; i++) Assert.Equal(FsaHoldEvent.None, g.D.Step(g.T + i * 0.5, g.Lat, g.Lon, g.Track, g.Kts, g.Fuel, true));
        Assert.Empty(g.Events);
    }

    [Fact]
    public void The_burn_is_measured_from_the_fuel_going_down()
    {
        var f = new Flight { BurnKgH = 2400 }.Fly(60, 0);
        Assert.Null(f.D.BurnKgPerHour());            // under two minutes
        f.Fly(300, 0);
        Assert.InRange(f.D.BurnKgPerHour()!.Value, 2350, 2450);
        var g = new Flight { BurnKgH = 0 }.Fly(400, 0);
        Assert.Null(g.D.BurnKgPerHour());            // a frozen gauge
    }

    // ---------------- the fuel sums ----------------

    [Fact]
    public void Spare_fuel_is_what_is_on_board_above_destination_alternate_and_reserve()
    {
        // 30 miles out, plan says 600 kg to land from here; at the present burn it is more, and the larger counts
        var f = FsaHoldFuelSums.Work(6000, 600, 30, 220, 1400, 1100, 2400)!;
        // 30 nm at 220 kt = 8.2 min + 6 min approach = 14.2 min at 2400 = 567 kg -> plan's 600 is larger
        Assert.Equal(600, f.ToDestinationKg);
        Assert.Equal(3100, f.MinimumKg);
        Assert.Equal(2900, f.SpareKg);
        Assert.Equal(72, f.Minutes);
        Assert.False(FsaHoldFuelSums.Urgent(f));
    }

    [Fact]
    public void The_larger_of_the_plan_and_the_present_burn_is_used_for_the_flight_in()
    {
        // the plan's descent figure is tiny (idle from cruise); held low at a high burn the estimate is larger
        var f = FsaHoldFuelSums.Work(6000, 150, 60, 200, 1400, 1100, 3000)!;
        // 60 nm at 200 kt = 18 min + 6 = 24 min at 3000 = 1200 kg
        Assert.Equal(1200, f.ToDestinationKg);
        Assert.Equal(3700, f.MinimumKg);
        Assert.Equal(2300, f.SpareKg);
        Assert.Equal(46, f.Minutes);
    }

    [Fact]
    public void Rounding_is_always_on_the_careful_side()
    {
        var f = FsaHoldFuelSums.Work(5004, 601, 0, 220, 1401, 1101, 2400)!;
        Assert.Equal(3110, f.MinimumKg);     // 3103 up
        Assert.Equal(1890, f.SpareKg);       // 1894 down
        Assert.Equal(47, f.Minutes);         // 47.25 down
    }

    [Fact]
    public void Nothing_to_spare_and_little_to_spare_are_urgent()
    {
        var none = FsaHoldFuelSums.Work(3000, 600, 30, 220, 1400, 1100, 2400)!;
        Assert.True(none.SpareKg <= 0);
        Assert.Null(none.Minutes);
        Assert.True(FsaHoldFuelSums.Urgent(none));
        Assert.Contains("Do not hold", FsaHoldFuelSums.Warning(none, "Dublin"));
        var little = FsaHoldFuelSums.Work(3400, 600, 30, 220, 1400, 1100, 2400)!;
        Assert.Equal(7, little.Minutes);
        Assert.True(FsaHoldFuelSums.Urgent(little));
        Assert.Contains("7 minutes", FsaHoldFuelSums.ShortWarning(little, "Dublin"));
    }

    [Fact]
    public void No_sums_without_a_final_reserve_or_any_way_to_cost_the_flight_in()
    {
        Assert.Null(FsaHoldFuelSums.Work(6000, 600, 30, 220, 1400, 0, 2400));     // no final reserve in the plan
        Assert.Null(FsaHoldFuelSums.Work(0, 600, 30, 220, 1400, 1100, 2400));     // no fuel reading
        Assert.Null(FsaHoldFuelSums.Work(6000, 0, 30, 220, 1400, 1100, null));    // neither a plan figure nor a burn
        // a plan with no alternate fuel still works, and without a burn there are no minutes
        var f = FsaHoldFuelSums.Work(6000, 600, 30, 220, 0, 1100, null)!;
        Assert.Equal(1700, f.MinimumKg);
        Assert.Null(f.Minutes);
    }

    [Fact]
    public void A_measured_burn_is_believed_only_when_it_is_near_the_plans()
    {
        Assert.Equal(2200, FsaHoldFuelSums.Flow(2200, 2600));
        Assert.Equal(2600, FsaHoldFuelSums.Flow(100, 2600));      // a gauge barely moving
        Assert.Equal(2600, FsaHoldFuelSums.Flow(20000, 2600));    // a fuel dump, a jump
        Assert.Equal(2600, FsaHoldFuelSums.Flow(null, 2600));
        Assert.Equal(2200, FsaHoldFuelSums.Flow(2200, 0));
        Assert.Null(FsaHoldFuelSums.Flow(null, 0));
    }

    [Fact]
    public void The_message_gives_the_figures_the_minutes_and_the_time()
    {
        var f = FsaHoldFuelSums.Work(6000, 600, 30, 220, 1400, 1100, 2400)!;
        var l = FsaHoldFuelSums.Lines(f, "Dublin", "Shannon", 5, 30, new DateTime(2026, 12, 5, 14, 0, 0, DateTimeKind.Utc));
        string all = string.Join(" ", l);
        Assert.Contains("Holding pattern detected, 30 nautical miles from Dublin", all);
        Assert.Contains("about 5 minutes", all);
        Assert.Contains("Shannon", all);
        Assert.Contains("no less than", all);
        Assert.Contains("about 72 minutes, until around 15:12 UTC", all);
        var none = FsaHoldFuelSums.Work(3000, 600, 30, 220, 1400, 1100, 2400)!;
        Assert.StartsWith("Fuel warning in the hold", FsaHoldFuelSums.Lines(none, "Dublin", "Shannon", 5, 30, DateTime.UtcNow)[0]);
        var no = FsaHoldFuelSums.NoPlanLines("Dublin", 5, 30, 6000, 2400, "There is no SimBrief plan with fuel figures for this flight");
        Assert.Contains("cannot work out how long you can hold", string.Join(" ", no));
        Assert.Contains("2 hours 30 minutes until the tanks are empty", string.Join(" ", no));
    }
}

public class FsaHoldWordsTests
{
    [Fact]
    public void A_plan_with_no_alternate_fuel_is_never_told_about_an_alternate()
    {
        var none = FsaHoldFuelSums.Work(1500, 600, 30, 220, 0, 1100, 2400)!;
        Assert.True(none.SpareKg <= 0);
        string warning = FsaHoldFuelSums.Warning(none, "Dublin");
        Assert.Contains("needed for Dublin and the final reserve", warning);
        Assert.DoesNotContain("alternate", warning);
        Assert.DoesNotContain("divert", warning);
        var some = FsaHoldFuelSums.Work(6000, 600, 30, 220, 0, 1100, 2400)!;
        var lines = FsaHoldFuelSums.Lines(some, "Dublin", null, 4, 30, new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc));
        Assert.Contains(lines, l => l.Contains("no fuel for an alternate"));
        Assert.DoesNotContain(lines, l => l.Contains("reach the alternate"));
        // with alternate fuel the words are as before
        var with = FsaHoldFuelSums.Work(1500, 600, 30, 220, 1400, 1100, 2400)!;
        Assert.Contains("Dublin, the alternate and the final reserve", FsaHoldFuelSums.Warning(with, "Dublin"));
    }

    [Fact]
    public void Off_track_time_is_infinite_outside_a_hold()
    {
        var d = new FsaHoldDetector();
        Assert.True(double.IsPositiveInfinity(d.SecondsOffTrack));
    }
}
