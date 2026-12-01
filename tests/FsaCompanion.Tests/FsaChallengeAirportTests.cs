using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaChallengeAirportTests
{
    private static List<FsaChallenge> All() => FsAirlinesService.BuiltInChallenges();

    [Fact]
    public void Every_short_runway_flag_names_an_airport_of_its_challenge()
    {
        foreach (var c in All().Where(c => c.SmallOnly != null))
        {
            var places = (c.Goal.Arrive ?? Array.Empty<string>()).Concat(c.Goal.Between?.SelectMany(x => x) ?? Array.Empty<string>()).ToHashSet();
            foreach (var a in c.SmallOnly!) Assert.True(places.Contains(a), $"{c.Id}: {a} is flagged but not in the goal");
        }
    }

    [Fact]
    public void London_city_is_back_with_its_short_runway_note_and_the_igs_airports_are_gone()
    {
        var tricky = All().Single(c => c.Id == "tricky-approaches");
        Assert.Contains("EGLC", tricky.Goal.Arrive!);
        Assert.True(tricky.IsSmallOnly("EGLC"));
        Assert.DoesNotContain("LSZA", tricky.Goal.Arrive!);   // Lugano: an IGS, not an ILS
        Assert.DoesNotContain("LSGS", tricky.Goal.Arrive!);   // Sion: an IGS too
        Assert.Equal("Short runways, only for small aircraft such as the 737-600, A318, A319, A220 or E-jets: EGLC, EKVG.", tricky.SmallOnlyNote(i => i));
    }

    [Fact]
    public void A_flight_to_a_short_runway_says_so()
    {
        var c = All().Single(x => x.Id == "strawberries-and-cream");
        var routes = new List<FsaRoute> { new(1, "BVI1", "EIDW", "", "EGLC", "", 1000, 1200, 1, "", 0, 0, 0, "") };
        var o = FsaChallenges.Options(c, routes, "EIDW", _ => null, new HashSet<string>(), i => i);
        Assert.Equal("BVI1: EIDW to EGLC, from where you are. Short runway: small aircraft only.", Assert.Single(o).Line);
    }

    [Fact]
    public void The_great_long_hauls_are_single_nonstop_flights()
    {
        var sunrise = All().Single(c => c.Id == "project-sunrise");
        var t = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
        FsaAirlineFlight F(string d, string a) => new(1, 1, "P", "QF1", d, a, t, "A35K", 21, 9190, 230, 0, 0, 0, 0, 100, -150);
        Assert.True(FsaChallenges.Progress(sunrise, new[] { F("EGLL", "YSSY") }, t.AddHours(1)).Done);
        Assert.True(FsaChallenges.Progress(sunrise, new[] { F("YSSY", "KJFK") }, t.AddHours(1)).Done);
        Assert.False(FsaChallenges.Progress(sunrise, new[] { F("YSSY", "WSSS"), F("WSSS", "EGLL") }, t.AddHours(1)).Done);   // a stop is not nonstop
        foreach (var id in new[] { "longest-flight", "kangaroo-route", "kia-ora-new-york", "desert-to-down-under", "texas-to-melbourne", "over-the-pole", "africa-to-america", "concorde-holiday", "seventeen-hours" })
            Assert.Contains(All(), c => c.Id == id);
    }
}
