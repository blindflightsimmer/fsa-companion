using System.Text.Json;
using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>Manual: FSA_LIVE=1 compares the airline's page on the website (the saved sign-in) with the kept airline
/// log in %APPDATA%\FSACompanion\apicache, as the start-up check does. No FS Airlines API calls.</summary>
public class AirlineLogCheckLiveProbe(ITestOutputHelper output)
{
    [Fact]
    public async Task Compare_the_airline_page_with_the_kept_log()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1") return;
        string app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FSACompanion");
        var s = JsonDocument.Parse(File.ReadAllText(Path.Combine(app, "settings.json"))).RootElement;
        var web = new FsaWebsite();
        string user = s.GetProperty("FsAirlinesUsername").GetString() ?? "";
        string pw = FsaSecret.Unprotect(s.GetProperty("FsAirlinesPasswordProtected").GetString() ?? "");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var (page, error) = await web.GetAirlinePageAsync(FsaDefaults.VaId, int.Parse(Environment.GetEnvironmentVariable("FSA_PILOT_ID") ?? "107385"),
            () => web.SignInAsync(user, pw));
        output.WriteLine($"page in {sw.ElapsedMilliseconds} ms{(error != null ? ", " + error : "")}");
        var gate = new FsaCallGate((_, _) => throw new InvalidOperationException("no API calls here"), folder: Path.Combine(app, "apicache"));
        string? kept = gate.Peek("getFlightReports", new Dictionary<string, string>());
        var recent = FsaLiveFlights.ParseRecent(page ?? "");
        foreach (var r in recent ?? new()) output.WriteLine($"page: {r.Pilot}, {r.Dep}-{r.Arr}, {r.Arrival}");
        output.WriteLine($"kept log from {gate.KeptAt("getFlightReports", new Dictionary<string, string>()):u}; nothing new since: {FsaLiveFlights.RecentMatchesLog(recent, kept)}");
    }
}
