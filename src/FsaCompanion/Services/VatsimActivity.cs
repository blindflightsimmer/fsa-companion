using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>A VATSIM event: its airports, and the routes it names (an event at one airport names none).</summary>
public sealed record VatsimEvent(int Id, string Name, string Type, DateTime StartUtc, DateTime EndUtc,
    IReadOnlyList<string> Airports, IReadOnlyList<(string Dep, string Arr)> Routes, string Summary, string Link)
{
    /// <summary>The event's full description (the calendar's "description"), for what the short one leaves out:
    /// slot booking, above all. Empty when the calendar gives none.</summary>
    public string Description { get; init; } = "";
    /// <summary>One of its organisers is VATSIM itself (the calendar's "organised_by_vatsim"), not a division.</summary>
    public bool OrganisedByVatsim { get; init; }

    /// <summary>The divisions of the event's organisers ("USA", "EUD", "VATUK"), upper case; empty when not given.</summary>
    public IReadOnlyList<string> Divisions { get; init; } = Array.Empty<string>();
}

/// <summary>An airport busy on VATSIM now: pilots waiting to leave it, and pilots on their way in.</summary>
public sealed record VatsimBusyAirport(string Icao, int Departing, int Arriving)
{
    public int Total => Departing + Arriving;
}

/// <summary>One way of flying to an event: from one airport to another, into an airport, or out of one.</summary>
public sealed record VatsimEventLeg(string? Dep, string? Arr, string Label);

/// <summary>Which events to show by time.</summary>
public enum VatsimEventWhen { OnNow, Next24Hours, Next7Days, AllUpcoming }

/// <summary>
/// VATSIM's own public data, with no sign-in and no key, and none of the FS Airlines allowance: the events calendar
/// (my.vatsim.net, read 2026-11-29: 243 events with name, type, start and end, airports and routes) and the live feed
/// (every connected pilot and prefiled plan). Each answer is kept a few minutes; a failure answers null and is logged.
/// </summary>
public sealed class VatsimActivity
{
    public const string EventsUrl = "https://my.vatsim.net/api/v2/events/latest";
    private static readonly TimeSpan EventsTtl = TimeSpan.FromMinutes(15), TrafficTtl = TimeSpan.FromMinutes(2);

    private readonly HttpClient _http;
    /// <summary>Where an airport is (the navigation database), for telling a pilot waiting to depart from one who
    /// has landed and parked at the other end. Null: no check.</summary>
    public Func<string, (double lat, double lon)?>? AirportAt { get; set; }
    private (DateTime at, List<VatsimEvent>? events) _events;
    private (DateTime at, List<VatsimBusyAirport>? busy, VatsimAtcNow? atc) _feed;
    private Task<bool>? _feedRead;
    /// <summary>The last live feed read, whole (a copy that outlives the download), for <see cref="FeedAsync"/>.</summary>
    private JsonElement? _feedRoot;

    /// <summary>Whether an ICAO code is an airport (the navigation database): how a three-letter controller callsign
    /// ("JFK_TWR") finds its airport. Null: four-letter callsigns only.</summary>
    public Func<string, bool>? IsAirport { get; set; }

    public VatsimActivity(HttpClient? http = null)
    {
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        if (http == null) _http.DefaultRequestHeaders.UserAgent.ParseAdd($"FSACompanion/{AppPaths.Version}");
    }

    public async Task<List<VatsimEvent>?> EventsAsync(bool refresh = false)
    {
        if (!refresh && _events.events != null && DateTime.UtcNow - _events.at < EventsTtl) return _events.events;
        try
        {
            // download and parse away from the window's thread, so the tab never freezes while it reads
            var list = await Task.Run(async () => VatsimEvents.Parse(await _http.GetStringAsync(EventsUrl).ConfigureAwait(false)));
            _events = (DateTime.UtcNow, list);
            return list;
        }
        catch (Exception ex) { Log.Info("vatsim", $"events: {ex.Message}"); return refresh ? null : _events.events; }
    }

    /// <summary>After a failed read, the last answer is still given for this long; older than that it is not "now"
    /// any more (traffic and controllers from an hour ago read out as the present), so the answer is null.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(10);

    /// <summary>Whether the last good answer may still stand in after a failed read. Pure.</summary>
    internal static bool StillUsable(DateTime readAtUtc, DateTime nowUtc) => nowUtc - readAtUtc <= StaleAfter;

    public async Task<List<VatsimBusyAirport>?> BusyAirportsAsync(bool refresh = false)
    {
        bool ok = await ReadFeedAsync(refresh);
        return ok || !refresh && StillUsable(_feed.at, DateTime.UtcNow) ? _feed.busy : null;
    }

    /// <summary>Who is controlling on VATSIM now, at each airport and over it (approach and centre, from VATSIM's map
    /// data); null when the feed could not be read. From the same live feed as <see cref="BusyAirportsAsync"/>, kept the
    /// same two minutes.</summary>
    public async Task<VatsimAtcNow?> AtcAsync(bool refresh = false)
    {
        bool ok = await ReadFeedAsync(refresh);
        return ok || !refresh && StillUsable(_feed.at, DateTime.UtcNow) ? _feed.atc : null;
    }

    /// <summary>The live feed itself (every pilot, prefiled plan and controller), from the same shared two-minute read
    /// as <see cref="BusyAirportsAsync"/>; null when it could not be read. For the arrival forecast and the
    /// controllers along a route.</summary>
    public async Task<JsonElement?> FeedAsync(bool refresh = false)
    {
        bool ok = await ReadFeedAsync(refresh);
        return ok || !refresh && StillUsable(_feed.at, DateTime.UtcNow) ? _feedRoot : null;
    }

    /// <summary>One read of the live feed for both lists (one already under way is shared). False when it failed.</summary>
    private Task<bool> ReadFeedAsync(bool refresh)
    {
        if (!refresh && _feed.busy != null && DateTime.UtcNow - _feed.at < TrafficTtl) return Task.FromResult(true);
        if (_feedRead is { IsCompleted: false } running) return running;
        return _feedRead = ReadFeedCoreAsync();
    }

    // ------------------------------------------------------------------ VATSIM's map data

    /// <summary>Where VATSIM says its current map files are (VATSpy: airports, centres, sector outlines).</summary>
    public const string MapDataUrl = "https://api.vatsim.net/api/map_data/";
    /// <summary>The approach areas (SimAware TRACON project), always the latest release.</summary>
    public const string TraconUrl = "https://github.com/vatsimnetwork/simaware-tracon-project/releases/latest/download/TRACONBoundaries.geojson";
    private static readonly TimeSpan MapDataTtl = TimeSpan.FromDays(7);
    private static string MapFolder => Path.Combine(AppPaths.DataFolder, "vatsim-map");
    private VatsimMapData? _map;
    private Task<VatsimMapData?>? _mapRead;

    /// <summary>VATSIM's map data: kept on disk and downloaded again once a week (about 5 MB); null when it has never
    /// been read, in which case only the airports' own controllers are known.</summary>
    public Task<VatsimMapData?> MapDataAsync()
    {
        if (_map != null) return Task.FromResult<VatsimMapData?>(_map);
        return _mapRead ??= ReadMapDataAsync();
    }

    private async Task<VatsimMapData?> ReadMapDataAsync()
    {
        try
        {
            Directory.CreateDirectory(MapFolder);
            string dat = Path.Combine(MapFolder, "VATSpy.dat"), fir = Path.Combine(MapFolder, "Boundaries.geojson"), tracon = Path.Combine(MapFolder, "TRACONBoundaries.geojson");
            bool stale = new[] { dat, fir, tracon }.Any(f => !File.Exists(f) || DateTime.UtcNow - File.GetLastWriteTimeUtc(f) > MapDataTtl);
            if (stale)
            {
                try
                {
                    using var doc = JsonDocument.Parse(await _http.GetStringAsync(MapDataUrl).ConfigureAwait(false));
                    string? datUrl = doc.RootElement.TryGetProperty("vatspy_dat_url", out var a) ? a.GetString() : null;
                    string? firUrl = doc.RootElement.TryGetProperty("fir_boundaries_geojson_url", out var b) ? b.GetString() : null;
                    foreach (var (url, file) in new[] { (datUrl, dat), (firUrl, fir), (TraconUrl, tracon) })
                    {
                        if (url == null) continue;
                        string text = await _http.GetStringAsync(url).ConfigureAwait(false);
                        if (text.Length > 1000) AtomicFile.Write(file, text);   // never replace a good copy with an error page
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or JsonException)
                {
                    Log.Info("vatsim", $"map data: {ex.Message} (using the copy kept, if any)");
                }
            }
            string? Read(string f) => File.Exists(f) ? File.ReadAllText(f) : null;
            var map = await Task.Run(() => VatsimMapData.Parse(Read(dat), Read(fir), Read(tracon))).ConfigureAwait(false);
            Log.Info("vatsim", $"map data: {map.Airports.Count} airports, {map.FirBoundaries.Count} centre outlines, {map.TraconByPrefix.Count} approach prefixes");
            if (map.HasCentres) _map = map;
            return map.HasCentres ? map : null;
        }
        catch (Exception ex) { Log.Info("vatsim", $"map data: {ex.Message}"); return null; }
        finally { if (_map == null) _mapRead = null; }   // try again next time
    }

    private async Task<bool> ReadFeedCoreAsync()
    {
        try
        {
            // the live feed is several megabytes and every pilot on the ground is checked against the navigation
            // database: all of it away from the window's thread, or the tab freezes for seconds while it reads
            var airportAt = AirportAt;
            var isAirport = IsAirport;
            var map = await MapDataAsync();
            var (busy, atc, root) = await Task.Run(async () =>
            {
                await using var stream = await _http.GetStreamAsync(VatsimStandData.FeedUrl).ConfigureAwait(false);
                using var doc = await JsonDocument.ParseAsync(stream).ConfigureAwait(false);
                return (VatsimTraffic.Busiest(doc.RootElement, airportAt: airportAt), VatsimAtcNow.Build(doc.RootElement, map, isAirport, airportAt), doc.RootElement.Clone());
            });
            _feedRoot = root;
            _feed = (DateTime.UtcNow, busy, atc);
            return true;
        }
        catch (Exception ex) { Log.Info("vatsim", $"traffic: {ex.Message}"); return false; }
    }
}

/// <summary>Pure: the events calendar.</summary>
public static class VatsimEvents
{
    public static List<VatsimEvent> Parse(string json)
    {
        var list = new List<VatsimEvent>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return list;
        foreach (var e in data.EnumerateArray())
        {
            if (!TryTime(e, "start_time", out var start) || !TryTime(e, "end_time", out var end)) continue;
            var airports = new List<string>();
            if (e.TryGetProperty("airports", out var aps) && aps.ValueKind == JsonValueKind.Array)
                foreach (var a in aps.EnumerateArray())
                    if (Str(a, "icao") is { Length: >= 3 } icao && !airports.Contains(icao.ToUpperInvariant())) airports.Add(icao.ToUpperInvariant());
            var routes = new List<(string, string)>();
            if (e.TryGetProperty("routes", out var rs) && rs.ValueKind == JsonValueKind.Array)
                foreach (var r in rs.EnumerateArray())
                    if (Str(r, "departure") is { Length: >= 3 } d && Str(r, "arrival") is { Length: >= 3 } a2)
                    {
                        var leg = (d.ToUpperInvariant(), a2.ToUpperInvariant());
                        if (!routes.Contains(leg)) routes.Add(leg);
                    }
            list.Add(new VatsimEvent(e.TryGetProperty("id", out var id) && id.TryGetInt32(out int n) ? n : 0,
                Clean(Str(e, "name") ?? ""), Str(e, "type") ?? "", start, end, airports, routes,
                Clean(Str(e, "short_description") ?? ""), Str(e, "link") ?? "")
            {
                Description = Clean(Str(e, "description") ?? ""),
                OrganisedByVatsim = e.TryGetProperty("organisers", out var orgs) && orgs.ValueKind == JsonValueKind.Array
                    && orgs.EnumerateArray().Any(o => o.ValueKind == JsonValueKind.Object && o.TryGetProperty("organised_by_vatsim", out var v) && v.ValueKind == JsonValueKind.True),
                Divisions = e.TryGetProperty("organisers", out var orgs2) && orgs2.ValueKind == JsonValueKind.Array
                    ? orgs2.EnumerateArray().Where(o => o.ValueKind == JsonValueKind.Object).Select(o => (Str(o, "division") ?? "").Trim().ToUpperInvariant()).Where(d => d.Length > 0).Distinct().ToList()
                    : Array.Empty<string>(),
            });
        }
        return list.OrderBy(x => x.StartUtc).ToList();
    }

    /// <summary>The events shown for a time choice: still running or starting within it; with <paramref name="served"/>,
    /// only those touching an airport in it (the airline's schedule). Controller exams are left out: a pilot's event
    /// is about traffic, an exam about one controller.</summary>
    public static List<VatsimEvent> Filter(IEnumerable<VatsimEvent> events, DateTime nowUtc, VatsimEventWhen when, ISet<string>? served = null) =>
        events.Where(e => e.EndUtc > nowUtc)
            .Where(e => !e.Type.Contains("Exam", StringComparison.OrdinalIgnoreCase) && !e.Name.Contains("Exam]", StringComparison.OrdinalIgnoreCase))
            .Where(e => e.Airports.Count > 0 || e.Routes.Count > 0)
            .Where(e => when switch
            {
                VatsimEventWhen.OnNow => e.StartUtc <= nowUtc,
                VatsimEventWhen.Next24Hours => e.StartUtc <= nowUtc.AddHours(24),
                VatsimEventWhen.Next7Days => e.StartUtc <= nowUtc.AddDays(7),
                _ => true,
            })
            .Where(e => served == null || AirportsOf(e).Any(served.Contains))
            .ToList();

    public static IEnumerable<string> AirportsOf(VatsimEvent e) =>
        e.Airports.Concat(e.Routes.SelectMany(r => new[] { r.Dep, r.Arr })).Distinct();

    /// <summary>"Spilled Milk Run Monday: Gold Coast and Sydney. On now until 1100 UTC. Routes: YBCG to YSSY, YSSY to YBCG."</summary>
    public static string Describe(VatsimEvent e, DateTime nowUtc, Func<string, string> nameOf)
    {
        var airports = e.Airports.Count > 0 ? e.Airports : AirportsOf(e).ToList();
        string where = airports.Count == 0 ? "" : ": " + JoinAnd(airports.Take(4).Select(nameOf).ToList()) + (airports.Count > 4 ? $" and {airports.Count - 4} more" : "");
        string when = e.StartUtc <= nowUtc
            ? $"On now until {Time(e.EndUtc, nowUtc)}"
            : $"{Time(e.StartUtc, nowUtc)} to {e.EndUtc:HHmm} UTC, {Until(e.StartUtc - nowUtc)}";
        string routes = e.Routes.Count == 0 ? "" : " Routes: " + string.Join(", ", e.Routes.Take(4).Select(r => $"{r.Dep} to {r.Arr}")) + (e.Routes.Count > 4 ? $" and {e.Routes.Count - 4} more" : "") + ".";
        return $"{e.Name}{where}. {when}.{routes}";
    }

    /// <summary>The ways to fly into an event (<paramref name="into"/>) or out of it: each route it names that ends
    /// (or starts) at one of its airports, then each of its airports. An event naming routes but no airports offers
    /// the routes' ends (or starts).</summary>
    public static List<VatsimEventLeg> Legs(VatsimEvent e, Func<string, string> nameOf, bool into)
    {
        var legs = new List<VatsimEventLeg>();
        var airports = e.Airports.Count > 0 ? e.Airports.ToList()
            : e.Routes.Select(r => into ? r.Arr : r.Dep).Distinct().ToList();
        foreach (var (dep, arr) in e.Routes)
            if (airports.Contains(into ? arr : dep)) legs.Add(new(dep, arr, $"The event route {nameOf(dep)} to {nameOf(arr)}"));
        foreach (var ap in airports)
            legs.Add(into ? new(null, ap, $"Into {nameOf(ap)}") : new(ap, null, $"Out of {nameOf(ap)}"));
        return legs;
    }

    private static string Time(DateTime t, DateTime now) =>
        t.Date == now.Date ? $"{t:HHmm} UTC" : t.Date == now.Date.AddDays(1) ? $"tomorrow {t:HHmm} UTC" : $"{t.ToString("dddd d MMMM", CultureInfo.InvariantCulture)} {t:HHmm} UTC";

    internal static string Until(TimeSpan span) =>
        span.TotalMinutes < 60 ? $"in {Count(Math.Max(1, (int)span.TotalMinutes), "minute")}"
        : span.TotalHours < 48 ? $"in {Count((int)Math.Round(span.TotalHours), "hour")}" : $"in {Count((int)Math.Round(span.TotalDays), "day")}";

    /// <summary>"1 minute", "2 minutes".</summary>
    internal static string Count(int n, string unit) => $"{n} {unit}{(n == 1 ? "" : "s")}";

    private static string JoinAnd(List<string> items) =>
        items.Count <= 1 ? string.Concat(items) : string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1];

    private static string Clean(string s) => System.Text.RegularExpressions.Regex.Replace(s.Replace('�', ' '), @"\s+", " ").Trim();

    private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool TryTime(JsonElement e, string name, out DateTime t)
    {
        t = default;
        return Str(e, name) is { } s && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t);
    }
}

/// <summary>Pure: the busiest airports in VATSIM's live feed.</summary>
public static class VatsimTraffic
{
    /// <summary>Under this ground speed a pilot with a plan from an airport is still there, waiting to leave.</summary>
    public const int OnGroundKts = 40;

    /// <summary>Each airport's pilots waiting to leave (connected and slow, or prefiled) and pilots on their way in
    /// (connected, moving, planned to it), busiest first.</summary>
    public static List<VatsimBusyAirport> Busiest(JsonElement root, int max = 30, Func<string, (double lat, double lon)?>? airportAt = null)
    {
        // a pilot on the ground is departing only while still at the departure airport: one who has landed and
        // parked (or is taxiing in) at the other end is neither departing nor inbound any more
        bool AwayFromDeparture(JsonElement p, string? dep)
        {
            if (airportAt == null || dep is not { Length: 4 }) return false;
            if (!(p.TryGetProperty("latitude", out var la) && la.TryGetDouble(out double lat)
                  && p.TryGetProperty("longitude", out var lo) && lo.TryGetDouble(out double lon))) return false;
            return airportAt(dep.ToUpperInvariant()) is { } at && FsaLiveFlights.DistanceNm(lat, lon, at.lat, at.lon) > 10;
        }
        // each airport is looked up once, not once per pilot waiting there (hundreds at a busy hub)
        if (airportAt != null)
        {
            var lookup = airportAt;
            var seen = new Dictionary<string, (double lat, double lon)?>(StringComparer.OrdinalIgnoreCase);
            airportAt = icao => seen.TryGetValue(icao, out var at) ? at : seen[icao] = lookup(icao);
        }
        var dep = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var arr = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        void Add(Dictionary<string, int> d, string? icao) { if (icao is { Length: 4 }) d[icao.ToUpperInvariant()] = d.GetValueOrDefault(icao.ToUpperInvariant()) + 1; }
        if (root.TryGetProperty("pilots", out var pilots) && pilots.ValueKind == JsonValueKind.Array)
            foreach (var p in pilots.EnumerateArray())
            {
                if (!p.TryGetProperty("flight_plan", out var fp) || fp.ValueKind != JsonValueKind.Object) continue;
                int gs = p.TryGetProperty("groundspeed", out var g) && g.TryGetInt32(out int v) ? v : 0;
                if (gs < OnGroundKts) { if (!AwayFromDeparture(p, Str(fp, "departure"))) Add(dep, Str(fp, "departure")); }
                else Add(arr, Str(fp, "arrival"));
            }
        if (root.TryGetProperty("prefiles", out var pre) && pre.ValueKind == JsonValueKind.Array)
            foreach (var p in pre.EnumerateArray())
                if (p.TryGetProperty("flight_plan", out var fp) && fp.ValueKind == JsonValueKind.Object) Add(dep, Str(fp, "departure"));
        return dep.Keys.Concat(arr.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(k => new VatsimBusyAirport(k, dep.GetValueOrDefault(k), arr.GetValueOrDefault(k)))
            .OrderByDescending(b => b.Total).ThenBy(b => b.Icao, StringComparer.Ordinal)
            .Take(max).ToList();
    }

    public static string Describe(VatsimBusyAirport b, Func<string, string> nameOf) =>
        $"{nameOf(b.Icao)}: {b.Departing} departing, {b.Arriving} arriving";

    private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

/// <summary>Pure: which scheduled flights fly a chosen way, the ones from where the pilot is first.</summary>
public static class VatsimFlights
{
    /// <summary>Time to get going before the flight leaves the gate: briefing, boarding, pushback.</summary>
    public const int PrepMinutes = 45;

    /// <summary>
    /// How a flight leaving soon fits an event's hours: rank 0 fits (lands during it when flying in, leaves during
    /// it when flying out), 1 too early, 2 too late, with the words: "you would land about 19:40 UTC, during the
    /// event", "about 3 hours before it starts", "after it ends at 18:00 UTC". Null without a flight time.
    /// </summary>
    public static (int rank, string words)? EventTiming(DateTime nowUtc, int blockMinutes, DateTime startUtc, DateTime endUtc, bool into)
    {
        if (blockMinutes <= 0) return null;
        var at = into ? nowUtc.AddMinutes(PrepMinutes + blockMinutes) : nowUtc.AddMinutes(PrepMinutes);
        string verb = into ? "land" : "leave";
        string clock = at.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (at < startUtc)
        {
            var early = startUtc - at;
            string gap = early.TotalHours >= 24 ? VatsimEvents.Count((int)early.TotalDays, "day") : early.TotalHours >= 1 ? $"about {VatsimEvents.Count((int)Math.Round(early.TotalHours), "hour")}" : VatsimEvents.Count(Math.Max(1, (int)early.TotalMinutes), "minute");
            return (1, $"you would {verb} about {clock} UTC, {gap} before the event starts");
        }
        if (at > endUtc) return (2, $"you would {verb} about {clock} UTC, after the event ends at {endUtc.ToString("HH:mm", CultureInfo.InvariantCulture)} UTC");
        return (0, $"you would {verb} about {clock} UTC, during the event");
    }

    public static List<FsaRoute> Scheduled(IEnumerable<FsaRoute> routes, string? dep, string? arr, string here, DateTime nowUtc)
    {
        string today = ((int)nowUtc.DayOfWeek == 0 ? 7 : (int)nowUtc.DayOfWeek).ToString(CultureInfo.InvariantCulture);
        bool Same(string a, string? b) => b != null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        return routes
            .Where(r => r.FlightType != 1)   // training flights are for training, offered in Flight suggestions
            .Where(r => (dep == null || Same(r.Dep, dep)) && (arr == null || Same(r.Arr, arr)))
            .Where(r => dep != null || arr != null)
            .OrderByDescending(r => Same(r.Dep, here))
            .ThenByDescending(r => r.Days.Contains(today, StringComparison.Ordinal))
            .ThenBy(r => r.Number, StringComparer.Ordinal)
            .ToList();
    }
}

/// <summary>An airport's controllers on VATSIM now: its own positions ("Ground", "Tower"...) and the approach and
/// centre controllers whose areas take it in ("SoCal Approach", "London Control").</summary>
public sealed record VatsimAtcAirport(string Icao, IReadOnlyList<string> Positions)
{
    public IReadOnlyList<string> Above { get; init; } = Array.Empty<string>();

    /// <summary>"delivery, ground and tower", "tower, with London Control above", "London Control from above".</summary>
    public string Words
    {
        get
        {
            string own = VatsimAtc.Join(Positions.Select(p => p.ToLowerInvariant()).ToList());
            string above = VatsimAtc.Join(Above.ToList());
            if (own.Length == 0) return above + " from above";
            return Above.Count == 0 ? own : $"{own}, with {above} above";
        }
    }
}

/// <summary>
/// Pure: the airports with a controller in VATSIM's live feed. Each controller's callsign names its airport and
/// position ("EGLL_N_TWR", "KJFK_GND", or the three-letter "JFK_TWR" the US and Canada use, found as KJFK, CJFK or PJFK
/// when that is an airport). Only the airport positions count: delivery, apron, ground, tower, departure and approach.
/// A centre covers a whole region with no airport in its callsign, so it is never claimed for one. Observers,
/// supervisors and ATIS are not controllers.
/// </summary>
public static class VatsimAtc
{
    private static readonly (string suffix, string name)[] Kinds =
    {
        ("DEL", "Delivery"), ("RMP", "Apron"), ("GND", "Ground"), ("TWR", "Tower"), ("DEP", "Departure"), ("APP", "Approach"),
    };

    public static Dictionary<string, VatsimAtcAirport> Parse(JsonElement root, Func<string, bool>? isAirport = null)
    {
        if (isAirport != null)
        {
            // each code looked up once (several controllers share an airport)
            var lookup = isAirport;
            var seen = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            isAirport = icao => seen.TryGetValue(icao, out bool known) ? known : seen[icao] = lookup(icao);
        }
        var found = new Dictionary<string, SortedSet<int>>(StringComparer.OrdinalIgnoreCase);
        if (root.TryGetProperty("controllers", out var cs) && cs.ValueKind == JsonValueKind.Array)
            foreach (var c in cs.EnumerateArray())
            {
                if (c.TryGetProperty("facility", out var fac) && fac.TryGetInt32(out int f) && f == 0) continue;   // an observer
                if (Str(c, "callsign") is not { } callsign || Position(callsign) is not { } kind || AirportOf(callsign, isAirport) is not { } icao) continue;
                if (!found.TryGetValue(icao, out var set)) found[icao] = set = new SortedSet<int>();
                set.Add(kind);
            }
        return found.ToDictionary(kv => kv.Key, kv => new VatsimAtcAirport(kv.Key, kv.Value.Select(i => Kinds[i].name).ToList()), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The index of the position in <see cref="Kinds"/>, from the callsign's last part; null for any other.</summary>
    public static int? Position(string callsign)
    {
        int us = callsign.LastIndexOf('_');
        if (us < 0) return null;
        string suffix = callsign[(us + 1)..].ToUpperInvariant();
        for (int i = 0; i < Kinds.Length; i++) if (Kinds[i].suffix == suffix) return i;
        return null;
    }

    /// <summary>The airport a controller's callsign names: its first part, four letters, or three found with a K, C or
    /// P in front (when <paramref name="isAirport"/> can tell). Null when it names none.</summary>
    public static string? AirportOf(string callsign, Func<string, bool>? isAirport)
    {
        int us = callsign.IndexOf('_');
        if (us <= 0) return null;
        string head = callsign[..us].ToUpperInvariant();
        if (!head.All(char.IsLetterOrDigit)) return null;
        if (head.Length == 4) return isAirport == null || isAirport(head) ? head : null;
        if (head.Length == 3 && isAirport != null)
            foreach (char p in "KCP")
                if (isAirport(p + head)) return p + head;
        return null;
    }

    /// <summary>One line for an airport's ATC now: "Ground and tower online on VATSIM at Heathrow (EGLL), with London
    /// Control above.", "No controller at Kastrup (EKCH), but Copenhagen Control is covering it from above on VATSIM.",
    /// or "No ATC on VATSIM covering Kastrup (EKCH) right now." — and, when the map data could not be read (so a centre
    /// could not be checked), "No tower, ground or approach online on VATSIM at Kastrup (EKCH); a centre may still be
    /// covering it."</summary>
    public static string Line(VatsimAtcNow atc, string icao, Func<string, string> nameOf)
    {
        var a = atc.At(icao);
        if (a == null)
            return atc.KnowsAbove ? $"No ATC on VATSIM covering {nameOf(icao)} right now."
                : $"No tower, ground or approach online on VATSIM at {nameOf(icao)}; a centre may still be covering it.";
        string above = Join(a.Above.ToList());
        if (a.Positions.Count == 0) return $"No controller at {nameOf(icao)}, but {above} {(a.Above.Count == 1 ? "is" : "are")} covering it from above on VATSIM.";
        string own = Capital(Join(a.Positions.Select(p => p.ToLowerInvariant()).ToList()));
        return a.Above.Count == 0 ? $"{own} online on VATSIM at {nameOf(icao)}." : $"{own} online on VATSIM at {nameOf(icao)}, with {above} above.";
    }

    public static string Join(List<string> items) =>
        items.Count <= 1 ? string.Concat(items) : string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1];

    /// <summary>The name of a position from <see cref="Position"/>: "Delivery", "Apron", "Ground", "Tower",
    /// "Departure", "Approach".</summary>
    public static string KindName(int kind) => Kinds[kind].name;

    private static string Capital(string s) => s.Length > 0 ? char.ToUpperInvariant(s[0]) + s[1..] : s;
    private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
