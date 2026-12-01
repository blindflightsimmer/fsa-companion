using System.Reflection;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>
/// The airline challenges (<see cref="FsaChallenges"/>): the list built into the program (data/challenges.json),
/// with the copy on FSA Companion's GitHub laid over it, downloaded at most twice a day (so a new challenge needs no
/// release). Progress and who completed what come from the airline's logbook and the pilot's own flights, which
/// the app reads anyway: no extra FS Airlines requests.
/// </summary>
public sealed partial class FsAirlinesService
{
    public const string ChallengesUrl = "https://raw.githubusercontent.com/blindflightsimmer/fsa-companion/main/data/challenges.json";
    private static string ChallengesFile => Path.Combine(AppPaths.DataFolder, "challenges.json");
    private List<FsaChallenge>? _challenges;

    /// <summary>When the last report was filed: the challenge list reads the pilot's flights again after it.</summary>
    public DateTime LastReportFiledUtc { get; private set; } = DateTime.MinValue;
    private DateTime _challengesAt = DateTime.MinValue;

    /// <summary>The built-in challenges (never fails: the file is part of the program).</summary>
    public static List<FsaChallenge> BuiltInChallenges()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("challenges.json");
        if (s == null) return new();
        using var r = new StreamReader(s);
        return FsaChallenges.Parse(r.ReadToEnd());
    }

    /// <summary>Every challenge: the built-in list with GitHub's newer copy laid over it.</summary>
    public async Task<List<FsaChallenge>> ChallengesAsync()
    {
        try { return await ChallengesCoreAsync(); }
        catch (Exception ex)
        {
            // never let a bad copy break the list (or the news after a flight): the built-in list always works
            Log.Warn("challenges", ex.Message);
            return _challenges ??= BuiltInChallenges();
        }
    }

    private async Task<List<FsaChallenge>> ChallengesCoreAsync()
    {
        if (_challenges != null && DateTime.UtcNow - _challengesAt < TimeSpan.FromHours(6)) return _challenges;
        string? json = null;
        bool fresh = File.Exists(ChallengesFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(ChallengesFile) < TimeSpan.FromHours(12);
        if (!fresh)
        {
            try
            {
                using var r = await RealWorldHttp.GetAsync(ChallengesUrl);
                if (r.IsSuccessStatusCode)
                {
                    json = await r.Content.ReadAsStringAsync();
                    // only a list that reads is kept: a broken edit on GitHub must not empty everyone's challenges
                    if (FsaChallenges.Parse(json).Count > 0) File.WriteAllText(ChallengesFile, json);
                    else { Log.Info("challenges", "the GitHub copy does not read; keeping the last one"); json = null; }
                }
                else Log.Info("challenges", $"HTTP {(int)r.StatusCode}");
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
            {
                Log.Info("challenges", ex.Message);
            }
        }
        if (json == null && File.Exists(ChallengesFile))
            try { json = File.ReadAllText(ChallengesFile); } catch (IOException) { }
        _challenges = FsaChallenges.Merge(BuiltInChallenges(), json == null ? null : FsaChallenges.Parse(json));
        _challengesAt = DateTime.UtcNow;
        return _challenges;
    }

    /// <summary>The airline's logbook (shared with the competition and the Airline tab, so usually already read).</summary>
    public async Task<List<FsaAirlineFlight>?> AirlineLogAsync()
    {
        var r = await Api.GetAirlineFlightsAsync(FsaApiClient.AirlineLogCount);
        return r.Ok ? r.Data : null;
    }

    /// <summary>The sentence for another pilot's challenges completed by this flight: "Gus Pacleb has completed the
    /// Christmas Run challenge."; null when none.</summary>
    public async Task<string?> ChallengeNewsAsync(IReadOnlyList<FsaAirlineFlight> airline, FsaAirlineFlight flight)
    {
        try
        {
            var mine = airline.Where(f => f.PilotId == flight.PilotId).ToList();
            if (mine.All(f => f.Id != flight.Id)) mine.Add(flight);
            // only where the airline's logbook reaches back to the challenge's start: the any-time challenges, and any
            // window older than the logbook, cannot be told apart from a pilot doing it again (a false "has completed")
            DateTime? oldest = airline.Where(f => f.When != null).Select(f => f.When!.Value).DefaultIfEmpty().Min();
            var counted = (await ChallengesAsync()).Where(c => !c.Period.Equals("always", StringComparison.OrdinalIgnoreCase)
                && flight.When is { } w && FsaChallenges.Window(c, w) is { } win && oldest is { } o && o <= win.from).ToList();
            var done = FsaChallenges.CompletedByFlight(counted, mine, flight, DateTime.UtcNow);
            if (done.Count == 0) return null;
            string titles = FsaCompetition.Names(done.Select(c => c.Title).ToList());
            return $"{flight.Pilot} has completed the {titles} challenge{(done.Count == 1 ? "" : "s")}.";
        }
        catch (Exception ex) { Log.Info("challenges", ex.Message); return null; }
    }
}
