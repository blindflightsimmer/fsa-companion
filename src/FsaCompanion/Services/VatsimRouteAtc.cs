using System.Text.Json;
using System.Text.RegularExpressions;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>
/// The en-route control along a route. <see cref="Regions"/>: the centre regions the route crosses, in order.
/// <see cref="OnlineNow"/>: the centre and oceanic controllers online now whose airspace the route passes through, in
/// route order. <see cref="Booked"/>: those booked for the time the route passes through theirs.
/// </summary>
public sealed record VatsimRouteAtcResult(IReadOnlyList<string> Regions, IReadOnlyList<string> OnlineNow, IReadOnlyList<(string Name, VatsimBooking Booking)> Booked)
{
    public static readonly VatsimRouteAtcResult None = new(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<(string, VatsimBooking)>());

    /// <summary>"Centre online along your route now: London, Maastricht." (or "No centre controller online along your
    /// route now." when the route's regions are known and none is), then "Booked for when you pass: Shanwick oceanic
    /// from 14:00 to 18:00 UTC." when any is booked. Nothing at all when the route's regions could not be worked out.
    /// </summary>
    public IReadOnlyList<string> Lines
    {
        get
        {
            var lines = new List<string>();
            if (OnlineNow.Count > 0) lines.Add($"Centre online along your route now: {string.Join(", ", OnlineNow)}.");
            else if (Regions.Count > 0) lines.Add("No centre controller online along your route now.");
            if (Booked.Count > 0)
                lines.Add($"Booked for when you pass: {string.Join(", ", Booked.Select(b => $"{b.Name}{VatsimBookings.Trainee(b.Booking)} {VatsimBookings.Span(b.Booking.StartUtc, b.Booking.EndUtc)}"))}.");
            return lines;
        }
    }
}

/// <summary>
/// Pure: which en-route controllers cover a route. Done with VATSIM's own sector outlines (the VATSpy data in
/// <see cref="VatsimMapData"/>), not by guessing from callsign prefixes: each route point is tested against the
/// outlines, and a centre (_CTR) or oceanic (_FSS) callsign, online or booked, is matched to its outlines the way
/// <see cref="VatsimAtcNow"/> matches them (the region-wide controllers first, then the longest callsign prefix).
/// A controller counts when a route point lies inside its airspace; a booking when the route is inside that airspace
/// during the booked hours. Any failure gives no lines, never an exception.
/// </summary>
public static class VatsimRouteAtc
{
    private static readonly Regex OceanicWord = new(@"\bOceanic\b", RegexOptions.CultureInvariant);

    /// <param name="routePoints">Points along the route with the time each is passed, in order.</param>
    /// <param name="map">VATSIM's map data (<see cref="VatsimActivity.MapDataAsync"/>); null gives nothing.</param>
    /// <param name="feed">The live feed (<see cref="VatsimActivity.FeedAsync"/>); null leaves out who is online.</param>
    /// <param name="bookings">The controller bookings (<see cref="VatsimBookings.GetAsync"/>); null leaves them out.</param>
    public static VatsimRouteAtcResult Along(IReadOnlyList<(double lat, double lon, DateTime passUtc)>? routePoints, VatsimMapData? map,
        JsonElement? feed, IEnumerable<VatsimBooking>? bookings)
    {
        try
        {
            if (routePoints == null || routePoints.Count == 0 || map == null || !map.HasCentres) return VatsimRouteAtcResult.None;

            // the regions crossed: every outline a route point lies in, by its centre's plain name, in route order
            var nameOfBoundary = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var list in map.FirByPrefix.Values)
                foreach (var (boundary, name) in list) nameOfBoundary.TryAdd(boundary, name);
            var regions = new List<string>();
            foreach (var p in routePoints)
                foreach (var (id, area) in map.FirBoundaries)
                    if (nameOfBoundary.TryGetValue(id, out var name) && area.Contains(p.lat, p.lon) && !regions.Contains(Said(name))) regions.Add(Said(name));

            // the first and last time the route is inside an area; null when it never is
            (int first, DateTime from, DateTime to)? Passage(VatsimArea area)
            {
                (int first, DateTime from, DateTime to)? span = null;
                for (int i = 0; i < routePoints.Count; i++)
                {
                    var p = routePoints[i];
                    if (!area.Contains(p.lat, p.lon)) continue;
                    span = span is { } s ? (s.first, s.from < p.passUtc ? s.from : p.passUtc, s.to > p.passUtc ? s.to : p.passUtc) : (i, p.passUtc, p.passUtc);
                }
                return span;
            }
            var passages = new Dictionary<VatsimArea, (int first, DateTime from, DateTime to)?>();
            (int first, DateTime from, DateTime to)? PassageOf(VatsimArea area) => passages.TryGetValue(area, out var known) ? known : passages[area] = Passage(area);

            var online = new List<(int first, string name)>();
            if (feed is { ValueKind: JsonValueKind.Object } root && root.TryGetProperty("controllers", out var cs) && cs.ValueKind == JsonValueKind.Array)
                foreach (var c in cs.EnumerateArray())
                {
                    if (c.ValueKind != JsonValueKind.Object) continue;
                    if (c.TryGetProperty("facility", out var fac) && fac.TryGetInt32(out int f) && f == 0) continue;   // an observer
                    if (!c.TryGetProperty("callsign", out var cv) || cv.ValueKind != JsonValueKind.String || cv.GetString() is not { } callsign) continue;
                    foreach (var (name, area) in AreasOf(map, callsign))
                        if (PassageOf(area) is { } pass && !online.Any(o => o.name == name)) online.Add((pass.first, name));
                }

            var booked = new List<(int first, string name, VatsimBooking booking)>();
            if (bookings != null)
                foreach (var b in bookings)
                    foreach (var (name, area) in AreasOf(map, b.Callsign))
                        if (PassageOf(area) is { } pass && b.StartUtc <= pass.to && b.EndUtc >= pass.from
                            && !booked.Any(x => x.name == name && x.booking.StartUtc == b.StartUtc && x.booking.EndUtc == b.EndUtc && x.booking.Type == b.Type))
                            booked.Add((pass.first, name, b));

            return new VatsimRouteAtcResult(regions,
                online.OrderBy(o => o.first).Select(o => o.name).ToList(),
                booked.OrderBy(b => b.first).ThenBy(b => b.booking.StartUtc).Select(b => (b.name, b.booking)).ToList());
        }
        catch (Exception ex)
        {
            Log.Info("vatsim", $"route ATC: {ex.Message}");
            return VatsimRouteAtcResult.None;
        }
    }

    /// <summary>The lines of <see cref="Along"/>; none on any failure.</summary>
    public static IReadOnlyList<string> Lines(IReadOnlyList<(double lat, double lon, DateTime passUtc)>? routePoints, VatsimMapData? map,
        JsonElement? feed, IEnumerable<VatsimBooking>? bookings) => Along(routePoints, map, feed, bookings).Lines;

    /// <summary>The airspace a centre or oceanic callsign works ("LON_S_CTR", "EGGX_FSS"), each outline with the name
    /// said for it; nothing for any other callsign, or one the map data does not know.</summary>
    public static List<(string name, VatsimArea area)> AreasOf(VatsimMapData map, string callsign)
    {
        var areas = new List<(string, VatsimArea)>();
        int us = callsign.LastIndexOf('_');
        if (us <= 0) return areas;
        string suffix = callsign[(us + 1)..].ToUpperInvariant(), head = callsign[..us].ToUpperInvariant();
        if (suffix is not ("CTR" or "FSS")) return areas;
        if (map.Uirs.TryGetValue(head, out var uir))
        {
            // a region-wide controller ("EURM_FSS"): every centre it is made of
            foreach (var fir in uir.firs)
                if (map.FirBoundaries.TryGetValue(fir, out var a)) areas.Add((Said(uir.name), a));
            return areas;
        }
        foreach (var prefix in VatsimAtcNow.Prefixes(head))
            if (map.FirByPrefix.TryGetValue(prefix, out var firs))
            {
                foreach (var (boundary, name) in firs)
                    if (map.FirBoundaries.TryGetValue(boundary, out var a)) areas.Add((Said(name), a));
                break;
            }
        return areas;
    }

    /// <summary>"Shanwick Oceanic" is said "Shanwick oceanic"; any other name as it is.</summary>
    private static string Said(string name) => OceanicWord.Replace(name, "oceanic");
}
