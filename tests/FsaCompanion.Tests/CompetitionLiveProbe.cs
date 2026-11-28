using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>
/// Manual: FSA_LIVE=1 runs the friendly-competition sentences against the airline's real flight log (the key from
/// fsa_api_key.txt beside the .slnx), printing what a pilot would hear. Skipped otherwise, and in CI.
/// </summary>
public class CompetitionLiveProbe(ITestOutputHelper output)
{
    [Fact]
    public async Task Print_the_competition_from_the_real_log()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1") return;
        string? dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "fsa_api_key.txt"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        string key = File.ReadAllText(Path.Combine(dir!, "fsa_api_key.txt")).Trim();
        var api = new FsaApiClient(() => (FsaDefaults.VaId, key));
        var now = DateTime.UtcNow;
        var airline = (await api.GetAirlineFlightsAsync(2000)).Data!;
        output.WriteLine($"{airline.Count} airline flights, oldest {airline.Min(f => f.When):d MMM yyyy}");
        output.WriteLine("Recap: " + FsaCompetition.Recap(airline, now));
        output.WriteLine("Goal: " + FsaCompetition.WeeklyGoal(airline, now));
        var (from, to) = FsaLeaderboard.Period(0, now);
        var view = FsaLeaderboard.Build(airline, from, to, 0, "this week");
        foreach (var a in view.Awards) output.WriteLine("Award: " + a);
        // the busiest pilot this year stands in for "me"
        int pilot = airline.GroupBy(f => f.PilotId).OrderByDescending(g => g.Count()).First().Key;
        var history = (await api.GetPilotFlightsAsync(pilot, 5000)).Data!;
        output.WriteLine($"Pilot {pilot}: {history.Count} flights");
        foreach (var r in FsaCompetition.Records(history)) output.WriteLine("Record: " + r);
        var (weeks, flown) = FsaCompetition.WeekStreak(history.Where(f => f.When != null).Select(f => f.When!.Value), now);
        output.WriteLine($"Streak: {weeks} weeks, flown this week: {flown} -> {FsaCompetition.StreakLine(weeks, flown)}");
        var latest = history[0];
        foreach (var n in FsaCompetition.FlightNews(airline, history, latest, latest.When!.Value.AddMinutes(5), s => s))
            output.WriteLine("News for their latest flight: " + n);
    }
}
