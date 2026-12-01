using System.Text.Json;
using System.Text.RegularExpressions;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>One ATIS a VATSIM controller is broadcasting: its callsign (EKCH_ATIS, or EKCH_A_ATIS / _D_ATIS where
/// arrivals and departures have their own), the letter, the frequency and the text.</summary>
public sealed record VatsimAtisInfo(string Callsign, string Letter, string Frequency, string Text)
{
    /// <summary>"arrival", "departure" or "" from the callsign.</summary>
    public string Kind => Regex.IsMatch(Callsign, @"_A_ATIS$", RegexOptions.IgnoreCase) ? "arrival"
        : Regex.IsMatch(Callsign, @"_D_ATIS$", RegexOptions.IgnoreCase) ? "departure" : "";
}

/// <summary>
/// The ATIS on VATSIM for an airport, from the network's public data feed (the datalink ATIS of the sim world; the
/// feed costs nothing and is kept 60 seconds). None when no controller is broadcasting one, or VATSIM cannot be reached.
/// </summary>
public static class VatsimAtis
{
    private static readonly HttpClient Http = MakeHttp();
    private static (DateTime at, List<VatsimAtisInfo> list) _feed = (DateTime.MinValue, new());

    private static HttpClient MakeHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd($"FSACompanion/{AppPaths.Version}");
        return h;
    }

    public static async Task<List<VatsimAtisInfo>> ForAsync(string icao)
    {
        icao = icao.Trim().ToUpperInvariant();
        if (icao.Length != 4) return new();
        if (DateTime.UtcNow - _feed.at > TimeSpan.FromSeconds(60))
        {
            try
            {
                await using var stream = await Http.GetStreamAsync(VatsimStandData.FeedUrl);
                using var doc = await JsonDocument.ParseAsync(stream);
                _feed = (DateTime.UtcNow, Parse(doc.RootElement));
            }
            catch (Exception ex)
            {
                Log.Info("acars", $"VATSIM ATIS: {ex.Message}");
                _feed = (DateTime.UtcNow, _feed.list);
            }
        }
        return _feed.list.Where(a => a.Callsign.StartsWith(icao + "_", StringComparison.OrdinalIgnoreCase)).OrderBy(a => a.Kind).ToList();
    }

    /// <summary>Every ATIS in a VATSIM data feed.</summary>
    public static List<VatsimAtisInfo> Parse(JsonElement root)
    {
        var list = new List<VatsimAtisInfo>();
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("atis", out var atis) || atis.ValueKind != JsonValueKind.Array) return list;
        foreach (var a in atis.EnumerateArray())
        {
            string S(string n) => a.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() ?? "" : "";
            string callsign = S("callsign");
            if (!Regex.IsMatch(callsign, @"^[A-Z0-9]{4}(_[A-Z0-9]+)?_ATIS$", RegexOptions.IgnoreCase)) continue;
            string text = a.TryGetProperty("text_atis", out var t) && t.ValueKind == JsonValueKind.Array
                ? string.Join(" ", t.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()?.Trim()).Where(x => !string.IsNullOrEmpty(x)))
                : "";
            if (text.Length == 0) continue;
            list.Add(new VatsimAtisInfo(callsign.ToUpperInvariant(), S("atis_code").ToUpperInvariant(), S("frequency"), Regex.Replace(text, @"\s+", " ")));
        }
        return list;
    }
}
