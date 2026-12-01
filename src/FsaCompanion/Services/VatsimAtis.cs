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

    public FsaAtis ToAtis() => new("VATSIM", Callsign.Length >= 4 ? Callsign[..4] : "", Letter, Frequency, Text, Kind);
}

/// <summary>An ATIS from whichever network the pilot flies on: VATSIM or SayIntentions.</summary>
public sealed record FsaAtis(string Network, string Icao, string Letter, string Frequency, string Text, string Kind)
{
    /// <summary>What identifies this broadcast: its letter, or the text when it has none.</summary>
    public string Identity => Letter.Length > 0 ? Letter : Text;
}

/// <summary>
/// The ATIS on VATSIM for an airport, from the network's ATIS feed (data.vatsim.net/v3/afv-atis-data.json: about
/// 40 KB, against 1.4 MB for the whole network, so it can be looked at every half minute). Kept 25 seconds. None when
/// no controller is broadcasting one, or VATSIM cannot be reached.
/// </summary>
public static class VatsimAtis
{
    public const string FeedUrl = "https://data.vatsim.net/v3/afv-atis-data.json";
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
        if (DateTime.UtcNow - _feed.at > TimeSpan.FromSeconds(25))
        {
            try
            {
                await using var stream = await Http.GetStreamAsync(FeedUrl);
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

    /// <summary>Every ATIS in the ATIS feed (an array) or the whole-network feed (its "atis" array).</summary>
    public static List<VatsimAtisInfo> Parse(JsonElement root)
    {
        var list = new List<VatsimAtisInfo>();
        var atis = root.ValueKind == JsonValueKind.Array ? root
            : root.ValueKind == JsonValueKind.Object && root.TryGetProperty("atis", out var a) && a.ValueKind == JsonValueKind.Array ? a : default;
        if (atis.ValueKind != JsonValueKind.Array) return list;
        foreach (var e in atis.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object) continue;
            string S(string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() ?? "" : "";
            string callsign = S("callsign");
            if (!Regex.IsMatch(callsign, @"^[A-Z0-9]{4}(_[A-Z0-9]+)?_ATIS$", RegexOptions.IgnoreCase)) continue;
            string text = e.TryGetProperty("text_atis", out var t) && t.ValueKind == JsonValueKind.Array
                ? string.Join(" ", t.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()?.Trim()).Where(x => !string.IsNullOrEmpty(x)))
                : "";
            if (text.Length == 0) continue;
            list.Add(new VatsimAtisInfo(callsign.ToUpperInvariant(), S("atis_code").ToUpperInvariant(), S("frequency"), Regex.Replace(text, @"\s+", " ")));
        }
        return list;
    }
}

/// <summary>
/// The ATIS SayIntentions is broadcasting for an airport of its flight, from its flight.json (departure_wx and
/// arrival_wx). Only those two blocks' airport and ATIS text are read: the file also holds the pilot's e-mail and API
/// key, which are never touched. Null when SayIntentions is not running or its flight has no ATIS for that airport.
/// </summary>
public static class SayIntentionsAtis
{
    public static FsaAtis? Read(string icao)
    {
        try
        {
            var path = SayIntentionsStand.FlightJsonPath;
            if (!File.Exists(path) || DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > SayIntentionsStand.ActiveWithin) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return Parse(doc.RootElement, icao);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Info("acars", $"SayIntentions ATIS: {ex.Message}");
            return null;
        }
    }

    /// <summary>The ATIS for this airport in a flight.json document (pure, for tests).</summary>
    public static FsaAtis? Parse(JsonElement root, string icao)
    {
        if (!root.TryGetProperty("flight_details", out var fd) || fd.ValueKind != JsonValueKind.Object) return null;
        foreach (var (block, kind) in new[] { ("departure_wx", "departure"), ("arrival_wx", "arrival") })
        {
            if (!fd.TryGetProperty(block, out var wx) || wx.ValueKind != JsonValueKind.Object) continue;
            string S(string n) => wx.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() ?? "" : "";
            if (!S("airport").Equals(icao, StringComparison.OrdinalIgnoreCase)) continue;
            string text = Regex.Replace(S("atis"), @"\s+", " ");
            if (text.Length == 0) continue;
            var letter = Regex.Match(text, @"\bINFO(?:RMATION)?\s+([A-Z]+)\b", RegexOptions.IgnoreCase);
            return new FsaAtis("SayIntentions", icao.ToUpperInvariant(), letter.Success ? FsaAcars.LetterOf(letter.Groups[1].Value) : "", "", text, kind);
        }
        return null;
    }
}
