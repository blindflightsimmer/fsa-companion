using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using FsaCompanion.Infrastructure;
using FsaCompanion.NavData;

namespace FsaCompanion.Services;

/// <summary>
/// Says where a point on Earth is the way a pilot would: "over Kansas, United States, 85 nautical miles north-west
/// of Wichita", "over the North Atlantic Ocean, 850 nautical miles east of St. John's, Canada". From Natural Earth
/// (public domain), built into the app as Resources/world.json.gz by tools/world-gen/build_world.py: 4,215 cities of
/// 50,000 people or more, every country, the states and provinces of the US, Canada and Australia, and the named
/// seas and oceans. Offline; no API calls, no navigation database needed. Loaded once, on first use.
/// </summary>
public sealed class WorldPlaces
{
    public sealed record City(string Name, string Country, int Population, double Lat, double Lon);

    private sealed record Ring(int[] Points, int MinLat, int MaxLat, int MinLon, int MaxLon)
    {
        public long BoxArea => (long)(MaxLat - MinLat) * (MaxLon - MinLon);
    }

    private sealed record Shape(string Name, string? Country, Ring[] Rings);

    /// <summary>What a point is over: a state or province, else a country, else a sea; each may be null.</summary>
    public sealed record Area(string? Country, string? State, string? Sea);

    private readonly List<City> _cities = new();
    private readonly List<Shape> _countries = new();
    private readonly List<Shape> _states = new();
    private readonly List<Shape> _seas = new();

    private static readonly Lazy<WorldPlaces?> Builtin = new(LoadBuiltin, isThreadSafe: true);

    /// <summary>The built-in world, or null when it could not be read (positions then come from airports only).</summary>
    public static WorldPlaces? Default => Builtin.Value;

    private static WorldPlaces? LoadBuiltin()
    {
        try
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("FsaCompanion.Resources.world.json.gz");
            if (s == null) { Log.Warn("live", "world data missing from the build"); return null; }
            using var gz = new GZipStream(s, CompressionMode.Decompress);
            using var reader = new StreamReader(gz);
            return FromJson(reader.ReadToEnd());
        }
        catch (Exception ex)
        {
            Log.Warn("live", $"world data: {ex.Message}");
            return null;
        }
    }

    public static WorldPlaces FromJson(string json)
    {
        var w = new WorldPlaces();
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        foreach (var c in root.GetProperty("cities").EnumerateArray())
            w._cities.Add(new City(c[0].GetString()!, c[1].GetString()!, c[2].GetInt32(), c[3].GetInt32() / 100.0, c[4].GetInt32() / 100.0));
        foreach (var c in root.GetProperty("countries").EnumerateArray())
            w._countries.Add(new Shape(c[0].GetString()!, null, Rings(c[1])));
        foreach (var c in root.GetProperty("states").EnumerateArray())
            w._states.Add(new Shape(c[0].GetString()!, c[1].GetString(), Rings(c[2])));
        foreach (var c in root.GetProperty("seas").EnumerateArray())
            w._seas.Add(new Shape(c[0].GetString()!, null, Rings(c[1])));
        return w;
    }

    private static Ring[] Rings(JsonElement rings) => rings.EnumerateArray().Select(r =>
    {
        var pts = r.EnumerateArray().Select(v => v.GetInt32()).ToArray();
        int minLat = int.MaxValue, maxLat = int.MinValue, minLon = int.MaxValue, maxLon = int.MinValue;
        for (int i = 0; i + 1 < pts.Length; i += 2)
        {
            minLat = Math.Min(minLat, pts[i]); maxLat = Math.Max(maxLat, pts[i]);
            minLon = Math.Min(minLon, pts[i + 1]); maxLon = Math.Max(maxLon, pts[i + 1]);
        }
        return new Ring(pts, minLat, maxLat, minLon, maxLon);
    }).ToArray();

    // ---------------- what a point is over ----------------

    /// <summary>The smallest shape containing the point (where shapes nest — Lesotho in South Africa, a bay in an
    /// ocean — the smaller is the right answer), or null.</summary>
    private static Shape? Containing(IEnumerable<Shape> shapes, double lat, double lon)
    {
        int y = (int)Math.Round(lat * 100), x = (int)Math.Round(lon * 100);
        Shape? best = null;
        long bestArea = long.MaxValue;
        foreach (var s in shapes)
            foreach (var r in s.Rings)
            {
                if (y < r.MinLat || y > r.MaxLat || x < r.MinLon || x > r.MaxLon || r.BoxArea >= bestArea) continue;
                if (Inside(r.Points, y, x)) { best = s; bestArea = r.BoxArea; }
            }
        return best;
    }

    /// <summary>Ray casting on a ring of (lat, lon) pairs.</summary>
    private static bool Inside(int[] p, int y, int x)
    {
        bool inside = false;
        int n = p.Length / 2;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            int yi = p[2 * i], xi = p[2 * i + 1], yj = p[2 * j], xj = p[2 * j + 1];
            if ((yi > y) != (yj > y) && x < (double)(xj - xi) * (y - yi) / (yj - yi) + xi) inside = !inside;
        }
        return inside;
    }

    public Area AreaAt(double lat, double lon)
    {
        var country = Containing(_countries, lat, lon);
        if (country != null)
        {
            var state = Containing(_states.Where(s => s.Country == country.Name), lat, lon);
            return new Area(country.Name, state?.Name, null);
        }
        return new Area(null, null, Containing(_seas, lat, lon)?.Name);
    }

    // ---------------- the city it is near ----------------

    /// <summary>
    /// The city to tell a position from: a big city a listener knows wins over a nearer small town. The nearest
    /// city of a million people within 100 nautical miles, else of 250,000 within 150, else of 50,000 within 300,
    /// else (over an ocean) of 100,000 within 3,000 — and in each, a city two and a half times bigger at most 40 miles further
    /// is named instead.
    /// </summary>
    public City? Landmark(double lat, double lon)
    {
        foreach (var (radius, population) in Tiers)
        {
            City? best = null;
            double bestNm = radius;
            foreach (var c in _cities)
            {
                if (c.Population < population || Math.Abs(c.Lat - lat) * 60 > bestNm) continue;
                double nm = FsaLiveFlights.DistanceNm(lat, lon, c.Lat, c.Lon);
                if (nm <= bestNm) { best = c; bestNm = nm; }
            }
            if (best == null) continue;
            // a much bigger city only a little further is the better landmark (Honolulu, not Wahiawa 15 miles nearer)
            City pick = best;
            foreach (var c in _cities)
            {
                if (c.Population < Math.Max(population, pick.Population * BiggerCityFactor) || Math.Abs(c.Lat - lat) * 60 > bestNm + BiggerCityExtraNm) continue;
                if (FsaLiveFlights.DistanceNm(lat, lon, c.Lat, c.Lon) <= bestNm + BiggerCityExtraNm) pick = c;
            }
            return pick;
        }
        return null;
    }

    /// <summary>How much bigger, and how little further, a city must be to be named instead of the nearest.</summary>
    private const double BiggerCityFactor = 2.5;
    private const double BiggerCityExtraNm = 40;

    private static readonly (double radiusNm, int population)[] Tiers =
        { (100, 1_000_000), (150, 250_000), (300, 50_000), (3000, 100_000) };

    /// <summary>The nearest city of any size in the data within the radius (an airport's own city).</summary>
    public City? NearestCity(double lat, double lon, double radiusNm)
    {
        City? best = null;
        double bestNm = radiusNm;
        foreach (var c in _cities)
        {
            if (Math.Abs(c.Lat - lat) * 60 > bestNm) continue;
            double nm = FsaLiveFlights.DistanceNm(lat, lon, c.Lat, c.Lon);
            if (nm <= bestNm) { best = c; bestNm = nm; }
        }
        return best;
    }

    // ---------------- the sentence ----------------

    /// <summary>A city this close is the place itself: "over Wichita".</summary>
    public const double OverCityNm = 8;

    /// <summary>
    /// Where the point is: "over Kansas, United States, 85 nautical miles north-west of Wichita"; "over Wichita,
    /// Kansas, United States"; "over the North Atlantic Ocean, 850 nautical miles east of St. John's, Canada"; or,
    /// on the ground at an airport, "at Logan International (KBOS), Boston". The city's country is added only when
    /// it is not the country the point is over.
    /// </summary>
    public string Describe(double lat, double lon, Airport? atAirport = null)
    {
        var area = AreaAt(lat, lon);
        if (atAirport != null)
        {
            var home = NearestCity(atAirport.Latitude, atAirport.Longitude, 30);
            string name = FsaLiveFlights.PlaceName(atAirport);
            string where = home != null && !name.Contains(home.Name, StringComparison.OrdinalIgnoreCase) ? $", {home.Name}"
                : area.Country != null ? $", {area.Country}" : "";
            return $"at {name}{where}";
        }
        string? over = AreaPhrase(area);
        var city = Landmark(lat, lon);
        if (city == null) return over != null ? $"over {over}" : $"at {FsaLiveFlights.Coordinates(lat, lon)}";
        double nm = FsaLiveFlights.DistanceNm(city.Lat, city.Lon, lat, lon);
        if (nm < OverCityNm)
            return $"over {city.Name}" + (area.Country != null ? ", " + Plain(area) : $", {city.Country}");
        string dir = FsaLiveFlights.CompassWord(FsaLiveFlights.BearingDeg(city.Lat, city.Lon, lat, lon));
        string cityCountry = area.Country != null && area.Country == city.Country ? "" : $", {city.Country}";
        string from = string.Create(CultureInfo.InvariantCulture, $"{nm:N0} nautical miles {dir} of {city.Name}{cityCountry}");
        return over != null ? $"over {over}, {from}" : from;
    }

    /// <summary>"Kansas, United States" / "France" / "the North Atlantic Ocean"; null when over neither.</summary>
    private static string? AreaPhrase(Area a) =>
        a.Country != null ? (a.State != null ? $"{a.State}, {a.Country}" : WithThe(a.Country))
        : a.Sea != null ? (a.Sea.StartsWith("The ", StringComparison.Ordinal) ? a.Sea.ToLowerInvariant()[..1] + a.Sea[1..] : "the " + a.Sea)
        : null;

    /// <summary>The land area with no article, for after a city: "Kansas, United States".</summary>
    private static string Plain(Area a) => a.State != null ? $"{a.State}, {a.Country}" : a.Country!;

    private static readonly HashSet<string> TheCountries = new(StringComparer.OrdinalIgnoreCase)
    {
        "United States", "United Kingdom", "Netherlands", "Philippines", "Bahamas", "Maldives", "United Arab Emirates",
        "Dominican Republic", "Central African Republic", "Democratic Republic of the Congo", "Gambia", "Comoros",
        "Seychelles", "Czech Republic", "Vatican",
    };

    /// <summary>"the United States", "the Faroe Islands", "France".</summary>
    public static string WithThe(string country) =>
        TheCountries.Contains(country) || country.EndsWith(" Islands", StringComparison.Ordinal) ? "the " + country : country;
}
