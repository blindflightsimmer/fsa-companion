using FsaCompanion.Services;
using Xunit;

namespace FsaCompanion.Tests;

public class FsaStepClimbTests
{
    /// <summary>A navlog along the equator heading east, one waypoint every 60 miles (8 minutes); the destination at the end.</summary>
    private static (List<FsaNavFix> log, double destLon) Plan(params (int ft, string stage)[] fixes)
    {
        var l = new List<FsaNavFix>();
        for (int i = 0; i < fixes.Length; i++)
            l.Add(new FsaNavFix("WP" + i, 0, i, fixes[i].ft, fixes[i].stage, 10 + i * 8, 0, 0));
        return (l, fixes.Length - 1);
    }

    private static List<FsaStepClimbPoint> Find(params (int ft, string stage)[] fixes)
    {
        var (log, lon) = Plan(fixes);
        return FsaStepClimb.Find(log, 0, lon);
    }

    private static readonly (int, string) C = (10000, "CLB"), D = (10000, "DSC");
    private static (int, string) Z(int fl) => (fl * 100, "CRZ");

    [Fact]
    public void A_real_step_climb_is_found_at_the_waypoint_it_starts_from()
    {
        var p = Assert.Single(Find(C, Z(340), Z(340), Z(340), Z(360), Z(360), Z(360), Z(360), D));
        Assert.Equal("WP3", p.Ident);
        Assert.Equal(36000, p.ToFt);
        Assert.Equal("WP3/360", p.Key);
        Assert.InRange(p.ToGoNm, 295, 305);       // five waypoints of 60 miles from the end
        Assert.Equal(24, p.HeldMinutes);
    }

    [Fact]
    public void A_dip_and_a_climb_back_is_not_a_step_climb()
    {
        // 360, down to 230 across a boundary, back up to 360: nothing
        Assert.Empty(Find(C, Z(360), Z(360), Z(230), Z(230), Z(360), Z(360), Z(360), Z(360), D));
        // and a climb back to LESS than was flown before
        Assert.Empty(Find(C, Z(380), Z(380), Z(300), Z(340), Z(340), Z(340), Z(340), D));
    }

    [Fact]
    public void A_climb_above_everything_flown_counts_even_after_a_dip_by_what_it_adds()
    {
        // 340, dip to 300, then 360: 2,000 feet above the highest so far
        var p = Assert.Single(Find(C, Z(340), Z(340), Z(300), Z(360), Z(360), Z(360), Z(360), D));
        Assert.Equal(36000, p.ToFt);
    }

    [Fact]
    public void A_level_not_held_a_tiny_change_and_a_huge_jump_are_left_alone()
    {
        Assert.Empty(Find(C, Z(340), Z(340), Z(360), Z(360), Z(340), Z(340), D));        // up for 8 minutes, down again
        Assert.Empty(Find(C, (34000, "CRZ"), (34000, "CRZ"), (34300, "CRZ"), (34300, "CRZ"), (34300, "CRZ"), (34300, "CRZ"), D));
        Assert.Empty(Find(C, Z(250), Z(250), Z(390), Z(390), Z(390), Z(390), Z(390), D)); // 14,000 feet is not a step
        Assert.Empty(Find(C, Z(360), Z(360), Z(340), Z(340), Z(340), Z(340), D));          // a descent
        Assert.Empty(Find(C, Z(360), D));
        Assert.Empty(Find());
    }

    [Fact]
    public void Two_steps_are_both_found_and_a_climb_over_two_waypoints_is_one()
    {
        var two = Find(C, Z(320), Z(320), Z(340), Z(340), Z(340), Z(340), Z(360), Z(360), Z(360), Z(360), D);
        Assert.Equal(new[] { 34000, 36000 }, two.Select(x => x.ToFt));
        var one = Assert.Single(Find(C, Z(320), Z(320), Z(330), Z(340), Z(340), Z(340), Z(340), D));
        Assert.Equal(34000, one.ToFt);
        Assert.Equal("WP2", one.Ident);
    }

    [Fact]
    public void Without_times_the_distance_at_the_level_decides()
    {
        var log = new List<FsaNavFix>();
        int[] fl = { 340, 340, 360, 360, 360, 360 };
        for (int i = 0; i < fl.Length; i++) log.Add(new FsaNavFix("WP" + i, 0, i, fl[i] * 100, "CRZ", 0, 0, 0));
        Assert.Single(FsaStepClimb.Find(log, 0, 6));          // 180 miles at 360
        log.RemoveRange(4, 2);
        log.Add(new FsaNavFix("END", 0, 3.5, 20000, "DSC", 0, 0, 0));
        Assert.Empty(FsaStepClimb.Find(log, 0, 6));           // 60 miles at 360
    }

    [Fact]
    public void It_is_due_forty_miles_before_once_and_not_when_already_there_or_long_past()
    {
        var pts = Find(C, Z(340), Z(340), Z(340), Z(360), Z(360), Z(360), Z(360), D);
        double at = pts[0].ToGoNm;
        var done = new List<string>();
        Assert.Null(FsaStepClimb.Due(pts, done, at + 60, 34000).Point);
        var d = FsaStepClimb.Due(pts, done, at + 39, 34000);
        Assert.NotNull(d.Point);
        Assert.True(d.Send);
        done.Add(d.Point!.Key);
        Assert.Null(FsaStepClimb.Due(pts, done, at + 10, 34000).Point);       // once
        // already at the level (climbed early): remembered, not sent
        Assert.False(FsaStepClimb.Due(pts, new List<string>(), at + 10, 35800).Send);
        // the app started long after the waypoint: remembered, not sent
        var late = FsaStepClimb.Due(pts, new List<string>(), at - 100, 34000);
        Assert.NotNull(late.Point);
        Assert.False(late.Send);
        // a little past it and still low: still worth saying
        Assert.True(FsaStepClimb.Due(pts, new List<string>(), at - 30, 34000).Send);
    }

    [Fact]
    public void The_message_gives_the_level_the_place_and_what_to_do()
    {
        var p = Find(C, Z(340), Z(340), Z(340), Z(360), Z(360), Z(360), Z(360), D)[0];
        var l = FsaStepClimb.Lines(p, 38, 34010, withAtc: true);
        Assert.Equal("Step climb ahead: your plan climbs to flight level 360 at WP3, about 40 nautical miles ahead.", l[0]);
        Assert.Equal("You are at flight level 340.", l[1]);
        Assert.Contains("for about 24 minutes", l[2]);
        Assert.Contains("Ask ATC for flight level 360", l[3]);
        var off = FsaStepClimb.Lines(p, 0, 34000, withAtc: false);
        Assert.Contains("where you are now", off[0]);
        Assert.Contains("Climb to flight level 360 now.", string.Join(" ", off));
        Assert.DoesNotContain("when you reach", string.Join(" ", off));
        // still ahead without ATC: climb at the waypoint
        Assert.Contains("Climb to flight level 360 when you reach WP3", string.Join(" ", FsaStepClimb.Lines(p, 38, 34000, withAtc: false)));
    }

    [Fact]
    public void A_message_that_comes_late_says_the_waypoint_is_behind()
    {
        var p = Find(C, Z(340), Z(340), Z(340), Z(360), Z(360), Z(360), Z(360), D)[0];
        var l = FsaStepClimb.Lines(p, -50, 34000, withAtc: false);
        Assert.Equal("Step climb due: your plan climbed to flight level 360 at WP3, about 50 nautical miles behind you.", l[0]);
        Assert.Contains("Climb to flight level 360 now.", l);
        Assert.DoesNotContain(l, x => x.Contains("where you are now") || x.Contains("when you reach"));
    }
}
