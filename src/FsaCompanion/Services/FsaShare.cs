using System.Text.Json;

namespace FsaCompanion.Services;

/// <summary>
/// Pure: what the shared flight page is sent (tools/share/worker.js on Cloudflare shows it at the pilot's link).
/// Only the flight: its number, aircraft type, airports, and where the aircraft is. Never the pilot's name or account.
/// </summary>
public static class FsaShare
{
    public const string Site = "https://fsa-share.fsacompanion.workers.dev";

    public static string Link(string id) => $"{Site}/f/{id}";

    /// <summary>One update of the page.</summary>
    public sealed record State(string Flight, string Type, string Dep, string DepName, string Arr, string ArrName,
        double? DepLat, double? DepLon, double? ArrLat, double? ArrLon, double Lat, double Lon, double AltFt, double GsKts,
        double HeadingDeg, double VsFpm, double? ToGoNm, double? TotalNm, bool OnGround, bool Flown, string Where,
        bool Ended = false, bool Stopped = false, bool Fresh = false);

    public static string Json(State s)
    {
        var o = new Dictionary<string, object>
        {
            ["flight"] = s.Flight, ["type"] = s.Type, ["dep"] = s.Dep, ["depName"] = s.DepName, ["arr"] = s.Arr, ["arrName"] = s.ArrName,
            ["lat"] = Math.Round(s.Lat, 5), ["lon"] = Math.Round(s.Lon, 5), ["alt"] = Math.Round(s.AltFt), ["gs"] = Math.Round(s.GsKts),
            ["hdg"] = Math.Round(s.HeadingDeg), ["vs"] = Math.Round(s.VsFpm), ["ground"] = s.OnGround, ["flown"] = s.Flown,
            ["where"] = s.Where, ["ended"] = s.Ended, ["stopped"] = s.Stopped, ["fresh"] = s.Fresh,
        };
        void Num(string k, double? v) { if (v is double d && double.IsFinite(d)) o[k] = Math.Round(d, 4); }
        Num("depLat", s.DepLat); Num("depLon", s.DepLon); Num("arrLat", s.ArrLat); Num("arrLon", s.ArrLon);
        Num("toGo", s.ToGoNm); Num("total", s.TotalNm);
        return JsonSerializer.Serialize(o);
    }

    /// <summary>
    /// How long to wait before the next update: 5 seconds while the aircraft moves on the ground or is low (the
    /// take-off, the landing and the taxi are watched on the map), 20 in the cruise, 30 parked.
    /// </summary>
    public static TimeSpan Interval(bool onGround, double gsKts, double aglFt) =>
        TimeSpan.FromSeconds(onGround ? (gsKts > 2 ? 5 : 30) : aglFt < 5000 ? 5 : 20);

    /// <summary>The id and key a POST to /api/start answered with; null when it is not that.</summary>
    public static (string Id, string Key)? ParseStart(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            string? id = d.RootElement.TryGetProperty("id", out var i) ? i.GetString() : null;
            string? key = d.RootElement.TryGetProperty("key", out var k) ? k.GetString() : null;
            return id is { Length: 10 } && key is { Length: >= 20 } ? (id, key) : null;
        }
        catch (JsonException) { return null; }
    }
}
