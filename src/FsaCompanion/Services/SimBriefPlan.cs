using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>
/// The pilot's latest SimBrief plan, the fields booking and adding a route need. Times are UTC, as HHMM like the
/// FS Airlines schedule (-1 when the plan has none). Cargo is in kilograms whatever the plan's units.
/// </summary>
public sealed record SimBriefPlan(
    string Airline, string FlightNumber, string Origin, string Destination, string Route,
    string AircraftIcao, string AircraftName, string Registration,
    int DepTimeUtc, int ArrTimeUtc, int BlockMinutes, int Passengers, double CargoKg,
    int DistanceNm, int CruiseAltitudeFt, DateTime? GeneratedUtc)
{
    /// <summary>"BVI2DW": the airline code and the flight number together, or empty.</summary>
    public string Callsign => (Airline + FlightNumber).Trim();
}

/// <summary>
/// Reads the latest plan of a SimBrief user (the public xml.fetcher.php, json=v2, which needs only the username;
/// measured 2026-11-28). Pure parsing in <see cref="Parse"/>; one anonymous request in <see cref="FetchAsync"/>.
/// </summary>
public static class SimBriefPlans
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("FSACompanion");
        return c;
    }

    public static async Task<(SimBriefPlan? plan, string? error)> FetchAsync(string username, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(username))
            return (null, "Enter your SimBrief username in Settings, on the FS Airlines tab");
        try
        {
            string url = "https://www.simbrief.com/api/xml.fetcher.php?json=v2&username=" + Uri.EscapeDataString(username.Trim());
            using var r = await Http.GetAsync(url, ct).ConfigureAwait(false);
            string body = await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return Parse(body);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Log.Warn("simbrief", $"fetch: {ex.Message}");
            return (null, "SimBrief could not be reached");
        }
    }

    /// <summary>The plan in a json=v2 answer, or SimBrief's own reason ("Error: Unknown UserID") when there is none.</summary>
    public static (SimBriefPlan? plan, string? error) Parse(string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException) { return (null, "SimBrief sent something that is not a flight plan"); }
        using (doc)
        {
            var root = doc.RootElement;
            string status = Str(Obj(root, "fetch"), "status");
            if (!status.Equals("Success", StringComparison.OrdinalIgnoreCase))
            {
                string reason = status.Length > 0 ? status : "No plan found";
                if (reason.Contains("Unknown UserID", StringComparison.OrdinalIgnoreCase) || reason.Contains("username", StringComparison.OrdinalIgnoreCase))
                    reason = "SimBrief does not know that username, or it has no plans yet";
                return (null, reason);
            }
            var general = Obj(root, "general");
            var times = Obj(root, "times");
            var weights = Obj(root, "weights");
            var aircraft = Obj(root, "aircraft");
            var p = Obj(root, "params");
            bool lbs = Str(p, "units").StartsWith("lb", StringComparison.OrdinalIgnoreCase);
            double cargo = Num(weights, "cargo");
            DateTime? outUtc = Time(times, "sched_out"), inUtc = Time(times, "sched_in");
            int block = outUtc is { } o && inUtc is { } i && i > o ? (int)Math.Round((i - o).TotalMinutes) : Duration(Str(times, "sched_block"));
            var plan = new SimBriefPlan(
                Str(general, "icao_airline").ToUpperInvariant(), Str(general, "flight_number").ToUpperInvariant(),
                Str(Obj(root, "origin"), "icao_code").ToUpperInvariant(), Str(Obj(root, "destination"), "icao_code").ToUpperInvariant(),
                Str(general, "route"),
                Str(aircraft, "icaocode").ToUpperInvariant(), Str(aircraft, "name"), Str(aircraft, "reg"),
                Hhmm(outUtc), Hhmm(inUtc), block,
                (int)Num(weights, "pax_count"), Math.Round(lbs ? cargo * 0.45359237 : cargo),
                (int)Num(general, "route_distance"), (int)Num(general, "initial_altitude"),
                Time(p, "time_generated"));
            if (plan.Origin.Length == 0 || plan.Destination.Length == 0) return (null, "The SimBrief plan has no departure or destination");
            return (plan, null);
        }
    }

    private static JsonElement Obj(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : default;

    private static string Str(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return "";
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString()?.Trim() ?? "",
            JsonValueKind.Number => v.GetRawText(),
            _ => "",   // SimBrief writes an empty field as {} in JSON
        };
    }

    private static double Num(JsonElement e, string name) =>
        double.TryParse(Str(e, name), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : 0;

    /// <summary>A SimBrief time: Unix seconds (the XML-era form) or ISO 8601 ("2026-11-23T20:25:00Z", json=v2).</summary>
    internal static DateTime? Time(JsonElement e, string name)
    {
        string s = Str(e, name);
        if (s.Length == 0) return null;
        if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long unix) && unix > 100000)
            return DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime;
        return DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t.UtcDateTime : null;
    }

    private static int Hhmm(DateTime? t) => t is { } v ? v.Hour * 100 + v.Minute : -1;

    /// <summary>"02:40:00" or "02:40" → 160.</summary>
    private static int Duration(string s)
    {
        var parts = s.Split(':');
        return parts.Length >= 2 && int.TryParse(parts[0], out int h) && int.TryParse(parts[1], out int m) ? h * 60 + m : 0;
    }
}
