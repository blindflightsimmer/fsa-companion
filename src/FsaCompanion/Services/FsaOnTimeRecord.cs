using System.Text.Json;

namespace FsaCompanion.Services;

/// <summary>One filed flight's arrival against its SimBrief plan (minutes late; negative is early).</summary>
public sealed record FsaOnTimeEntry(DateTime DateUtc, string Flight, string Dep, string Arr, int LateMinutes)
{
    /// <summary>The delay reason the pilot gave in ACARS, or null.</summary>
    public string? Reason { get; init; }
}

/// <summary>
/// The pilot's own on-time record: FSA Companion's, not FS Airlines' (which knows nothing of the SimBrief plan), so
/// it is kept on this computer beside the settings, one entry per filed flight that had a plan. Said in the debrief
/// ("6 of your last 10 arrivals on time, 3 in a row") and listed in My career. On time is the usual airline measure:
/// on blocks no more than 15 minutes after the plan.
/// </summary>
public static class FsaOnTimeRecord
{
    public const int Window = 10, Kept = 200;

    public static bool OnTime(FsaOnTimeEntry e) => e.LateMinutes <= FsaOnTime.OnTimeMinutes;

    /// <summary>The entries with this flight added, newest first, at most <see cref="Kept"/>.</summary>
    public static List<FsaOnTimeEntry> Add(IEnumerable<FsaOnTimeEntry> record, FsaOnTimeEntry e) =>
        new[] { e }.Concat(record).OrderByDescending(x => x.DateUtc).Take(Kept).ToList();

    /// <summary>Arrivals on time running back from the newest.</summary>
    public static int Streak(IReadOnlyList<FsaOnTimeEntry> newestFirst) => newestFirst.TakeWhile(OnTime).Count();

    /// <summary>
    /// The debrief's line after a flight: "That is 3 on-time arrivals in a row, and 6 of your last 10." / "Your first
    /// on-time arrival recorded." / "6 of your last 10 arrivals were on time." Null with no record.
    /// </summary>
    public static string? AfterFlight(IReadOnlyList<FsaOnTimeEntry> newestFirst)
    {
        if (newestFirst.Count == 0) return null;
        var last = newestFirst.Take(Window).ToList();
        int onTime = last.Count(OnTime), streak = Streak(newestFirst);
        string ofLast = last.Count == 1 ? "" : $"{onTime} of your last {last.Count}";
        if (newestFirst.Count == 1) return OnTime(newestFirst[0]) ? "Your first on-time arrival recorded." : null;
        if (streak >= 2) return $"That is {streak} on-time arrivals in a row, and {ofLast}.";
        return $"{char.ToUpperInvariant(ofLast[0])}{ofLast[1..]} arrivals were on time.";
    }

    /// <summary>My career's lines: the share on time, the average, the streak, the best and the worst.</summary>
    public static List<string> CareerLines(IReadOnlyList<FsaOnTimeEntry> newestFirst)
    {
        if (newestFirst.Count == 0)
            return new List<string> { "On-time arrivals: none recorded yet. FSA Companion keeps them for flights with a SimBrief plan." };
        var last = newestFirst.Take(Window).ToList();
        double avg = last.Average(e => e.LateMinutes);
        var l = new List<string>
        {
            $"On-time arrivals: {last.Count(OnTime)} of your last {last.Count} (on blocks within {FsaOnTime.OnTimeMinutes} minutes of your SimBrief plan)",
            Math.Abs(avg) < 2.5 ? "Average arrival: right on time" : $"Average arrival: {FsaOnTime.Span((int)Math.Round(Math.Abs(avg)))} {(avg > 0 ? "late" : "early")}",
        };
        if (Streak(newestFirst) >= 2) l.Add($"On-time streak: {Streak(newestFirst)} in a row");
        // the delay reason given most often, once it has been given twice: a pattern worth knowing
        var reasons = newestFirst.Where(e => !string.IsNullOrWhiteSpace(e.Reason)).GroupBy(e => e.Reason!).OrderByDescending(g => g.Count()).FirstOrDefault();
        if (reasons is { } top && top.Count() >= 2)
            l.Add($"Most common delay reason you gave: {top.Key} ({top.Count()} times)");
        if (newestFirst.Count >= 3)
        {
            var best = newestFirst.MinBy(e => Math.Abs(e.LateMinutes))!;
            l.Add($"Closest to the plan: {best.Flight}, {best.Dep} to {best.Arr}, {FsaOnTime.Delay(best.LateMinutes)}");
        }
        return l;
    }

    public static List<FsaOnTimeEntry> Load(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<List<FsaOnTimeEntry>>(File.ReadAllText(path)) ?? new() : new(); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            FsaCompanion.Infrastructure.Log.Info("ontime", $"ontime-record.json: {ex.Message}");
            return new();
        }
    }

    public static void Save(string path, IEnumerable<FsaOnTimeEntry> record)
    {
        try { FsaCompanion.Infrastructure.AtomicFile.Write(path, JsonSerializer.Serialize(record)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            FsaCompanion.Infrastructure.Log.Info("ontime", $"ontime-record.json: {ex.Message}");
        }
    }
}
