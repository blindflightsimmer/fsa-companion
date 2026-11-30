using System.Net.Http;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>
/// METARs from the US Aviation Weather Center's public service (aviationweather.gov, no key, worldwide; read
/// 2026-11-30: "METAR EGLL 300020Z ..."), so weather costs none of the FS Airlines allowance. Kept 10 minutes per
/// airport. Null when it could not be reached or has no report for the airport; the caller may then ask FS Airlines.
/// </summary>
public static class PublicMetar
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly Dictionary<string, (DateTime at, string? metar)> Kept = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The service failed: not asked again for two minutes (FS Airlines answers meanwhile), so a pilot never
    /// waits for its timeout twice in a row.</summary>
    private static DateTime _downUntil = DateTime.MinValue;

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd($"FSACompanion/{AppPaths.Version}");
        return c;
    }

    public static async Task<string?> GetAsync(string icao)
    {
        icao = icao.Trim().ToUpperInvariant();
        if (icao.Length != 4) return null;
        lock (Kept) if (Kept.TryGetValue(icao, out var k) && DateTime.UtcNow - k.at < TimeSpan.FromMinutes(10)) return k.metar;
        if (DateTime.UtcNow < _downUntil) return null;
        try
        {
            string text = await Http.GetStringAsync($"https://aviationweather.gov/api/data/metar?ids={Uri.EscapeDataString(icao)}&format=raw");
            string? metar = Parse(text, icao);
            lock (Kept) Kept[icao] = (DateTime.UtcNow, metar);
            return metar;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Log.Info("weather", $"public METAR {icao}: {ex.Message}");
            _downUntil = DateTime.UtcNow.AddMinutes(2);
            return null;
        }
    }

    /// <summary>The report for <paramref name="icao"/> from the service's raw answer, without the leading
    /// "METAR"/"SPECI" word (FS Airlines' METARs start at the airport code).</summary>
    public static string? Parse(string text, string icao)
    {
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith("METAR ", StringComparison.Ordinal)) line = line[6..];
            else if (line.StartsWith("SPECI ", StringComparison.Ordinal)) line = line[6..];
            if (line.StartsWith(icao + " ", StringComparison.OrdinalIgnoreCase)) return line;
        }
        return null;
    }
}
