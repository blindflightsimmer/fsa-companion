using System.Text.Json;

namespace FsaCompanion.Services;

/// <summary>One of the pilot's own filed flights, block time by FSA Companion's flight clock (off blocks to on blocks).</summary>
public sealed record FsaFlightTimeEntry(DateTime FiledUtc, string Flight, string Dep, string Arr, int BlockMinutes);

/// <summary>
/// The pilot's own block times, timed by FSA Companion's flight clock (<see cref="FsaFlightClock"/>: it stands still
/// while the simulator is paused in the air and ignores the simulator's clock when it jumps), kept on this computer.
/// FS Airlines' "hours" is the simulator's block-out to block-in clock, so a sim clock that jumps during a pause
/// turns into hours never flown: live 2026-12-07, EGLL-KLAX (BVI3485) blocked 11:41 to 22:24 UTC, 10 hours 43, was
/// filed as 16.1 hours. FSA Companion cannot change FS Airlines' figure (that would be a new website call), so where
/// it shows hours it puts the pilot's own flights at the time recorded here. Other pilots' flights keep FS Airlines'.
/// </summary>
public static class FsaFlightTimes
{
    public const int Kept = 1000;
    /// <summary>A report is the one recorded when it was filed within this long of the recording.</summary>
    public static readonly TimeSpan MatchWindow = TimeSpan.FromHours(3);

    public static List<FsaFlightTimeEntry> Add(IEnumerable<FsaFlightTimeEntry> record, FsaFlightTimeEntry e) =>
        new[] { e }.Concat(record).OrderByDescending(x => x.FiledUtc).Take(Kept).ToList();

    /// <summary>The flights with the pilot's own recorded block times in place of FS Airlines' hours. Each recording
    /// fits one report at most: same pilot, same airports, filed nearest in time and within <see cref="MatchWindow"/>.</summary>
    public static List<FsaAirlineFlight> Apply(IEnumerable<FsaAirlineFlight> flights, int myPilotId, IReadOnlyList<FsaFlightTimeEntry> record)
    {
        var list = flights.ToList();
        if (myPilotId <= 0 || record.Count == 0) return list;
        var used = new HashSet<int>();
        foreach (var e in record)
        {
            int best = -1;
            double bestGap = double.MaxValue;
            for (int i = 0; i < list.Count; i++)
            {
                var f = list[i];
                if (used.Contains(i) || f.PilotId != myPilotId || f.When is not { } w) continue;
                if (!string.Equals(f.Dep, e.Dep, StringComparison.OrdinalIgnoreCase) || !string.Equals(f.Arr, e.Arr, StringComparison.OrdinalIgnoreCase)) continue;
                double gap = Math.Abs((w - e.FiledUtc).TotalMinutes);
                if (gap <= MatchWindow.TotalMinutes && gap < bestGap) { best = i; bestGap = gap; }
            }
            if (best < 0) continue;
            used.Add(best);
            list[best] = list[best] with { Hours = e.BlockMinutes / 60.0 };
        }
        return list;
    }

    /// <summary>
    /// The airline's shared corrections (flight-corrections.json on FSA Companion's GitHub repository: report id and
    /// the block time really flown) applied to ANY pilot's flight, so every pilot's standings show the same hours for
    /// a flight FS Airlines filed too long. Applied before the pilot's own recordings, which then stand for their flights.
    /// </summary>
    public static List<FsaAirlineFlight> ApplyShared(IEnumerable<FsaAirlineFlight> flights, IReadOnlyDictionary<int, int> minutesByReportId)
    {
        var list = flights.ToList();
        if (minutesByReportId.Count == 0) return list;
        for (int i = 0; i < list.Count; i++)
            if (minutesByReportId.TryGetValue(list[i].Id, out int minutes) && minutes > 0) list[i] = list[i] with { Hours = minutes / 60.0 };
        return list;
    }

    /// <summary>{"reports":[{"id":4741568,"minutes":643}]} → report id to minutes; empty when it is not that.</summary>
    public static Dictionary<int, int> ParseShared(string json)
    {
        var map = new Dictionary<int, int>();
        try
        {
            using var d = JsonDocument.Parse(json);
            if (d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty("reports", out var rs) && rs.ValueKind == JsonValueKind.Array)
                foreach (var r in rs.EnumerateArray())
                    if (r.TryGetProperty("id", out var id) && id.TryGetInt32(out int rid) && r.TryGetProperty("minutes", out var m) && m.TryGetInt32(out int min) && min is > 0 and < 3000)
                        map[rid] = min;
        }
        catch (JsonException) { }
        return map;
    }

    public static List<FsaFlightTimeEntry> Load(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<List<FsaFlightTimeEntry>>(File.ReadAllText(path)) ?? new() : new(); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            FsaCompanion.Infrastructure.Log.Info("ontime", $"flight-times.json: {ex.Message}");
            return new();
        }
    }

    public static void Save(string path, IEnumerable<FsaFlightTimeEntry> record)
    {
        try { FsaCompanion.Infrastructure.AtomicFile.Write(path, JsonSerializer.Serialize(record)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            FsaCompanion.Infrastructure.Log.Info("ontime", $"flight-times.json: {ex.Message}");
        }
    }
}
