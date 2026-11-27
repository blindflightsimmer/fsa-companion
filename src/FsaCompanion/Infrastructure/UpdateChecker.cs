using System.Net.Http;
using System.Text.Json;

namespace FsaCompanion.Infrastructure;

/// <summary>
/// Asks GitHub for the latest FSA Companion release. One anonymous request (no account, nothing about the pilot
/// sent), at start-up and from Help, Check for updates. A failure — offline, GitHub down, rate-limited — is
/// silent at start-up and reported only when the pilot asked.
/// </summary>
public static class UpdateChecker
{
    public const string LatestReleaseApi = "https://api.github.com/repos/blindflightsimmer/fsa-companion/releases/latest";
    public const string ReleasesPage = "https://github.com/blindflightsimmer/fsa-companion/releases/latest";

    public sealed record Result(bool Ok, string Latest, bool Newer, string Error);

    public static async Task<Result> CheckAsync(CancellationToken ct = default)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("FSACompanion/" + AppPaths.Version);   // GitHub requires one
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            using var resp = await http.GetAsync(LatestReleaseApi, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return new(false, "", false, $"GitHub answered {(int)resp.StatusCode}");
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            string tag = doc.RootElement.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            string latest = tag.TrimStart('v', 'V');
            return new(true, latest, IsNewer(latest, AppPaths.Version), "");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            Log.Debug("Update", $"check failed: {ex.Message}");
            return new(false, "", false, "Could not reach GitHub");
        }
    }

    /// <summary>True when <paramref name="latest"/> ("1.0.10") is a higher version than <paramref name="current"/>
    /// ("1.0.9"), comparing numerically; anything unparseable is never "newer".</summary>
    public static bool IsNewer(string latest, string current) =>
        Version.TryParse(Normalise(latest), out var l) && Version.TryParse(Normalise(current), out var c) && l > c;

    private static string Normalise(string v)
    {
        v = v.Trim().TrimStart('v', 'V');
        int dash = v.IndexOfAny(new[] { '-', '+' });
        if (dash >= 0) v = v[..dash];
        return v.Count(ch => ch == '.') == 0 ? v + ".0" : v;
    }
}
