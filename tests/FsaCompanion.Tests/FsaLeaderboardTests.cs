using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaLeaderboardTests
{
    private static readonly DateTime Monday = new(2026, 11, 23, 0, 0, 0, DateTimeKind.Utc);

    private static FsaAirlineFlight F(int pilot, string name, double hours, double pay, int vs = -200, int day = 1, string dep = "KBOS", string arr = "CYHZ", double rating = 100) =>
        new(pilot, pilot, name, "BVI1", dep, arr, Monday.AddDays(day).AddHours(12), "A320", hours, hours * 400, 150, 1000, 0, pay / 20, pay, rating, vs);

    [Fact]
    public void This_week_starts_on_monday_and_last_week_is_the_seven_days_before()
    {
        var saturday = new DateTime(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc);
        Assert.Equal(Monday, FsaLeaderboard.Period(0, saturday).from);
        Assert.Equal((Monday.AddDays(-7), Monday), FsaLeaderboard.Period(1, saturday));
        Assert.Equal(new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), FsaLeaderboard.Period(2, saturday).from);
        Assert.Equal(Monday, FsaLeaderboard.Period(0, Monday).from);   // a Monday is its own week
    }

    [Fact]
    public void Awards_name_the_pilot_and_what_they_did()
    {
        var flights = new[] { F(1, "Gus", 10, 5000, vs: -90), F(1, "Gus", 2, 1000), F(2, "Robin", 3, 9000, vs: -300) };
        var v = FsaLeaderboard.Build(flights, Monday, DateTime.MaxValue, 99, "this week");
        Assert.Contains("Longest in the cockpit: Gus, 12 hours in the air", v.Awards);
        Assert.Contains("Biggest earner: Robin, 9,000 v$ earned for the airline from 1 flight", v.Awards);
        Assert.Contains("Smoothest landing: Gus, 90 feet per minute at CYHZ", v.Awards);
        Assert.Equal("1. Gus: 12 hours, 2 flights, 4,800 nautical miles, earned the airline 6,000 v$, average rating 100", v.Standings[0]);
    }

    [Fact]
    public void Latest_flights_say_what_each_flight_earned_the_airline()
    {
        var v = FsaLeaderboard.Build(new[] { F(2, "Robin", 15.4, 10360850, vs: -150), F(1, "Gus", 1, 0) }, Monday, DateTime.MaxValue, 0, "this week");
        Assert.Contains(v.Recent, l => l.Contains("Robin, KBOS to CYHZ") && l.Contains(", rating 100, earned the airline 10,360,850 v$, landed at 150 feet per minute"));
        Assert.DoesNotContain(v.Recent, l => l.Contains("Gus") && l.Contains("earned"));   // nothing earned: nothing said
    }

    [Fact]
    public void Flights_outside_the_period_do_not_count()
    {
        var flights = new[] { F(1, "Gus", 10, 5000, day: -2), F(2, "Robin", 1, 100) };
        var v = FsaLeaderboard.Build(flights, Monday, DateTime.MaxValue, 0, "this week");
        Assert.Equal(1, v.Flights);
        Assert.Single(v.Standings);
    }

    [Fact]
    public void Your_place_says_how_far_to_the_next_pilot_and_the_leader()
    {
        var flights = new[] { F(1, "Gus", 10, 0), F(2, "Robin", 5, 0), F(3, "Me", 2, 0) };
        var you = FsaLeaderboard.Build(flights, Monday, DateTime.MaxValue, 3, "this week").You;
        Assert.StartsWith("You are number 3 of 3", you[0]);
        Assert.Equal("3 hours 3 minutes more in the air passes Robin, and 8 hours 3 minutes catches the leader, Gus.", you[1]);
    }

    [Fact]
    public void The_leader_is_told_to_keep_flying()
    {
        var you = FsaLeaderboard.Build(new[] { F(1, "Gus", 10, 0), F(2, "Me", 11, 0) }, Monday, DateTime.MaxValue, 2, "this week").You;
        Assert.Equal("You lead the airline this week, 1 hour ahead of Gus. Keep flying.", you[1]);
    }

    [Fact]
    public void A_pilot_who_has_not_flown_is_shown_the_way_onto_the_board()
    {
        var you = FsaLeaderboard.Build(new[] { F(1, "Gus", 10, 0), F(2, "Robin", 1, 0) }, Monday, DateTime.MaxValue, 3, "this week").You;
        Assert.Equal("You have not flown this week yet. One flight of 1 hour 6 minutes puts you ahead of Robin.", Assert.Single(you));
    }

    [Fact]
    public void An_empty_week_invites_the_first_flight()
    {
        var v = FsaLeaderboard.Build(new[] { F(1, "Gus", 10, 0, day: -3) }, Monday, DateTime.MaxValue, 1, "this week");
        Assert.Equal(0, v.Flights);
        Assert.Contains("first one to land", v.Totals[0]);
        Assert.Single(v.Recent);   // the latest flights still show
    }

    [Theory]
    [InlineData(0.5, "30 minutes")]
    [InlineData(1, "1 hour")]
    [InlineData(1.1, "1 hour 6 minutes")]
    [InlineData(48.8, "48 hours 48 minutes")]
    public void Hours_are_spoken_in_words(double hours, string text) => Assert.Equal(text, FsaLeaderboard.Hours(hours));
    private static readonly DateTime Saturday = new(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Welcome_names_the_location_and_congratulates_this_weeks_leader()
    {
        var flights = new[] { F(1, "Gus", 3, 100), F(2, "Robin", 5, 100), F(3, "Old", 50, 100, day: -3) };
        Assert.Equal("Pilot location is Gatwick, EGKK. Congratulations Robin, leading the standings this week!",
            FsaLeaderboard.Welcome("EGKK", "Gatwick", flights, 1, Saturday));
    }

    [Fact]
    public void Welcome_says_you_when_you_lead()
    {
        var flights = new[] { F(1, "Gus", 3, 100), F(2, "Robin", 5, 100) };
        Assert.Equal("Pilot location is KBOS. Congratulations, you are leading the standings this week!",
            FsaLeaderboard.Welcome("KBOS", null, flights, 2, Saturday));
    }

    [Fact]
    public void Welcome_copes_with_a_quiet_week_and_missing_halves()
    {
        Assert.Equal("Nobody has flown this week yet, so the lead is yours for the taking.",
            FsaLeaderboard.Welcome(null, null, new[] { F(1, "Gus", 3, 100, day: -2) }, 1, Saturday));
        Assert.Equal("Pilot location is KBOS.", FsaLeaderboard.Welcome("KBOS", "", null, 1, Saturday));
        Assert.Equal("", FsaLeaderboard.Welcome("", null, null, 1, Saturday));
    }
}
