using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaPilotBoxTests
{
    // 2026-12-02, a tester moved EGLL to EGCC: the client's box kept its sign-in values, the website had the new ones
    private static readonly string[] ClientBox = { "Name: Andreas", "Rank: Captain", "Location: EGLL", "Budget: 9,885 v$" };

    [Fact]
    public void A_transfer_since_the_client_signed_in_shows_where_the_pilot_is_now()
    {
        var lines = FsaPilotBox.Correct(ClientBox, "EGCC", 6102);
        Assert.Equal("Location: EGCC (the client still shows EGLL, from when it signed in)", lines[2]);
        Assert.Equal("Budget: 6,102 v$ (the client still shows 9,885 v$, from when it signed in)", lines[3]);
        Assert.Equal("Name: Andreas", lines[0]);
    }

    [Fact]
    public void Matching_values_keep_the_clients_lines() =>
        Assert.Equal(ClientBox, FsaPilotBox.Correct(ClientBox, "egll", 9885));

    [Fact]
    public void Nothing_known_yet_keeps_the_clients_lines() =>
        Assert.Equal(ClientBox, FsaPilotBox.Correct(ClientBox, null, null));

    [Fact]
    public void The_OCR_reading_v_dollar_as_capital_VS_is_money() =>
        Assert.Equal("Budget: 9,885 v$", FsaPageBuilder.Numbers("Budget: 9,885 VS"));
}

public class FsaPilotLocationAdoptTests
{
    private static readonly TimeSpan LongAgo = TimeSpan.FromHours(3);

    [Fact]
    public void A_transfer_made_on_the_website_moves_the_app_too() =>
        Assert.Equal("EGCC", FsaPilotBox.AdoptLocation("EGLL", "egcc", LongAgo));

    [Fact]
    public void The_same_airport_changes_nothing() =>
        Assert.Null(FsaPilotBox.AdoptLocation("EGCC", "EGCC", LongAgo));

    [Fact]
    public void Just_after_a_filed_flight_the_website_is_not_followed() =>
        Assert.Null(FsaPilotBox.AdoptLocation("EGCC", "EGLL", TimeSpan.FromSeconds(30)));

    [Fact]
    public void No_airport_from_the_website_changes_nothing() =>
        Assert.Null(FsaPilotBox.AdoptLocation("EGLL", "", LongAgo));
}

public class FsaPilotBudgetChoiceTests
{
    private static readonly DateTime T0 = new(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void The_newer_of_the_two_answers_wins()
    {
        Assert.Equal(6102, FsaPilotBox.ChooseBudget((6102, T0.AddMinutes(5)), (9885, T0), DateTime.MinValue));
        Assert.Equal(9885, FsaPilotBox.ChooseBudget((6102, T0), (9885, T0.AddMinutes(5)), DateTime.MinValue));
    }

    [Fact]
    public void Nothing_known_since_the_budget_changed_leaves_it_unknown() =>
        Assert.Null(FsaPilotBox.ChooseBudget((6102, T0), (9885, T0.AddMinutes(1)), T0.AddMinutes(2)));

    [Fact]
    public void A_sign_in_after_the_change_is_used() =>
        Assert.Equal(6102, FsaPilotBox.ChooseBudget(null, (6102, T0.AddMinutes(3)), T0.AddMinutes(2)));

}
