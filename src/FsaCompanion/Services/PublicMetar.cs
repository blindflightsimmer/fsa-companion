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

    private static readonly Dictionary<string, (DateTime at, string? taf)> KeptTaf = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The airport's latest TAF from the same service (kept 30 minutes), as one line; null when there is none
    /// or the service cannot be reached.</summary>
    public static async Task<string?> GetTafAsync(string icao)
    {
        icao = icao.Trim().ToUpperInvariant();
        if (icao.Length != 4) return null;
        lock (KeptTaf) if (KeptTaf.TryGetValue(icao, out var k) && DateTime.UtcNow - k.at < TimeSpan.FromMinutes(30)) return k.taf;
        if (DateTime.UtcNow < _downUntil) return null;
        try
        {
            string text = await Http.GetStringAsync($"https://aviationweather.gov/api/data/taf?ids={Uri.EscapeDataString(icao)}&format=raw");
            string? taf = ParseTaf(text, icao);
            lock (KeptTaf) KeptTaf[icao] = (DateTime.UtcNow, taf);
            return taf;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Log.Info("weather", $"public TAF {icao}: {ex.Message}");
            return null;
        }
    }

    private static readonly Dictionary<string, (DateTime at, FsaTaf? taf)> KeptDecoded = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The latest TAF of several airports, decoded into periods, in ONE request (the service's JSON form; kept 30
    /// minutes per airport). An airport with no TAF comes back null, and so does every airport asked for when the
    /// service cannot be reached (then not asked again for two minutes). HTTP 204 or an empty body means no data.
    /// </summary>
    public static async Task<Dictionary<string, FsaTaf?>> GetTafsDecodedAsync(IEnumerable<string> icaos)
    {
        var result = new Dictionary<string, FsaTaf?>(StringComparer.OrdinalIgnoreCase);
        var ask = new List<string>();
        foreach (var raw in icaos)
        {
            string icao = raw.Trim().ToUpperInvariant();
            if (icao.Length != 4 || result.ContainsKey(icao)) continue;
            lock (KeptDecoded)
            {
                if (KeptDecoded.TryGetValue(icao, out var k) && DateTime.UtcNow - k.at < TimeSpan.FromMinutes(30)) { result[icao] = k.taf; continue; }
            }
            result[icao] = null;
            ask.Add(icao);
        }
        if (ask.Count == 0 || DateTime.UtcNow < _downUntil) return result;
        try
        {
            using var response = await Http.GetAsync($"https://aviationweather.gov/api/data/taf?ids={Uri.EscapeDataString(string.Join(",", ask))}&format=json");
            response.EnsureSuccessStatusCode();
            string text = response.StatusCode == System.Net.HttpStatusCode.NoContent ? "" : await response.Content.ReadAsStringAsync();
            var found = ParseTafsDecoded(text);
            foreach (var icao in ask)
            {
                found.TryGetValue(icao, out var taf);
                result[icao] = taf;
                lock (KeptDecoded) KeptDecoded[icao] = (DateTime.UtcNow, taf);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            Log.Info("weather", $"public decoded TAFs {string.Join(",", ask)}: {ex.Message}");
            _downUntil = DateTime.UtcNow.AddMinutes(2);
        }
        return result;
    }

    /// <summary>The service's JSON answer as one decoded TAF per airport (the first, which is the latest, when an
    /// airport appears twice); empty for an empty body.</summary>
    public static Dictionary<string, FsaTaf> ParseTafsDecoded(string json)
    {
        var found = new Dictionary<string, FsaTaf>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json)) return found;
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array) return found;
        foreach (var item in doc.RootElement.EnumerateArray())
            if (FsaTaf.Parse(item) is { } taf) found.TryAdd(taf.Icao, taf);
        return found;
    }

    private static (DateTime at, List<FsaSigmet> list)? _sigmets;

    /// <summary>Every SIGMET in force, international and US, from the same service (kept 15 minutes); null when the
    /// service cannot be reached.</summary>
    public static async Task<List<FsaSigmet>?> GetSigmetsAsync()
    {
        if (_sigmets is { } k && DateTime.UtcNow - k.at < TimeSpan.FromMinutes(15)) return k.list;
        try
        {
            var list = new List<FsaSigmet>();
            using (var doc = System.Text.Json.JsonDocument.Parse(await Http.GetStringAsync("https://aviationweather.gov/api/data/isigmet?format=json")))
                list.AddRange(FsaSigmets.ParseInternational(doc.RootElement));
            using (var doc = System.Text.Json.JsonDocument.Parse(await Http.GetStringAsync("https://aviationweather.gov/api/data/airsigmet?format=json&type=sigmet")))
                list.AddRange(FsaSigmets.ParseUs(doc.RootElement));
            _sigmets = (DateTime.UtcNow, list);
            return list;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            Log.Info("weather", $"SIGMETs: {ex.Message}");
            return null;
        }
    }

    /// <summary>The TAF for this airport in the service's answer, its lines joined; null when there is none.</summary>
    public static string? ParseTaf(string text, string icao)
    {
        string joined = string.Join(" ", text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
        int at = joined.IndexOf("TAF ", StringComparison.Ordinal);
        if (at < 0 || !joined.Contains(" " + icao.ToUpperInvariant() + " ", StringComparison.OrdinalIgnoreCase)) return null;
        int next = joined.IndexOf(" TAF ", at + 4, StringComparison.Ordinal);
        return (next > 0 ? joined[at..next] : joined[at..]).Trim();
    }

    /// <summary>
    /// Several airports in ONE request (the service takes a comma-separated list): the diversion helper weighs up to
    /// eight alternates at once, and eight requests in a row were refused after the fourth (2026-11-30). Kept answers
    /// are used first; an airport the service has no report for comes back null.
    /// </summary>
    public static async Task<Dictionary<string, string?>> GetManyAsync(IEnumerable<string> icaos)
    {
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var ask = new List<string>();
        foreach (var raw in icaos)
        {
            string icao = raw.Trim().ToUpperInvariant();
            if (icao.Length != 4 || result.ContainsKey(icao)) continue;
            lock (Kept)
            {
                if (Kept.TryGetValue(icao, out var k) && DateTime.UtcNow - k.at < TimeSpan.FromMinutes(10)) { result[icao] = k.metar; continue; }
            }
            result[icao] = null;
            ask.Add(icao);
        }
        if (ask.Count == 0 || DateTime.UtcNow < _downUntil) return result;
        try
        {
            string text = await Http.GetStringAsync($"https://aviationweather.gov/api/data/metar?ids={Uri.EscapeDataString(string.Join(",", ask))}&format=raw");
            foreach (var icao in ask)
            {
                string? metar = Parse(text, icao);
                result[icao] = metar;
                lock (Kept) Kept[icao] = (DateTime.UtcNow, metar);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Log.Info("weather", $"public METARs {string.Join(",", ask)}: {ex.Message}");
            _downUntil = DateTime.UtcNow.AddMinutes(2);
        }
        return result;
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
