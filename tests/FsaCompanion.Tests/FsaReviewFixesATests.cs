using FsaCompanion.Services;
using Xunit;

namespace FsaCompanion.Tests;

/// <summary>Spoken-text fixes from the 2026-12-06 review: said once, no repeats.</summary>
public class FsaReviewFixesATests
{
    private static readonly DateTime T0 = new(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_further_reason_says_only_the_reason()
    {
        var r = new FsaPolicyExit();
        Assert.True(r.Arm(FsaPolicy.HardLandingReason(-850, 800), T0));
        Assert.False(r.LastArmAddedReason);
        Assert.True(r.Arm(FsaPolicy.PenaltyReason("crash"), T0.AddSeconds(2), immediate: true));
        Assert.True(r.LastArmAddedReason);
        Assert.Equal("Also, FS Airlines gave a crash penalty. FSA Companion is exiting the FS Airlines client now.",
            FsaPolicyExit.AddedText(FsaPolicy.PenaltyReason("crash"), immediate: true));
        Assert.False(r.Arm(FsaPolicy.PenaltyReason("crash"), T0.AddSeconds(3)));   // known: nothing to say
        Assert.False(r.LastArmAddedReason);
    }

    [Fact]
    public void The_touchdown_rule_does_not_repeat_the_rate()
    {
        string text = FsaPolicyExit.HardLandingRuleText(800);
        Assert.StartsWith("That is harder than the airline's limit of 800 feet per minute, so under the airline's policy", text);
        Assert.DoesNotContain("850", text);
        Assert.EndsWith("FSA Companion is exiting the FS Airlines client now. Your booking is kept.", text);   // at once, no wait to slow
        Assert.Equal("Also, that is harder than the airline's limit of 800 feet per minute. FSA Companion is exiting the FS Airlines client now.",
            FsaPolicyExit.HardLandingRuleText(800, added: true));
    }

    [Theory]
    [InlineData("Off blocks 16:52, planned 16:40: 12 minutes late.", "Off blocks 16:52 UTC, planned 16:40: 12 minutes late.")]
    [InlineData("Landed 09:05.", "Landed 09:05 UTC.")]
    [InlineData("Airborne 10:00 UTC.", "Airborne 10:00 UTC.")]
    public void Report_times_say_UTC_inline(string line, string expected) =>
        Assert.Equal(expected, FsAirlinesService.UtcAfterFirstTime(line));

    [Fact]
    public void A_report_for_a_flight_that_ended_away_from_its_destination_is_not_in()
    {
        var f = new FsaAirlineFlight(1, 7, "Robin Kipp", "BVI3480", "KBOS", "VHHH", T0, "A359", 15, 7000, 300, 0, 0, 0, 0, 90, -300);
        Assert.StartsWith("Robin Kipp's flight to Hong Kong is in: rating 90",
            FsaCompetition.OtherPilotReport(new[] { f }, f, "Hong Kong", T0));
        Assert.StartsWith("Robin Kipp's report for the flight to Hong Kong: rating 90",
            FsaCompetition.OtherPilotReport(new[] { f }, f, "Hong Kong", T0, landed: false));
    }
}
