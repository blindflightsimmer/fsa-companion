using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaEtaTests
{
    // a straight route due east along the equator: 0°E at 0 min, 5°E (300 nm) at 50 min, 10°E (600 nm) at 80 min
    private static readonly List<FsaNavFix> Log = new()
    {
        new("A", 0, 0, 0, "CLB", 0, 0, 0),
        new("B", 0, 5, 37000, "CRZ", 50, 0, 0),
        new("C", 0, 10, 0, "DSC", 80, 0, 0),
    };

    [Fact]
    public void The_navlog_gives_the_planned_time_abeam_the_aircraft()
    {
        Assert.Equal(25, FsaEta.PlannedElapsedOnNavlog(Log, 0.3, 2.5)!.Value, 0);    // halfway along the first leg, 18 nm north of it
        Assert.Equal(65, FsaEta.PlannedElapsedOnNavlog(Log, 0, 7.5)!.Value, 0);
        Assert.Null(FsaEta.PlannedElapsedOnNavlog(Log, 3, 5));                         // 180 nm off the route: not on this plan
    }

    [Fact]
    public void Minutes_to_go_come_from_the_plan_not_the_ground_speed()
    {
        // abeam 25 planned minutes, 20 minutes airborne (too soon for a pace correction): 80 - 25 = 55 to go
        Assert.Equal(55, FsaEta.MinutesToGo(Log, 0, 2.5, 450, 600, 600, 80, 20)!.Value, 0);
    }

    [Fact]
    public void Flying_slower_than_planned_stretches_the_rest_of_the_trip()
    {
        // abeam 50 planned minutes after 60 actual (stronger headwinds than forecast): 30 to go x 1.2
        Assert.Equal(36, FsaEta.MinutesToGo(Log, 0, 5, 300, 600, 600, 80, 60)!.Value, 0);
        Assert.Equal(1.25, FsaEta.Pace(200, 50));   // held to 1.25
        Assert.Equal(1, FsaEta.Pace(25, 30));       // too soon to judge
    }

    [Fact]
    public void Without_a_navlog_the_share_of_the_route_left_is_used()
    {
        // 600 nm straight, 690 nm planned route, 100 minutes; 150 nm left in a straight line is a quarter: 25 minutes
        Assert.Equal(25, FsaEta.MinutesToGo(null, 0, 0, 150, 600, 690, 100, 10)!.Value, 0);
        Assert.Null(FsaEta.MinutesToGo(null, 0, 0, 150, 600, 690, 0, 10));
    }

    [Fact]
    public void The_expected_landing_uses_the_plan_minutes_when_given()
    {
        var t = new FsaOnTime { Dep = "EGLL", Arr = "LEMD" };
        var off = new DateTime(2026, 12, 7, 20, 0, 0, DateTimeKind.Utc);
        Assert.True(t.AttachPlan(new FsaPlanTimes(off.AddMinutes(-15), off, off.AddMinutes(120), off.AddMinutes(130)), "EGLL", "LEMD", off.AddMinutes(-20)));
        t.Airborne(off);
        var now = off.AddMinutes(10);
        // climbing at 250 knots with 700 nm to go reads 168 minutes, 58 late; the plan says 108 to go: on time
        Assert.Equal(58, t.LateMinutes(now, 700, 250));
        t.MinutesToGo = 108;
        Assert.Equal(-2, t.LateMinutes(now, 700, 250));
    }
}
