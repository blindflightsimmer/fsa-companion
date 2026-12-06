using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FsaCompanion.Services;

/// <summary>One SIGMET: a warning of severe weather over an area, between two levels, for a time.</summary>
public sealed record FsaSigmet(string Key, string Hazard, string Qualifier, string Region, int BaseFt, int TopFt,
    DateTime FromUtc, DateTime UntilUtc, List<(double lat, double lon)> Coords, bool Area, string Raw);

/// <summary>A point along the planned route: position, planned altitude, minutes from take-off, distance to go.</summary>
public sealed record FsaRoutePoint(double Lat, double Lon, int AltitudeFt, double ElapsedMinutes, double ToGoNm, string NearIdent);

/// <summary>A SIGMET the route goes through: where it first meets it, and when.</summary>
public sealed record FsaSigmetHit(FsaSigmet Sigmet, FsaRoutePoint At, DateTime AtUtc);

/// <summary>
/// Pure: the SIGMETs (from the public aviation weather service, international and US) that will genuinely affect
/// this flight, and nothing else. A SIGMET counts only when the route still to fly passes through its area, at the
/// altitude the plan has the aircraft at there (within 1,000 feet of the band), while it is in force (from half an
/// hour before it starts). Everything else, the hundreds of SIGMETs elsewhere in the world, above or below the
/// flight, or over before the aircraft gets there, is left out.
/// </summary>
public static class FsaSigmets
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public const int LevelMarginFt = 1000;
    public const double LineBufferNm = 20;

    // ---------------- reading the service ----------------

    /// <summary>The international SIGMETs (api/data/isigmet?format=json).</summary>
    public static List<FsaSigmet> ParseInternational(JsonElement root)
    {
        var list = new List<FsaSigmet>();
        if (root.ValueKind != JsonValueKind.Array) return list;
        foreach (var s in root.EnumerateArray())
        {
            var coords = Coords(s);
            if (coords.Count == 0) continue;
            string geom = Str(s, "geom").ToUpperInvariant();
            int top = Int(s, "top");
            list.Add(new FsaSigmet($"{Str(s, "icaoId")}/{Str(s, "firId")}/{Str(s, "seriesId")}/{Int(s, "validTimeFrom")}", Str(s, "hazard").ToUpperInvariant(),
                Str(s, "qualifier"), Region(Str(s, "firName"), Str(s, "firId")), Int(s, "base"), top > 0 ? top : 60000,
                Unix(s, "validTimeFrom"), Unix(s, "validTimeTo"), coords, geom is "" or "AREA" && coords.Count >= 3, Str(s, "rawSigmet")));
        }
        return list;
    }

    /// <summary>The US SIGMETs (api/data/airsigmet?format=json&amp;type=sigmet); AIRMETs are not asked for.</summary>
    public static List<FsaSigmet> ParseUs(JsonElement root)
    {
        var list = new List<FsaSigmet>();
        if (root.ValueKind != JsonValueKind.Array) return list;
        foreach (var s in root.EnumerateArray())
        {
            if (!Str(s, "airSigmetType").Equals("SIGMET", StringComparison.OrdinalIgnoreCase) && Str(s, "airSigmetType").Length > 0) continue;
            var coords = Coords(s);
            if (coords.Count == 0) continue;
            int low = Int(s, "altitudeLow1") is int l1 and > 0 ? l1 : Int(s, "altitudeLow2");
            int hi = Int(s, "altitudeHi2") is int h2 and > 0 ? h2 : Int(s, "altitudeHi1");
            list.Add(new FsaSigmet($"US/{Str(s, "seriesId")}/{Int(s, "validTimeFrom")}", Str(s, "hazard").ToUpperInvariant(), "", "the United States",
                low, hi > 0 ? hi : 60000, Unix(s, "validTimeFrom"), Unix(s, "validTimeTo"), coords, coords.Count >= 3, Str(s, "rawAirSigmet")));
        }
        return list;
    }

    // ---------------- reissues ----------------

    /// <summary>How long after a SIGMET ends a new one for the same hazard and area still counts as its reissue.</summary>
    public static readonly TimeSpan ReissueGrace = TimeSpan.FromMinutes(30);

    /// <summary>A warned SIGMET as kept in the log: hazard, qualifier and area, and when it ends.</summary>
    public static string Warned(FsaSigmet s) =>
        $"{s.Hazard}|{s.Qualifier}|{s.Region}|{s.UntilUtc.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>True when a SIGMET with the same hazard, qualifier and area was already warned about and was still in
    /// force (or ended within <see cref="ReissueGrace"/>) when this one began: the office reissued it, often every few
    /// hours for one storm, and a new warning each time told the pilot nothing new.</summary>
    public static bool IsReissue(FsaSigmet s, IEnumerable<string> warned)
    {
        string head = $"{s.Hazard}|{s.Qualifier}|{s.Region}|";
        foreach (var w in warned)
        {
            if (!w.StartsWith(head, StringComparison.Ordinal)
                || !long.TryParse(w.AsSpan(head.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out long ticks)) continue;
            if (new DateTime(ticks, DateTimeKind.Utc) + ReissueGrace >= s.FromUtc.ToUniversalTime()) return true;
        }
        return false;
    }

    // ---------------- the route ----------------

    /// <summary>The planned route as points about every 10 nautical miles, with altitude and time between waypoints
    /// interpolated, and each point's distance to the destination.</summary>
    public static List<FsaRoutePoint> Route(IReadOnlyList<FsaNavFix> navlog, double destLat, double destLon)
    {
        var pts = new List<FsaRoutePoint>();
        for (int i = 0; i < navlog.Count; i++)
        {
            var b = navlog[i];
            if (i > 0)
            {
                var a = navlog[i - 1];
                double leg = FsaFuelCheck.Nm(a.Lat, a.Lon, b.Lat, b.Lon);
                int steps = Math.Clamp((int)(leg / 10), 0, 200);
                for (int k = 1; k < steps; k++)
                {
                    double f = (double)k / steps;
                    double lat = a.Lat + (b.Lat - a.Lat) * f, lon = a.Lon + LonDiff(a.Lon, b.Lon) * f;
                    pts.Add(new FsaRoutePoint(lat, lon, (int)(a.AltitudeFt + (b.AltitudeFt - a.AltitudeFt) * f), a.ElapsedMinutes + (b.ElapsedMinutes - a.ElapsedMinutes) * f,
                        FsaFuelCheck.Nm(lat, lon, destLat, destLon), f < 0.5 ? a.Ident : b.Ident));
                }
            }
            pts.Add(new FsaRoutePoint(b.Lat, b.Lon, b.AltitudeFt, b.ElapsedMinutes, FsaFuelCheck.Nm(b.Lat, b.Lon, destLat, destLon), b.Ident));
        }
        return pts;
    }

    /// <summary>The SIGMETs the route still to fly goes through. <paramref name="timeAt"/> gives the time the aircraft
    /// will be at a point; points behind the aircraft (further from the destination than it is) do not count.</summary>
    public static List<FsaSigmetHit> Affecting(IEnumerable<FsaSigmet> sigmets, IReadOnlyList<FsaRoutePoint> route, double aircraftToGoNm, Func<FsaRoutePoint, DateTime> timeAt)
    {
        var hits = new List<FsaSigmetHit>();
        var ahead = route.Where(p => p.ToGoNm <= aircraftToGoNm + 5).ToList();
        foreach (var s in sigmets)
            foreach (var p in ahead)
            {
                if (p.AltitudeFt < s.BaseFt - LevelMarginFt || p.AltitudeFt > s.TopFt + LevelMarginFt) continue;
                var t = timeAt(p);
                if (t < s.FromUtc.AddMinutes(-30) || t > s.UntilUtc) continue;
                if (!(s.Area ? Inside(s.Coords, p.Lat, p.Lon) : NearLine(s.Coords, p.Lat, p.Lon, LineBufferNm))) continue;
                hits.Add(new FsaSigmetHit(s, p, t));
                break;
            }
        return hits.OrderBy(h => h.AtUtc).ToList();
    }

    // ---------------- words ----------------

    /// <summary>The message lines for the SIGMETs that affect the route.</summary>
    public static List<string> Lines(IReadOnlyList<FsaSigmetHit> hits)
    {
        var l = new List<string>();
        foreach (var h in hits)
        {
            var s = h.Sigmet;
            string band = s.BaseFt <= 0 ? $"from the surface to {Level(s.TopFt)}" : s.TopFt >= 60000 ? $"above {Level(s.BaseFt)}" : $"from {Level(s.BaseFt)} to {Level(s.TopFt)}";
            l.Add($"{Capital(HazardWords(s.Hazard, s.Qualifier))}, {band}, over {s.Region}, valid until {s.UntilUtc.ToString("HH:mm", Inv)} UTC.");
            l.Add($"Your route goes through it near {h.At.NearIdent} at {Level(h.At.AltitudeFt)}, around {h.AtUtc.ToString("HH:mm", Inv)} UTC.");
        }
        foreach (var h in hits.Where(h => h.Sigmet.Raw.Length > 0)) l.Add("As issued: " + Regex.Replace(h.Sigmet.Raw, @"\s+", " ").Trim());
        return l;
    }

    public static string HazardWords(string hazard, string qualifier)
    {
        string q = qualifier.ToUpperInvariant();
        string what = hazard switch
        {
            "TS" or "CONVECTIVE" => q.Contains("SQL") ? "a squall line of thunderstorms" : q.Contains("EMBD") ? "embedded thunderstorms" : q.Contains("OBSC") ? "obscured thunderstorms" : q.Contains("FRQ") ? "frequent thunderstorms" : "thunderstorms",
            "TURB" => "severe turbulence",
            "ICE" => q.Contains("FZRA") ? "severe icing in freezing rain" : "severe icing",
            "MTW" => "severe mountain waves",
            "VA" => "volcanic ash",
            "TC" => "a tropical cyclone",
            "DS" => "a heavy duststorm",
            "SS" => "a heavy sandstorm",
            "RDOACT" => "a radioactive cloud",
            "IFR" => "low cloud and visibility",
            _ => hazard.Length > 0 ? $"a {hazard.ToLowerInvariant()} SIGMET" : "a SIGMET",
        };
        if (hazard is "TS" or "CONVECTIVE" && q.Contains("GR")) what += " with hail";
        return what;
    }

    private static string Level(int ft) => ft >= 18000 ? $"flight level {ft / 100}" : $"{ft.ToString("N0", Inv)} feet";
    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private static string Region(string firName, string firId)
    {
        string name = Regex.Replace(firName, @"^\w{4}\s+", "").Trim();
        name = Regex.Replace(name.ToLowerInvariant(), @"\b\w", m => m.Value.ToUpperInvariant());
        if (name.Length == 0) return firId.Length > 0 ? $"the {firId} region" : "the area given";
        return firId.Length > 0 ? $"the {name} region ({firId})" : $"the {name} region";
    }

    // ---------------- geometry ----------------

    /// <summary>
    /// Point in polygon (ray casting). The polygon's longitudes are unwrapped edge by edge (so one across the date line
    /// stays one piece), and the point is taken within half a world of the polygon's middle. Measuring each corner
    /// from the POINT instead split any area lying at the point's opposite longitude: its corners wrapped both ways and
    /// the polygon stretched round the globe, so a Montreal to Chicago flight (about 80 W) was "inside" a turbulence
    /// SIGMET over Mongolia (about 100 E) at the same latitude (2026-12-03).
    /// </summary>
    public static bool Inside(IReadOnlyList<(double lat, double lon)> poly, double lat, double lon)
    {
        if (poly.Count < 3) return false;
        var xs = new double[poly.Count];
        xs[0] = poly[0].lon;
        for (int k = 1; k < poly.Count; k++) xs[k] = xs[k - 1] + LonDiff(poly[k - 1].lon, poly[k].lon);
        double mid = (xs.Min() + xs.Max()) / 2;
        double x = mid + LonDiff(mid, lon);
        bool inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            double xi = xs[i], yi = poly[i].lat, xj = xs[j], yj = poly[j].lat;
            if ((yi > lat) != (yj > lat) && x < (xj - xi) * (lat - yi) / (yj - yi) + xi) inside = !inside;
        }
        return inside;
    }

    /// <summary>Within this distance of a point or a line of points.</summary>
    public static bool NearLine(IReadOnlyList<(double lat, double lon)> line, double lat, double lon, double nm)
    {
        if (line.Count == 1) return FsaFuelCheck.Nm(lat, lon, line[0].lat, line[0].lon) <= nm;
        for (int i = 1; i < line.Count; i++)
        {
            var (a, b) = (line[i - 1], line[i]);
            double leg = FsaFuelCheck.Nm(a.lat, a.lon, b.lat, b.lon);
            int steps = Math.Max(1, (int)(leg / 5));
            for (int k = 0; k <= steps; k++)
            {
                double f = (double)k / steps;
                if (FsaFuelCheck.Nm(lat, lon, a.lat + (b.lat - a.lat) * f, a.lon + LonDiff(a.lon, b.lon) * f) <= nm) return true;
            }
        }
        return false;
    }

    private static double LonDiff(double from, double to)
    {
        double d = to - from;
        while (d > 180) d -= 360;
        while (d < -180) d += 360;
        return d;
    }

    private static List<(double, double)> Coords(JsonElement s)
    {
        var list = new List<(double, double)>();
        if (!s.TryGetProperty("coords", out var c) || c.ValueKind != JsonValueKind.Array) return list;
        foreach (var p in c.EnumerateArray())
            if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty("lat", out var la) && p.TryGetProperty("lon", out var lo)
                && la.TryGetDouble(out double lat) && lo.TryGetDouble(out double lon))
                list.Add((lat, lon));
        return list;
    }

    private static string Str(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() ?? "" : "";
    private static int Int(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) ? (int)d : 0;
    private static DateTime Unix(JsonElement e, string n) => DateTimeOffset.FromUnixTimeSeconds(Int(e, n)).UtcDateTime;
}
