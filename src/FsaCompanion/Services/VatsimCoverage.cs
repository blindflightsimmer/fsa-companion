using System.Globalization;
using System.Text.Json;

namespace FsaCompanion.Services;

/// <summary>An area on VATSIM's maps: a centre sector or an approach area, and its outline.</summary>
public sealed class VatsimArea
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>Outer rings of the area, each a closed list of (lon, lat), with its bounding box.</summary>
    public List<(double[] lon, double[] lat, double minLon, double maxLon, double minLat, double maxLat)> Rings { get; } = new();

    public bool Contains(double lat, double lon)
    {
        foreach (var r in Rings)
        {
            // an outline crossing the date line may run past 180 degrees: try the point both ways round
            foreach (double x in new[] { lon, lon + 360, lon - 360 })
                if (x >= r.minLon && x <= r.maxLon && lat >= r.minLat && lat <= r.maxLat && InRing(r.lon, r.lat, x, lat)) return true;
        }
        return false;
    }

    private static bool InRing(double[] xs, double[] ys, double x, double y)
    {
        bool inside = false;
        for (int i = 0, j = xs.Length - 1; i < xs.Length; j = i++)
            if ((ys[i] > y) != (ys[j] > y) && x < (xs[j] - xs[i]) * (y - ys[i]) / (ys[j] - ys[i]) + xs[i]) inside = !inside;
        return inside;
    }
}

/// <summary>
/// VATSIM's map data, the files VATSIM's own radar tools draw from: the VATSpy data project (every airport and the
/// centre it lies under, every centre callsign's sector, the region-wide controllers made of several centres, and the
/// sectors' outlines) and the SimAware TRACON project (approach areas and the callsigns that work them, "SCT" for
/// SoCal, "NY" for New York). Pure parsing; <see cref="VatsimActivity"/> downloads the files.
/// </summary>
public sealed class VatsimMapData
{
    /// <summary>Airports: position, from VATSpy.</summary>
    public Dictionary<string, (double lat, double lon)> Airports { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Centre callsign prefix ("LON_S", "LON", "EGTT") to its sector outlines' ids and the centre's name.</summary>
    public Dictionary<string, List<(string boundary, string name)>> FirByPrefix { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>A region-wide controller ("AFRN") to the centres (FIR ICAO codes) it is made of.</summary>
    public Dictionary<string, (string name, List<string> firs)> Uirs { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Centre sector outlines, by VATSpy boundary id ("EGTT", "EGTT-S").</summary>
    public Dictionary<string, VatsimArea> FirBoundaries { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Approach areas by the callsign prefix that works them, with the position suffix when it is not APP/DEP.</summary>
    public Dictionary<string, List<(VatsimArea area, string? suffix)>> TraconByPrefix { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool HasCentres => FirBoundaries.Count > 0 && FirByPrefix.Count > 0;

    public static VatsimMapData Parse(string? vatspyDat, string? firGeojson, string? traconGeojson)
    {
        var d = new VatsimMapData();
        if (vatspyDat != null) d.ReadVatspy(vatspyDat);
        if (firGeojson != null) d.ReadFirBoundaries(firGeojson);
        if (traconGeojson != null) d.ReadTracons(traconGeojson);
        return d;
    }

    private void ReadVatspy(string text)
    {
        string section = "";
        var firNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == ';') continue;
            if (line[0] == '[') { section = line; continue; }
            var f = line.Split('|');
            switch (section)
            {
                case "[Airports]" when f.Length >= 4 && f[0].Length >= 3:
                    if (double.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double lat)
                        && double.TryParse(f[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double lon))
                        Airports.TryAdd(f[0], (lat, lon));
                    break;
                case "[FIRs]" when f.Length >= 4:
                {
                    // ICAO | name | callsign prefix | boundary id
                    string icao = f[0], name = FirName(f[1]), prefix = f[2].Length > 0 ? f[2] : f[0], boundary = f[3].Length > 0 ? f[3] : f[0];
                    if (!icao.Contains('-')) firNames.TryAdd(icao, name);
                    Add(FirByPrefix, prefix, (boundary, name));
                    if (!icao.Contains('-') && !FirByPrefix.ContainsKey(icao)) Add(FirByPrefix, icao, (boundary, name));
                    break;
                }
                case "[UIRs]" when f.Length >= 3:
                    Uirs[f[0]] = (f[1], f[2].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList());
                    break;
            }
        }
        // a sector is called by its centre's plain name ("Helsinki ACC (H)" is Helsinki), so two sectors of one centre
        // read as one
        foreach (var list in FirByPrefix.Values)
            for (int i = 0; i < list.Count; i++)
            {
                string baseId = list[i].boundary.Split('-')[0];
                if (firNames.TryGetValue(baseId, out var plain)) list[i] = (list[i].boundary, plain);
            }
    }

    /// <summary>"London ACC (Central) - London" reads as "London".</summary>
    private static string FirName(string name)
    {
        int dash = name.LastIndexOf(" - ", StringComparison.Ordinal);
        return (dash >= 0 ? name[(dash + 3)..] : name).Trim();
    }

    private void ReadFirBoundaries(string json)
    {
        using var doc = JsonDocument.Parse(json);
        foreach (var f in Features(doc.RootElement))
            if (Prop(f, "id") is { Length: > 0 } id && Area(f, id, id) is { } area) FirBoundaries[id] = area;
    }

    private void ReadTracons(string json)
    {
        using var doc = JsonDocument.Parse(json);
        foreach (var f in Features(doc.RootElement))
        {
            if (!f.TryGetProperty("properties", out var p) || !p.TryGetProperty("prefix", out var prefixes) || prefixes.ValueKind != JsonValueKind.Array) continue;
            string name = Prop(f, "name") ?? Prop(f, "id") ?? "";
            string? suffix = Prop(f, "suffix");
            if (Area(f, Prop(f, "id") ?? name, name) is not { } area) continue;
            foreach (var px in prefixes.EnumerateArray())
                if (px.GetString() is { Length: > 0 } prefix) Add(TraconByPrefix, prefix, (area, suffix));
        }
    }

    private static IEnumerable<JsonElement> Features(JsonElement root) =>
        root.TryGetProperty("features", out var fs) && fs.ValueKind == JsonValueKind.Array
            ? fs.EnumerateArray().Where(f => f.TryGetProperty("geometry", out var g) && g.ValueKind == JsonValueKind.Object)
            : Enumerable.Empty<JsonElement>();

    private static string? Prop(JsonElement f, string name) =>
        f.TryGetProperty("properties", out var p) && p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var v)
            ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString() : null;

    /// <summary>The outer rings of a Polygon or MultiPolygon (holes are left out: no sector is drawn with one).</summary>
    private static VatsimArea? Area(JsonElement f, string id, string name)
    {
        var g = f.GetProperty("geometry");
        if (!g.TryGetProperty("coordinates", out var c) || !g.TryGetProperty("type", out var t)) return null;
        var area = new VatsimArea { Id = id, Name = name };
        IEnumerable<JsonElement> polygons = t.GetString() switch
        {
            "Polygon" => new[] { c },
            "MultiPolygon" => c.EnumerateArray(),
            _ => Enumerable.Empty<JsonElement>(),
        };
        foreach (var poly in polygons)
        {
            var outer = poly.EnumerateArray().FirstOrDefault();
            if (outer.ValueKind != JsonValueKind.Array) continue;
            var lon = new List<double>(); var lat = new List<double>();
            foreach (var pt in outer.EnumerateArray())
            {
                if (pt.GetArrayLength() < 2) continue;
                lon.Add(pt[0].GetDouble()); lat.Add(pt[1].GetDouble());
            }
            if (lon.Count >= 3) area.Rings.Add((lon.ToArray(), lat.ToArray(), lon.Min(), lon.Max(), lat.Min(), lat.Max()));
        }
        return area.Rings.Count > 0 ? area : null;
    }

    private static void Add<T>(Dictionary<string, List<T>> d, string key, T value)
    {
        if (!d.TryGetValue(key, out var l)) d[key] = l = new List<T>();
        l.Add(value);
    }
}

/// <summary>
/// Pure: who is controlling where on VATSIM right now — at each airport, and over it. An airport's own controllers
/// come from their callsigns (<see cref="VatsimAtc"/>); above it, an approach controller whose area contains it and a
/// centre (or a region-wide controller) whose sector contains it, from VATSIM's map data. So an airport with no
/// tower is still "covered" when London Control is working the airspace over it, the way VATSIM controlling works
/// (top-down). Without the map data only the airports' own controllers are known.
/// </summary>
public sealed class VatsimAtcNow
{
    private readonly Dictionary<string, VatsimAtcAirport> _local;
    private readonly List<(string name, VatsimArea area, string? ownAirport)> _above;
    private readonly Func<string, (double lat, double lon)?>? _position;
    private readonly Dictionary<string, VatsimAtcAirport?> _seen = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The airports with a controller of their own.</summary>
    public IReadOnlyDictionary<string, VatsimAtcAirport> Local => _local;

    /// <summary>Whether coverage from above (approach and centre) could be worked out: the map data was there.</summary>
    public bool KnowsAbove { get; }

    public VatsimAtcNow(Dictionary<string, VatsimAtcAirport> local, List<(string name, VatsimArea area, string? ownAirport)> above, bool knowsAbove,
        Func<string, (double lat, double lon)?>? position)
    {
        _local = local;
        _above = above;
        KnowsAbove = knowsAbove;
        _position = position;
    }

    /// <summary>Who covers an airport now; null when nobody does (as far as VATSIM's data can tell).</summary>
    public VatsimAtcAirport? At(string icao)
    {
        if (_seen.TryGetValue(icao, out var known)) return known;
        _local.TryGetValue(icao, out var own);
        var above = new List<string>();
        if (_position?.Invoke(icao) is { } p)
            foreach (var (name, area, ownAirport) in _above)
                // a controller named after this airport ("IND_E_APP" at KIND) is already one of its own positions
                if (!above.Contains(name) && !string.Equals(ownAirport, icao, StringComparison.OrdinalIgnoreCase)
                    && area.Contains(p.lat, p.lon)) above.Add(name);
        VatsimAtcAirport? result = own == null && above.Count == 0 ? null
            : new VatsimAtcAirport(icao, own?.Positions ?? Array.Empty<string>()) { Above = above };
        return _seen[icao] = result;
    }

    /// <summary>
    /// From VATSIM's live feed: each airport's own controllers, and each approach, centre and region-wide controller
    /// matched to its area. A centre callsign ("LON_S_CTR") is matched on its prefix, the longest first ("LON_S", then
    /// "LON"); an approach callsign ("NY_CAM_APP", "SCT_APP") on the approach areas' prefixes the same way, with a TWR
    /// that works an approach area (the TRACON data marks those) counted too.
    /// </summary>
    public static VatsimAtcNow Build(JsonElement feed, VatsimMapData? map, Func<string, bool>? isAirport, Func<string, (double lat, double lon)?>? navPosition)
    {
        var local = VatsimAtc.Parse(feed, isAirport);
        var above = new List<(string name, VatsimArea area, string? ownAirport)>();
        if (map != null && feed.TryGetProperty("controllers", out var cs) && cs.ValueKind == JsonValueKind.Array)
            foreach (var c in cs.EnumerateArray())
            {
                if (c.TryGetProperty("facility", out var fac) && fac.TryGetInt32(out int f) && f == 0) continue;
                if (!c.TryGetProperty("callsign", out var cv) || cv.GetString() is not { } callsign) continue;
                int us = callsign.LastIndexOf('_');
                if (us <= 0) continue;
                string suffix = callsign[(us + 1)..].ToUpperInvariant(), head = callsign[..us];
                if (suffix is "CTR" or "FSS") above.AddRange(Centre(map, head).Select(x => (x.Item1, x.Item2, (string?)null)));
                else if (suffix is "APP" or "DEP" or "TWR")
                {
                    string? own = VatsimAtc.Position(callsign) != null ? VatsimAtc.AirportOf(callsign, isAirport) : null;
                    above.AddRange(Approach(map, head, suffix).Select(x => (x.Item1, x.Item2, own)));
                }
            }
        Func<string, (double lat, double lon)?> position = icao =>
            map != null && map.Airports.TryGetValue(icao, out var p) ? p : navPosition?.Invoke(icao);
        return new VatsimAtcNow(local, above, map?.HasCentres == true, position);
    }

    private static IEnumerable<(string, VatsimArea)> Centre(VatsimMapData map, string head)
    {
        // the region-wide controllers first ("AFRN_CTR"): every centre they are made of
        if (map.Uirs.TryGetValue(head, out var uir))
        {
            foreach (var fir in uir.firs)
                if (map.FirBoundaries.TryGetValue(fir, out var a)) yield return ($"{uir.name}", a);
            yield break;
        }
        foreach (var prefix in Prefixes(head))
            if (map.FirByPrefix.TryGetValue(prefix, out var firs))
            {
                foreach (var (boundary, name) in firs)
                    if (map.FirBoundaries.TryGetValue(boundary, out var a)) yield return ($"{name} Control", a);
                yield break;
            }
    }

    private static IEnumerable<(string, VatsimArea)> Approach(VatsimMapData map, string head, string suffix)
    {
        foreach (var prefix in Prefixes(head))
            if (map.TraconByPrefix.TryGetValue(prefix, out var areas))
            {
                // an approach area is worked by APP/DEP unless the data says another position works it (a TWR)
                var matching = areas.Where(x => x.suffix is null ? suffix is "APP" or "DEP" : string.Equals(x.suffix, suffix, StringComparison.OrdinalIgnoreCase)).ToList();
                foreach (var (area, _) in matching) yield return (area.Name, area);
                if (matching.Count > 0) yield break;
            }
    }

    /// <summary>"NY_CAM" gives "NY_CAM", then "NY".</summary>
    public static IEnumerable<string> Prefixes(string head)
    {
        string s = head.ToUpperInvariant();
        while (true)
        {
            yield return s;
            int us = s.LastIndexOf('_');
            if (us <= 0) yield break;
            s = s[..us];
        }
    }
}
