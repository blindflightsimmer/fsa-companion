using System.Diagnostics;
using System.Text.Json;
using FsaCompanion.Infrastructure;
using FsaCompanion.NavData;
using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>Manual, read-only: FSA_LIVE=1 builds rosters from the KEPT schedule (no API call), the website's aircraft
/// export (a website page) and the navigation database, from FSA_ROSTER_FROM airports (default a few BVI bases),
/// and prints them with the time each took.</summary>
public class RosterLiveProbe(ITestOutputHelper output)
{
    [Fact]
    public async Task Rosters_from_the_real_schedule()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1") return;
        string app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FSACompanion");
        var s = JsonDocument.Parse(File.ReadAllText(Path.Combine(app, "settings.json"))).RootElement;
        var api = new FsaApiClient(() => (FsaDefaults.VaId, ""), Path.Combine(app, "apicache"));
        var routes = api.ParseKeptRouteList()!;
        output.WriteLine($"kept schedule: {routes.Count} routes");
        var web = new FsaWebsite();
        string user = s.GetProperty("FsAirlinesUsername").GetString() ?? "";
        string pw = FsaSecret.Unprotect(s.GetProperty("FsAirlinesPasswordProtected").GetString() ?? "");
        var (fleet, error) = await web.GetAircraftCsvAsync(FsaDefaults.VaId, () => web.SignInAsync(user, pw));
        Assert.True(fleet != null, error);
        output.WriteLine($"fleet: {fleet!.Count} aircraft, {fleet.Count(a => a.FreeForBooking)} free");
        var db = NavDatabase.Find(s.TryGetProperty("NavDatabasePath", out var nd) ? nd.GetString() : null);
        output.WriteLine($"nav database: {(db == null ? "none" : "found")}");
        string Name(string icao) => db?.GetAirport(icao)?.Name is { Length: > 0 } n ? $"{n} ({icao})" : icao;
        var real = File.Exists(Path.Combine(app, "realworld-routes.json")) ? FsaRealWorldRoutes.Parse(File.ReadAllText(Path.Combine(app, "realworld-routes.json"))) : null;
        var froms = (Environment.GetEnvironmentVariable("FSA_ROSTER_FROM") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (froms.Count == 0)
            froms = fleet.Where(a => a.FreeForBooking && !FsaTraining.InTrainingFleet(a)).GroupBy(a => a.Location).OrderByDescending(g => g.Count()).Take(5).Select(g => g.Key).ToList();
        foreach (var (flights, hours, home, useReal) in new[] { (3, 8.0, true, false), (4, 10.0, false, false), (2, 5.0, true, true) })
            foreach (var here in froms)
            {
                var ac = fleet.Where(a => a.FreeForBooking && !FsaTraining.InTrainingFleet(a) && a.Condition >= FsaFlyNext.MinCondition && string.Equals(a.Location, here, StringComparison.OrdinalIgnoreCase)).ToList();
                var q = new FsaRosterRequest(here, flights, (int)(hours * 60), home, ac, routes, Array.Empty<string>(), DateTime.UtcNow,
                    FsaRoster.Distances(icao => db?.GetAirport(icao) is { } x ? (x.Latitude, x.Longitude) : null), useReal ? real : null);
                var sw = Stopwatch.StartNew();
                var r = FsaRoster.Build(q);
                output.WriteLine($"--- {here}: {flights} flights, {hours} h, home {home}, real {useReal}, {ac.Count} aircraft here ({sw.ElapsedMilliseconds} ms)");
                if (r.Note != null) output.WriteLine("  note: " + r.Note);
                if (r.Plan is { } p) foreach (var l in FsaRoster.Lines(p, DateTime.UtcNow.AddMinutes(30), Name, FsaLiveTracker.ShortTypeName)) output.WriteLine("  " + l);
            }
    }
}
