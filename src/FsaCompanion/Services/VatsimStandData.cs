using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>
/// VATSIM's public data, no sign-in and no key: the live feed of every connected pilot (positions, refreshed by
/// VATSIM every 15 seconds; ~2 MB), and for UK airports VATSIM UK's stand system (UKCP), which says per stand
/// whether it is available, occupied, assigned or blocked, and which stand it has assigned to a callsign. Each
/// answer is kept briefly so a recheck does not download again. A failure answers null and is logged; the caller
/// says VATSIM could not be checked rather than calling a stand free.
/// </summary>
public sealed class VatsimStandData
{
    public const string FeedUrl = "https://data.vatsim.net/v3/vatsim-data.json";
    public const string UkBase = "https://ukcp.vatsim.uk/api/";

    private static readonly TimeSpan FeedTtl = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan UkTtl = TimeSpan.FromSeconds(60);

    private readonly HttpClient _http;
    private (DateTime at, List<VatsimPilot>? pilots) _feed;
    private readonly Dictionary<string, (DateTime at, List<UkStand>? stands)> _uk = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (DateTime at, UkAssignment? a)> _assign = new(StringComparer.OrdinalIgnoreCase);

    public VatsimStandData(HttpClient? http = null)
    {
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        if (http == null) _http.DefaultRequestHeaders.UserAgent.ParseAdd($"FSACompanion/{AppPaths.Version}");
    }

    /// <summary>Every connected pilot, or null when VATSIM could not be reached.</summary>
    public async Task<List<VatsimPilot>?> PilotsAsync()
    {
        if (_feed.pilots != null && DateTime.UtcNow - _feed.at < FeedTtl) return _feed.pilots;
        try
        {
            using var stream = await _http.GetStreamAsync(FeedUrl);
            var pilots = await ParsePilotsAsync(stream);
            _feed = (DateTime.UtcNow, pilots);
            return pilots;
        }
        catch (Exception ex)
        {
            Log.Info("stands", $"VATSIM feed: {ex.Message}");
            return null;
        }
    }

    /// <summary>Whether VATSIM UK's stand system can cover this airport (UK and Crown Dependency codes).</summary>
    public static bool UkCovers(string icao) => icao.StartsWith("EG", StringComparison.OrdinalIgnoreCase);

    /// <summary>VATSIM UK's stands at the airport; an empty list where it has none, null when it could not be reached.</summary>
    public async Task<List<UkStand>?> UkStandsAsync(string icao)
    {
        if (!UkCovers(icao)) return new List<UkStand>();
        if (_uk.TryGetValue(icao, out var kept) && DateTime.UtcNow - kept.at < UkTtl) return kept.stands;
        try
        {
            using var resp = await _http.GetAsync($"{UkBase}stand/status?airfield={Uri.EscapeDataString(icao.ToUpperInvariant())}");
            List<UkStand>? stands = resp.StatusCode == System.Net.HttpStatusCode.NotFound ? new List<UkStand>()
                : resp.IsSuccessStatusCode ? ParseUkStands(await resp.Content.ReadAsStringAsync()) : null;
            _uk[icao] = (DateTime.UtcNow, stands);
            return stands;
        }
        catch (Exception ex)
        {
            Log.Info("stands", $"VATSIM UK stands ({icao}): {ex.Message}");
            return null;
        }
    }

    /// <summary>The stand VATSIM UK has assigned to this callsign, or null (none, or not reachable).</summary>
    public async Task<UkAssignment?> UkAssignmentAsync(string callsign)
    {
        if (_assign.TryGetValue(callsign, out var kept) && DateTime.UtcNow - kept.at < UkTtl) return kept.a;
        try
        {
            using var resp = await _http.GetAsync($"{UkBase}stand/assignment/{Uri.EscapeDataString(callsign.ToUpperInvariant())}");
            UkAssignment? a = resp.IsSuccessStatusCode ? ParseUkAssignment(await resp.Content.ReadAsStringAsync()) : null;
            _assign[callsign] = (DateTime.UtcNow, a);
            return a;
        }
        catch (Exception ex)
        {
            Log.Info("stands", $"VATSIM UK assignment ({callsign}): {ex.Message}");
            return null;
        }
    }

    // ---------------- parsing (pure, tested) ----------------

    /// <summary>The "pilots" array of the v3 feed: callsign, latitude, longitude, altitude, groundspeed.</summary>
    public static async Task<List<VatsimPilot>> ParsePilotsAsync(Stream json)
    {
        using var doc = await JsonDocument.ParseAsync(json);
        return ReadPilots(doc.RootElement);
    }

    public static List<VatsimPilot> ParsePilots(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return ReadPilots(doc.RootElement);
    }

    private static List<VatsimPilot> ReadPilots(JsonElement root)
    {
        var list = new List<VatsimPilot>();
        if (!root.TryGetProperty("pilots", out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var p in arr.EnumerateArray())
        {
            string cs = Str(p, "callsign") ?? "";
            double? lat = Num(p, "latitude"), lon = Num(p, "longitude");
            if (cs.Length == 0 || lat == null || lon == null) continue;
            bool hasPlan = p.TryGetProperty("flight_plan", out var fp) && fp.ValueKind == JsonValueKind.Object;
            string type = hasPlan ? Str(fp, "aircraft_short") ?? "" : "";
            string arrival = hasPlan ? (Str(fp, "arrival") ?? "").ToUpperInvariant() : "";
            list.Add(new VatsimPilot(cs, lat.Value, lon.Value, (int)(Num(p, "altitude") ?? 0), (int)(Num(p, "groundspeed") ?? 0), type) { Arrival = arrival });
        }
        return list;
    }

    /// <summary>UKCP <c>stand/status?airfield=</c>: {"stands":[{identifier, type, latitude, longitude (strings),
    /// aerodrome_reference_code, max_aircraft:{wingspan}, status, callsign?}]}.</summary>
    public static List<UkStand> ParseUkStands(string json)
    {
        var list = new List<UkStand>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("stands", out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var s in arr.EnumerateArray())
        {
            string id = Str(s, "identifier") ?? "";
            double? lat = Num(s, "latitude"), lon = Num(s, "longitude");
            if (id.Length == 0 || lat == null || lon == null) continue;
            string? arc = Str(s, "aerodrome_reference_code");
            double? span = s.TryGetProperty("max_aircraft", out var max) && max.ValueKind == JsonValueKind.Object ? Num(max, "wingspan") : null;
            list.Add(new UkStand(id, lat.Value, lon.Value, arc is { Length: 1 } ? char.ToUpperInvariant(arc[0]) : null,
                span is > 0 ? span : null, Str(s, "type"), Str(s, "status") ?? "available", Str(s, "callsign")));
        }
        return list;
    }

    /// <summary>UKCP <c>stand/assignment/{callsign}</c>: {"callsign","id","airfield","identifier","assignment_source"}.</summary>
    public static UkAssignment? ParseUkAssignment(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        if (r.ValueKind != JsonValueKind.Object) return null;
        string? airfield = Str(r, "airfield"), id = Str(r, "identifier");
        return airfield is { Length: > 0 } && id is { Length: > 0 } ? new UkAssignment(Str(r, "callsign") ?? "", airfield, id) : null;
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) ? v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            _ => null,
        } : null;

    private static double? Num(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d)) return d;
        if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
        return null;
    }
}

/// <summary>A stand VATSIM UK has assigned to a callsign.</summary>
public sealed record UkAssignment(string Callsign, string Airfield, string Identifier);
