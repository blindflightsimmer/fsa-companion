using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>Manual: FSA_LIVE=1 FSA_FLEET_CSV=path makes ONE getAircraftList call and lists, for each "status" number
/// the API gives, the website export's status words for the same aircraft — what the numbers mean.</summary>
public class AircraftStatusLiveProbe(ITestOutputHelper output)
{
    [Fact]
    public async Task Map_status_numbers_to_words()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1" || Environment.GetEnvironmentVariable("FSA_FLEET_CSV") is not { Length: > 0 } csv) return;
        var api = new FsaApiClient(() => (FsaDefaults.VaId, FsaDefaults.ApiKey));
        var r = await api.GetAircraftListAsync();
        Assert.True(r.Ok, r.Explain());
        var words = FsaAircraftCsv.Parse(File.ReadAllText(csv)).ToDictionary(a => a.Id, a => a.StatusText);
        foreach (var g in r.Data!.GroupBy(a => a.Status).OrderBy(g => g.Key))
            output.WriteLine($"status {g.Key}: {g.Count()} aircraft; export says " +
                string.Join(", ", g.GroupBy(a => words.TryGetValue(a.Id, out var w) ? w : "(not in export)").Select(w => $"{w.Key} {w.Count()}")));
        output.WriteLine($"fleet ids present: {r.Data.Count(a => a.FleetId > 0)} of {r.Data.Count}");
    }
}
