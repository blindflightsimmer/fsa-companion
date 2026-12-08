using FsaCompanion.Infrastructure;
using FsaCompanion.NavData;
using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>The reviewed fixes to the debrief, the share text, the competition lines, Wrapped goals, the race and
/// Flight suggestions.</summary>
public class DebriefReviewFixesTests
{
    private static readonly DateTime T0 = new(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);   // a Wednesday
    private static readonly DateTime ThisMon = new(2026, 11, 23, 0, 0, 0, DateTimeKind.Utc);

    private static FsaAirlineFlight F(int id, int pilot, string name, DateTime when, double hours, int vs = -150, string number = "BVI1",
        string dep = "EIDW", string arr = "EKCH", int depTime = -1, int arrTime = -1) =>
        new(id, pilot, name, number, dep, arr, when, "B752", hours, 600, 150, 0, 0, 1000, 500_000, 100, vs) { DepTime = depTime, ArrTime = arrTime };

    private static FlightSample S(int second, bool ground, double vs, double alt = 1000, double gs = 140) =>
        new(T0.AddSeconds(second), 55, 12, alt, ground ? 0 : alt, gs, gs, vs, 0, 90, 100, true, ground, 1.0, 2, 1);

    /// <summary>A minute on the ground, <paramref name="airborne"/> seconds in the air, then on the ground.</summary>
    private static List<FlightSample> Hop(int airborne, params double[] lastSinks)
    {
        var s = new List<FlightSample>();
        int t = 0;
        for (int i = 0; i < 60; i++) s.Add(S(t++, true, 0, 0, 10));
        for (int i = 0; i < airborne; i++) s.Add(S(t++, false, -500, 3000));
        for (int i = 0; i < lastSinks.Length; i++) s[s.Count - lastSinks.Length + i] = s[s.Count - lastSinks.Length + i] with { VsFpm = -lastSinks[i] };
        for (int i = 0; i < 40; i++) s.Add(S(t++, true, 0, 0, 60));
        return s;
    }

    private static FlightDebriefResult Build(List<FlightSample> s, int? filed, FsaAirlineFlight? report = null) =>
        FlightDebrief.Build(new FlightDebriefInput(s, "EKCH", Array.Empty<Runway>(), null, filed, Array.Empty<string>(), report, Array.Empty<FsaAirlineFlight>()));

    private static List<string> Section(FlightDebriefResult r, string title) => r.Sections.First(x => x.Title == title).Lines;

    // ---------------- 1: only the pilot's own record is a highlight

    [Fact]
    public void Somebody_elses_route_record_is_not_a_highlight()
    {
        var me = F(1, 1, "Declan", T0, 2, depTime: 1000, arrTime: 1212);
        var gus = F(2, 2, "Gus", T0.AddDays(-3), 2, depTime: 1000, arrTime: 1200);
        var r = Build(new List<FlightSample>(), -150, me) with { };
        var lost = FlightDebrief.Build(new FlightDebriefInput(new List<FlightSample>(), "EKCH", Array.Empty<Runway>(), null, -150, Array.Empty<string>(), me, new[] { me, gus }));
        Assert.Contains(Section(lost, "Race the clock"), l => l.StartsWith("Route record: 2 hours by Gus", StringComparison.Ordinal) && l.EndsWith("You were 12 minutes behind.", StringComparison.Ordinal));
        Assert.DoesNotContain(lost.Highlights, l => l.Contains("Route record", StringComparison.Ordinal));
        var slower = gus with { ArrTime = 1230 };
        var won = FlightDebrief.Build(new FlightDebriefInput(new List<FlightSample>(), "EKCH", Array.Empty<Runway>(), null, -150, Array.Empty<string>(), me, new[] { me, slower }));
        Assert.Contains(won.Highlights, l => l.StartsWith("Route record!", StringComparison.Ordinal));
        Assert.Contains(r.Highlights, l => l.StartsWith("Route record: nobody else", StringComparison.Ordinal));
    }

    // ---------------- 2 and 3: the landing rate

    [Fact]
    public void A_filed_rate_is_judged_even_when_the_landing_was_not_recorded()
    {
        var r = Build(new List<FlightSample>(), -520);
        Assert.Contains("Touchdown at 520 feet per minute: hard.", Section(r, "Landing"));
        Assert.Equal(75, r.Score);
        Assert.True(r.LandingJudged);
        Assert.Contains("hard landing", Section(r, "Verdict")[0]);
    }

    [Fact]
    public void The_reports_own_rate_counts_as_filed()
    {
        var r = Build(new List<FlightSample>(), null, F(1, 1, "Declan", T0, 2, vs: -470));
        Assert.Contains("Touchdown at 470 feet per minute: hard.", Section(r, "Landing"));
    }

    [Fact]
    public void No_recording_and_no_filed_rate_claims_nothing_about_the_landing()
    {
        var me = F(1, 1, "Declan", T0, 2, vs: 0);
        var r = Build(new List<FlightSample>(), 0, me);
        Assert.False(r.LandingJudged);
        Assert.EndsWith("The landing was not recorded, so it is not part of this score.", Section(r, "Verdict")[0]);
        Assert.DoesNotContain(Section(r, "Landing"), l => l.StartsWith("Touchdown", StringComparison.Ordinal));
        string share = FlightShare.Text(me, r, Array.Empty<string>());
        Assert.DoesNotContain("ebrief", share);
        Assert.DoesNotContain("100/100", share);
    }

    [Fact]
    public void The_apps_own_rate_is_the_largest_sink_of_the_last_two_seconds_and_zero_is_not_measured()
    {
        var s = Hop(120, 380, 20);   // flared in the very last second
        int t = FlightDebrief.FindTouchdown(s);
        Assert.Equal(380, FlightDebrief.OwnTouchdownFpm(s, t));
        var r = Build(s, 0);
        Assert.Contains(Section(r, "Landing"), l => l.StartsWith("Touchdown at 380 feet per minute: firm. FS Airlines recorded no landing rate", StringComparison.Ordinal));

        var flat = Hop(120, 0, 0);
        Assert.Null(FlightDebrief.OwnTouchdownFpm(flat, FlightDebrief.FindTouchdown(flat)));
        var landing = Section(Build(flat, 0), "Landing");
        Assert.DoesNotContain(landing, l => l.Contains("butter", StringComparison.Ordinal));
        Assert.Contains(landing, l => l.StartsWith("The landing rate was not recorded", StringComparison.Ordinal));
    }

    // ---------------- 13: a touch-and-go is one flight

    [Fact]
    public void The_climb_is_measured_from_the_first_take_off_after_a_touch_and_go()
    {
        var s = new List<FlightSample>();
        int t = 0;
        for (int i = 0; i < 60; i++) s.Add(S(t++, true, 0, 0, 10));
        for (int i = 0; i < 300; i++) s.Add(S(t++, false, 1000, Math.Min(5000, 100 + i * 50)));   // up to 5,000 feet
        for (int i = 0; i < 100; i++) s.Add(S(t++, false, -1000, 5000 - i * 49));
        for (int i = 0; i < 8; i++) s.Add(S(t++, true, 0, 0, 120));                                // the touch-and-go
        for (int i = 0; i < 120; i++) s.Add(S(t++, false, 500, Math.Min(1500, i * 25)));           // a circuit at 1,500 feet
        for (int i = 0; i < 60; i++) s.Add(S(t++, false, -500, 1500 - i * 25));
        for (int i = 0; i < 40; i++) s.Add(S(t++, true, 0, 0, 50));
        Assert.Contains(Section(Build(s, -150), "The flight"), l => l.StartsWith("Climbed to 5,000 feet", StringComparison.Ordinal));
    }

    // ---------------- 4 and 5: the competition's sentences

    [Fact]
    public void Best_week_ever_is_said_by_the_flight_that_passed_the_old_best_only()
    {
        var history = new List<FsaAirlineFlight>
        {
            F(1, 1, "Declan", T0.AddDays(-30), 2), F(2, 1, "Declan", T0.AddDays(-20), 4), F(3, 1, "Declan", T0.AddDays(-14), 3),
        };
        var first = F(4, 1, "Declan", T0.AddHours(-20), 3);     // 3 hours this week: not past the best week's 4
        Assert.DoesNotContain(FsaCompetition.PersonalBests(history.Append(first).ToList(), first, T0), l => l.StartsWith("Your best week", StringComparison.Ordinal));
        var second = F(5, 1, "Declan", T0.AddHours(-10), 2);    // 5 hours: this flight passed it
        var withSecond = history.Append(first).Append(second).ToList();
        Assert.Contains("Your best week ever, 5 hours in the air.", FsaCompetition.PersonalBests(withSecond, second, T0));
        var third = F(6, 1, "Declan", T0, 1);                   // already past it before this flight: not again
        Assert.DoesNotContain(FsaCompetition.PersonalBests(withSecond.Append(third).ToList(), third, T0), l => l.StartsWith("Your best week", StringComparison.Ordinal));
    }

    [Fact]
    public void The_gap_behind_is_the_true_gap_and_a_tie_is_level()
    {
        var mine = F(10, 1, "Declan", T0, 1);
        var all = new[] { F(11, 3, "Robin", ThisMon, 1 + 10 / 60.0), mine };
        Assert.Equal("You are 2nd this week, 10 minutes behind Robin.", FsaCompetition.Climb(all, mine, T0));
        var tied = new[] { F(12, 3, "Robin", ThisMon, 1), mine };
        string? line = FsaCompetition.Climb(tied, mine, T0);
        Assert.NotNull(line);
        Assert.EndsWith("level with Robin.", line);
        Assert.DoesNotContain("0 minutes", line);
    }

    // ---------------- 8: which report is the flight that left the map

    [Fact]
    public void A_report_must_be_on_the_same_airports_and_not_filed_long_after()
    {
        var ended = T0;
        var charter = F(20, 3, "Robin", ended.AddMinutes(-5), 2, number: "CHARTER", dep: "EGLL", arr: "KJFK");
        Assert.True(FsaCompetition.IsReportOf(charter, "Robin", "CHARTER", ended));
        Assert.True(FsaCompetition.IsReportOf(charter, "Robin", "charter", ended, "egll", "KJFK"));
        Assert.True(FsaCompetition.IsReportOf(charter, "Robin", "CHARTER", ended, "EGLL", null));     // ended elsewhere: arrival not checked
        Assert.False(FsaCompetition.IsReportOf(charter, "Robin", "CHARTER", ended, "EHAM", null));    // another charter of theirs
        Assert.False(FsaCompetition.IsReportOf(charter, "Robin", "CHARTER", ended, "EGLL", "KBOS"));
        var later = charter with { When = ended.AddHours(2) };
        Assert.False(FsaCompetition.IsReportOf(later, "Robin", "CHARTER", ended));                    // a later flight's report
    }

    // ---------------- 6: the landing goal to keep

    [Fact]
    public void The_keep_landing_goal_is_one_the_same_month_would_have_met()
    {
        var oct = FsaWrapped.Month(2026, 10);
        var history = Enumerable.Range(1, 4).Select(i => F(i, 1, "Declan", oct.from.AddDays(i), 2, vs: -150)).ToList();
        var goal = FsaWrapped.Goals(history, oct.from, oct.to, _ => null).Single(g => g.Kind == FsaWrapped.GoalLanding);
        Assert.Equal(new FsaWrapped.WrappedGoal(FsaWrapped.GoalLanding, 160, "keep"), goal);
        Assert.True(FsaWrapped.GoalProgress(goal, history, oct.from, oct.to, _ => null).met);
    }

    // ---------------- 7: a block time that wrapped past midnight twice

    [Fact]
    public void A_flight_paused_overnight_does_not_take_the_route_record()
    {
        var me = F(30, 1, "Declan", T0, 2, depTime: 1000, arrTime: 1210);
        var paused = F(31, 2, "Gus", T0.AddDays(-2), 25, depTime: 2200, arrTime: 2300);   // 25 hours logged, the clock reads 1 hour
        Assert.False(FlightRace.Raceable(paused));
        Assert.True(FlightRace.Raceable(me));
        var lines = FlightRace.Lines(me, new[] { me, paused });
        Assert.StartsWith("Route record: nobody else", lines[1]);
        Assert.Null(FlightRace.RecordLine("EIDW", "EKCH", new[] { paused }));
        Assert.Empty(FlightRace.Lines(paused, new[] { me, paused }));
        Assert.DoesNotContain("1 hour", FlightShare.Text(paused, null, Array.Empty<string>()).Split(Environment.NewLine)[1]);
    }

    // ---------------- 13: repeated headings

    [Fact]
    public void A_repeated_heading_gets_githubs_numbered_id()
    {
        string html = GuideRenderer.ToHtml("## Keys\n\ntext\n\n## Keys\n\n## Keys\n", "Guide");
        Assert.Contains("<h2 id=\"keys\">", html);
        Assert.Contains("<h2 id=\"keys-1\">", html);
        Assert.Contains("<h2 id=\"keys-2\">", html);
    }
}

/// <summary>Flight suggestions leaves the training flights to pilots still in training.</summary>
public class FlyNextTrainingFilterTests
{
    private static readonly DateTime Now = new(2026, 11, 29, 18, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_pilot_past_training_is_not_offered_training_routes()
    {
        var routes = new List<FsaRoute>
        {
            new(1, "TRN001", "EKCH", "", "ESSA", "", 900, 1000, 16, "1234567", 200, 1, 0, "-1"),
            new(2, "BVI002", "EKCH", "", "EGLL", "", 900, 1100, 16, "1234567", 200, 0, 0, "-1"),
        };
        var fleet = new List<FsaAircraft> { new(100, "B752", "N752BV", "", "EKCH", 98, 1, 5000, 0, null) };
        var mine = Enumerable.Range(1, 5).Select(i => new FsaAirlineFlight(i, 7, "Me", "BVI002", "EKCH", "EGLL", Now.AddDays(-i), "B752", 2, 500, 150, 0, 0, 1000, 500_000, 100, -150)).ToList();
        var pos = new Dictionary<string, (double lat, double lon)> { ["EKCH"] = (55.62, 12.65), ["EGLL"] = (51.47, -0.45), ["ESSA"] = (59.65, 17.92) };
        var x = new FlyNextInput("EKCH", routes, fleet, mine, mine, Now, icao => pos.TryGetValue(icao, out var p) ? p : null, icao => icao) { TraineeRank = false };
        Assert.False(FsaTraining.Progress(mine, routes, false).NeedsTraining);
        var offered = FsaFlyNext.Suggest(x);
        Assert.DoesNotContain(offered, o => o.Route.FlightType == 1);
        Assert.Contains(offered, o => o.Route.Id == 2);
    }
}
