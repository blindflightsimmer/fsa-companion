using FsaCompanion.Services;
using static FsaCompanion.Services.SimBriefAirframes;

namespace FsaCompanion.Tests;

/// <summary>When SimBrief's aircraft list is downloaded again, and who waits for it (2026-12-23: the A350 V2 was missing from a two-week-old copy).</summary>
public class SimBriefAirframeListAgeTests
{
    [Theory]
    [InlineData(1, false)]
    [InlineData(25, true)]
    [InlineData(16 * 24, true)]
    public void A_copy_is_never_waited_on_and_is_replaced_after_a_day(int hours, bool refresh) =>
        Assert.Equal(refresh ? ListRead.UseCopyAndRefresh : ListRead.UseCopy, HowToRead(true, TimeSpan.FromHours(hours), fresh: false));

    [Fact]
    public void Asking_for_the_list_gets_a_new_one_unless_it_was_only_just_read()
    {
        Assert.Equal(ListRead.WaitThenCopy, HowToRead(true, TimeSpan.FromHours(1), fresh: true));
        Assert.Equal(ListRead.UseCopy, HowToRead(true, TimeSpan.FromMinutes(1), fresh: true));
    }

    [Fact]
    public void With_no_copy_the_list_is_waited_for() => Assert.Equal(ListRead.WaitForList, HowToRead(false, TimeSpan.MaxValue, fresh: false));
}
