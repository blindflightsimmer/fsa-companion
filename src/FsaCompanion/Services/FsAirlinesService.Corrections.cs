using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>
/// Shared flight-time corrections (<see cref="FsaFlightTimes.ApplyShared"/>): a small file on FSA Companion's GitHub
/// repository, downloaded at start (at most every three hours) and kept in the data folder. None of FS Airlines'
/// allowance; nothing about the pilot is sent.
/// </summary>
public sealed partial class FsAirlinesService
{
    public const string CorrectionsUrl = "https://raw.githubusercontent.com/blindflightsimmer/fsa-companion/corrections-data/flight-corrections.json";
    private static string CorrectionsFile => Path.Combine(AppPaths.DataFolder, "flight-corrections.json");
    private Dictionary<int, int>? _corrections;

    private IReadOnlyDictionary<int, int> SharedCorrections()
    {
        if (_corrections != null) return _corrections;
        try { _corrections = File.Exists(CorrectionsFile) ? FsaFlightTimes.ParseShared(File.ReadAllText(CorrectionsFile)) : new(); }
        catch (IOException) { _corrections = new(); }
        return _corrections;
    }

    private async Task RefreshSharedCorrectionsAsync()
    {
        try
        {
            if (File.Exists(CorrectionsFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(CorrectionsFile) < TimeSpan.FromHours(3)) return;
            using var r = await RealWorldHttp.GetAsync(CorrectionsUrl).ConfigureAwait(false);
            if (!r.IsSuccessStatusCode) return;
            string json = await r.Content.ReadAsStringAsync().ConfigureAwait(false);
            var parsed = FsaFlightTimes.ParseShared(json);
            if (parsed.Count == 0 && !json.Contains("\"reports\"", StringComparison.Ordinal)) return;   // not the file: the kept one stands
            AtomicFile.Write(CorrectionsFile, json);
            _corrections = parsed;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            Log.Info("corrections", ex.Message);
        }
    }
}
