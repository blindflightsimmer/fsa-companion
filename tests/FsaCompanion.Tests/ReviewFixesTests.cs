using FsaCompanion.Infrastructure;
using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>The defects the 1 December 2026 review found, pinned so they stay fixed.</summary>
public class ReviewFixesTests
{
    private static FsaAirlineFlight F(string dep, string arr, int vs = -200, double nm = 500) =>
        new(1, 1, "P", "X", dep, arr, new DateTime(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc), "A320", 2, nm, 100, 0, 0, 0, 0, 100, vs);

    [Fact]
    public void A_challenges_file_with_nulls_or_bad_entries_never_throws()
    {
        var list = FsaChallenges.Parse("""
        [ { "id": "ok", "title": "OK", "goal": null, "period": null, "difficulty": null, "story": null, "task": null },
          { "id": null, "title": "No id" },
          { "id": "x", "title": null },
          { "id": "s", "title": "Season without dates", "period": "season" },
          { "id": "bad", "title": "Bad type", "goal": { "flights": "lots" } },
          "not even an object" ]
        """);
        var c = Assert.Single(list);
        Assert.Equal(("ok", "always", "medium", ""), (c.Id, c.Period, c.Difficulty, c.Task));
        Assert.NotNull(c.Goal);
        Assert.True(FsaChallenges.Progress(c, new[] { F("EGLL", "KJFK") with { When = FsaChallenges.LastingFrom.AddDays(1) } }, FsaChallenges.LastingFrom.AddDays(2)).Done);
    }

    [Theory]
    [InlineData("PHNL", "the United States")]
    [InlineData("PANC", "the United States")]
    [InlineData("TJSJ", "the United States")]
    [InlineData("KLAX", "the United States")]
    [InlineData("GCLP", "Spain")]
    [InlineData("WBSB", "Brunei")]
    [InlineData("WBKK", "Malaysia")]
    [InlineData("FMEE", "France")]
    [InlineData("FMMI", "Madagascar")]
    [InlineData("UTTT", "Uzbekistan")]
    [InlineData("UTDD", "Tajikistan")]
    [InlineData("FYWH", "Namibia")]
    [InlineData("FSIA", "the Seychelles")]
    public void Countries_count_one_per_country(string icao, string country) => Assert.Equal(country, FsaChallenges.CountryForCount(icao));

    [Fact]
    public void Hawaii_is_domestic_and_three_us_states_are_one_country()
    {
        Assert.True(FsaChallenges.Qualifies(new() { Domestic = true, DepartCountries = new[] { "United States" } }, F("KLAX", "PHNL")));
        var stamps = new FsaChallenge { Id = "p", Title = "P", Period = "always", Goal = new() { DistinctCountries = 3 } };
        Assert.False(FsaChallenges.Progress(stamps, new[] { F("KSEA", "KLAX"), F("KLAX", "PHNL"), F("PHNL", "PANC") }, DateTime.UtcNow).Done);
    }

    [Fact]
    public void Under_means_under()
    {
        Assert.False(FsaChallenges.Qualifies(new() { MaxLandingFpm = 100 }, F("A", "B", vs: -100)));
        Assert.True(FsaChallenges.Qualifies(new() { MaxLandingFpm = 100 }, F("A", "B", vs: -99)));
        Assert.False(FsaChallenges.Qualifies(new() { MaxDistanceNm = 250 }, F("A", "B", nm: 250)));
    }

    [Fact]
    public void Greek_summer_goes_only_to_airports_with_an_ils()
    {
        var c = FsAirlinesService.BuiltInChallenges().Single(x => x.Id == "greek-island-hopper");
        Assert.Equal("Greek Summer", c.Title);
        Assert.Equal(new[] { "LGAV", "LGTS", "LGRP", "LGSA", "LGKL", "LGPZ" }, c.Goal.Arrive);   // checked against the navdata's ILS
        Assert.DoesNotContain(FsAirlinesService.BuiltInChallenges(), x => x.Id == "the-rock");   // Gibraltar: no ILS
    }

    [Fact]
    public void A_country_counting_challenge_offers_countries_not_yet_visited()
    {
        var c = new FsaChallenge { Id = "c", Title = "C", Period = "always", Goal = new() { DistinctCountries = 3 } };
        var routes = new List<FsaRoute>
        {
            new(1, "R1", "EKCH", "", "EKBI", "", 1000, 1200, 1, "", 0, 0, 0, ""),   // Denmark again
            new(2, "R2", "EKCH", "", "ESSA", "", 1000, 1200, 1, "", 0, 0, 0, ""),   // Sweden
        };
        var o = FsaChallenges.Options(c, routes, "EKCH", _ => null, new HashSet<string> { "EKCH" }, i => i);
        Assert.Equal("R2", Assert.Single(o).Route.Number);
    }

    [Fact]
    public void A_long_notam_with_no_spaces_is_cut_without_throwing()
    {
        var n = new FsaNotam("EKCH", "1", "QMXLC", "Taxiway", "Closed", new string('X', 400), null, null, false, "", false);
        string line = FsaNotams.Line(n, null, DateTime.UtcNow);
        Assert.Contains("the rest is in your SimBrief briefing", line);
    }

    [Fact]
    public void A_file_is_written_whole()
    {
        string path = Path.Combine(Path.GetTempPath(), $"atomic-{Guid.NewGuid():N}.json");
        try
        {
            AtomicFile.Write(path, "one");
            AtomicFile.Write(path, "two");
            Assert.Equal("two", File.ReadAllText(path));
            Assert.False(File.Exists(path + ".tmp"));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void A_heavy_add_on_is_not_told_to_load_a_negative_payload()
    {
        var i = new FsaReadyInputs("B738", "Boeing 737-800 (B738)", "B738", 0.2, "EGLL", 9000, 9000, 45000, 43000, 70000, 79000)
            { SimEmptyKg = 45000, ExpectedDowKg = 41000 };
        string advice = FsaReadyCheck.ZfwCause(i, 2000);
        Assert.DoesNotContain("-", advice.Replace("zero-fuel", ""));
        Assert.Contains("the difference is the aircraft", advice);
    }
}
