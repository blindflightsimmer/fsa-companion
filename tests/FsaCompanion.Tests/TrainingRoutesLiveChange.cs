using System.Text.Json;
using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>
/// Manual, and it CHANGES the airline's schedule (asked for 2026-11-29): FSA_LIVE=1 FSA_TRAINING_CHANGE=1 makes
/// BVI0123 KMIA-KATL and BVI0124 KATL-KMIA training flights and BVI1572 KDFW-KATL a scheduled one, through the Edit
/// Route form ("flighttype" 1 = training, 0 = scheduled), checking every other field of each form came back unchanged.
/// The saved sign-in; no FS Airlines API calls.
/// </summary>
public class TrainingRoutesLiveChange(ITestOutputHelper output)
{
    [Fact]
    public async Task Make_Atlanta_Miami_the_US_training_flights()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1" || Environment.GetEnvironmentVariable("FSA_TRAINING_CHANGE") != "1") return;
        string app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FSACompanion");
        var s = JsonDocument.Parse(File.ReadAllText(Path.Combine(app, "settings.json"))).RootElement;
        var web = new FsaWebsite();
        string user = s.GetProperty("FsAirlinesUsername").GetString() ?? "";
        string pw = FsaSecret.Unprotect(s.GetProperty("FsAirlinesPasswordProtected").GetString() ?? "");
        Func<Task<bool>> signIn = () => web.SignInAsync(user, pw);
        int va = FsaDefaults.VaId, pilot = 107385;
        var changes = new[]
        {
            (new FsaRoute(17781915, "BVI0123", "KMIA", "", "KATL", "", 0, 0, 16, "", 0, 0, 0, ""), "1"),
            (new FsaRoute(17781924, "BVI0124", "KATL", "", "KMIA", "", 0, 0, 16, "", 0, 0, 0, ""), "1"),
            (new FsaRoute(20281494, "BVI1572", "KDFW", "", "KATL", "", 0, 0, 16, "", 0, 0, 0, ""), "0"),
        };
        foreach (var (route, type) in changes)
        {
            var (before, e1) = await web.GetRouteEditFormAsync(va, pilot, route.Id, signIn);
            Assert.True(before != null, e1 ?? "no edit form");
            var (outcome, detail) = await web.UpdateRouteFieldsAsync(va, pilot, route, new Dictionary<string, string> { ["flighttype"] = type }, signIn);
            output.WriteLine($"{route.Number} {route.Dep}-{route.Arr}: {outcome} {detail}");
            Assert.True(outcome is FsaRouteEditOutcome.Updated or FsaRouteEditOutcome.AlreadyCurrent, detail);
            var (after, _) = await web.GetRouteEditFormAsync(va, pilot, route.Id, signIn);
            Assert.Equal(type, after!.Value("flighttype"));
            var b = before!.Fields.Where(f => f.Key != "flighttype").ToList();
            var a = after.Fields.Where(f => f.Key != "flighttype").ToList();
            foreach (var f in a.Except(b)) output.WriteLine($"  changed/new: {f.Key}={f.Value}");
            foreach (var f in b.Except(a)) output.WriteLine($"  lost: {f.Key}={f.Value}");
            Assert.Equal(b, a);
        }
    }
}
