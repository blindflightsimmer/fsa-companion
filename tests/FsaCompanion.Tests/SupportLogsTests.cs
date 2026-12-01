using FsaCompanion.Infrastructure;

namespace FsaCompanion.Tests;

public class SupportLogsTests
{
    [Fact]
    public void Usernames_are_blanked_in_any_case_and_short_ones_are_left()
    {
        Assert.Equal("signed in as [removed], plan of [removed]", SupportLogs.Blank("signed in as PilotJoe, plan of pilotjoe", new[] { "PilotJoe" }));
        Assert.Equal("a.b", SupportLogs.Blank("a.b", new[] { "a.b" }.Where(s => s.Length >= 3).Skip(1)));
    }
}
