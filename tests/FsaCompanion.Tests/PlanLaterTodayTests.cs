using FsaCompanion.Services;
using Xunit;

namespace FsaCompanion.Tests;

/// <summary>
/// Andreas, 2026-12-19: a SimBrief plan for 23:00 UTC made in the morning was called the wrong date (more than 12
/// hours away), Plan in SimBrief moved it to 30 minutes from now, and the briefing room's Leaving box offered only
/// 12 or 24 hours. A plan later today is now used as it is, and the briefing room offers its exact time.
/// </summary>
public class PlanLaterTodayTests
{
    private static readonly DateTime Morning = new(2026, 12, 19, 10, 2, 0, DateTimeKind.Utc);
    private static readonly DateTime Evening = new(2026, 12, 19, 23, 0, 0, DateTimeKind.Utc);

    private static SimBriefPlan EveningPlan() =>
        new SimBriefPlan("BVI", "2DW", "EIDW", "EGKK", "LIFFY UL975 WAL", "A20N", "A320neo", "G-INEO", 2300, 10, 0, 180, 0, 0, 0, null)
        {
            Times = new FsaPlanTimes(Evening, Evening.AddMinutes(20), Evening.AddMinutes(80), Evening.AddMinutes(90)),
        };

    [Fact]
    public void A_plan_up_to_a_day_ahead_fits_but_one_more_than_12_hours_late_does_not()
    {
        Assert.True(FsaOnTime.PlanDateFits(Evening, Morning));                 // 13 hours ahead
        Assert.True(FsaOnTime.PlanDateFits(Morning.AddHours(23.5), Morning));
        Assert.False(FsaOnTime.PlanDateFits(Morning.AddHours(25), Morning));
        Assert.False(FsaOnTime.PlanDateFits(Morning.AddHours(-13), Morning)); // a morning plan seen in the evening
        Assert.True(FsaOnTime.PlanDateFits(Morning.AddHours(-11), Morning));
    }

    [Fact]
    public void The_on_time_record_takes_a_plan_for_this_evening()
    {
        var t = FsaOnTime.For("BVI2DW", "EIDW", "EGKK");
        Assert.True(t.AttachPlan(EveningPlan().Times, "EIDW", "EGKK", Morning));
        Assert.Null(t.WrongDatePlanOut);
    }

    [Fact]
    public void Plan_in_SimBrief_keeps_this_evenings_time_with_its_date()
    {
        const string link = "http://www.simbrief.com/system/dispatch.php?orig=EIDW&dest=EGKK&deph=9&depm=30&pax=150";
        string url = FsaPlanMatch.WithPlanRouteAndTime(link, EveningPlan(), "EIDW", "EGKK", out bool used, Morning);
        Assert.True(used);
        Assert.Contains("date=19DEC26", url);
        Assert.Contains("deph=23", url);
        Assert.Contains("depm=0", url);
        // the setup-time check keeps a dated departure 13 hours away, where it used to move it to 10:35
        Assert.Equal(url, FsaPlanMatch.WithSetupTime(url, Morning));
    }

    [Fact]
    public void A_dated_departure_already_past_still_becomes_half_an_hour_from_now()
    {
        const string link = "http://www.simbrief.com/system/dispatch.php?orig=EIDW&dest=EGKK&date=19DEC26&deph=9&depm=30";
        string url = FsaPlanMatch.WithSetupTime(link, Morning);
        Assert.Contains("deph=10&depm=35", url);
        Assert.DoesNotContain("depm=30", url);
    }

    [Fact]
    public void Leaving_offers_every_hour_to_a_day_and_the_plans_own_time_chosen_first()
    {
        var plain = BriefingLeaving.Choices(Morning);
        Assert.Contains(plain, c => c.Words == "In 13 hours, at 23:05 UTC");
        Assert.Contains(plain, c => c.Words == "In 24 hours, at 10:05 UTC tomorrow");
        Assert.Equal(new DateTime(2026, 12, 19, 10, 35, 0, DateTimeKind.Utc), plain[BriefingLeaving.DefaultIndex(plain, Morning)].At);

        var withPlan = BriefingLeaving.Choices(Morning, Evening);
        int i = BriefingLeaving.DefaultIndex(withPlan, Morning);
        Assert.Equal(Evening, withPlan[i].At);
        Assert.Equal("In 12 hours 58 minutes, at 23:00 UTC, your SimBrief plan's departure", withPlan[i].Words);
        Assert.True(withPlan.Zip(withPlan.Skip(1)).All(p => p.First.At < p.Second.At));   // in time order
    }

    [Fact]
    public void A_plan_already_past_or_more_than_a_day_ahead_is_not_offered()
    {
        Assert.DoesNotContain(BriefingLeaving.Choices(Morning, Morning.AddHours(-1)), c => c.IsPlan);
        Assert.DoesNotContain(BriefingLeaving.Choices(Morning, Morning.AddHours(30)), c => c.IsPlan);
    }
}
