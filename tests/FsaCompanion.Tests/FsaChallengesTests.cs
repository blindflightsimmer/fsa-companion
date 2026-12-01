using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaChallengesTests
{
    private static int _id;
    private static FsaAirlineFlight F(string dep, string arr, DateTime when, int pilot = 1, string type = "A320", double hours = 2, double nm = 500,
        int pax = 150, double cargo = 0, double packages = 0, int vs = -200, double rating = 100, int depTime = 1200, int arrTime = 1400, string name = "Pilot One") =>
        new(++_id, pilot, name, "BVI1", dep, arr, when, type, hours, nm, pax, cargo, packages, 0, 0, rating, vs) { DepTime = depTime, ArrTime = arrTime };

    private static DateTime D(int y, int m, int d, int h = 12) => new(y, m, d, h, 0, 0, DateTimeKind.Utc);

    private static FsaChallenge C(string period, FsaChallengeGoal goal, string? from = null, string? to = null) =>
        new() { Id = Guid.NewGuid().ToString("N"), Title = "Test", Task = "t", Story = "s", Period = period, Goal = goal,
                Season = from != null ? new FsaSeason { From = from, To = to! } : null };

    // ---------------- the file ----------------

    private static List<FsaChallenge> All() => FsAirlinesService.BuiltInChallenges();

    [Fact]
    public void The_built_in_challenges_all_read_and_are_complete()
    {
        var all = All();
        Assert.True(all.Count >= 60, $"only {all.Count} challenges");
        Assert.Equal(all.Count, all.Select(c => c.Id).Distinct().Count());
        foreach (var c in all)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Title), c.Id);
            Assert.False(string.IsNullOrWhiteSpace(c.Story), c.Id);
            Assert.False(string.IsNullOrWhiteSpace(c.Task), c.Id);
            Assert.Contains(c.Difficulty, new[] { "easy", "medium", "hard", "epic" });
            Assert.Contains(c.Period, new[] { "season", "week", "month", "always" });
            if (c.Period == "season") Assert.NotNull(FsaChallenges.Next(c, D(2026, 1, 1)) ?? FsaChallenges.Window(c, D(2026, 1, 1)));
            foreach (var icao in (c.Goal.Arrive ?? Array.Empty<string>()).Concat(c.Goal.Depart ?? Array.Empty<string>()).Concat(c.Goal.Between?.SelectMany(x => x) ?? Array.Empty<string>()))
                Assert.Matches("^[A-Z]{4}$", icao);
            if (c.Goal.Distinct > 0 && c.Goal.Arrive != null) Assert.True(c.Goal.Arrive.Length >= c.Goal.Distinct, c.Id);
            foreach (var k in (c.Goal.ArriveContinents ?? Array.Empty<string>()).Concat(c.Goal.BetweenContinents ?? Array.Empty<string>()))
                Assert.Contains(k, new[] { "Europe", "Asia", "Africa", "North America", "South America", "Oceania" });
        }
    }

    [Fact]
    public void Every_month_has_something_seasonal_on()
    {
        var seasonal = All().Where(c => c.Period == "season").ToList();
        for (int m = 1; m <= 12; m++)
            Assert.True(seasonal.Any(c => FsaChallenges.IsActive(c, D(2026, m, 15)) || FsaChallenges.IsActive(c, D(2026, m, 25))), $"nothing seasonal in month {m}");
    }

    [Fact]
    public void A_newer_list_replaces_by_id_and_adds()
    {
        var a = new FsaChallenge { Id = "a", Title = "Old" };
        var merged = FsaChallenges.Merge(new[] { a }, new[] { new FsaChallenge { Id = "a", Title = "New" }, new FsaChallenge { Id = "b", Title = "B" } });
        Assert.Equal(2, merged.Count);
        Assert.Equal("New", merged.Single(c => c.Id == "a").Title);
        Assert.Empty(FsaChallenges.Parse("not json"));
        Assert.Single(FsaChallenges.Parse("// a comment\n[ { \"id\": \"x\", \"title\": \"X\", }, ]"));
    }

    // ---------------- when ----------------

    [Fact]
    public void A_season_runs_over_the_new_year()
    {
        var c = C("season", new(), "12-31", "01-01");
        Assert.NotNull(FsaChallenges.Window(c, D(2026, 12, 31, 23)));
        var w = FsaChallenges.Window(c, D(2027, 1, 1, 10))!.Value;
        Assert.Equal(D(2026, 12, 31, 0), w.from);
        Assert.Null(FsaChallenges.Window(c, D(2027, 1, 2)));
        Assert.Equal(D(2027, 12, 31, 0), FsaChallenges.Next(c, D(2027, 1, 2))!.Value.from);
    }

    [Fact]
    public void A_week_runs_monday_to_sunday_and_a_month_its_calendar_month()
    {
        var wk = FsaChallenges.Window(C("week", new()), D(2026, 12, 3))!.Value;   // a Thursday
        Assert.Equal(D(2026, 11, 30, 0), wk.from);
        Assert.Equal(DayOfWeek.Sunday, wk.to.DayOfWeek);
        var mo = FsaChallenges.Window(C("month", new()), D(2026, 2, 10))!.Value;
        Assert.Equal((D(2026, 2, 1, 0), 28), (mo.from, mo.to.Day));
    }

    [Fact]
    public void The_when_words_say_how_long_is_left()
    {
        var c = C("season", new(), "12-01", "12-24");
        Assert.Equal("until 24 December, 5 days left", FsaChallenges.WhenWords(c, D(2026, 12, 20, 12)));
        Assert.Equal("from 1 December to 24 December", FsaChallenges.WhenWords(c, D(2026, 10, 1)));
        Assert.Equal("any time", FsaChallenges.WhenWords(C("always", new()), D(2026, 12, 10)));
        Assert.Equal("from 1 December 2026", FsaChallenges.WhenWords(C("always", new()), D(2026, 10, 1)));   // before they began
    }

    // ---------------- progress ----------------

    [Fact]
    public void The_christmas_run_counts_only_lapland_and_only_in_december()
    {
        var c = All().Single(x => x.Id == "christmas-run");
        Assert.True(FsaChallenges.Progress(c, new[] { F("EFHK", "EFRO", D(2026, 12, 10)) }, D(2026, 12, 12)).Done);
        Assert.False(FsaChallenges.Progress(c, new[] { F("EFHK", "EFRO", D(2026, 11, 28)) }, D(2026, 12, 12)).Done);   // too early
        Assert.False(FsaChallenges.Progress(c, new[] { F("EFHK", "EFOU", D(2026, 12, 10)) }, D(2026, 12, 12)).Done);   // Oulu is not Lapland
    }

    [Fact]
    public void Distinct_places_report_what_was_visited_and_what_is_left()
    {
        var c = All().Single(x => x.Id == "greek-island-hopper");
        var flights = new[] { F("EGLL", "LGAV", D(2026, 7, 1)), F("LGAV", "LGRP", D(2026, 7, 3)), F("LGRP", "LGRP", D(2026, 7, 4)) };
        var p = FsaChallenges.Progress(c, flights, D(2026, 7, 10));
        Assert.False(p.Done);
        Assert.Equal((2, 3), (p.Have, p.Need));
        Assert.Equal("Progress: 2 of 3.", p.Lines[0]);
        Assert.Equal("Visited: LGAV, LGRP.", p.Lines[1]);
        Assert.StartsWith("Still to visit: LGTS, LGSA", p.Lines[2]);
        var done = FsaChallenges.Progress(c, flights.Append(F("LGRP", "LGTS", D(2026, 7, 6))), D(2026, 7, 10));
        Assert.True(done.Done);
        Assert.Equal(D(2026, 7, 6), done.CompletedUtc);
        Assert.Equal("Completed 6 July.", done.Lines[0]);
    }

    [Fact]
    public void Any_time_challenges_count_only_flights_from_when_they_began()
    {
        var jumbo = All().Single(x => x.Id == "queen-of-the-skies");
        var old = F("KJFK", "EDDB", D(2021, 2, 14), type: "B748");
        Assert.False(FsaChallenges.Progress(jumbo, new[] { old }, D(2026, 12, 5)).Done);   // years of flying do not complete it
        Assert.False(FsaChallenges.Progress(jumbo, new[] { F("KJFK", "EDDB", D(2026, 11, 30, 23), type: "B748") }, D(2026, 12, 5)).Done);
        var now = F("KJFK", "EDDB", D(2026, 12, 1, 6), type: "B748");
        var p = FsaChallenges.Progress(jumbo, new[] { old, now }, D(2026, 12, 5));
        Assert.True(p.Done);
        Assert.Equal(now.When, p.CompletedUtc);
        Assert.Single(FsaChallenges.CompletedByFlight(new[] { jumbo }, new[] { old, now }, now, D(2026, 12, 5)));   // the flight that did it is told
        // one added later counts from its own day, never earlier than the first
        var later = C("always", new() { Arrive = new[] { "EGLL" } }); later.Since = "2027-03-01";
        Assert.False(FsaChallenges.IsActive(later, D(2027, 2, 1)));
        Assert.Equal("from 1 March 2027", FsaChallenges.WhenWords(later, D(2027, 2, 1)));
        Assert.False(FsaChallenges.Progress(later, new[] { F("EKCH", "EGLL", D(2027, 2, 20)) }, D(2027, 3, 5)).Done);
        Assert.True(FsaChallenges.Progress(later, new[] { F("EKCH", "EGLL", D(2027, 3, 2)) }, D(2027, 3, 5)).Done);
        var early = C("always", new()); early.Since = "2020-01-01";
        Assert.Equal(FsaChallenges.LastingFrom, FsaChallenges.Window(early, D(2027, 1, 1))!.Value.from);
    }

    [Fact]
    public void Countries_continents_hours_and_one_day_thresholds()
    {
        var countries = C("always", new() { DistinctCountries = 3 });
        Assert.True(FsaChallenges.Progress(countries, new[] { F("EKCH", "EGLL", D(2027, 1, 1)), F("EGLL", "LFPG", D(2027, 1, 2)), F("LFPG", "EDDF", D(2027, 1, 3)) }, D(2027, 2, 1)).Done);
        Assert.False(FsaChallenges.Progress(countries, new[] { F("EKCH", "EGLL", D(2027, 1, 1)), F("EGLL", "EGKK", D(2027, 1, 2)), F("EGKK", "LFPG", D(2027, 1, 3)) }, D(2027, 2, 1)).Done);
        var conts = C("always", new() { DistinctContinents = 2 });
        Assert.True(FsaChallenges.Progress(conts, new[] { F("EGLL", "KJFK", D(2027, 1, 1)), F("KJFK", "EGLL", D(2027, 1, 2)) }, D(2027, 2, 1)).Done);
        var hours = C("month", new() { TotalHours = 10 });
        Assert.True(FsaChallenges.Progress(hours, new[] { F("A", "B", D(2026, 3, 1), hours: 6), F("B", "A", D(2026, 3, 9), hours: 4.5) }, D(2026, 3, 20)).Done);
        var sameDay = C("always", new() { SameDay = 3 });
        Assert.False(FsaChallenges.Progress(sameDay, new[] { F("A", "B", D(2027, 3, 1, 6)), F("B", "C", D(2027, 3, 1, 10)), F("C", "D", D(2027, 3, 2, 1)) }, D(2027, 3, 20)).Done);
        Assert.True(FsaChallenges.Progress(sameDay, new[] { F("A", "B", D(2027, 3, 1, 6)), F("B", "C", D(2027, 3, 1, 10)), F("C", "D", D(2027, 3, 1, 20)) }, D(2027, 3, 20)).Done);
    }

    [Fact]
    public void Each_flight_condition_is_checked()
    {
        var t = D(2026, 5, 5);
        Assert.True(FsaChallenges.Qualifies(new() { Aircraft = new[] { "B74" } }, F("A", "B", t, type: "B744")));
        Assert.False(FsaChallenges.Qualifies(new() { Aircraft = new[] { "B74" } }, F("A", "B", t, type: "B77W")));
        Assert.True(FsaChallenges.Qualifies(new() { Between = new[] { new[] { "EGLL" }, new[] { "KJFK" } } }, F("KJFK", "EGLL", t)));
        Assert.False(FsaChallenges.Qualifies(new() { Between = new[] { new[] { "EGLL" }, new[] { "KJFK" } } }, F("EGLL", "KBOS", t)));
        Assert.True(FsaChallenges.Qualifies(new() { BetweenContinents = new[] { "Europe", "North America" } }, F("CYYZ", "EIDW", t)));
        Assert.True(FsaChallenges.Qualifies(new() { Domestic = true, DepartCountries = new[] { "United States" } }, F("KATL", "KLAX", t)));
        Assert.False(FsaChallenges.Qualifies(new() { Domestic = true }, F("KATL", "CYYZ", t)));
        Assert.True(FsaChallenges.Qualifies(new() { ArriveCountries = new[] { "France" } }, F("EGLL", "LFMN", t)));
        Assert.True(FsaChallenges.Qualifies(new() { MaxLandingFpm = 100 }, F("A", "B", t, vs: -88)));
        Assert.False(FsaChallenges.Qualifies(new() { MaxLandingFpm = 100 }, F("A", "B", t, vs: 0)));      // unknown is not a butter
        Assert.True(FsaChallenges.Qualifies(new() { DepUtcFrom = 2200, DepUtcTo = 400 }, F("A", "B", t, depTime: 230)));
        Assert.False(FsaChallenges.Qualifies(new() { DepUtcFrom = 2200, DepUtcTo = 400 }, F("A", "B", t, depTime: 1200)));
        Assert.True(FsaChallenges.Qualifies(new() { CrossesMidnightUtc = true }, F("A", "B", t, depTime: 2230, arrTime: 115)));
        Assert.False(FsaChallenges.Qualifies(new() { CrossesMidnightUtc = true }, F("A", "B", t, depTime: 1000, arrTime: 1300)));
        Assert.False(FsaChallenges.Qualifies(new() { Clean = true }, F("A", "B", t, rating: 95)));
        Assert.True(FsaChallenges.Qualifies(new() { MinCargoKg = 5000 }, F("A", "B", t, cargo: 3000, packages: 2500)));
        Assert.False(FsaChallenges.Qualifies(new() { MinPassengers = 300 }, F("A", "B", t, pax: 299)));
        Assert.False(FsaChallenges.Qualifies(new() { MaxDistanceNm = 100 }, F("A", "B", t, nm: 0)));     // unknown distance does not count as short
    }

    [Fact]
    public void Who_completed_it_comes_from_the_airlines_log_first_first()
    {
        var c = All().Single(x => x.Id == "christmas-run");
        var log = new[]
        {
            F("EFHK", "EFRO", D(2026, 12, 9), pilot: 2, name: "Robin Kipp"),
            F("EFHK", "EFRO", D(2026, 12, 3), pilot: 3, name: "Gus Pacleb"),
            F("EFHK", "EGLL", D(2026, 12, 3), pilot: 4, name: "Andreas"),
        };
        var who = FsaChallenges.CompletedBy(c, log, D(2026, 12, 12));
        Assert.Equal(new[] { "Gus Pacleb", "Robin Kipp" }, who.Select(w => w.pilot));
    }

    [Fact]
    public void Only_the_flight_that_meets_the_goal_completes_it()
    {
        var c = All().Single(x => x.Id == "midsummer");   // 2 Nordic capitals
        var first = F("EGLL", "EKCH", D(2026, 6, 16));
        var second = F("EKCH", "ESSA", D(2026, 6, 18));
        var third = F("ESSA", "ENGM", D(2026, 6, 20));
        var all = new List<FsaChallenge> { c };
        Assert.Empty(FsaChallenges.CompletedByFlight(all, new[] { first }, first, D(2026, 6, 21)));
        Assert.Single(FsaChallenges.CompletedByFlight(all, new[] { first, second }, second, D(2026, 6, 21)));
        Assert.Empty(FsaChallenges.CompletedByFlight(all, new[] { first, second, third }, third, D(2026, 6, 21)));   // already done
    }

    // ---------------- flights for a challenge ----------------

    private static FsaRoute R(int id, string number, string dep, string arr, string types = "") =>
        new(id, number, dep, "", arr, "", 1000, 1200, 1, "", 0, 0, 0, types);

    private static readonly Dictionary<string, (double lat, double lon)> Pos = new()
    {
        ["EKCH"] = (55.6, 12.6), ["EFHK"] = (60.3, 24.9), ["EFRO"] = (66.6, 25.8), ["ESSA"] = (59.6, 17.9), ["EGLL"] = (51.5, -0.5), ["EFKT"] = (67.7, 24.8),
    };

    [Fact]
    public void Flights_from_where_you_are_come_first_then_connections_then_elsewhere()
    {
        var c = All().Single(x => x.Id == "christmas-run");
        var routes = new List<FsaRoute>
        {
            R(1, "BVI1", "EKCH", "EFHK"), R(2, "BVI2", "EFHK", "EFRO"), R(3, "BVI3", "ESSA", "EFKT"), R(4, "BVI4", "EKCH", "EGLL"), R(5, "BVI5", "EKCH", "ESSA"),
        };
        var o = FsaChallenges.Options(c, routes, "EKCH", i => Pos.TryGetValue(i, out var p) ? p : null, new HashSet<string>(), i => i);
        Assert.Equal(new[] { "BVI1", "BVI5", "BVI3", "BVI2" }, o.Select(x => x.Route.Number));
        Assert.Equal("BVI1: EKCH to EFHK, then BVI2 on to EFRO.", o[0].Line);
        Assert.Equal("BVI3: ESSA to EFKT, leaving from ESSA (you are moved there first).", o[2].Line);
    }

    [Fact]
    public void A_direct_flight_from_here_leads_and_visited_places_are_skipped()
    {
        var c = All().Single(x => x.Id == "nordic-five");
        var routes = new List<FsaRoute> { R(1, "BVI1", "EKCH", "EFHK"), R(2, "BVI2", "EKCH", "ESSA") };
        var o = FsaChallenges.Options(c, routes, "EKCH", i => Pos.TryGetValue(i, out var p) ? p : null, new HashSet<string> { "EFHK" }, i => i);
        Assert.Equal("BVI2: EKCH to ESSA, from where you are.", Assert.Single(o).Line);
    }

    [Fact]
    public void An_aircraft_challenge_keeps_routes_that_allow_that_type()
    {
        var c = All().Single(x => x.Id == "queen-of-the-skies");
        var routes = new List<FsaRoute> { R(1, "BVI1", "EKCH", "EGLL", "A320,A321"), R(2, "BVI2", "EKCH", "EFHK", "B744,B748"), R(3, "BVI3", "EKCH", "ESSA") };
        var o = FsaChallenges.Options(c, routes, "EKCH", i => Pos.TryGetValue(i, out var p) ? p : null, new HashSet<string>(), i => i);
        Assert.Equal(new[] { "BVI2", "BVI3" }, o.Select(x => x.Route.Number));   // no types listed: any aircraft may fly it
    }

    // ---------------- where ----------------

    [Theory]
    [InlineData("EKCH", "Europe")]
    [InlineData("BIKF", "Europe")]
    [InlineData("KJFK", "North America")]
    [InlineData("TNCM", "North America")]
    [InlineData("SBGL", "South America")]
    [InlineData("FAOR", "Africa")]
    [InlineData("GCLP", "Europe")]
    [InlineData("BKPR", "Europe")]
    [InlineData("OMDB", "Asia")]
    [InlineData("LLBG", "Asia")]
    [InlineData("RJTT", "Asia")]
    [InlineData("YSSY", "Oceania")]
    [InlineData("PHNL", "Oceania")]
    [InlineData("PANC", "North America")]
    [InlineData("UUEE", "Europe")]
    public void Continents(string icao, string continent) => Assert.Equal(continent, FsaChallenges.ContinentOf(icao));

    // ---------------- weights ----------------

    [Fact]
    public void The_weight_setting_overrides_the_account()
    {
        // the rule alone: the shared setting is not touched, so tests running alongside never see it change
        Assert.False(FsaWeight.Resolve("account", false));
        Assert.True(FsaWeight.Resolve("account", true));
        Assert.True(FsaWeight.Resolve("lbs", false));
        Assert.False(FsaWeight.Resolve("kg", true));
        Assert.True(FsaWeight.Resolve(null, true));
        Assert.Equal("2,205 pounds", FsaWeight.Text(1000, pounds: true));
    }
}
