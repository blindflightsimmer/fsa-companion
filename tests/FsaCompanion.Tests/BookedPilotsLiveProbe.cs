using System.Diagnostics;
using System.Text.Json;
using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>Manual, read-only: FSA_LIVE=1 reads the Flight Monitor's hangar list, the airline page's pilot list, the
/// "Flight booked" pilots' profiles and the aircraft export (website pages with the saved sign-in, no API call) and
/// prints the hangar lines as the Live flights tab would show them, with how long it took.</summary>
public class BookedPilotsLiveProbe(ITestOutputHelper output)
{
    [Fact]
    public async Task Who_booked_the_hangar_flights()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1") return;
        string app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FSACompanion");
        var s = JsonDocument.Parse(File.ReadAllText(Path.Combine(app, "settings.json"))).RootElement;
        var web = new FsaWebsite();
        string user = s.GetProperty("FsAirlinesUsername").GetString() ?? "";
        string pw = FsaSecret.Unprotect(s.GetProperty("FsAirlinesPasswordProtected").GetString() ?? "");
        Func<Task<bool>> signIn = () => web.SignInAsync(user, pw);
        int me = int.Parse(Environment.GetEnvironmentVariable("FSA_PILOT_ID") ?? "107385");
        int va = FsaDefaults.VaId;
        var sw = Stopwatch.StartNew();
        using var http = new HttpClient();
        var rows = FsaLiveFlights.ParseBooked(await http.GetStringAsync(FsaLiveFlights.TableUrl(va)), va)!;
        output.WriteLine($"hangar rows: {rows.Count} ({sw.ElapsedMilliseconds} ms)");
        string airlinePage = (await web.GetAirlinePageAsync(va, me, signIn)).html ?? "";
        var pilots = FsaBookedPilots.ParsePilotList(airlinePage)!;
        output.WriteLine($"unread messages in the menu: {FsaMessages.UnreadCount(airlinePage)?.ToString() ?? "no menu"}");
        output.WriteLine($"pilots: {pilots.Count}, booked: {string.Join(", ", pilots.Where(p => p.HasBooked).Select(p => p.Name))} ({sw.ElapsedMilliseconds} ms)");
        var profiles = await Task.WhenAll(pilots.Where(p => p.HasBooked).Select(async p =>
            FsaBookedPilots.ParseProfileBooking(p.PilotId, (await web.GetProfilePageAsync(va, p.PilotId, signIn)).html)));
        foreach (var b in profiles) output.WriteLine($"  profile: {b}");
        output.WriteLine($"profiles read ({sw.ElapsedMilliseconds} ms)");
        var (fleet, error) = await web.GetAircraftCsvAsync(va, signIn);
        output.WriteLine($"fleet: {fleet?.Count.ToString() ?? error} ({sw.ElapsedMilliseconds} ms)");
        var by = FsaBookedPilots.Match(rows, profiles.OfType<FsaProfileBooking>().ToList(), pilots.ToDictionary(p => p.PilotId, p => p.Name), fleet, me);
        foreach (var r in rows) output.WriteLine(FsaLiveFlights.BookedLine(r, by.GetValueOrDefault(FsaBookedPilots.Key(r)), FsaLiveTracker.ShortTypeName));
        string? Booked(FsaPilotState p) => by.FirstOrDefault(kv => kv.Value.PilotId == p.PilotId) is { Value: not null } kv && rows.FirstOrDefault(r => FsaBookedPilots.Key(r) == kv.Key) is { } row
            ? $"{row.Number}, {row.From} to {row.To}, {FsaLiveTracker.ShortTypeName(kv.Value.AircraftType)} {kv.Value.Registration}".Trim() : null;
        foreach (var line in FsaPilotList.Lines(pilots, me, DateTime.UtcNow, _ => null, Booked)) output.WriteLine("pilot: " + line);
    }
}
