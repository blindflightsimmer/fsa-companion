using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaLandingWeightTests
{
    [Fact]
    public void The_Flying_page_gives_FS_Airlines_maximum_not_the_bracket()
    {
        Assert.Equal(87400, FsaLandingWeight.MaxFromPage("Landing weight: 87400 kg (-6403 kg)"));
        Assert.Equal(87400, FsaLandingWeight.MaxFromPage("Landing weight: 192,684 lbs (+300 lbs)")!.Value, 0);
        Assert.Null(FsaLandingWeight.MaxFromPage("Current weight: 73803 kg"));
        Assert.Null(FsaLandingWeight.MaxFromPage("Landing weight: 87 kg"));
        Assert.Null(FsaLandingWeight.MaxFromPage("Landing weight: (read from the screen)"));
    }

    [Fact]
    public void The_notice_says_by_how_much_or_that_FS_Airlines_counted_more()
    {
        Assert.StartsWith("FS Airlines logged a landing over the maximum landing weight, by 600 kg: your aircraft weighed 88,000 kg at touchdown, and FS Airlines' maximum for this aircraft is 87,400 kg.",
            FsaLandingWeight.Notice(87400, 88000));
        string under = FsaLandingWeight.Notice(87400, 86000);
        Assert.Contains("your simulator had the aircraft at 86,000 kg at touchdown, 1,400 kg under FS Airlines' maximum of 87,400 kg.", under);
        Assert.Contains("FS Airlines counted a heavier weight than your simulator did.", under);
        Assert.Contains("weighed 86,000 kg at touchdown", FsaLandingWeight.Notice(null, 86000));
        Assert.Contains("maximum for this aircraft is 87,400 kg", FsaLandingWeight.Notice(87400, null));
        Assert.EndsWith("couple of hundred pounds.", FsaLandingWeight.Notice(null, null));
    }

    [Fact]
    public void The_in_flight_line_gives_the_maximum_the_weight_now_and_the_plan()
    {
        Assert.Equal("Landing weight: FS Airlines' maximum 66,000 kg; weight now 68,400 kg, 2,400 kg over the maximum: burn that before landing; SimBrief plan lands at 64,200 kg",
            FsaLandingWeight.InFlightLine(68400, 66000, 67400, 64200));
        Assert.Equal("Landing weight: FS Airlines' maximum 66,000 kg; weight now 63,000 kg, 3,000 kg under the maximum",
            FsaLandingWeight.InFlightLine(63000, 66000, null, null));
        Assert.StartsWith("Landing weight: maximum 67,400 kg (the SimBrief airframe's;", FsaLandingWeight.InFlightLine(63000, null, 67400, 64200));
        Assert.Equal("Landing weight: weight now 63,000 kg, maximum not known", FsaLandingWeight.InFlightLine(63000, null, 0, null));
        Assert.Null(FsaLandingWeight.InFlightLine(null, null, null, null));
    }

    private static SimBriefPlan Plan(string icao, double ldw, double maxLdw) =>
        new("BVI", "1", "EKCH", "LOWW", "", icao, "", "", 0, 0, 0, 0, 0, 0, 0, null) { EstLandingKg = ldw, MaxLandingKg = maxLdw };

    [Fact]
    public void The_Ready_list_checks_the_plan_against_FS_Airlines_maximum_first()
    {
        var plan = Plan("B752", 88000, 89800);
        Assert.Equal("Your SimBrief plan lands at 88,000 kg, 600 kg over FS Airlines' maximum landing weight of 87,400 kg for the B752 (the SimBrief airframe allows 89,800 kg, but FS Airlines judges by its own). Burn or carry less fuel, or the landing is logged as overweight.",
            FsaLandingWeight.OverLine(plan, "b752", 87400));
        Assert.Null(FsaLandingWeight.OverLine(plan, "B752", 89000));          // within FS Airlines' own: the airframe's is not used
        Assert.Null(FsaLandingWeight.OverLine(plan, "B752", null));           // within the airframe's
        Assert.Contains("over the SimBrief airframe's maximum landing weight of 87,000 kg", FsaLandingWeight.OverLine(Plan("B752", 88000, 87000), "B752", null));
        Assert.Null(FsaLandingWeight.OverLine(plan, "A320", 50000));          // a plan for another type says nothing
    }

    [Fact]
    public void The_website_figure_wins_and_a_screen_read_must_agree_with_SimBrief()
    {
        // Andreas, 2026-12-18: the A380's Flying page read as 12,292 kg; the type page says 391,000
        Assert.Equal(391000, FsaLandingWeight.Choose(391000, 12292, 395000));
        Assert.Null(FsaLandingWeight.Choose(null, 12292, 395000));           // a wild screen read is dropped
        Assert.Null(FsaLandingWeight.Choose(null, 87400, 67400));            // A320neo: 6 read as 8
        Assert.Equal(390000, FsaLandingWeight.Choose(null, 390000, 395000)); // agrees within 10 %: used
        Assert.Null(FsaLandingWeight.Choose(null, 390000, null));            // nothing to check it against: not used
        Assert.Null(FsaLandingWeight.Choose(null, null, 395000));            // the SimBrief figure is the caller's fallback, said as such
    }
}
