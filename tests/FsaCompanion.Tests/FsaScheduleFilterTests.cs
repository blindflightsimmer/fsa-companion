using FsaCompanion.NavData;
using FsaCompanion.Services;
using Xunit;

namespace FsaCompanion.Tests;

public class FsaScheduleFilterTests
{
    private static FsaRoute R(int id, string dep, string arr) => new(id, "BVI" + id, dep, "", arr, "", 930, 1100, 16, "1234567", 100, 0, 0, "-1");

    [Fact]
    public void Any_airport_shows_the_whole_schedule_even_with_only_bookable_ticked()
    {
        var routes = new[] { R(1, "KLAX", "KJFK"), R(2, "EGLL", "EDDF"), R(3, "EIDW", "EFRO") };
        var bookable = new[] { routes[0] };
        Assert.Equal(3, FsaScheduleFilter.Source(true, bookable, routes, null, "KLAX").Count());       // Any airport
        Assert.Equal(3, FsaScheduleFilter.Source(true, bookable, routes, "EGLL", "KLAX").Count());     // another airport
        Assert.Single(FsaScheduleFilter.Source(true, bookable, routes, "klax", "KLAX"));               // my own: what can be booked
        Assert.Equal(3, FsaScheduleFilter.Source(false, bookable, routes, "KLAX", "KLAX").Count());
        Assert.Single(FsaScheduleFilter.Source(true, bookable, null, null, "KLAX"));                   // no schedule read: what there is
    }

    [Fact]
    public void Kuwaits_old_code_is_known()
        => Assert.Equal("OKKK", NavDatabase.FormerCodes["okbk"]);
}
