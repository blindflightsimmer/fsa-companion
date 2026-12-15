using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaCompetitionTests
{
    // Wednesday 25 November 2026: this week began Monday 23 November, last week Monday 16 November
    private static readonly DateTime Now = new(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime ThisMon = new(2026, 11, 23, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime LastMon = new(2026, 11, 16, 0, 0, 0, DateTimeKind.Utc);
    private const int Me = 1, Gus = 2, Robin = 3, Tom = 4;
    private static readonly Dictionary<int, string> Who = new() { [Me] = "Declan", [Gus] = "Gus", [Robin] = "Robin", [Tom] = "Tom" };

    private static int _id = 1000;
    private static FsaAirlineFlight F(int pilot, DateTime when, double hours, int vs = 0, int pax = 0, double dist = 0, double rating = 100,
        string dep = "EGLL", string arr = "KJFK", string type = "B738", double earned = 0, int? id = null) =>
        new(id ?? ++_id, pilot, Who[pilot], "BVI1", dep, arr, when, type, hours, dist, pax, 0, 0, 0, earned, rating, vs);

    private static string Name(string icao) => icao == "LPMA" ? "Madeira (LPMA)" : icao;

    // ---------------- helpers

    [Theory]
    [InlineData(1, "1st")] [InlineData(2, "2nd")] [InlineData(3, "3rd")] [InlineData(4, "4th")]
    [InlineData(11, "11th")] [InlineData(12, "12th")] [InlineData(13, "13th")] [InlineData(21, "21st")] [InlineData(22, "22nd")] [InlineData(103, "103rd")]
    public void Ordinals(int n, string expected) => Assert.Equal(expected, FsaCompetition.Ordinal(n));

    [Fact]
    public void Names_join_naturally()
    {
        Assert.Equal("Gus", FsaCompetition.Names(new[] { "Gus" }));
        Assert.Equal("Gus and Robin", FsaCompetition.Names(new[] { "Gus", "Robin" }));
        Assert.Equal("Gus, Robin and Tom", FsaCompetition.Names(new[] { "Gus", "Robin", "Tom" }));
        Assert.Equal("A, B, C and 2 others", FsaCompetition.Names(new[] { "A", "B", "C", "D", "E" }));
    }

    [Fact]
    public void Weeks_are_keyed_by_their_monday_in_utc()
    {
        Assert.Equal("2026-11-23", FsaCompetition.WeekKey(Now));
        Assert.Equal("2026-11-23", FsaCompetition.WeekKey(ThisMon));
        Assert.Equal("2026-11-16", FsaCompetition.WeekKey(ThisMon.AddMinutes(-1)));   // Sunday 23:59 is last week
    }

    // ---------------- climbing the standings

    [Fact]
    public void A_flight_that_passes_someone_says_who_and_how_far_to_the_next()
    {
        var mine = F(Me, Now, 3);
        var all = new[] { F(Robin, ThisMon.AddDays(1), 6), F(Gus, ThisMon.AddDays(1), 4), F(Me, ThisMon, 2), mine };
        Assert.Equal("You moved up to 2nd this week, passing Gus. 1 hour behind Robin.", FsaCompetition.Climb(all, mine, Now));
    }

    [Fact]
    public void Taking_the_lead_and_holding_it()
    {
        var mine = F(Me, Now, 5);
        var all = new[] { F(Gus, ThisMon.AddDays(1), 4), F(Me, ThisMon, 1), mine };
        Assert.Equal("You moved up to 1st this week, passing Gus. You lead the airline, 2 hours ahead of Gus.", FsaCompetition.Climb(all, mine, Now));
        var more = F(Me, Now, 1);
        Assert.Equal("You still lead the airline this week, 3 hours ahead of Gus.", FsaCompetition.Climb(all.Append(more).ToList(), more, Now));
    }

    [Fact]
    public void A_first_flight_of_the_week_and_staying_put()
    {
        var mine = F(Me, Now, 1);
        var all = new[] { F(Robin, ThisMon, 6), F(Gus, ThisMon, 0.5), mine };
        Assert.Equal("You are 2nd this week, ahead of Gus, 5 hours behind Robin.", FsaCompetition.Climb(all, mine, Now));
        var small = F(Me, Now, 0.25);
        var all2 = new[] { F(Robin, ThisMon, 6), F(Me, ThisMon, 1), small };
        Assert.Equal("You are still 2nd this week, 4 hours 45 minutes behind Robin.", FsaCompetition.Climb(all2, small, Now));
    }

    [Fact]
    public void A_late_report_from_last_week_is_not_this_weeks_climb()
    {
        var late = F(Me, ThisMon.AddMinutes(-30), 2);
        Assert.Null(FsaCompetition.Climb(new[] { late }, late, Now));
    }

    [Fact]
    public void Who_passed_you_since_last_time_within_the_same_week()
    {
        var before = new[] { F(Me, ThisMon, 3), F(Gus, ThisMon, 1) };
        var (week, behind) = FsaCompetition.Snapshot(before, Me, Now.AddHours(-5));
        Assert.Equal(new[] { Gus }, behind);
        var after = before.Append(F(Gus, Now.AddHours(-1), 3)).ToList();
        Assert.Equal("Gus passed you this week. You are 2nd, 1 hour behind Gus.", FsaCompetition.PassedYou(after, Me, week, behind, Now));
        Assert.Null(FsaCompetition.PassedYou(after, Me, "2026-11-16", behind, Now));   // a new week starts everyone again
        Assert.Null(FsaCompetition.PassedYou(before, Me, week, behind, Now));          // still behind
    }

    // ---------------- the airline's week

    [Fact]
    public void The_weekly_goal_counts_down_then_says_it_is_reached()
    {
        var all = new List<FsaAirlineFlight> { F(Gus, LastMon.AddDays(2), 10), F(Robin, ThisMon, 4) };
        Assert.Equal("Weekly goal: the airline needs 6 hours 1 minute more in the air to beat last week's 10 hours.", FsaCompetition.WeeklyGoal(all, Now));
        all.Add(F(Tom, ThisMon.AddDays(1), 7));
        Assert.Equal("Weekly goal reached: the airline has beaten last week's 10 hours, by 1 hour.", FsaCompetition.WeeklyGoal(all, Now));
        Assert.Null(FsaCompetition.WeeklyGoal(new[] { F(Gus, ThisMon, 2) }, Now));   // nothing last week to beat
    }

    [Fact]
    public void Only_the_flight_that_crosses_the_goal_is_told_it_did()
    {
        var mine = F(Me, Now, 3);
        var all = new[] { F(Gus, LastMon, 10), F(Robin, ThisMon, 8), mine };
        Assert.Equal("Your flight took the airline past last week's 10 hours. Weekly goal reached!", FsaCompetition.GoalCrossed(all, mine, Now));
        var after = F(Me, Now, 1);
        Assert.Null(FsaCompetition.GoalCrossed(all.Append(after).ToList(), after, Now));
    }

    [Fact]
    public void Landing_league_needs_three_landings_and_ranks_the_average()
    {
        var flights = new[]
        {
            F(Gus, Now, 1, vs: -100), F(Gus, Now, 1, vs: -120), F(Gus, Now, 1, vs: -140),
            F(Robin, Now, 1, vs: -50), F(Robin, Now, 1, vs: -60),   // only two: not in the league
            F(Tom, Now, 1, vs: -200), F(Tom, Now, 1, vs: -220), F(Tom, Now, 1, vs: -240), F(Tom, Now, 1, vs: 0),
        };
        Assert.Equal(("Gus", 120, 3), FsaCompetition.LandingLeague(flights));
        Assert.Null(FsaCompetition.LandingLeague(flights.Where(f => f.PilotId == Robin)));
    }

    [Fact]
    public void Cleanest_flying_counts_flights_rated_100()
    {
        var flights = new[] { F(Gus, Now, 1), F(Gus, Now, 1), F(Gus, Now, 1, rating: 90), F(Robin, Now, 1), F(Robin, Now, 2), F(Robin, Now, 1), F(Tom, Now, 5) };
        Assert.Equal(("Robin", 3), FsaCompetition.CleanFlying(flights));
        Assert.Null(FsaCompetition.CleanFlying(new[] { F(Tom, Now, 5) }));   // one flight is not a record
    }

    [Fact]
    public void The_monday_recap_names_last_weeks_winners_and_the_target()
    {
        var all = new[]
        {
            F(Gus, LastMon.AddDays(1), 6, vs: -150, earned: 2_000_000), F(Gus, LastMon.AddDays(2), 2, vs: -90, arr: "EGKK"),
            F(Robin, LastMon.AddDays(3), 3, vs: -300, earned: 3_000_000),
            F(Tom, ThisMon, 9),   // this week: not in the recap
        };
        Assert.Equal("Last week's winners: Gus was longest in the cockpit, 8 hours; Robin earned the airline the most, 3,000,000 v$; " +
                     "Gus had the smoothest landing, 90 feet per minute at EGKK; Gus flew cleanest, 2 flights rated 100. " +
                     "The airline flew 11 hours last week. Beat it this week!", FsaCompetition.Recap(all, Now));
        Assert.Null(FsaCompetition.Recap(new[] { F(Tom, ThisMon, 9) }, Now));
    }

    // ---------------- the pilot's own history

    [Fact]
    public void Streaks_count_back_from_this_week_or_last_week_while_still_alive()
    {
        var weeks = new[] { ThisMon.AddDays(1), LastMon.AddDays(3), LastMon.AddDays(-5), LastMon.AddDays(-20) };   // this, last, 2 back, (gap), 4 back
        Assert.Equal((3, true), FsaCompetition.WeekStreak(weeks, Now));
        Assert.Equal((2, false), FsaCompetition.WeekStreak(weeks.Skip(1), Now));   // not flown this week yet: last week's streak still counts
        Assert.Equal((0, false), FsaCompetition.WeekStreak(new[] { LastMon.AddDays(-9) }, Now));
        Assert.Null(FsaCompetition.StreakLine(3, true));   // flown this week: nothing to do about it, not said at start
        Assert.Equal("You have flown 2 weeks in a row. Fly this week to make it 3.", FsaCompetition.StreakLine(2, false));
        Assert.Null(FsaCompetition.StreakLine(1, true));
    }

    [Fact]
    public void Personal_bests_need_some_history_and_beat_every_earlier_flight()
    {
        var history = new List<FsaAirlineFlight>
        {
            F(Me, Now.AddDays(-30), 2, vs: -150, pax: 120), F(Me, Now.AddDays(-20), 4, vs: -90, pax: 150), F(Me, Now.AddDays(-14), 3, vs: -200, pax: 100),
        };
        var mine = F(Me, Now, 5, vs: -60, pax: 180);
        history.Insert(0, mine);
        Assert.Equal(new[]
        {
            "Your smoothest landing ever, 60 feet per minute.",
            "Your longest flight ever, 5 hours.",
            "The most passengers you have ever carried, 180.",
            "Your best week ever, 5 hours in the air.",
        }, FsaCompetition.PersonalBests(history, mine, Now));
        var newbie = F(Me, Now, 9, vs: -10, pax: 400);
        Assert.Empty(FsaCompetition.PersonalBests(new[] { newbie, F(Me, Now.AddDays(-3), 1) }, newbie, Now));   // too little history
    }

    [Fact]
    public void Firsts_new_airport_new_type_and_the_airlines_first_in_a_long_while()
    {
        var history = new[] { F(Me, Now.AddDays(-40), 2), F(Me, Now.AddDays(-30), 2), F(Me, Now.AddDays(-20), 2) };
        var mine = F(Me, Now, 2, arr: "LPMA", type: "A20N");
        var airline = new[] { F(Gus, Now.AddDays(-200), 1), F(Robin, Now.AddDays(-10), 1), mine };
        Assert.Equal(new[]
        {
            "A new airport for you: Madeira (LPMA).",
            "Your first flight in the A20N.",
            "The airline's first flight into Madeira (LPMA) since at least May 2026.",
        }, FsaCompetition.Firsts(airline, history, mine, Name));
        var visited = new[] { F(Gus, Now.AddDays(-200), 1), F(Robin, Now.AddDays(-10), 1, arr: "LPMA"), mine };
        Assert.DoesNotContain(FsaCompetition.Firsts(visited, history, mine, Name), s => s.StartsWith("The airline's first"));
        var shortLog = new[] { F(Robin, Now.AddDays(-10), 1), mine };   // the log does not reach back 90 days: no claim
        Assert.DoesNotContain(FsaCompetition.Firsts(shortLog, history, mine, Name), s => s.StartsWith("The airline's first"));
    }

    [Fact]
    public void Milestones_are_crossed_by_this_flight_only()
    {
        var history = Enumerable.Range(0, 99).Select(i => F(Me, Now.AddDays(-i - 1), 1, dist: 100)).ToList();   // 99 flights, 99 hours, 9,900 nm
        var mine = F(Me, Now, 2, dist: 200);
        Assert.Equal(new[]
        {
            "Milestone: 100 flights with the airline!",
            "Milestone: 100 hours in the air with the airline!",
            "Milestone: 10,000 nautical miles with the airline!",
        }, FsaCompetition.Milestones(history.Prepend(mine).ToList(), mine));
        var next = F(Me, Now, 1, dist: 10);
        Assert.Empty(FsaCompetition.Milestones(history.Prepend(mine).Prepend(next).ToList(), next));
    }

    [Fact]
    public void Records_list_the_pilots_bests()
    {
        var history = new[]
        {
            F(Me, new DateTime(2025, 3, 4, 10, 0, 0, DateTimeKind.Utc), 9, vs: -55, pax: 300, arr: "EGLL"),
            F(Me, new DateTime(2025, 3, 5, 10, 0, 0, DateTimeKind.Utc), 2, vs: -400, pax: 410, dep: "KJFK", arr: "KBOS"),
        };
        Assert.Equal(new[]
        {
            "Your smoothest landing: 55 feet per minute at EGLL, 4 March 2025",
            "Your longest flight: 9 hours, EGLL to EGLL, 4 March 2025",
            "Most passengers: 410, KJFK to KBOS, 5 March 2025",
            "Your best week: 11 hours, the week of 3 March 2025",
        }, FsaCompetition.Records(history));
        Assert.Empty(FsaCompetition.Records(Array.Empty<FsaAirlineFlight>()));
    }

    [Fact]
    public void Flight_news_comes_in_the_order_a_pilot_cares_about()
    {
        var history = new List<FsaAirlineFlight>
        {
            F(Me, LastMon.AddDays(2), 2, vs: -150), F(Me, LastMon.AddDays(-5), 2, vs: -150), F(Me, LastMon.AddDays(-12), 2, vs: -150),
        };
        var mine = F(Me, Now, 1, vs: -80);
        history.Insert(0, mine);
        var airline = new[] { F(Gus, ThisMon, 0.5), mine };
        var news = FsaCompetition.FlightNews(airline, history, mine, Now, Name);
        Assert.Equal("You lead the airline this week, 30 minutes ahead of Gus.", news[0]);
        Assert.Equal("That is 4 weeks in a row.", news[1]);
        Assert.Equal("Your smoothest landing ever, 80 feet per minute.", news[2]);
    }

    // ---------------- other pilots' reports

    [Fact]
    public void Another_pilots_report_says_rating_landing_and_earnings()
    {
        var f = F(Robin, Now, 15.4, vs: -150, earned: 10360850, arr: "VHHH");
        var log = new[] { f, F(Gus, LastMon.AddDays(1), 2, vs: -120) };
        Assert.Equal("Robin's flight to Hong Kong is in: rating 100, landed at 150 feet per minute, earned the airline 10,360,850 v$.",
            FsaCompetition.OtherPilotReport(log, f, "Hong Kong", Now));
    }

    [Fact]
    public void A_landing_rate_of_zero_is_not_recorded_and_wins_nothing()
    {
        var f = F(Robin, Now, 15.4, vs: 0, arr: "VHHH");
        var log = new[] { f, F(Gus, ThisMon.AddHours(5), 2, vs: -200) };
        Assert.Equal("Robin's flight to Hong Kong is in: rating 100, landing rate not recorded.", FsaCompetition.OtherPilotReport(log, f, "Hong Kong", Now));
        Assert.Null(FsaCompetition.LandingAchievement(log, f, Now));
    }

    [Fact]
    public void Landing_achievements_from_the_biggest_down()
    {
        var older = Enumerable.Range(0, 25).Select(i => F(Tom, LastMon.AddHours(-i * 10), 1, vs: -70 - i)).ToList();
        var week = F(Gus, ThisMon.AddHours(3), 1, vs: -90);
        var record = F(Robin, Now, 1, vs: -40);
        Assert.Equal("Achievement: the smoothest landing in the airline's last 27 flights!",
            FsaCompetition.LandingAchievement(older.Append(week).Append(record).ToList(), record, Now));
        var weekBest = F(Robin, Now, 1, vs: -80);
        Assert.Equal("Achievement: the smoothest landing in the airline this week!",
            FsaCompetition.LandingAchievement(older.Append(week).Append(weekBest).ToList(), weekBest, Now));
        var own = new[] { F(Robin, LastMon, 1, vs: -300), F(Robin, LastMon.AddDays(-1), 1, vs: -250), F(Robin, LastMon.AddDays(-2), 1, vs: -200), F(Robin, Now, 1, vs: -180) };
        Assert.Equal("Achievement: Robin's smoothest landing on record!", FsaCompetition.LandingAchievement(own, own[3], Now));
        var butter = F(Robin, Now, 1, vs: -55);
        Assert.Equal("A butter landing!", FsaCompetition.LandingAchievement(new[] { butter, F(Gus, LastMon, 1, vs: -20) }, butter, Now));
        var plain = F(Robin, Now, 1, vs: -250);
        Assert.Null(FsaCompetition.LandingAchievement(new[] { plain, F(Gus, LastMon, 1, vs: -20) }, plain, Now));
    }

    [Fact]
    public void A_report_is_matched_by_pilot_number_and_filing_time()
    {
        var ended = Now;
        var f = F(Robin, ended.AddMinutes(-3), 15.4);
        Assert.True(FsaCompetition.IsReportOf(f, " robin ", "bvi1", ended));
        Assert.False(FsaCompetition.IsReportOf(f, "Gus", "BVI1", ended));
        Assert.False(FsaCompetition.IsReportOf(f, "Robin", "BVI2", ended));
        Assert.False(FsaCompetition.IsReportOf(F(Robin, ended.AddHours(-2), 1), "Robin", "BVI1", ended));   // an earlier flight
    }

    [Fact]
    public void LandingTrend_NeedsFiveLandings_AndLeavesOutUnrecordedOnes()
    {
        var few = Enumerable.Range(0, 4).Select(i => F(Me, Now.AddDays(-i), 1, vs: -200)).Concat(new[] { F(Me, Now.AddDays(-9), 1, vs: 0) }).ToList();
        Assert.Empty(FsaCompetition.LandingTrend(few));
    }

    [Fact]
    public void LandingTrend_ComparesTheLastTenWithTheTenBefore_AndNamesTheBestType()
    {
        var history = new List<FsaAirlineFlight>();
        for (int i = 0; i < 10; i++) history.Add(F(Me, Now.AddDays(-i), 1, vs: -150, type: i < 4 ? "A320" : "B738"));
        for (int i = 10; i < 20; i++) history.Add(F(Me, Now.AddDays(-i), 1, vs: -250, type: "B738"));
        var lines = FsaCompetition.LandingTrend(history);
        Assert.Equal("Your last ten landings average 150 feet per minute, smoother than the 250 of the ten before them.", lines[0]);
        Assert.StartsWith("You land the A320 best: 150 feet per minute over 4 landings", lines[1]);
    }

    [Fact]
    public void LandingTrend_SaysFirmerOrAboutTheSame()
    {
        var firmer = new List<FsaAirlineFlight>();
        for (int i = 0; i < 10; i++) firmer.Add(F(Me, Now.AddDays(-i), 1, vs: -300));
        for (int i = 10; i < 16; i++) firmer.Add(F(Me, Now.AddDays(-i), 1, vs: -200));
        Assert.Equal("Your last ten landings average 300 feet per minute, firmer than the 200 of the 6 before them.", FsaCompetition.LandingTrend(firmer)[0]);
        var same = new List<FsaAirlineFlight>();
        for (int i = 0; i < 20; i++) same.Add(F(Me, Now.AddDays(-i), 1, vs: i < 10 ? -205 : -200));
        Assert.Equal("Your last ten landings average 205 feet per minute, about the same as the ten before them (200).", FsaCompetition.LandingTrend(same)[0]);
    }

    [Fact]
    public void StreakTabLine_IsNeverEmpty_AndSaysTheStreakOnceFlown()
    {
        // the case that crashed the Airline tab: a 2+ week streak with this week already flown
        Assert.Equal("You have flown 3 weeks in a row, including this week.", FsaCompetition.StreakTabLine(3, true));
        Assert.Equal("You have flown 3 weeks in a row. Fly this week to make it 4.", FsaCompetition.StreakTabLine(3, false));
        Assert.Equal("You have flown this week. Fly next week too to start a streak.", FsaCompetition.StreakTabLine(1, true));
        Assert.Equal("Fly this week to start a streak.", FsaCompetition.StreakTabLine(1, false));
        Assert.Equal("Fly this week to start a streak.", FsaCompetition.StreakTabLine(0, false));
        for (int w = 0; w < 5; w++) { Assert.NotNull(FsaCompetition.StreakTabLine(w, true)); Assert.NotNull(FsaCompetition.StreakTabLine(w, false)); }
    }
}
