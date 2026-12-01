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

    /// <summary>The fuel the plan has on board at the gate (SimBrief's plan_ramp), kilograms; 0 when not given.</summary>
    public double RampFuelKg { get; init; }

    /// <summary>SimBrief trimmed the cargo to keep the aircraft within its maximum zero fuel weight.</summary>
    public bool LimitedByMzfw { get; init; }

    /// <summary>The passengers' bags in the plan, kilograms (SimBrief counts them in its cargo; FS Airlines does not).</summary>
    public double BaggageKg { get; init; }

    /// <summary>The plan's estimated off-block, take-off, landing and on-block times (see <see cref="FsaPlanTimes"/>), or null.</summary>
    public FsaPlanTimes? Times { get; init; }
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
            // SimBrief's "cargo" is the bags AND the freight (measured 2026-12-01: 5,770 lb = 142 bags of 35 lb + 800 lb
            // freight_added); FS Airlines' cargo is freight only, its baggage a separate line, so the plan's cargo here is
            // the freight: freight_added, else cargo less the bags
            double bags = Num(weights, "bag_count") * Num(weights, "bag_weight");
            double cargo = Has(weights, "freight_added") ? Num(weights, "freight_added") : Math.Max(0, Num(weights, "cargo") - bags);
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
            // SimBrief trims the cargo when the load would pass the aircraft's maximum zero fuel weight (its remark
            // "PAYLOAD/CARGO LIMITED BY MZFW"): the plan's ZFW then sits on the maximum
            double estZfw = Num(weights, "est_zfw"), maxZfw = Num(weights, "max_zfw");
            bool atMzfw = maxZfw > 0 && estZfw >= maxZfw - (lbs ? 100 : 50);
            double ramp = Num(Obj(root, "fuel"), "plan_ramp");
            return (plan with { Times = PlanTimes(times), BaggageKg = Math.Round(lbs ? bags * 0.45359237 : bags), LimitedByMzfw = atMzfw,
                                RampFuelKg = Math.Round(lbs ? ramp * 0.45359237 : ramp) }, null);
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

    private static bool Has(JsonElement e, string name) => Str(e, name).Length > 0;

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

    /// <summary>
    /// The estimated times (est_out/off/on/in), each falling back to its scheduled twin, and the take-off and on-block
    /// times to off-block plus taxi out and landing plus taxi in. Null without an off-block and a landing or on-block.
    /// </summary>
    internal static FsaPlanTimes? PlanTimes(JsonElement times)
    {
        DateTime? T(string name) => Time(times, "est_" + name) ?? Time(times, "sched_" + name);
        var o = T("out");
        if (o is not { } outUtc) return null;
        var off = T("off") ?? outUtc.AddMinutes(Duration(Str(times, "taxi_out")));
        var on = T("on");
        var inn = T("in");
        if (on == null && inn == null) return null;
        on ??= inn!.Value.AddMinutes(-Duration(Str(times, "taxi_in")));
        inn ??= on.Value.AddMinutes(Duration(Str(times, "taxi_in")));
        if (!(outUtc <= off && off < on && on <= inn)) return null;
        return new FsaPlanTimes(outUtc, off, on.Value, inn.Value);
    }

    private static int Hhmm(DateTime? t) => t is { } v ? v.Hour * 100 + v.Minute : -1;

    /// <summary>"02:40:00" or "02:40" → 160.</summary>
    private static int Duration(string s)
    {
        var parts = s.Split(':');
        return parts.Length >= 2 && int.TryParse(parts[0], out int h) && int.TryParse(parts[1], out int m) ? h * 60 + m : 0;
    }
}
