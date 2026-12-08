using System.Text.Json;
using FsaCompanion.NavData;
using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>
/// Manual: FSA_LIVE=1 prints "Flight suggestions" from the data kept in %APPDATA%\FSACompanion\apicache (the route list
/// and the airline log) and the navigation database. No network at all. The fleet is not kept on disk, so where each
/// aircraft is comes from the arrival of its latest flight in the log (condition unknown, taken as 100). FSA_HERE sets
/// the pilot's airport (default EKCH), FSA_PILOT_ID whose history counts as "yours".
/// </summary>
public class FlyNextLiveProbe(ITestOutputHelper output)
{
    [Fact]
    public void Print_suggestions()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1") return;
        string cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FSACompanion", "apicache");
        var api = new FsaApiClient(() => (FsaDefaults.VaId, ""), cache);   // only its kept answers are read
        int pilot = int.Parse(Environment.GetEnvironmentVariable("FSA_PILOT_ID") ?? "107385");
        // the airline's log when it is on disk, else the pilot's own history standing in for it
        var log = api.ParseKeptAirlineLog() ?? ParseKept(cache, "getFlightReports_*.json").Select(FsaApiClient.ParseAirlineFlight).ToList();
        var routes = ParseKept(cache, "getRouteList_*.json").Select(FsaApiClient.ParseRoute).ToList();
        // the website's aircraft export when given (FSA_FLEET_CSV), else each aircraft placed at its latest arrival in the log
        var fleet = Environment.GetEnvironmentVariable("FSA_FLEET_CSV") is { Length: > 0 } csv
            ? FsaAircraftCsv.Parse(File.ReadAllText(csv))
            : log.Where(f => f.AircraftId > 0).GroupBy(f => f.AircraftId)
                .Select(g => g.OrderByDescending(f => f.When).First())
                .Select(f => new FsaAircraft(f.AircraftId, f.AircraftType, $"AC{f.AircraftId}", "", f.Arr, 100, 0, 0, 0, null)).ToList();
        string here = Environment.GetEnvironmentVariable("FSA_HERE") ?? "EKCH";
        int me = pilot;
        var db = NavDatabase.Find(null);
        output.WriteLine($"{routes.Count} routes, {log.Count} logged flights, {fleet.Count} aircraft placed from the log; nav db {(db?.DatabaseExists == true ? db.DatabasePath : "none")}");
        foreach (var (min, max, label) in new[] { (0, 0, "Any length"), (0, 120, "Up to 2 hours"), (120, 300, "2 to 5 hours"), (300, 0, "Over 5 hours") })
        {
            var history = Environment.GetEnvironmentVariable("FSA_NEW_PILOT") == "1" ? new List<FsaAirlineFlight>() : log.Where(f => f.PilotId == me).ToList();
            var opts = FsaFlyNext.Suggest(new FlyNextInput(here, routes, fleet, log, history, DateTime.UtcNow,
                icao => db?.GetAirport(icao) is { } a ? (a.Latitude, a.Longitude) : null,
                icao => db?.GetAirport(icao)?.Name ?? icao, "B752", max, min));
            output.WriteLine($"--- {label} from {here}: {opts.Count}");
            foreach (var o in opts) output.WriteLine(FsaFlyNext.Describe(o, icao => db?.GetAirport(icao)?.Name ?? icao));
        }
    }

    private static List<JsonElement> ParseKept(string folder, string pattern)
    {
        var f = Directory.GetFiles(folder, pattern).First();
        using var d = JsonDocument.Parse(File.ReadAllText(f));
        return d.RootElement.GetProperty("data").EnumerateArray().Select(e => e.Clone()).ToList();
    }
}
