using FsaCompanion.Infrastructure;
using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class BriefingRouteTests
{
    private static readonly FsaBriefing Briefing = new(new[]
    {
        new FsaBriefingSection("Flight", new[] { "Origin: EIDW" }),
        new FsaBriefingSection("Route", new[] { "Distance NM: 262", "Route: LIFFY UL975 WAL", "Estimated fuel: 2,317 kg" }),
    }, null);

    private static SimBriefPlan Plan(string dep, string arr, string route) =>
        new("BVI", "2DW", dep, arr, route, "A20N", "A320neo", "G-ADSV", 1200, 1300, 60, 150, 1000, 262, 35000, null);

    [Fact]
    public void The_websites_route_is_named_and_the_simbrief_route_follows_it()
    {
        var lines = FsaPlanMatch.BriefingLines(Briefing, Plan("EIDW", "EGKK", "BAKUR UN546 STU"), "eidw", "EGKK");
        Assert.Equal(new[] { "Flight:", "Origin: EIDW", "Route:", "Distance NM: 262", "FS Airlines route: LIFFY UL975 WAL",
            "SimBrief route: BAKUR UN546 STU", "Estimated fuel: 2,317 kg" }, lines);
    }

    [Fact]
    public void A_plan_for_other_airports_says_so_and_a_direct_plan_reads_direct()
    {
        Assert.Contains("SimBrief route: your latest SimBrief plan is for EGLL to EDDF, not this flight",
            FsaPlanMatch.BriefingLines(Briefing, Plan("EGLL", "EDDF", "X"), "EIDW", "EGKK"));
        Assert.Contains("SimBrief route: direct", FsaPlanMatch.BriefingLines(Briefing, Plan("EIDW", "EGKK", "DCT"), "EIDW", "EGKK"));
    }

    [Fact]
    public void No_plan_adds_nothing()
    {
        var lines = FsaPlanMatch.BriefingLines(Briefing, null, "EIDW", "EGKK");
        Assert.DoesNotContain(lines, l => l.StartsWith("SimBrief", StringComparison.Ordinal));
        Assert.Contains("FS Airlines route: LIFFY UL975 WAL", lines);
    }
}

public class HotkeyChoiceTests
{
    [Fact]
    public void Defaults_are_ctrl_alt_shift_a_and_s()
    {
        var s = new UserSettings();
        Assert.Equal("Ctrl+Alt+Shift+A", HotkeyChoice.ShowName(s));
        Assert.Equal("Ctrl+Alt+Shift+S", HotkeyChoice.StatusName(s));
        Assert.Equal(0x7u, HotkeyChoice.ModifierFlags(s.HotkeyModifiers));
    }

    [Fact]
    public void A_bad_saved_value_falls_back_to_the_default()
    {
        var s = new UserSettings { HotkeyModifiers = "Hyper", ShowWindowHotkey = "Enter", StatusHotkey = "f5" };
        Assert.Equal("Ctrl+Alt+Shift+A", HotkeyChoice.ShowName(s));
        Assert.Equal("Ctrl+Alt+Shift+F5", HotkeyChoice.StatusName(s));
    }

    [Theory]
    [InlineData("F", Keys.F)]
    [InlineData("7", Keys.D7)]
    [InlineData("F12", Keys.F12)]
    [InlineData("F1", Keys.F1)]
    public void Keys_map_to_virtual_keys(string name, Keys expected) => Assert.Equal(expected, HotkeyChoice.VirtualKey(name));

    [Fact]
    public void Ctrl_shift_is_control_and_shift() => Assert.Equal(0x6u, HotkeyChoice.ModifierFlags("Ctrl+Shift"));
}
