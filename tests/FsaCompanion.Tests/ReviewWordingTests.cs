using FsaCompanion.Services;
using Xunit;

namespace FsaCompanion.Tests;

/// <summary>Wording fixes from the December 2026 review: plurals, spelled-out durations, money, unknown answers.</summary>
public class ReviewWordingTests
{
    [Theory]
    [InlineData("", "")]
    [InlineData("(Nov 1 - Nov 2)", "(Nov 1 - Nov 2)")]
    [InlineData("Fuel", "Fuel")]
    public void A_short_or_empty_bank_use_does_not_throw(string use, string kind) => Assert.Equal(kind, FsaBankParser.Kind(use));

    [Theory]
    [InlineData(1, "1 minute")]
    [InlineData(45, "45 minutes")]
    [InlineData(60, "1 hour")]
    [InlineData(65, "1 hour 5 minutes")]
    [InlineData(125, "2 hours 5 minutes")]
    public void Roster_hours_are_spelled_out_with_plurals(int minutes, string text) => Assert.Equal(text, FsaRoster.Hours(minutes));

    [Theory]
    [InlineData(20, "less than 50 v$")]
    [InlineData(420, "400 v$")]
    [InlineData(64_400, "64,000 v$")]
    [InlineData(1_300_000, "1.3 million v$")]
    public void Fly_next_money_is_never_rounded_to_nothing(double v, string text) => Assert.Equal(text, FsaFlyNext.Money(v));

    [Theory]
    [InlineData("?")]
    [InlineData("LOGIN FAILED")]
    public void An_unknown_status_is_not_read_out_raw(string status) =>
        Assert.Equal("FS Airlines gave an answer FSA Companion did not understand", new FsaResult<int>(status, 0).Explain());
}
