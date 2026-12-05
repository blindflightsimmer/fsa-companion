using FsaCompanion.Forms;

namespace FsaCompanion.Tests;

public class ComboTypeAheadTests
{
    private static readonly string[] Airports = { "Anywhere", "At my airport (EGNX)", "EGLL", "EKCH", "LEBL", "LPFR", "LPPT" };

    [Theory]
    [InlineData("lp", "LPFR")]        // the first that starts with the letters
    [InlineData("lpp", "LPPT")]
    [InlineData("LPPT", "LPPT")]      // the whole code lands on it
    [InlineData("eg", "EGLL")]
    [InlineData("egnx", "At my airport (EGNX)")]   // no choice starts with it: a word inside one does
    [InlineData("a", "Anywhere")]
    public void Typed_letters_find_the_choice(string typed, string expected) =>
        Assert.Equal(expected, Airports[ComboTypeAhead.Find(Airports, typed)]);

    [Theory]
    [InlineData("zz")]
    [InlineData("")]
    [InlineData("gll")]   // the middle of a word is not a match
    public void No_match_is_minus_one(string typed) => Assert.Equal(-1, ComboTypeAhead.Find(Airports, typed));

    [Fact]
    public void A_word_inside_a_type_name_matches() =>
        Assert.Equal(1, ComboTypeAhead.Find(new[] { "All types", "Boeing 777-300ER", "Airbus A320" }, "777"));
}
