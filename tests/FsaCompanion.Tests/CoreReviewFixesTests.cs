using FsaCompanion.Services;
using Xunit;

namespace FsaCompanion.Tests;

public class CoreReviewFixesTests
{
    [Fact]
    public void Quiet_starts_below_the_height_on_the_way_down_and_lasts_through_the_landing_roll()
    {
        Assert.False(FsaQuietApproach.Quiet(false, 5000, false, 250, 3000, pastClimb: false));   // the climb-out
        Assert.False(FsaQuietApproach.Quiet(false, 5000, false, 250, 6000, pastClimb: true));
        Assert.True(FsaQuietApproach.Quiet(false, 5000, false, 200, 4900, pastClimb: true));
        Assert.True(FsaQuietApproach.Quiet(true, 5000, false, 200, 5300, pastClimb: true));      // a bump does not end it
        Assert.False(FsaQuietApproach.Quiet(true, 5000, false, 200, 5600, pastClimb: true));     // a go-around does
        Assert.True(FsaQuietApproach.Quiet(true, 5000, true, 120, 0, pastClimb: true));          // the landing roll
        Assert.False(FsaQuietApproach.Quiet(true, 5000, true, 30, 0, pastClimb: true));          // rolled out: released
        Assert.False(FsaQuietApproach.Quiet(false, 5000, true, 140, 0, pastClimb: false));       // the take-off roll
        Assert.False(FsaQuietApproach.Quiet(true, 0, false, 200, 1000, pastClimb: true));        // off
    }

    [Fact]
    public void A_restart_carries_the_cruise_state_on()
    {
        var c = new FsaCruiseDetector();
        var t = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
        c.Restore(reached: true, descending: true, cruiseFt: 36000, maxFt: 36000, t);
        Assert.True(c.CruiseReached);
        Assert.True(c.Descending);
        Assert.False(c.InCruise);
        // level at 4,000 feet on the approach for ten minutes: not "cruise reached" a second time
        bool again = false;
        for (int i = 0; i < 600; i += 5) again |= c.Step(t.AddSeconds(i), 4000, false, 36000);
        Assert.False(again);
        Assert.True(c.Descending);
    }

    [Fact]
    public void A_delay_reason_is_asked_only_past_the_on_time_limit()
    {
        Assert.False(FsaOnTime.AsksForReason(null));
        Assert.False(FsaOnTime.AsksForReason(FsaOnTime.OnTimeMinutes));       // 15 late is on time everywhere else
        Assert.True(FsaOnTime.AsksForReason(FsaOnTime.OnTimeMinutes + 1));
    }
}
