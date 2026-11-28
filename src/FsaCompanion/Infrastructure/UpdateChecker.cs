using System.Net.Http;
using System.Text.Json;

namespace FsaCompanion.Infrastructure;

/// <summary>
/// Asks GitHub for the latest FSA Companion release. One anonymous request (no account, nothing about the pilot
/// sent), at start-up and from Help, Check for updates. A failure — offline, GitHub down, rate-limited — is
/// silent at start-up and reported only when the pilot asked. The release's zip (the asset the release workflow
/// attaches, "FSACompanion-vX.Y.Z.zip") is what <see cref="AutoUpdater"/> installs.
/// </summary>
public static class UpdateChecker
{
    public const string LatestReleaseApi = "https://api.github.com/repos/blindflightsimmer/fsa-companion/releases/latest";
    public const string ReleasesPage = "https://github.com/blindflightsimmer/fsa-companion/releases/latest";

    /// <param name="ZipUrl">The release zip's download address, or empty when the release has none.</param>
    /// <param name="Sha256">The zip's SHA-256 as GitHub reports it (lower-case hex), or empty when it does not.</param>
    public sealed record Result(bool Ok, string Latest, bool Newer, string Error, string ZipUrl = "", string Sha256 = "", long ZipBytes = 0);

    public static async Task<Result> CheckAsync(CancellationToken ct = default)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("FSACompanion/" + AppPaths.Version);   // GitHub requires one
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            using var resp = await http.GetAsync(LatestReleaseApi, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return new(false, "", false, $"GitHub answered {(int)resp.StatusCode}");
            return ParseRelease(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false), AppPaths.Version);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            Log.Debug("Update", $"check failed: {ex.Message}");
            return new(false, "", false, "Could not reach GitHub");
        }
    }

    /// <summary>Pure: GitHub's latest-release answer → the version, whether it is newer, and its zip.</summary>
    public static Result ParseRelease(string json, string currentVersion)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
        string latest = tag.TrimStart('v', 'V');
        string url = "", sha = "";
        long size = 0;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            foreach (var a in assets.EnumerateArray())
            {
                string name = a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                if (!name.StartsWith("FSACompanion", StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                url = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() ?? "" : "";
                if (a.TryGetProperty("size", out var s) && s.TryGetInt64(out long bytes)) size = bytes;
                // GitHub reports "digest": "sha256:<hex>" for release assets
                string digest = a.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() ?? "" : "";
                if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) sha = digest[7..].Trim().ToLowerInvariant();
                break;
            }
        if (!url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) url = "";   // only GitHub's own download address
        return new(true, latest, IsNewer(latest, currentVersion), "", url, sha, size);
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
