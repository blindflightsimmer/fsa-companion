using FsaCompanion.NavData;
using FsaCompanion.Services;
using Xunit;

namespace FsaCompanion.Tests;

/// <summary>Where a flight is, from the built-in Natural Earth world map: a major city a listener knows, the state,
/// country, sea or ocean it is over.</summary>
public class WorldPlacesTests
{
    private static WorldPlaces W => WorldPlaces.Default!;

    [Theory]
    [InlineData(38.6, -98.6, "over Kansas, United States, 80 nautical miles north-west of Wichita")]
    [InlineData(51.95, 105.47, "over Russia, 50 nautical miles south-east of Irkutsk")]
    [InlineData(50.0, -35.0, "over the North Atlantic Ocean, 712 nautical miles east of St. John's, Canada")]
    [InlineData(51.5, -0.12, "over London, United Kingdom")]
    [InlineData(-29.5, 28.2, "over Lesotho, 39 nautical miles east of Maseru")]   // inside South Africa: the smaller shape wins
    [InlineData(30.0, -150.0, "over the North Pacific Ocean, 673 nautical miles north-east of Honolulu, United States")]
    [InlineData(50.3, -1.0, "over the English Channel, 79 nautical miles south-west of London, United Kingdom")]
    public void Real_places_read_as_a_pilot_would_say_them(double lat, double lon, string expected) =>
        Assert.Equal(expected, W.Describe(lat, lon));

    [Fact]
    public void A_much_bigger_city_a_little_further_is_named_not_the_small_town()
    {
        Assert.StartsWith("over the North Pacific Ocean", W.Describe(30.0, -150.0));
        Assert.Contains("of Honolulu", W.Describe(30.0, -150.0));          // not Wahiawa, 15 miles nearer
        Assert.Contains("of Paris", W.Describe(46.6, 2.4));                 // not Saint-Etienne
        Assert.Contains("of Bilbao, Spain", W.Describe(45.5, -4.0));       // not Gijon, 5 miles nearer
        Assert.StartsWith("over the Bay of Biscay", W.Describe(45.5, -4.0));
    }

    [Fact]
    public void On_the_ground_at_an_airport_it_names_the_airport_and_its_city()
    {
        var bos = new Airport("KBOS", "Logan Intl", "", "", 42.3643, -71.0052, 20, 0);
        Assert.Equal("at Logan International (KBOS), Boston", W.Describe(42.36, -71.0, bos));
        var ikt = new Airport("UIII", "Irkutsk", "", "", 52.268, 104.389, 1675, 0);
        Assert.Equal("at Irkutsk (UIII), Russia", W.Describe(52.27, 104.39, ikt));   // the city is already in the name
    }

    [Fact]
    public void Countries_take_the_article_where_english_does()
    {
        Assert.Equal("the United States", WorldPlaces.WithThe("United States"));
        Assert.Equal("the Faroe Islands", WorldPlaces.WithThe("Faroe Islands"));
        Assert.Equal("France", WorldPlaces.WithThe("France"));
    }

    [Fact]
    public void The_smallest_shape_and_the_state_decide_the_area()
    {
        var w = WorldPlaces.FromJson("""
            {"cities":[["Bigtown","Landia",2000000,1000,1000]],
             "countries":[["Landia",[[0,0,0,2000,2000,2000,2000,0]]],["Islet",[[900,900,900,1100,1100,1100,1100,900]]]],
             "states":[],
             "seas":[["Great Ocean",[[-5000,-5000,-5000,5000,5000,5000,5000,-5000]]]]}
            """);
        Assert.Equal("Islet", w.AreaAt(10, 10).Country);
        Assert.Equal("Landia", w.AreaAt(5, 5).Country);
        Assert.Equal("Great Ocean", w.AreaAt(30, 30).Sea);
        Assert.Equal("over the Great Ocean, 1,642 nautical miles north-east of Bigtown, Landia", w.Describe(30, 30));
    }
}
