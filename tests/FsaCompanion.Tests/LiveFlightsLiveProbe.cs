using System.Net.Http;
using System.Text.Json;
using FsaCompanion.NavData;
using FsaCompanion.Services;
using Xunit;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>
/// Manual: FSA_LIVE=1 reads the real Flight Monitor (and, with FSA_PILOT_ID set, the airline's page through the
/// sign-in saved in %APPDATA%\FSACompanion\settings.json) and prints the Live flights tab as a pilot would hear it,
/// positions named from the navigation database. FSA_LIVE_OUT writes the same text to a file. No API calls.
/// Skipped otherwise, and in CI.
/// </summary>
public class LiveFlightsLiveProbe(ITestOutputHelper output)
{
    [Fact]
    public async Task Print_the_live_flights_tab_from_the_real_site()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1") return;
        int va = FsaDefaults.VaId;
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("FSACompanion");
        var flights = FsaLiveFlights.ParseMap(await http.GetStringAsync(FsaLiveFlights.MapUrl(va)))!;
        string table = await http.GetStringAsync(FsaLiveFlights.TableUrl(va));
        var merged = FsaLiveFlights.WithTable(flights, FsaLiveFlights.ParseTable(table));
        var booked = FsaLiveFlights.ParseBooked(table, va) ?? new();
        var db = NavDatabase.Find(null);
        var placed = merged.Select(f => FsaLiveFlights.Place(f,
            (lat, lon, r) => db?.NearestAirport(lat, lon, r, FsaLiveTracker.LandmarkRunwayFt),
            (lat, lon) => db?.NearestAirport(lat, lon, 3, 0))).ToList();

        List<FsaRecentFlight>? recent = null;
        List<FsaVaPilot>? pilots = null;
        if (int.TryParse(Environment.GetEnvironmentVariable("FSA_PILOT_ID"), out int pilotId))
        {
            var s = JsonDocument.Parse(File.ReadAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FSACompanion", "settings.json"))).RootElement;
            string user = s.GetProperty("FsAirlinesUsername").GetString() ?? "";
            string pw = FsaSecret.Unprotect(s.GetProperty("FsAirlinesPasswordProtected").GetString() ?? "");
            var web = new FsaWebsite();
            var (page, error) = await web.GetAirlinePageAsync(va, pilotId, () => web.SignInAsync(user, pw));
            if (page != null) { recent = FsaLiveFlights.ParseRecent(page); pilots = FsaLiveFlights.ParsePilots(page); }
            else output.WriteLine("airline page: " + error);
        }

        var now = DateTime.UtcNow;
        var lines = new List<string> { $"Read at {now:HH:mm} UTC on {now:d MMMM yyyy}.", "" };
        string airline = placed.Select(p => p.Flight.Airline).FirstOrDefault(a => a.Length > 0) ?? "the airline";
        lines.Add("STATUS BOX");
        string bookedNote = booked.Count switch { 0 => "", 1 => " 1 flight booked, in the hangar.", _ => $" {booked.Count} flights booked, in the hangar." };
        lines.Add(placed.Count == 0 ? $"Nobody from {airline} is flying right now. Checked at {now:HH:mm} UTC.{bookedNote}"
            : $"{(placed.Count == 1 ? "1 pilot flying" : $"{placed.Count} pilots flying")} for {airline}. Updated at {now:HH:mm} UTC.{bookedNote}");
        lines.Add("");
        lines.Add("LIVE FLIGHTS LIST");
        foreach (var p in placed) lines.Add(FsaLiveFlights.ListLine(p, false, FsaLiveTracker.AircraftTypeName));
        if (placed.Count == 0) lines.Add("Nobody from the airline is flying right now.");
        foreach (var p in placed)
        {
            lines.Add("");
            lines.Add($"DETAILS WINDOW (Enter on {p.Flight.Pilot}): {p.Flight.Pilot}, {p.Flight.Number}");
            lines.AddRange(FsaLiveFlights.Details(p, now, FsaLiveTracker.AircraftTypeName));
        }
        lines.Add("");
        lines.Add("BOOKED, IN THE HANGAR");
        lines.AddRange(booked.Select(b => FsaLiveFlights.BookedLine(b, pilots)));
        if (booked.Count == 0) lines.Add("No flights booked and waiting.");
        lines.Add("");
        lines.Add("LAST 5 FLIGHTS");
        if (recent == null) lines.Add("(not read: set FSA_PILOT_ID)");
        else lines.AddRange(recent.Select(r => FsaLiveFlights.RecentLine(r, icao => FsaLiveFlights.Speakable(FsAirlinesService.AirportName(db, icao)), FsaLiveTracker.AircraftTypeName)));
        lines.Add("");
        lines.Add("SPOKEN NOTICES (when each happens)");
        lines.AddRange(FsaLiveFlights.Notices(merged, Array.Empty<FsaLiveFlight>(), _ => false, FsaLiveTracker.AircraftTypeName).Select(n => "When it starts: " + n));
        lines.AddRange(merged.Where(f => f.ArrLat != null).Select(f => f with { Lat = f.ArrLat!.Value, Lon = f.ArrLon!.Value })
            .SelectMany(f => FsaLiveFlights.Notices(Array.Empty<FsaLiveFlight>(), new[] { f }, _ => false, FsaLiveTracker.AircraftTypeName)).Select(n => "When it lands: " + n));
        if (placed.Count > 0)
        {
            lines.Add("");
            lines.Add("IN FLIGHT LIST (if that flight were yours, near the top)");
            lines.Add(FsaLiveFlights.MineLine(placed[0]));
        }

        foreach (var l in lines) output.WriteLine(l);
        if (Environment.GetEnvironmentVariable("FSA_LIVE_OUT") is { Length: > 0 } outPath) File.WriteAllLines(outPath, lines);
    }
}
