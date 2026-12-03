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
        var cases = new[] { (3, 8.0, true, false), (4, 10.0, false, false), (2, 5.0, true, true) };
        // FSA_ROSTER_CASE=flights,hours,home(1/0),real(1/0), e.g. 3,12,1,0
        if (Environment.GetEnvironmentVariable("FSA_ROSTER_CASE") is { Length: > 0 } one && one.Split(',') is { Length: 4 } c)
            cases = new[] { (int.Parse(c[0]), double.Parse(c[1], System.Globalization.CultureInfo.InvariantCulture), c[2] == "1", c[3] == "1") };
        bool each = Environment.GetEnvironmentVariable("FSA_ROSTER_EACH") == "1";
        foreach (var (flights, hours, home, useReal) in cases)
            foreach (var here in froms)
            {
                var all = fleet.Where(a => a.FreeForBooking && !FsaTraining.InTrainingFleet(a) && a.Condition >= FsaFlyNext.MinCondition && string.Equals(a.Location, here, StringComparison.OrdinalIgnoreCase)).ToList();
                foreach (var ac in each ? all.Select(a => new List<FsaAircraft> { a }).ToList() : new List<List<FsaAircraft>> { all })
            {
                if (each) output.WriteLine($"=== aircraft {ac[0].Registration} {ac[0].Icao}");
                var q = new FsaRosterRequest(here, flights, (int)(hours * 60), home, ac, routes, Array.Empty<string>(), DateTime.UtcNow,
                    FsaRoster.Distances(icao => db?.GetAirport(icao) is { } x ? (x.Latitude, x.Longitude) : null), useReal ? real : null,
                    FirstLegIds: Environment.GetEnvironmentVariable("FSA_ROSTER_FIRSTHERE") == "1" ? routes.Where(r => string.Equals(r.Dep, here, StringComparison.OrdinalIgnoreCase)).Select(r => r.Id).ToList() : null);
                var sw = Stopwatch.StartNew();
                var r = FsaRoster.Build(q);
                output.WriteLine($"--- {here}: {flights} flights, {hours} h, home {home}, real {useReal}, {ac.Count} aircraft here ({sw.ElapsedMilliseconds} ms)");
                if (r.Note != null) output.WriteLine("  note: " + r.Note);
                if (r.Plan is { } p) foreach (var l in FsaRoster.Lines(p, DateTime.UtcNow.AddMinutes(30), Name, FsaLiveTracker.ShortTypeName)) output.WriteLine("  " + l);
            }
            }
    }
}
