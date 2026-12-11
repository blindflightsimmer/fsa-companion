using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>Where and when a wind is wanted (the time is UTC).</summary>
public sealed record WindPoint(double Lat, double Lon, DateTime WhenUtc);

/// <summary>The forecast wind at a point at the cruise level: direction true, blowing from; knots; the air
/// temperature in Celsius. The position and time are the ones asked for.</summary>
public sealed record WindAloft(double Lat, double Lon, DateTime WhenUtc, double DirFromTrue, double Kts, double TempC);

/// <summary>The forecast at the surface for one hour: wind (true, blowing from; knots), gusts, whether the hour has a
/// thunderstorm, snow or freezing rain or drizzle, the visibility in metres and the temperature in Celsius. Gusts,
/// visibility and temperature are null when the forecast does not give them.</summary>
public sealed record SurfaceForecast(int WindDirFromTrue, int WindKts, int? GustKts, bool Thunder, bool Snow, bool FreezingRain,
    int? VisibilityMetres, double? TempC);

/// <summary>
/// Forecast winds from Open-Meteo's public service (api.open-meteo.com, no key; the American GFS model), so the
/// briefing costs none of the FS Airlines allowance. EVERY LOCATION in a request counts as one call against the
/// service's limit (600 a minute, 5,000 an hour, 10,000 a day), so a request carries at most
/// <see cref="MaxPoints"/> points, answers are kept for an hour, and after a refusal (HTTP 429) or any failure the
/// service is not asked again for ten minutes. Null when it could not be reached or gave nothing usable.
/// </summary>
public static class OpenMeteoWinds
{
    /// <summary>The data is CC BY 4.0: the window showing it must show this.</summary>
    public const string Attribution = "Wind forecast by Open-Meteo.com";
    /// <summary>The most points one winds-aloft request carries; more are thinned evenly to this many.</summary>
    public const int MaxPoints = 20;

    /// <summary>The pressure levels the service has winds for, hectopascals, lowest level first.</summary>
    public static readonly IReadOnlyList<int> LevelsHpa = [500, 400, 350, 300, 275, 250, 225, 200, 175, 150];

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly HttpClient Http = CreateClient();
    private static readonly Dictionary<string, (DateTime at, IReadOnlyList<WindAloft> winds)> KeptAloft = new();
    private static readonly Dictionary<string, (DateTime at, SurfaceForecast? forecast)> KeptSurface = new();
    private static readonly TimeSpan Keep = TimeSpan.FromHours(1), BackOff = TimeSpan.FromMinutes(10);
    private static DateTime _downUntil = DateTime.MinValue;

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd($"FSACompanion/{AppPaths.Version}");
        return c;
    }

    /// <summary>
    /// The winds at the cruise level for these points, each at the forecast hour nearest its own time, in ONE request.
    /// More than <see cref="MaxPoints"/> points are thinned evenly to that many. A point the forecast has nothing for
    /// is left out, so match the answers by position. Null when the service cannot be asked or fails.
    /// </summary>
    public static async Task<IReadOnlyList<WindAloft>?> AloftAsync(IReadOnlyList<WindPoint> points, int cruiseFt)
    {
        points = Thin(points, MaxPoints);
        if (points.Count == 0 || cruiseFt <= 0) return null;
        var levels = LevelsFor(cruiseFt);
        string url = AloftUrl(points, levels);
        string key = AloftKey(points, levels, cruiseFt);
        lock (KeptAloft) if (KeptAloft.TryGetValue(key, out var k) && DateTime.UtcNow - k.at < Keep) return k.winds;
        if (await GetAsync(url, "winds aloft") is not { } json) return null;
        try
        {
            var winds = ParseAloft(json, points, cruiseFt);
            if (winds == null) return null;
            lock (KeptAloft) KeptAloft[key] = (DateTime.UtcNow, winds);
            return winds;
        }
        catch (JsonException ex)
        {
            Log.Info("weather", $"Open-Meteo winds aloft: {ex.Message}");
            return null;
        }
    }

    /// <summary>The surface forecast at a place for the hour nearest <paramref name="hourUtc"/> (for an airport with
    /// no TAF). Null when the service cannot be asked, fails, or has no wind for that hour.</summary>
    public static async Task<SurfaceForecast?> SurfaceAsync(double lat, double lon, DateTime hourUtc)
    {
        string key = string.Create(Inv, $"{lat:0.00},{lon:0.00},{Hour(hourUtc)}");
        lock (KeptSurface) if (KeptSurface.TryGetValue(key, out var k) && DateTime.UtcNow - k.at < Keep) return k.forecast;
        if (await GetAsync(SurfaceUrl(lat, lon, hourUtc), "surface forecast") is not { } json) return null;
        try
        {
            var forecast = ParseSurface(json, hourUtc);
            lock (KeptSurface) KeptSurface[key] = (DateTime.UtcNow, forecast);
            return forecast;
        }
        catch (JsonException ex)
        {
            Log.Info("weather", $"Open-Meteo surface forecast: {ex.Message}");
            return null;
        }
    }

    private static async Task<string?> GetAsync(string url, string what)
    {
        if (DateTime.UtcNow < _downUntil) return null;
        try
        {
            using var response = await Http.GetAsync(url);
            if (!response.IsSuccessStatusCode)
            {
                Log.Info("weather", $"Open-Meteo {what}: HTTP {(int)response.StatusCode}");
                var wait = response.Headers.RetryAfter?.Delta is { } d && d > BackOff ? d : BackOff;
                _downUntil = DateTime.UtcNow + wait;
                return null;
            }
            return await response.Content.ReadAsStringAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Log.Info("weather", $"Open-Meteo {what}: {ex.Message}");
            _downUntil = DateTime.UtcNow + BackOff;
            return null;
        }
    }

    // ---------------- pure ----------------

    /// <summary>At most <paramref name="max"/> of the points, evenly spread, the first and last kept.</summary>
    public static IReadOnlyList<WindPoint> Thin(IReadOnlyList<WindPoint> points, int max)
    {
        if (points.Count <= max) return points;
        var kept = new List<WindPoint>();
        for (int k = 0; k < max; k++) kept.Add(points[max == 1 ? 0 : (int)Math.Round((double)k * (points.Count - 1) / (max - 1))]);
        return kept;
    }

    /// <summary>The two pressure levels either side of a cruise level (standard atmosphere), the lower level first;
    /// one level when the cruise level is on it or outside the levels the service has.</summary>
    public static IReadOnlyList<int> LevelsFor(int cruiseFt)
    {
        double p = FsaRouteWinds.PressureHpa(cruiseFt);
        if (p >= LevelsHpa[0]) return [LevelsHpa[0]];
        if (p <= LevelsHpa[^1]) return [LevelsHpa[^1]];
        for (int i = 1; i < LevelsHpa.Count; i++)
        {
            if (Math.Abs(p - LevelsHpa[i]) < 0.5) return [LevelsHpa[i]];
            if (p > LevelsHpa[i]) return Math.Abs(p - LevelsHpa[i - 1]) < 0.5 ? [LevelsHpa[i - 1]] : [LevelsHpa[i - 1], LevelsHpa[i]];
        }
        return [LevelsHpa[^1]];
    }

    /// <summary>The forecast hour nearest a time, as the service writes it: "2026-12-12T00:00".</summary>
    public static string Hour(DateTime utc) =>
        new DateTime(utc.Year, utc.Month, utc.Day, utc.Hour, 0, 0, DateTimeKind.Utc).AddHours(utc.Minute >= 30 ? 1 : 0).ToString("yyyy-MM-dd'T'HH:mm", Inv);

    /// <summary>The winds-aloft request for these points and levels, covering the hours the points span.</summary>
    public static string AloftUrl(IReadOnlyList<WindPoint> points, IReadOnlyList<int> levelsHpa)
    {
        string lats = string.Join(",", points.Select(p => p.Lat.ToString("0.00", Inv)));
        string lons = string.Join(",", points.Select(p => p.Lon.ToString("0.00", Inv)));
        string vars = string.Join(",", levelsHpa.Select(l => $"wind_speed_{l}hPa,wind_direction_{l}hPa,temperature_{l}hPa"));
        var hours = points.Select(p => Hour(p.WhenUtc)).OrderBy(h => h, StringComparer.Ordinal).ToList();
        return $"https://api.open-meteo.com/v1/gfs?latitude={lats}&longitude={lons}&hourly={vars}&wind_speed_unit=kn&timezone=GMT&start_hour={hours[0]}&end_hour={hours[^1]}";
    }

    /// <summary>The surface request for one place and hour.</summary>
    public static string SurfaceUrl(double lat, double lon, DateTime hourUtc)
    {
        string h = Hour(hourUtc);
        return string.Create(Inv, $"https://api.open-meteo.com/v1/forecast?latitude={lat:0.00}&longitude={lon:0.00}&hourly=wind_speed_10m,wind_direction_10m,wind_gusts_10m,weather_code,snowfall,visibility,temperature_2m,precipitation&wind_speed_unit=kn&models=gfs_seamless&timezone=GMT&start_hour={h}&end_hour={h}");
    }

    private static string AloftKey(IReadOnlyList<WindPoint> points, IReadOnlyList<int> levels, int cruiseFt) =>
        string.Join(";", points.Select(p => string.Create(Inv, $"{p.Lat:0.00},{p.Lon:0.00},{Hour(p.WhenUtc)}"))) + "|" + string.Join(",", levels) + "|" + cruiseFt.ToString(Inv);

    /// <summary>
    /// The service's winds-aloft answer for these points (one object for one point, an array in the order asked for
    /// several), each read at the hour nearest its own time and brought to the cruise level between whichever
    /// pressure levels the answer carries (linear in the logarithm of pressure, on the wind's components). A point
    /// whose hour is missing or whose values are null is left out. Null when the answer is not for these points.
    /// </summary>
    public static IReadOnlyList<WindAloft>? ParseAloft(string json, IReadOnlyList<WindPoint> points, int cruiseFt)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var places = root.ValueKind == JsonValueKind.Array ? root.EnumerateArray().ToList()
            : root.ValueKind == JsonValueKind.Object ? [root] : [];
        if (places.Count != points.Count || places.Count == 0) return null;
        double target = FsaRouteWinds.PressureHpa(cruiseFt);
        var winds = new List<WindAloft>();
        for (int i = 0; i < points.Count; i++)
        {
            if (places[i].ValueKind != JsonValueKind.Object || !places[i].TryGetProperty("hourly", out var hourly)) continue;
            int at = Index(hourly, Hour(points[i].WhenUtc));
            if (at < 0) continue;
            var levels = new List<(int hpa, double dir, double kts, double temp)>();
            foreach (int l in LevelsHpa)
                if (Value(hourly, $"wind_speed_{l}hPa", at) is { } kts && Value(hourly, $"wind_direction_{l}hPa", at) is { } dir)
                    levels.Add((l, dir, kts, Value(hourly, $"temperature_{l}hPa", at) ?? double.NaN));
            if (levels.Count == 0) continue;
            // the level at or below the cruise level (higher pressure) and the one at or above it
            var below = levels.Where(l => l.hpa >= target).DefaultIfEmpty(levels[0]).Last();
            var above = levels.Where(l => l.hpa <= target).DefaultIfEmpty(levels[^1]).First();
            var (d, k) = FsaRouteWinds.Interpolate(below.hpa, below.dir, below.kts, above.hpa, above.dir, above.kts, target);
            double f = FsaRouteWinds.Fraction(below.hpa, above.hpa, target);
            double temp = double.IsNaN(below.temp) ? above.temp : double.IsNaN(above.temp) ? below.temp : below.temp + (above.temp - below.temp) * f;
            if (double.IsNaN(temp)) temp = FsaRouteWinds.IsaTempC(cruiseFt);
            winds.Add(new WindAloft(points[i].Lat, points[i].Lon, points[i].WhenUtc, d, k, temp));
        }
        return winds;
    }

    /// <summary>The service's surface answer at the hour nearest <paramref name="hourUtc"/>; null when that hour is
    /// missing or has no wind.</summary>
    public static SurfaceForecast? ParseSurface(string json, DateTime hourUtc)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Array) root = root.GetArrayLength() > 0 ? root[0] : default;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("hourly", out var hourly)) return null;
        int at = Index(hourly, Hour(hourUtc));
        if (at < 0) return null;
        if (Value(hourly, "wind_speed_10m", at) is not { } kts || Value(hourly, "wind_direction_10m", at) is not { } dir) return null;
        int code = Value(hourly, "weather_code", at) is { } c ? (int)Math.Round(c) : -1;
        double snowfall = Value(hourly, "snowfall", at) ?? 0;
        return new SurfaceForecast((int)Math.Round(dir) % 360, (int)Math.Round(kts),
            Value(hourly, "wind_gusts_10m", at) is { } g ? (int)Math.Round(g) : null,
            IsThunder(code), IsSnow(code) || snowfall > 0, IsFreezingRain(code),
            Value(hourly, "visibility", at) is { } v ? (int)Math.Round(v) : null,
            Value(hourly, "temperature_2m", at));
    }

    /// <summary>Weather code 95, 96 or 99: a thunderstorm.</summary>
    public static bool IsThunder(int weatherCode) => weatherCode is 95 or 96 or 99;

    /// <summary>Weather code 71 to 77, 85 or 86: snow.</summary>
    public static bool IsSnow(int weatherCode) => weatherCode is (>= 71 and <= 77) or 85 or 86;

    /// <summary>Weather code 56, 57, 66 or 67: freezing drizzle or freezing rain.</summary>
    public static bool IsFreezingRain(int weatherCode) => weatherCode is 56 or 57 or 66 or 67;

    private static int Index(JsonElement hourly, string hour)
    {
        if (!hourly.TryGetProperty("time", out var time) || time.ValueKind != JsonValueKind.Array) return -1;
        int i = 0;
        foreach (var t in time.EnumerateArray())
        {
            if (t.ValueKind == JsonValueKind.String && t.GetString() == hour) return i;
            i++;
        }
        return -1;
    }

    private static double? Value(JsonElement hourly, string name, int at)
    {
        if (!hourly.TryGetProperty(name, out var a) || a.ValueKind != JsonValueKind.Array || at >= a.GetArrayLength()) return null;
        var v = a[at];
        return v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
    }
}
