using System.Text.Json;

namespace FsaCompanion.Services;

/// <summary>A route flown in the real world: departures seen on <see cref="Day"/>, and the aircraft types that flew it.</summary>
/// <param name="WayBack">Only flights the other way were seen (Arr to Dep), and the figures are theirs.</param>
public sealed record FsaRealWorldRoute(string Dep, string Arr, int Flights, IReadOnlyDictionary<string, int> Types, string Day, bool WayBack = false);

/// <summary>
/// Pure: the real-world routes file. A nightly job on FSA Companion's GitHub repository (tools/realworld) reads the
/// previous day's departures from the airports BVI flies from on the OpenSky Network (ADS-B receivers run by
/// volunteers), keeps airline flights only, counts them per destination with their aircraft types, and publishes
/// one small JSON file; the app downloads it once a day. No airline is named anywhere: the job drops the callsign.
/// Coverage follows OpenSky's receivers: thin over Africa, the oceans and some islands, so a count is "at least".
/// </summary>
public static class FsaRealWorldRoutes
{
    /// <summary>Every route in the file, by "DEP>ARR".</summary>
    public static Dictionary<string, FsaRealWorldRoute> Parse(string json)
    {
        var result = new Dictionary<string, FsaRealWorldRoute>(StringComparer.OrdinalIgnoreCase);
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("airports", out var airports) || airports.ValueKind != JsonValueKind.Object) return result;
        foreach (var ap in airports.EnumerateObject())
        {
            string day = ap.Value.TryGetProperty("day", out var d) ? d.GetString() ?? "" : "";
            // "routes": the airport's latest reading. "more": routes an earlier reading saw, or seen only the other way,
            // each with its own day (one day is a thin sample where OpenSky has few receivers)
            foreach (string list in new[] { "routes", "more" })
            foreach (var r in ap.Value.TryGetProperty(list, out var routes) && routes.ValueKind == JsonValueKind.Array ? routes.EnumerateArray().ToList() : new())
            {
                string to = r.TryGetProperty("to", out var t) ? t.GetString() ?? "" : "";
                int n = r.TryGetProperty("n", out var c) && c.TryGetInt32(out int v) ? v : 0;
                if (to.Length < 3 || n <= 0) continue;
                var types = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                if (r.TryGetProperty("types", out var ty) && ty.ValueKind == JsonValueKind.Object)
                    foreach (var p in ty.EnumerateObject()) if (p.Value.TryGetInt32(out int k)) types[p.Name] = k;
                string seen = r.TryGetProperty("day", out var rd) ? rd.GetString() ?? day : day;
                bool back = r.TryGetProperty("back", out var b) && b.TryGetInt32(out int bv) && bv == 1;
                result.TryAdd(ap.Name.ToUpperInvariant() + ">" + to.ToUpperInvariant(), new(ap.Name.ToUpperInvariant(), to.ToUpperInvariant(), n, types, seen, back));
            }
        }
        return result;
    }

    /// <summary>The family a type belongs to, for matching the airline's aircraft to what really flies a route
    /// ("A20N" and "A321" are both the A320 family); a type with no family is its own.</summary>
    public static string Family(string icaoType)
    {
        string t = icaoType.Trim().ToUpperInvariant();
        return t switch
        {
            "A318" or "A319" or "A320" or "A321" or "A19N" or "A20N" or "A21N" => "A320 family",
            "BCS1" or "BCS3" => "A220",
            "A332" or "A333" or "A337" or "A338" or "A339" => "A330",
            "A342" or "A343" or "A345" or "A346" => "A340",
            "A359" or "A35K" => "A350",
            "A388" => "A380",
            "B736" or "B737" or "B738" or "B739" or "B37M" or "B38M" or "B39M" or "B3XM" => "737",
            "B744" or "B748" or "B74F" => "747",
            "B752" or "B753" => "757",
            "B762" or "B763" or "B764" => "767",
            "B772" or "B773" or "B77L" or "B77W" or "B778" or "B779" => "777",
            "B788" or "B789" or "B78X" => "787",
            "E170" or "E175" or "E75L" or "E75S" or "E190" or "E195" or "E290" or "E295" => "E-Jet",
            "CRJ2" or "CRJ7" or "CRJ9" or "CRJX" => "CRJ",
            "AT43" or "AT45" or "AT72" or "AT75" or "AT76" => "ATR",
            "DH8A" or "DH8B" or "DH8C" or "DH8D" => "Dash 8",
            "MD11" => "MD-11",
            _ => t,
        };
    }

    /// <summary>
    /// How close an aircraft type is to the ones wanted, lower is closer: 0 the same type as the first wanted, 1 the same
    /// family as it (an A321 for an A320neo), then the same for each later wanted type, and the rest last. For
    /// ordering the aircraft lists so the pilot starts on the nearest match.
    /// </summary>
    public static int Closeness(string icao, params string?[] wanted)
    {
        int rank = 0;
        foreach (var w in wanted)
        {
            if (string.IsNullOrWhiteSpace(w)) continue;
            if (string.Equals(icao.Trim(), w.Trim(), StringComparison.OrdinalIgnoreCase)) return rank;
            if (Family(icao) == Family(w)) return rank + 1;
            rank += 2;
        }
        return int.MaxValue;
    }

    /// <summary>
    /// A type's size, 1 to 6: 1 light aircraft and business jets, 2 turboprop airliners (ATR, Dash 8, Saab), 3 regional
    /// jets (CRJ, E-Jet, A220), 4 narrow-bodies (A320 family, 737, 757), 5 wide-bodies (A300 to A350, 767, 777, 787,
    /// MD-11), 6 the 747 and A380. A type not listed is judged from its range; null when nothing is known about it.
    /// </summary>
    public static int? Size(string icaoType)
    {
        string t = icaoType.Trim().ToUpperInvariant();
        switch (Family(t))
        {
            case "ATR" or "Dash 8": return 2;
            case "CRJ" or "E-Jet" or "A220": return 3;
            case "A320 family" or "737" or "757": return 4;
            case "A330" or "A340" or "A350" or "767" or "777" or "787" or "MD-11": return 5;
            case "747" or "A380": return 6;
        }
        if (t is "SF34" or "SB20" or "JS41" or "B190" or "F50" or "D328") return 2;
        if (t is "A306" or "A30B" or "A310" or "B74D" or "DC10") return 5;
        if (t is "RJ85" or "RJ1H" or "B461" or "B462" or "B463" or "F70" or "F100" or "E135" or "E145") return 3;
        return FsaAircraftRange.Of(t) switch
        {
            null => null,
            < 1300 => 1,   // light aircraft and small turboprops: the range table's short end
            _ => null,     // business jets reach airliner ranges, so range says nothing about their size
        };
    }

    /// <summary>
    /// How far an aircraft type is in size from what really flies the route, lower is closer: for ordering the
    /// airline's aircraft when none is the same type or family as one seen on it. The types seen are weighted by
    /// flights, so a route flown mostly by ATRs prefers an A320neo to an MD-11. Unknown sizes come last.
    /// </summary>
    /// <param name="distanceNm">The route's length: when no type seen on it has a known size, the size expected for
    /// that distance stands in (EGNX to EGJB was recorded with no types, and the MD-11 won on condition).</param>
    public static double SizeGap(string icao, FsaRealWorldRoute r, double distanceNm = 0)
    {
        if (Size(icao) is not int mine) return double.MaxValue;
        double sum = 0, n = 0;
        foreach (var kv in r.Types)
            if (Size(kv.Key) is int s) { sum += s * kv.Value; n += kv.Value; }
        if (n > 0) return Math.Abs(mine - sum / n);
        return ExpectedSize(distanceNm) is int e ? Math.Abs(mine - e) : double.MaxValue;
    }

    /// <summary>The size an airline route of this length is usually flown with: regional under 300 nm, narrow-body
    /// under 2,500 nm, wide-body beyond; null with no distance.</summary>
    public static int? ExpectedSize(double distanceNm) => distanceNm <= 0 ? null : distanceNm < 300 ? 3 : distanceNm < 2500 ? 4 : 5;

    /// <summary>The type seen most on the route, or null.</summary>
    public static string? TopType(FsaRealWorldRoute r) => r.Types.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key).FirstOrDefault();

    /// <summary>The airline's aircraft type flies this route in the real world (same family as one seen on it).</summary>
    public static bool FlownBy(FsaRealWorldRoute r, string fleetIcao) =>
        r.Types.Keys.Any(t => Family(t) == Family(fleetIcao));

    /// <summary>"mostly A320 family and 737" — the two families seen most, by flights.</summary>
    public static string TypesText(FsaRealWorldRoute r)
    {
        var families = r.Types.GroupBy(kv => Family(kv.Key)).Select(g => (family: g.Key, n: g.Sum(kv => kv.Value)))
            .OrderByDescending(f => f.n).ThenBy(f => f.family, StringComparer.Ordinal).Take(2).Select(f => f.family).ToList();
        return families.Count switch
        {
            0 => "",
            1 => $"mostly {families[0]}",
            _ => $"mostly {families[0]} and {families[1]}",
        };
    }

    /// <summary>"Flown 9 times on 30 November in the real world, mostly A320 family and 737."</summary>
    public static string Describe(FsaRealWorldRoute r)
    {
        string when = DateTime.TryParse(r.Day, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d)
            ? " on " + d.ToString("d MMMM", System.Globalization.CultureInfo.InvariantCulture) : "";
        string times = r.Flights switch { 1 => "once", 2 => "twice", _ => $"{r.Flights} times" };
        string types = TypesText(r);
        return $"Flown {(r.WayBack ? "the other way " : "")}{times}{when} in the real world{(types.Length > 0 ? ", " + types : "")}.";
    }
}
