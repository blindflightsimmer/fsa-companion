using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaRouteDetailsTests
{
    private static FsaRoute R(int id, string arr, string arrCountry = "", string days = "") =>
        new(id, "BVI" + id, "KBOS", "", arr, arrCountry, 930, 1020, 16, days, 200, 0, 0, "");

    [Fact]
    public void Bookable_routes_get_their_country_and_days_from_the_full_list()
    {
        var bookable = new[] { R(1, "PANC"), R(2, "KATL"), R(3, "CYHZ") };
        var all = new[] { R(1, "PANC", "United States", "1234567"), R(2, "KATL", "United States", "135"), R(9, "EGLL", "United Kingdom", "1") };
        var filled = FsaRouteDetails.FillFrom(bookable, all);
        Assert.Equal(("United States", "1234567"), (filled[0].ArrCountry, filled[0].Days));
        Assert.Equal("135", filled[1].Days);
        Assert.Equal(("", ""), (filled[2].ArrCountry, filled[2].Days));   // not in the full list: kept as it is
        Assert.Equal(3, filled.Count);
    }

    [Fact]
    public void Without_the_full_list_the_bookable_routes_are_unchanged() =>
        Assert.Equal("KATL", FsaRouteDetails.FillFrom(new[] { R(2, "KATL") }, null).Single().Arr);
}
