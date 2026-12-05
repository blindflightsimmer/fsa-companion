using System.Globalization;
using System.Text.Json;

namespace FsaCompanion.Services;

/// <summary>
/// The pilot's own landing-conditions record: FSA Companion's, from its own recording of each landing (FS Airlines
/// knows nothing of the wind or the light), so it is kept on this computer beside the settings. The strongest
/// crosswind landed, with where and when, and the landings made at night. A new strongest crosswind and the night
/// landings worth a word go into the debrief's "Your milestones"; the totals are listed in My career.
/// </summary>
public sealed record FsaLandingRecord
{
    /// <summary>A crosswind under this is no record worth telling (whole knots).</summary>
    public const int MinRecordKts = 5;

    public int StrongestCrosswindKts { get; init; }
    public string StrongestAirport { get; init; } = "";
    public DateTime? StrongestDateUtc { get; init; }
    /// <summary>Landings whose crosswind was known, and whose light was known: what the two figures are out of.</summary>
    public int WindLandings { get; init; }
    public int LightLandings { get; init; }
    public int NightLandings { get; init; }
    /// <summary>The last landing counted (its touchdown), so one landing is never counted twice.</summary>
    public long LastTouchdownTicks { get; init; }

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly int[] NightMilestones = { 10, 25, 50, 100, 250, 500, 1000 };

    /// <summary>
    /// The record with this landing added, and what it is worth saying in the debrief's "Your milestones": a new
    /// strongest crosswind (whole knots, at least <see cref="MinRecordKts"/>), the first night landing and the round
    /// numbers after it. A landing already counted, or one the recording knew nothing about, changes nothing.
    /// </summary>
    public static (FsaLandingRecord record, List<string> news) Add(FsaLandingRecord record, LandingFacts f, string airport)
    {
        var news = new List<string>();
        if (f.TouchdownUtc.Ticks == record.LastTouchdownTicks || (f.CrosswindKts == null && f.Night == null)) return (record, news);
        var r = record with { LastTouchdownTicks = f.TouchdownUtc.Ticks };
        if (f.CrosswindKts is double cross)
        {
            int kts = (int)Math.Round(cross, MidpointRounding.AwayFromZero);
            r = r with { WindLandings = r.WindLandings + 1 };
            if (kts >= MinRecordKts && kts > r.StrongestCrosswindKts)
            {
                news.Add(r.StrongestCrosswindKts == 0
                    ? $"Your first crosswind landing on record: {kts.ToString(Inv)} knots, at {airport}."
                    : $"Your strongest crosswind landing yet: {kts.ToString(Inv)} knots, at {airport}.");
                r = r with { StrongestCrosswindKts = kts, StrongestAirport = airport, StrongestDateUtc = f.TouchdownUtc };
            }
        }
        if (f.Night is bool night)
        {
            r = r with { LightLandings = r.LightLandings + 1, NightLandings = r.NightLandings + (night ? 1 : 0) };
            if (night && r.NightLandings == 1) news.Add("Your first night landing on record.");
            else if (night && NightMilestones.Contains(r.NightLandings)) news.Add($"That is {r.NightLandings.ToString(Inv)} night landings.");
        }
        return (r, news);
    }

    /// <summary>My career's lines.</summary>
    public List<string> CareerLines()
    {
        if (WindLandings == 0 && LightLandings == 0)
            return new List<string> { "Landing conditions: none recorded yet. FSA Companion keeps your strongest crosswind landing and your night landings from its own recording of each flight." };
        var l = new List<string>();
        if (StrongestCrosswindKts > 0)
            l.Add($"Strongest crosswind landed: {StrongestCrosswindKts.ToString(Inv)} knots, at {StrongestAirport}"
                  + (StrongestDateUtc is { } d ? $" on {d.ToString("d MMMM yyyy", Inv)}" : ""));
        else if (WindLandings > 0)
            l.Add($"Strongest crosswind landed: none of {MinRecordKts} knots or more yet");
        if (LightLandings > 0)
            l.Add($"Night landings: {NightLandings.ToString(Inv)} of {LightLandings.ToString(Inv)} landings recorded");
        return l;
    }

    public static FsaLandingRecord Load(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<FsaLandingRecord>(File.ReadAllText(path)) ?? new() : new(); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            FsaCompanion.Infrastructure.Log.Info("landings", $"landing-record.json: {ex.Message}");
            return new();
        }
    }

    public static void Save(string path, FsaLandingRecord record)
    {
        try { FsaCompanion.Infrastructure.AtomicFile.Write(path, JsonSerializer.Serialize(record)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            FsaCompanion.Infrastructure.Log.Info("landings", $"landing-record.json: {ex.Message}");
        }
    }
}
