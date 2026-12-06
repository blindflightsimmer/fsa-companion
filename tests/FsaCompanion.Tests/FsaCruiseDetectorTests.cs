using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaCruiseDetectorTests
{
    private static readonly DateTime T0 = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
    private DateTime _t = T0;
    private readonly FsaCruiseDetector _d = new();

    /// <summary>Flies at an altitude for a while, a sample every 5 seconds; true if cruise was reached on the way.</summary>
    private bool Hold(double ft, TimeSpan span, int? planned, double wobble = 0)
    {
        bool reached = false;
        for (var end = _t + span; _t < end; _t = _t.AddSeconds(5))
            reached |= _d.Step(_t, ft + (wobble == 0 ? 0 : (_t.Second % 10 == 0 ? wobble : -wobble)), false, planned);
        return reached;
    }

    /// <summary>Climbs or descends at 2,000 feet a minute.</summary>
    private bool Climb(double from, double to, int? planned)
    {
        bool reached = false;
        double step = (to > from ? 1 : -1) * 2000 / 12.0;
        for (double ft = from; to > from ? ft < to : ft > to; ft += step, _t = _t.AddSeconds(5))
            reached |= _d.Step(_t, ft, false, planned);
        return reached;
    }

    [Fact]
    public void A_level_off_at_the_initial_altitude_is_not_cruise()
    {
        Climb(0, 5000, 37000);
        Assert.False(Hold(5000, TimeSpan.FromMinutes(4), 37000));   // the SID's 5,000 feet: the client would call it cruise
        Assert.False(_d.CruiseReached);
        Climb(5000, 37000, 37000);
        Assert.True(Hold(37000, TimeSpan.FromSeconds(70), 37000));
        Assert.True(_d.InCruise);
    }

    [Fact]
    public void Cruise_comes_a_minute_after_levelling_within_a_thousand_feet_of_the_plan()
    {
        Climb(0, 36200, 37000);
        Assert.False(Hold(36200, TimeSpan.FromSeconds(50), 37000));
        Assert.True(Hold(36200, TimeSpan.FromSeconds(20), 37000));
    }

    [Fact]
    public void Held_lower_than_planned_counts_after_eight_minutes()
    {
        Climb(0, 30000, 37000);
        Assert.False(Hold(30000, TimeSpan.FromMinutes(7), 37000));
        Assert.True(Hold(30000, TimeSpan.FromMinutes(2), 37000));
    }

    [Fact]
    public void Without_a_plan_a_short_level_off_is_not_cruise_and_eight_minutes_is()
    {
        Climb(0, 12000, null);
        Assert.False(Hold(12000, TimeSpan.FromMinutes(3), null));
        Climb(12000, 24000, null);
        Assert.True(Hold(24000, TimeSpan.FromMinutes(9), null));
    }

    [Fact]
    public void A_low_short_hop_finds_cruise_too()
    {
        Climb(0, 6000, null);
        Assert.True(Hold(6000, TimeSpan.FromMinutes(9), null));
    }

    [Fact]
    public void Wobble_within_the_band_is_level_and_beyond_it_is_not()
    {
        Climb(0, 37000, 37000);
        Assert.False(Hold(37000, TimeSpan.FromMinutes(3), 37000, wobble: 250));   // 500 feet peak to peak: climbing or descending
        Assert.True(Hold(37000, TimeSpan.FromMinutes(2), 37000, wobble: 100));
    }

    [Fact]
    public void Descent_is_three_thousand_feet_below_the_cruise_level_and_going_down()
    {
        Climb(0, 37000, 37000);
        Hold(37000, TimeSpan.FromMinutes(2), 37000);
        Climb(37000, 36000, 37000);                       // a thousand-foot step down for traffic
        Hold(36000, TimeSpan.FromMinutes(2), 37000);
        Assert.False(_d.Descending);
        Climb(36000, 33000, 37000);
        Assert.True(_d.Descending);
        Assert.False(_d.InCruise);
    }

    [Fact]
    public void A_dip_and_a_climb_back_to_the_cruise_level_is_cruise_again()
    {
        // a plan or ATC that goes down and up again across a boundary: flight level 360, 230, 360
        Climb(0, 36000, 36000);
        Hold(36000, TimeSpan.FromMinutes(2), 36000);
        Climb(36000, 23000, 36000);
        Hold(23000, TimeSpan.FromMinutes(10), 36000);
        Assert.True(_d.Descending);
        Climb(23000, 36000, 36000);
        Assert.True(_d.Descending);                       // not until it is level up there
        Hold(36000, TimeSpan.FromMinutes(2), 36000);
        Assert.False(_d.Descending);
        Assert.True(_d.InCruise);
        Climb(36000, 32000, 36000);                       // and the real descent is still found afterwards
        Assert.True(_d.Descending);
    }

    [Fact]
    public void Levelling_off_on_the_way_down_is_still_the_descent()
    {
        Climb(0, 36000, 36000);
        Hold(36000, TimeSpan.FromMinutes(2), 36000);
        Climb(36000, 30000, 36000);
        Hold(30000, TimeSpan.FromMinutes(10), 36000);
        Assert.True(_d.Descending);
    }

    [Fact]
    public void A_step_climb_keeps_cruise_and_raises_the_level_descent_is_measured_from()
    {
        Climb(0, 35000, 35000);
        Hold(35000, TimeSpan.FromMinutes(2), 35000);
        Climb(35000, 39000, 35000);
        Hold(39000, TimeSpan.FromMinutes(2), 35000);
        Climb(39000, 36500, 35000);                       // 2,500 below the step: not yet the descent
        Assert.False(_d.Descending);
        Assert.True(_d.CruiseReached);
    }

    [Fact]
    public void Without_cruise_found_a_big_drop_still_counts_as_the_descent()
    {
        Climb(0, 20000, 37000);
        Climb(20000, 15000, 37000);
        Assert.True(_d.Descending);
        Assert.False(_d.CruiseReached);
    }

    [Fact]
    public void Cruise_is_reported_once()
    {
        Climb(0, 37000, 37000);
        Assert.True(Hold(37000, TimeSpan.FromMinutes(2), 37000));
        Assert.False(Hold(37000, TimeSpan.FromMinutes(10), 37000));
    }

    [Fact]
    public void On_the_ground_nothing_counts()
    {
        for (int i = 0; i < 200; i++) Assert.False(_d.Step(T0.AddSeconds(i * 5), 400, true, 37000));
        Assert.False(_d.CruiseReached);
    }
}
