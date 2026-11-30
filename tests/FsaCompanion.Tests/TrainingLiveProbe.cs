using System.Text.Json;
using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>
/// Manual, read-only: FSA_LIVE=1 shows what a brand-new pilot would see in the training window today — the training
/// flights from the kept schedule, the training aircraft waiting (the website's aircraft export), the welcome lines —
/// from a few starting airports. No API calls, nothing changed.
/// </summary>
public class TrainingLiveProbe(ITestOutputHelper output)
{
    [Fact]
    public async Task What_a_new_pilot_sees()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1") return;
        string app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FSACompanion");
        var s = JsonDocument.Parse(File.ReadAllText(Path.Combine(app, "settings.json"))).RootElement;
        var web = new FsaWebsite();
        string user = s.GetProperty("FsAirlinesUsername").GetString() ?? "";
        string pw = FsaSecret.Unprotect(s.GetProperty("FsAirlinesPasswordProtected").GetString() ?? "");
        var (fleet, err) = await web.GetAircraftCsvAsync(FsaDefaults.VaId, () => web.SignInAsync(user, pw));
        Assert.True(fleet != null, err);
        var cache = Directory.GetFiles(Path.Combine(app, "apicache"), "getRouteList_*.json").Single();
        var data = JsonDocument.Parse(File.ReadAllText(cache)).RootElement.GetProperty("data");
        if (data.ValueKind == JsonValueKind.String) data = JsonDocument.Parse(data.GetString()!).RootElement;
        var routes = data.EnumerateArray().Select(r => new FsaRoute(int.Parse(r.GetProperty("id").ToString()), r.GetProperty("number").GetString()!,
            r.GetProperty("dep").GetString()!, "", r.GetProperty("arr").GetString()!, "", 0, 0, 16, r.GetProperty("days").GetString() ?? "", 0,
            int.Parse(r.GetProperty("flighttype").ToString()), 0, r.GetProperty("acdb_list").ToString()) { State = int.Parse(r.GetProperty("state").ToString()) }).ToList();
        output.WriteLine("training routes: " + string.Join(", ", routes.Where(r => r.FlightType == 1).Select(r => $"{r.Number} {r.Dep}-{r.Arr} state {r.State} types {r.AircraftTypes}")));
        output.WriteLine("training fleet: " + string.Join(", ", fleet!.Where(FsaTraining.InTrainingFleet).Select(a => $"{a.Registration} {a.Icao} at {a.Location} {a.StatusText} {a.Condition:0}% type {a.TypeId}")));
        var progress = FsaTraining.Progress(new List<FsaAirlineFlight>(), routes);
        output.WriteLine($"new pilot: needs training {progress.NeedsTraining}");
        foreach (string here in new[] { "EGLL", "KATL", "EDDF", "YSSY" })
        {
            var choices = FsaTraining.Choices(routes, fleet!, here);
            output.WriteLine($"--- starting at {here}: {choices.Count} choices");
            foreach (var l in FsaTraining.Intro("Sam", "BVI virtual", choices.Count, here)) output.WriteLine("  " + l);
            foreach (var c in choices) output.WriteLine("  * " + FsaTraining.Describe(c));
        }
    }
}
