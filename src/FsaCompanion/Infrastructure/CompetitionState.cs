using System.Text.Json;

namespace FsaCompanion.Infrastructure;

/// <summary>
/// What the friendly competition remembers between runs (<c>%APPDATA%\FSACompanion\competition.json</c>): the week
/// whose recap was last spoken (so the Monday recap is said once a week), and who was behind the pilot in the
/// standings the last time they looked (so the next start can say who passed them). Best-effort: a missing or
/// broken file just means nothing remembered.
/// </summary>
public sealed class CompetitionState
{
    public string? RecapWeek { get; set; }
    public string? SnapshotWeek { get; set; }
    public List<int> BehindMe { get; set; } = new();

    private static string FilePath => Path.Combine(AppPaths.DataFolder, "competition.json");

    public static CompetitionState Load()
    {
        try
        {
            return File.Exists(FilePath) ? JsonSerializer.Deserialize<CompetitionState>(File.ReadAllText(FilePath)) ?? new() : new();
        }
        catch (Exception ex)
        {
            Log.Warn("Competition", $"state: {ex.Message}");
            return new();
        }
    }

    public void Save()
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(this)); }
        catch (Exception ex) { Log.Warn("Competition", $"state save: {ex.Message}"); }
    }
}
