using FsaCompanion.Infrastructure;
using Microsoft.Data.Sqlite;

namespace FsaCompanion.NavData;

/// <summary>What the FS Airlines features need from a navigation database: names, positions, runways.</summary>
public interface IAirportDataProvider
{
    bool DatabaseExists { get; }
    string DatabasePath { get; }
    Airport? GetAirport(string icao);
    List<Runway> GetRunways(string icao);
    List<string> GetNearbyAirportICAOs(double latitude, double longitude, double radiusNm);

    /// <summary>The nearest open airport within the radius with a runway at least this long; null when none
    /// (and for providers that cannot search by position).</summary>
    Airport? NearestAirport(double latitude, double longitude, double radiusNm, int minRunwayFt) => null;

    /// <summary>The airport's parking positions (empty when unknown, and for providers without them).</summary>
    List<NavStand> GetStands(string icao) => new();

    /// <summary>Every airport's longest runway, read once; null for providers without it (then not judged).</summary>
    IReadOnlyDictionary<string, Services.FsaRunwayInfo>? LongestRunways() => null;

    /// <summary>Every airport's position by ICAO code (and by ident), read in ONE query: for work over thousands of
    /// routes, where <see cref="GetAirport"/> is a full table scan each (11 ms on 84,000 airports). Null when not offered.</summary>
    IReadOnlyDictionary<string, (double lat, double lon)>? AllPositions() => null;

    /// <summary>Every airport's name by ICAO code (and by ident), read in ONE query, for naming the airports of a
    /// whole schedule (a <see cref="GetAirport"/> per airport froze the schedule list for seconds). Null when not offered.</summary>
    IReadOnlyDictionary<string, string>? AllNames() => null;
}

/// <summary>
/// Read-only access to a Little Navmap-schema navigation database — the one MSFS Blind Assist builds with
/// navdatareader (%APPDATA%\MSFSBlindAssist\databases\fs2024.sqlite or fs2020.sqlite). It is optional: without
/// one, airports are named by their ICAO code, and the landing-runway suggestion, the nearby-airport list and the
/// wrong-airport warning are unavailable.
/// </summary>
public sealed class NavDatabase : IAirportDataProvider
{
    private readonly string _connectionString;

    public bool DatabaseExists { get; }
    public string DatabasePath { get; }

    public NavDatabase(string path)
    {
        DatabasePath = path;
        DatabaseExists = File.Exists(path);
        _connectionString = $"Data Source={path};Mode=ReadOnly;Pooling=false;";
    }

    /// <summary>
    /// The database to use: the pilot's chosen file, else MSFS Blind Assist's for the simulator that is running,
    /// else whichever of its two exists (newest first). Null when there is none.
    /// </summary>
    public static NavDatabase? Find(string? chosen)
    {
        if (!string.IsNullOrWhiteSpace(chosen) && File.Exists(chosen)) return new NavDatabase(chosen);
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var folders = new[] { Path.Combine(appData, "MSFSBlindAssist", "databases"), Path.Combine(appData, "FBWBA", "databases") };
        bool fs2024Running = System.Diagnostics.Process.GetProcessesByName("FlightSimulator2024").Length > 0;
        var names = fs2024Running ? new[] { "fs2024.sqlite", "fs2020.sqlite" } : new[] { "fs2020.sqlite", "fs2024.sqlite" };
        bool simRunning = fs2024Running || System.Diagnostics.Process.GetProcessesByName("FlightSimulator").Length > 0;
        var found = folders.SelectMany(f => names.Select(n => new FileInfo(Path.Combine(f, n)))).Where(f => f.Exists).ToList();
        if (found.Count == 0) return null;
        // the running sim's database wins; with no sim running, the most recently built one
        var pick = simRunning ? found[0] : found.OrderByDescending(f => f.LastWriteTimeUtc).First();
        Log.Info("NavData", $"using {pick.FullName}");
        return new NavDatabase(pick.FullName);
    }

    /// <summary>
    /// Airports whose ICAO code changed: FS Airlines' schedule still has the old one, a current navigation database
    /// only the new one. Without this the airport has no name and no position, so a route to it has no distance and
    /// its placeholder times stand (BVI0463, Los Angeles to Kuwait, read "flight time 50 minutes", 2026-12-08).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> FormerCodes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["OKBK"] = "OKKK",   // Kuwait International
        ["UTSS"] = "UZSS",   // Samarkand International
        ["KPBI"] = "KDJT",   // Palm Beach International: KDJT in the simulator's current data (found 2026-12-08)
    };

    private Dictionary<string, (double lat, double lon)>? _positions;

    public IReadOnlyDictionary<string, (double lat, double lon)>? AllPositions()
    {
        if (_positions != null) return _positions;
        if (!DatabaseExists) return null;
        try
        {
            var d = new Dictionary<string, (double, double)>(StringComparer.OrdinalIgnoreCase);
            using var c = new SqliteConnection(_connectionString);
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT ident, icao, laty, lonx FROM airport";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var pos = (D(r["laty"]), D(r["lonx"]));
                if (r["icao"] is string icao && icao.Length > 0) d.TryAdd(icao, pos);
                if (r["ident"] is string ident && ident.Length > 0) d.TryAdd(ident, pos);
            }
            foreach (var (old, now) in FormerCodes)
                if (!d.ContainsKey(old) && d.TryGetValue(now, out var same)) d[old] = same;
            return _positions = d;
        }
        catch (Exception ex)
        {
            Log.Warn("NavData", $"AllPositions: {ex.Message}");
            return null;
        }
    }

    private Dictionary<string, string>? _names;

    public IReadOnlyDictionary<string, string>? AllNames()
    {
        if (_names != null) return _names;
        if (!DatabaseExists) return null;
        try
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using var c = new SqliteConnection(_connectionString);
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT ident, icao, name FROM airport";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                string name = r["name"] as string ?? "";
                if (r["icao"] is string icao && icao.Length > 0) d.TryAdd(icao, name);
                if (r["ident"] is string ident && ident.Length > 0) d[ident] = name;   // the ident's own airport wins, as GetAirport picks
            }
            foreach (var (old, now) in FormerCodes)
                if (!d.ContainsKey(old) && d.TryGetValue(now, out var same)) d[old] = same;
            return _names = d;
        }
        catch (Exception ex)
        {
            Log.Warn("NavData", $"AllNames: {ex.Message}");
            return null;
        }
    }

    private Dictionary<string, Services.FsaRunwayInfo>? _longest;

    /// <summary>Every airport's longest runway (length and width in feet, surface code), by ICAO code and ident,
    /// read once. Null when the database cannot be read.</summary>
    public IReadOnlyDictionary<string, Services.FsaRunwayInfo>? LongestRunways()
    {
        if (_longest != null) return _longest;
        if (!DatabaseExists) return null;
        try
        {
            var d = new Dictionary<string, Services.FsaRunwayInfo>(StringComparer.OrdinalIgnoreCase);
            using var c = new SqliteConnection(_connectionString);
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT ident, icao, longest_runway_length, longest_runway_width, longest_runway_surface FROM airport";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r["longest_runway_length"] is DBNull) continue;
                var info = new Services.FsaRunwayInfo(D(r["longest_runway_length"]), r["longest_runway_width"] is DBNull ? 0 : D(r["longest_runway_width"]),
                    r["longest_runway_surface"] as string ?? "");
                if (r["icao"] is string icao && icao.Length > 0) d.TryAdd(icao, info);
                if (r["ident"] is string ident && ident.Length > 0) d.TryAdd(ident, info);
            }
            return _longest = d;
        }
        catch (Exception ex)
        {
            Log.Warn("NavData", $"LongestRunways: {ex.Message}");
            return null;
        }
    }

    public Airport? GetAirport(string icao)
    {
        if (!DatabaseExists || string.IsNullOrWhiteSpace(icao)) return null;
        try
        {
            using var c = new SqliteConnection(_connectionString);
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = @"SELECT ident, icao, name, city, country, laty, lonx, altitude, mag_var FROM airport
                                WHERE icao = @i OR ident = @i ORDER BY (ident = @i) DESC LIMIT 1";   // the same airport GetStands picks
            cmd.Parameters.AddWithValue("@i", icao.Trim().ToUpperInvariant());   // idents are stored in capitals, so a plain compare uses the index
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return FormerCodes.TryGetValue(icao.Trim(), out var now) ? GetAirport(now) : null;
            string code = r["icao"] is string s && s.Length > 0 ? s : r["ident"]?.ToString() ?? icao;
            return new Airport(code, r["name"]?.ToString() ?? "", r["city"]?.ToString() ?? "", r["country"]?.ToString() ?? "",
                D(r["laty"]), D(r["lonx"]), D(r["altitude"]), D(r["mag_var"]));
        }
        catch (Exception ex)
        {
            Log.Warn("NavData", $"GetAirport({icao}): {ex.Message}");
            return null;
        }
    }

    /// <summary>One entry per runway END ("09L" and "27R" separately), with its true heading, length in feet and
    /// ILS (airport-scoped, so a shared ILS ident at another airport is never taken).</summary>
    public List<Runway> GetRunways(string icao)
    {
        var list = new List<Runway>();
        if (!DatabaseExists || string.IsNullOrWhiteSpace(icao)) return list;
        try
        {
            using var c = new SqliteConnection(_connectionString);
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = @"
                SELECT re.name, re.heading, re.laty, re.lonx, re.altitude, re.offset_threshold, r.length, r.width, r.surface,
                       (SELECT i.frequency FROM ils i WHERE i.ident = re.ils_ident AND i.loc_airport_ident = @i LIMIT 1) AS ils_freq,
                       (SELECT i.gs_pitch FROM ils i WHERE i.ident = re.ils_ident AND i.loc_airport_ident = @i LIMIT 1) AS ils_gs
                FROM runway r
                JOIN airport a ON a.airport_id = r.airport_id
                JOIN runway_end re ON re.runway_end_id IN (r.primary_end_id, r.secondary_end_id)
                WHERE a.icao = @i OR a.ident = @i
                ORDER BY re.name";
            cmd.Parameters.AddWithValue("@i", icao.Trim().ToUpperInvariant());   // idents are stored in capitals, so a plain compare uses the index
            using var rd = cmd.ExecuteReader();
            while (rd.Read())
            {
                double freq = rd["ils_freq"] is DBNull ? 0 : D(rd["ils_freq"]) / 1000.0;
                list.Add(new Runway
                {
                    AirportICAO = icao.ToUpperInvariant(),
                    RunwayID = rd["name"]?.ToString() ?? "",
                    Heading = D(rd["heading"]),
                    StartLat = D(rd["laty"]),
                    StartLon = D(rd["lonx"]),
                    ThresholdElevation = D(rd["altitude"]),
                    ThresholdOffset = D(rd["offset_threshold"]),
                    Length = D(rd["length"]),
                    Width = D(rd["width"]),
                    ILSFreq = freq,
                    ILSHasGlideslope = freq > 0 && rd["ils_gs"] is not DBNull && D(rd["ils_gs"]) > 0,
                    GlideslopeAngleDeg = freq > 0 && rd["ils_gs"] is not DBNull ? D(rd["ils_gs"]) : 0,
                });
            }
        }
        catch (Exception ex)
        {
            Log.Warn("NavData", $"GetRunways({icao}): {ex.Message}");
        }
        return list;
    }

    public List<string> GetNearbyAirportICAOs(double latitude, double longitude, double radiusNm)
    {
        var list = new List<string>();
        if (!DatabaseExists) return list;
        try
        {
            double latDelta = radiusNm / 60.0;
            double lonDelta = Math.Min(180, radiusNm / (60.0 * Math.Max(0.01, Math.Cos(latitude * Math.PI / 180.0))));
            using var c = new SqliteConnection(_connectionString);
            c.Open();
            using var cmd = c.CreateCommand();
            // the same box as NearestAirport, wrapping across 180 degrees of longitude: near the date line (Fiji,
            // the Aleutians) the airports just over the line are as near as the ones on this side
            cmd.CommandText = @"SELECT COALESCE(NULLIF(icao, ''), ident) AS code, laty, lonx FROM airport
                                WHERE laty BETWEEN @a AND @b
                                  AND (lonx BETWEEN @c AND @d OR lonx >= @c + 360 OR lonx <= @d - 360)";
            cmd.Parameters.AddWithValue("@a", latitude - latDelta);
            cmd.Parameters.AddWithValue("@b", latitude + latDelta);
            cmd.Parameters.AddWithValue("@c", longitude - lonDelta);
            cmd.Parameters.AddWithValue("@d", longitude + lonDelta);
            using var r = cmd.ExecuteReader();
            var found = new List<(string code, double score)>();
            while (r.Read())
                if (r["code"]?.ToString() is { Length: > 0 } code)
                    found.Add((code, NearnessScore(latitude, longitude, D(r["laty"]), D(r["lonx"]))));
            // nearest first, as before (the callers take the first few)
            list.AddRange(found.OrderBy(x => x.score).Select(x => x.code));
        }
        catch (Exception ex)
        {
            Log.Warn("NavData", $"GetNearbyAirportICAOs: {ex.Message}");
        }
        return list;
    }

    /// <summary>The order the nearby airports come in: degrees of latitude plus degrees of longitude apart, the
    /// longitude taken the short way round, so an airport just across the 180 degree line is near and not 359
    /// degrees away. Pure.</summary>
    internal static double NearnessScore(double lat, double lon, double otherLat, double otherLon)
    {
        double dLon = Math.Abs(otherLon - lon) % 360;
        if (dLon > 180) dLon = 360 - dLon;
        return Math.Abs(otherLat - lat) + dLon;
    }

    public List<NavStand> GetStands(string icao)
    {
        var list = new List<NavStand>();
        if (!DatabaseExists || string.IsNullOrWhiteSpace(icao)) return list;
        try
        {
            using var c = new SqliteConnection(_connectionString);
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = @"SELECT p.type, p.name, p.number, p.suffix, p.heading, p.laty, p.lonx, p.radius, p.has_jetway, p.airline_codes
                                FROM parking p JOIN airport a ON a.airport_id = p.airport_id
                                WHERE a.airport_id = (SELECT airport_id FROM airport WHERE icao = @i OR ident = @i
                                                      ORDER BY (ident = @i) DESC LIMIT 1)
                                ORDER BY p.name, p.number, p.suffix";
            cmd.Parameters.AddWithValue("@i", icao.Trim().ToUpperInvariant());   // idents are stored in capitals, so a plain compare uses the index
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new NavStand(
                    r["name"] as string ?? "", r["number"] is DBNull ? 0 : Convert.ToInt32(r["number"]), r["suffix"] as string ?? "",
                    (r["type"] as string ?? "").ToUpperInvariant(), D(r["laty"]), D(r["lonx"]), D(r["heading"]), D(r["radius"]),
                    !(r["has_jetway"] is DBNull) && Convert.ToInt32(r["has_jetway"]) == 1, r["airline_codes"] as string ?? ""));
            }
        }
        catch (Exception ex)
        {
            Log.Warn("NavData", $"GetStands({icao}): {ex.Message}");
        }
        return list;
    }

    /// <summary>
    /// The nearest open airport within <paramref name="radiusNm"/> whose longest runway is at least
    /// <paramref name="minRunwayFt"/> long (0: any airport), or null. Used to say where a flight on the live map is:
    /// a sizeable airport is a landmark a listener knows, a grass strip is not. The box search uses the indexed
    /// laty/lonx columns and wraps across 180 degrees of longitude.
    /// </summary>
    public Airport? NearestAirport(double latitude, double longitude, double radiusNm, int minRunwayFt)
    {
        if (!DatabaseExists) return null;
        try
        {
            double latDelta = radiusNm / 60.0;
            double lonDelta = Math.Min(180, radiusNm / (60.0 * Math.Max(0.01, Math.Cos(latitude * Math.PI / 180.0))));
            double west = longitude - lonDelta, east = longitude + lonDelta;
            using var c = new SqliteConnection(_connectionString);
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = @"SELECT ident, icao, name, city, country, laty, lonx, altitude, mag_var FROM airport
                                WHERE laty BETWEEN @a AND @b
                                  AND (lonx BETWEEN @c AND @d OR lonx >= @c + 360 OR lonx <= @d - 360)
                                  AND is_closed = 0 AND longest_runway_length >= @rwy";
            cmd.Parameters.AddWithValue("@a", latitude - latDelta);
            cmd.Parameters.AddWithValue("@b", latitude + latDelta);
            cmd.Parameters.AddWithValue("@c", west);
            cmd.Parameters.AddWithValue("@d", east);
            cmd.Parameters.AddWithValue("@rwy", minRunwayFt);
            using var r = cmd.ExecuteReader();
            Airport? best = null;
            double bestNm = double.MaxValue;
            while (r.Read())
            {
                double lat = D(r["laty"]), lon = D(r["lonx"]);
                double nm = FsaCompanion.Services.FsaLiveFlights.DistanceNm(latitude, longitude, lat, lon);
                if (nm > radiusNm || nm >= bestNm) continue;
                string code = r["icao"] is string s && s.Length > 0 ? s : r["ident"]?.ToString() ?? "";
                if (code.Length == 0) continue;
                bestNm = nm;
                best = new Airport(code, r["name"]?.ToString() ?? "", r["city"]?.ToString() ?? "", r["country"]?.ToString() ?? "",
                    lat, lon, D(r["altitude"]), D(r["mag_var"]));
            }
            return best;
        }
        catch (Exception ex)
        {
            Log.Warn("NavData", $"NearestAirport: {ex.Message}");
            return null;
        }
    }

    private static double D(object? o) => o == null || o is DBNull ? 0 : Convert.ToDouble(o, System.Globalization.CultureInfo.InvariantCulture);
}
