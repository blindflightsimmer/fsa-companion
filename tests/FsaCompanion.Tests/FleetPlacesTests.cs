using FsaCompanion.Forms;
using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FleetPlacesTests
{
    private static FsaAircraft Ac(int id, string icao, string loc) => new(id, icao, $"N{id}", "", loc, 100, 1, 0, 0, null);

    private static readonly string[] Types =
    {
        "All types", "Airbus A320 (A320)", "Airbus A320neo (A20N)", "Boeing 737-700 (B737)", "Boeing 737-800 (B738)",
        "Boeing 737-900ER (B739)", "Boeing 737 MAX 8 (B38M)",
    };

    [Theory]
    [InlineData("b738", "Boeing 737-800 (B738)")]
    [InlineData("B38M", "Boeing 737 MAX 8 (B38M)")]
    [InlineData("a20n", "Airbus A320neo (A20N)")]
    [InlineData("a320", "Airbus A320 (A320)")]
    [InlineData("737-9", "Boeing 737-900ER (B739)")]   // a word of the name still works
    public void An_icao_code_lands_on_its_type(string typed, string expected) =>
        Assert.Equal(expected, Types[ComboTypeAhead.Find(Types, typed)]);

    [Fact]
    public void An_exact_code_beats_a_name_word_that_comes_first()
    {
        // "A320neo" starts with A320 and sorts first here; the code in brackets still wins
        var items = new[] { "All types", "Airbus A320neo (A20N)", "Airbus A320 (A320)" };
        Assert.Equal(2, ComboTypeAhead.Find(items, "a320"));
    }

    [Fact]
    public void Locations_are_only_where_the_aircraft_are_with_counts()
    {
        var list = new[] { Ac(1, "B738", "EGLL"), Ac(2, "B738", "egll"), Ac(3, "B738", "KATL"), Ac(4, "B738", "") };
        Assert.Equal(new[] { "Anywhere", "EGLL, 2 aircraft", "KATL, 1 aircraft" }, FsaFleetPlaces.Choices(list, "EGNX"));
    }

    [Fact]
    public void My_airport_is_offered_only_when_one_is_there()
    {
        var list = new[] { Ac(1, "B738", "EGNX"), Ac(2, "B738", "KATL") };
        Assert.Equal(new[] { "Anywhere", "At my airport (EGNX)", "EGNX, 1 aircraft", "KATL, 1 aircraft" }, FsaFleetPlaces.Choices(list, "egnx"));
    }

    [Theory]
    [InlineData("Anywhere", null)]
    [InlineData(null, null)]
    [InlineData("At my airport (EGNX)", "EGNX")]
    [InlineData("KATL, 3 aircraft", "KATL")]
    [InlineData("KATL", "KATL")]
    public void A_choice_names_its_airport(string? choice, string? airport) => Assert.Equal(airport, FsaFleetPlaces.AirportOf(choice));

    [Fact]
    public void The_pilots_airport_is_kept_when_still_offered_else_anywhere()
    {
        var choices = new[] { "Anywhere", "At my airport (EGNX)", "EGNX, 1 aircraft", "KATL, 2 aircraft" };
        Assert.Equal(3, FsaFleetPlaces.KeepIndex(choices, "KATL, 5 aircraft"));      // same airport, count changed
        Assert.Equal(1, FsaFleetPlaces.KeepIndex(choices, "At my airport (EGNX)"));  // said the same way
        Assert.Equal(2, FsaFleetPlaces.KeepIndex(choices, "EGNX, 4 aircraft"));
        Assert.Equal(0, FsaFleetPlaces.KeepIndex(choices, "EGLL, 1 aircraft"));      // no longer there: Anywhere
        Assert.Equal(0, FsaFleetPlaces.KeepIndex(choices, "Anywhere"));
        Assert.Equal(1, FsaFleetPlaces.KeepIndex(new[] { "Anywhere", "KATL, 1 aircraft" }, "At my airport (KATL)"));   // the other way when only that is offered
    }
}
