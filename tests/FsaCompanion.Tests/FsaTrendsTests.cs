using FsaCompanion.Services;
using Xunit;

namespace FsaCompanion.Tests;

public class FsaTrendsTests
{
    private static List<FsaAirlineFlight> Flights(int[] landings, double[]? ratings = null) =>
        landings.Select((vs, i) => new FsaAirlineFlight(i + 1, 7, "P", "BVI" + i, "EGBB", "LFPG", new DateTime(2026, 11, 1).AddDays(i),
            "A320", 1, 300, 100, 0, 0, 0, 0, ratings?[i] ?? 95, vs)).ToList();

    [Fact]
    public void Softer_landings_are_told_on_the_flight_where_the_change_first_shows()
    {
        var f = Flights(new[] { -300, -300, -300, -300, -300, -300, -150, -150, -150, -150 });
        // after 10 flights: last five average 180, the five before 300: a change of 120 (40 percent)
        var news = FsaTrends.News(f, f[^1]);
        Assert.Single(news);
        Assert.StartsWith("Your landings are getting softer: an average of 180 feet per minute", news[0]);
    }

    [Fact]
    public void It_is_not_repeated_on_the_next_flight()
    {
        var f = Flights(new[] { -300, -300, -300, -300, -300, -300, -150, -150, -150, -150, -150 });
        Assert.Empty(FsaTrends.News(f, f[^1]));
    }

    [Fact]
    public void Firmer_landings_and_slipping_ratings_are_told_too()
    {
        var f = Flights(new[] { -150, -150, -150, -150, -150, -150, -150, -400, -400, -400 },
            new double[] { 98, 98, 98, 98, 98, 98, 98, 80, 80, 80 });
        var news = FsaTrends.News(f, f[^1]);
        Assert.Contains(news, n => n.StartsWith("Your landings have been getting firmer"));
        Assert.Contains(news, n => n.StartsWith("Your FS Airlines ratings have slipped"));
    }

    [Fact]
    public void Small_changes_and_short_records_say_nothing()
    {
        var steady = Flights(new[] { -200, -210, -190, -220, -200, -180, -190, -170, -200, -185 });
        Assert.Empty(FsaTrends.News(steady, steady[^1]));
        var few = Flights(new[] { -400, -400, -400, -100, -100, -100 });
        Assert.Empty(FsaTrends.News(few, few[^1]));
    }
}
