using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>
/// Today's missions (<see cref="FsaMissions"/>): the file the daily Missions job publishes on FSA Companion's GitHub
/// repository, downloaded at most every three hours into the data folder and read from the copy kept there when
/// GitHub cannot be reached. None of FS Airlines' allowance; nothing about the pilot is sent.
/// </summary>
public sealed partial class FsAirlinesService
{
    public const string MissionsUrl = "https://raw.githubusercontent.com/blindflightsimmer/fsa-companion/missions-data/missions.json";
    private static string MissionsFile => Path.Combine(AppPaths.DataFolder, "missions.json");
    private static string MissionsSaidFile => Path.Combine(AppPaths.DataFolder, "missions-said.txt");
    private List<FsaMission>? _missions;
    private DateTime _missionsAt = DateTime.MinValue;

    private static List<FsaMission>? TryParseMissions(string json)
    {
        try { return FsaMissions.Parse(json, DateTime.UtcNow); }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
        { return null; }
    }

    /// <summary>Today's missions; an empty list when there are none today or the file cannot be had.</summary>
    public async Task<List<FsaMission>> MissionsAsync()
    {
        if (_missions != null && DateTime.UtcNow - _missionsAt < TimeSpan.FromHours(1)) return _missions;
        string? json = null;
        bool fresh = File.Exists(MissionsFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(MissionsFile) < TimeSpan.FromHours(3);
        if (!fresh)
        {
            try
            {
                using var r = await RealWorldHttp.GetAsync(MissionsUrl);
                if (r.IsSuccessStatusCode)
                {
                    string got = await r.Content.ReadAsStringAsync();
                    if (TryParseMissions(got) != null) { json = got; AtomicFile.Write(MissionsFile, json); }   // a broken download never replaces the kept file
                }
                else Log.Info("missions", $"missions file: HTTP {(int)r.StatusCode}");
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
            {
                Log.Info("missions", $"missions file: {ex.Message}");
            }
        }
        if (json == null && File.Exists(MissionsFile))
            try { json = File.ReadAllText(MissionsFile); } catch (IOException) { }
        _missions = (json == null ? null : TryParseMissions(json)) ?? new List<FsaMission>();
        _missionsAt = DateTime.UtcNow;
        return _missions;
    }

    /// <summary>True once a day (UTC): the first time today's missions are there to be told about.</summary>
    public static bool MissionsNotSaidToday(string firstMissionId)
    {
        try
        {
            if (File.Exists(MissionsSaidFile) && File.ReadAllText(MissionsSaidFile).Trim() == firstMissionId) return false;
            AtomicFile.Write(MissionsSaidFile, firstMissionId);
            return true;
        }
        catch (IOException) { return false; }
    }
}
