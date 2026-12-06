using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>
/// The real-world routes file (<see cref="FsaRealWorldRoutes"/>): published by the nightly job on FSA Companion's
/// GitHub repository, downloaded at most twice a day into the data folder, and read from the copy kept there when
/// GitHub cannot be reached. None of FS Airlines' allowance; nothing about the pilot is sent.
/// </summary>
public sealed partial class FsAirlinesService
{
    public const string RealWorldUrl = "https://raw.githubusercontent.com/blindflightsimmer/fsa-companion/realworld-data/realworld-routes.json";
    private static readonly HttpClient RealWorldHttp = CreateRealWorldHttp();
    private static string RealWorldFile => Path.Combine(AppPaths.DataFolder, "realworld-routes.json");
    private Dictionary<string, FsaRealWorldRoute>? _realWorld;
    private DateTime _realWorldAt = DateTime.MinValue;

    private static HttpClient CreateRealWorldHttp()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("FSACompanion");
        return c;
    }

    private static bool ParsesToRoutes(string json)
    {
        try { return FsaRealWorldRoutes.Parse(json).Count > 0; }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
        { return false; }
    }

    /// <summary>Real-world routes by "DEP>ARR", or null when there is no file yet and GitHub cannot be reached.</summary>
    public async Task<Dictionary<string, FsaRealWorldRoute>?> RealWorldRoutesAsync()
    {
        if (_realWorld != null && DateTime.UtcNow - _realWorldAt < TimeSpan.FromHours(6)) return _realWorld;
        string? json = null;
        bool fresh = File.Exists(RealWorldFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(RealWorldFile) < TimeSpan.FromHours(12);
        if (!fresh)
        {
            try
            {
                using var r = await RealWorldHttp.GetAsync(RealWorldUrl);
                if (r.IsSuccessStatusCode)
                {
                    string got = await r.Content.ReadAsStringAsync();
                    // kept only when it parses to routes: a broken download must not replace the good file
                    // (it would count as fresh for 12 hours)
                    if (ParsesToRoutes(got)) { json = got; AtomicFile.Write(RealWorldFile, json); }
                    else Log.Info("realworld", "routes file: the download did not parse, the kept file stays");
                }
                else Log.Info("realworld", $"routes file: HTTP {(int)r.StatusCode}");
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
            {
                Log.Info("realworld", $"routes file: {ex.Message}");
            }
        }
        if (json == null && File.Exists(RealWorldFile))
            try { json = File.ReadAllText(RealWorldFile); } catch (IOException) { }
        if (json == null) return null;
        try
        {
            _realWorld = FsaRealWorldRoutes.Parse(json);
            _realWorldAt = DateTime.UtcNow;
            return _realWorld;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
        {
            Log.Info("realworld", $"routes file: {ex.Message}");
            return null;
        }
    }
}
