using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class GuidedChallengeTests
{
    private static List<FsaChallenge> All() => FsAirlinesService.BuiltInChallenges();
    private static FsaRoute R(string number, string dep, string arr) => new(1, number, dep, "", arr, "", 1000, 1200, 1, "", 0, 0, 0, "");

    [Fact]
    public void A_route_challenge_offers_every_way_round_from_here_first()
    {
        var legs = FsaChallenges.Legs(All().Single(c => c.Id == "project-sunrise"), new HashSet<string>(), "EGLL");
        Assert.Equal(4, legs.Count);
        Assert.Equal(new FsaChallengeLeg("EGLL", "YSSY"), legs[0]);
        Assert.Contains(new FsaChallengeLeg("YSSY", "KJFK"), legs);
    }

    [Fact]
    public void A_list_challenge_offers_the_places_still_to_visit_and_not_where_you_are()
    {
        var c = All().Single(x => x.Id == "nordic-five");
        var legs = FsaChallenges.Legs(c, new HashSet<string> { "ESSA" }, "EKCH");
        Assert.Equal(new[] { "ENGM", "EFHK", "BIKF" }, legs.Select(l => l.Arr));
        Assert.All(legs, l => Assert.Null(l.Dep));
    }

    [Fact]
    public void A_challenge_not_about_named_places_has_no_legs()
    {
        Assert.Empty(FsaChallenges.Legs(All().Single(c => c.Id == "seventeen-hours"), new HashSet<string>(), "EKCH"));
        Assert.Empty(FsaChallenges.Legs(All().Single(c => c.Id == "africa-explorer"), new HashSet<string>(), "EKCH"));
    }

    [Fact]
    public void The_tour_follows_the_schedule_and_says_where_a_charter_is_needed()
    {
        var c = All().Single(x => x.Id == "nordic-five");
        var pos = new Dictionary<string, (double, double)> { ["EKCH"] = (55.6, 12.6), ["ENGM"] = (60.2, 11.1), ["ESSA"] = (59.6, 17.9), ["EFHK"] = (60.3, 24.9), ["BIKF"] = (64.0, -22.6) };
        var routes = new List<FsaRoute> { R("BVI1", "EKCH", "ENGM"), R("BVI2", "ENGM", "ESSA"), R("BVI3", "ESSA", "EFHK") };
        string tour = FsaChallenges.Tour(c, routes, "EKCH", new HashSet<string>(), i => pos.TryGetValue(i, out var p) ? p : null, i => i)!;
        Assert.Equal("Suggested order: EKCH to ENGM (BVI1), then ENGM to ESSA (BVI2), then ESSA to EFHK (BVI3), then EFHK to BIKF (no scheduled flight: a charter), then BIKF to EKCH (no scheduled flight: a charter).", tour);
        Assert.Null(FsaChallenges.Tour(All().Single(x => x.Id == "christmas-run"), routes, "EKCH", new HashSet<string>(), _ => null, i => i));   // one place: no order
    }

    [Fact]
    public void A_place_counts_for_a_country_or_continent_challenge()
    {
        var africa = All().Single(c => c.Id == "africa-explorer").Goal;
        Assert.True(FsaChallenges.PlaceQualifies(africa, "EGLL", "FAOR"));
        Assert.False(FsaChallenges.PlaceQualifies(africa, "EGLL", "LFPG"));
    }

    [Fact]
    public void Event_timing_says_whether_you_land_during_it()
    {
        var now = new DateTime(2026, 12, 1, 15, 0, 0, DateTimeKind.Utc);
        var start = new DateTime(2026, 12, 1, 18, 0, 0, DateTimeKind.Utc);
        var end = new DateTime(2026, 12, 1, 22, 0, 0, DateTimeKind.Utc);
        Assert.Equal((0, "you would land about 19:45 UTC, during the event"), VatsimFlights.EventTiming(now, 240, start, end, into: true));
        Assert.Equal((1, "you would land about 16:45 UTC, about 1 hour before the event starts"), VatsimFlights.EventTiming(now, 60, start, end, into: true));
        Assert.Equal((2, "you would land about 00:45 UTC, after the event ends at 22:00 UTC"), VatsimFlights.EventTiming(now, 540, start, end, into: true));
        Assert.Equal(1, VatsimFlights.EventTiming(now, 540, start, end, into: false)!.Value.rank);   // leaving now: before a fly-out starts
        Assert.Null(VatsimFlights.EventTiming(now, 0, start, end, into: true));
        Assert.Contains("2 days before", VatsimFlights.EventTiming(now, 60, start.AddDays(2), end.AddDays(2), into: true)!.Value.words);
    }
}
