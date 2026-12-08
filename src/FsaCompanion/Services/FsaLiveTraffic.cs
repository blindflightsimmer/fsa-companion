using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>
/// Find a flight's "leaving now" (2026-12-08): the real airline flights leaving an airport right now, from two free
/// community services — adsb.lol (live ADS-B positions near the airport) and adsbdb (a callsign's route). Asked only
/// when the pilot shows real-world routes with an airport in From (or, for arrivals, in To alone); nothing about the pilot is sent, and none of FS
/// Airlines' allowance is used. A callsign's route is kept for the session (routes rarely change); an airport's
/// departures for a minute. When either service fails, null: the list then shows the real-world file alone.
/// </summary>
public static class FsaLiveTraffic
{
    public const int RadiusNm = 8, MaxLookups = 30, LookupsAtOnce = 4;
    /// <summary>The whole look, positions and every route lookup, gives up after this: a callsign not looked up by then
    /// is left out rather than keep the pilot waiting.</summary>
    public static readonly TimeSpan Deadline = TimeSpan.FromSeconds(10);
    private static readonly HttpClient Http = CreateClient();
    private static readonly Dictionary<string, (DateTime at, LiveRoute? route)> Routes = new(StringComparer.OrdinalIgnoreCase);
    private static DateTime _downUntil = DateTime.MinValue;

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd($"FSACompanion/{AppPaths.Version}");
        return c;
    }

    /// <summary>The flights leaving <paramref name="icao"/> now, or null when the services could not be reached.</summary>
    public static Task<List<LiveDeparture>?> DeparturesAsync(string icao, double lat, double lon) => LookAsync(icao, lat, lon, arriving: false);

    /// <summary>The flights arriving at <paramref name="icao"/> now (landing, taxiing in, just on the stand), or null
    /// when the services could not be reached.</summary>
    public static Task<List<LiveDeparture>?> ArrivalsAsync(string icao, double lat, double lon) => LookAsync(icao, lat, lon, arriving: true);

    private static async Task<List<LiveDeparture>?> LookAsync(string icao, double lat, double lon, bool arriving)
    {
        if (DateTime.UtcNow < _downUntil) return null;
        using var cts = new CancellationTokenSource(Deadline);
        try
        {
            string json = await Http.GetStringAsync(FsaLiveDepartures.PointUrl(lat, lon, RadiusNm), cts.Token);
            var seen = FsaLiveDepartures.ParseAircraft(json);
            var candidates = (arriving ? FsaLiveDepartures.ArrivalCandidates(seen) : FsaLiveDepartures.Candidates(seen)).Take(MaxLookups).ToList();
            using var gate = new SemaphoreSlim(LookupsAtOnce);
            var looked = await Task.WhenAll(candidates.Select(async a =>
            {
                try { await gate.WaitAsync(cts.Token); }
                catch (OperationCanceledException) { return (a.Callsign, route: (LiveRoute?)null); }
                try { return (a.Callsign, route: await RouteAsync(a.Callsign, cts.Token)); }
                finally { gate.Release(); }
            }));
            var byCallsign = looked.ToDictionary(x => x.Callsign, x => x.route);
            Func<string, LiveRoute?> routeOf = cs => byCallsign.TryGetValue(cs, out var r) ? r : null;
            return arriving ? FsaLiveDepartures.Arrivals(candidates, routeOf, icao) : FsaLiveDepartures.Departures(candidates, routeOf, icao);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            Log.Info("live", $"{(arriving ? "arrivals" : "departures")} {icao}: {ex.Message}");
            _downUntil = DateTime.UtcNow.AddMinutes(2);
            return null;
        }
    }

    /// <summary>A callsign's route, kept six hours (an unknown callsign too); a failed request is not kept.</summary>
    private static async Task<LiveRoute?> RouteAsync(string callsign, CancellationToken ct)
    {
        lock (Routes) if (Routes.TryGetValue(callsign, out var k) && DateTime.UtcNow - k.at < TimeSpan.FromHours(6)) return k.route;
        try
        {
            using var r = await Http.GetAsync($"https://api.adsbdb.com/v0/callsign/{Uri.EscapeDataString(callsign)}", ct);
            // adsbdb answers an unknown callsign with 404 and {"response":"unknown callsign"}: kept as no route
            if (!r.IsSuccessStatusCode && (int)r.StatusCode != 404) { Log.Info("live", $"route {callsign}: HTTP {(int)r.StatusCode}"); return null; }
            var route = FsaLiveDepartures.ParseRoute(await r.Content.ReadAsStringAsync(ct));
            lock (Routes) Routes[callsign] = (DateTime.UtcNow, route);
            return route;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            Log.Info("live", $"route {callsign}: {ex.Message}");
            return null;
        }
    }
}
