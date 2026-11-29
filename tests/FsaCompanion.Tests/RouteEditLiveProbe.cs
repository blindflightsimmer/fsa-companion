using System.Text.Json;
using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>
/// Manual, and it CHANGES the airline's schedule: FSA_LIVE=1 FSA_ROUTE_EDIT=1 sets the route string and times of
/// BVI3479 (KBOS-CYHZ, route id 27126182, the test route added 2026-11-28) through the app's own edit, checks every
/// other field of the form came back unchanged, checks a second edit with the same values sends nothing, then puts
/// the route and times back as they were. The saved sign-in; no FS Airlines API calls.
/// </summary>
public class RouteEditLiveProbe(ITestOutputHelper output)
{
    [Fact]
    public async Task Edit_BVI3479s_route_and_put_it_back()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1" || Environment.GetEnvironmentVariable("FSA_ROUTE_EDIT") != "1") return;
        string app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FSACompanion");
        var s = JsonDocument.Parse(File.ReadAllText(Path.Combine(app, "settings.json"))).RootElement;
        var web = new FsaWebsite();
        string user = s.GetProperty("FsAirlinesUsername").GetString() ?? "";
        string pw = FsaSecret.Unprotect(s.GetProperty("FsAirlinesPasswordProtected").GetString() ?? "");
        Func<Task<bool>> signIn = () => web.SignInAsync(user, pw);
        int va = FsaDefaults.VaId, pilot = int.Parse(Environment.GetEnvironmentVariable("FSA_PILOT_ID") ?? "107385");
        var route = new FsaRoute(27126182, "BVI3479", "KBOS", "US", "CYHZ", "CA", 1500, 1610, 16, "1234567", 97, 0, 0, "");

        var (before, e1) = await web.GetRouteEditFormAsync(va, pilot, route.Id, signIn);
        Assert.True(before != null, e1 ?? "no edit form");
        string original = before!.Value("route");
        output.WriteLine($"before: route \"{original}\", {before.Fields.Count} fields");
        foreach (var f in before.Fields) output.WriteLine($"  {f.Key}={f.Value}");

        const string test = "SSOXS5 SSOXS DCT ENE J573 YQI";
        var edit = FsaPlanEdit.FromPlan(test, 1430, 1545);
        var (outcome, detail) = await web.UpdateFromPlanAsync(va, pilot, route, edit, signIn);
        output.WriteLine($"edit: {outcome} {detail}");
        Assert.Equal(FsaRouteEditOutcome.Updated, outcome);

        var (after, _) = await web.GetRouteEditFormAsync(va, pilot, route.Id, signIn);
        Assert.NotNull(after);
        Assert.Equal(test, after!.Value("route"));
        Assert.Equal("1430", after.Value("deptime"));
        Assert.Equal("1545", after.Value("arrtime"));
        string[] edited = { "route", "deptime", "arrtime" };
        var b = before.Fields.Where(f => !edited.Contains(f.Key)).ToList();
        var a = after.Fields.Where(f => !edited.Contains(f.Key)).ToList();
        foreach (var f in a.Except(b)) output.WriteLine($"  changed/new: {f.Key}={f.Value}");
        foreach (var f in b.Except(a)) output.WriteLine($"  lost: {f.Key}={f.Value}");
        Assert.Equal(b, a);

        var (again, _) = await web.UpdateFromPlanAsync(va, pilot, route, FsaPlanEdit.FromPlan(test.ToLowerInvariant(), 1430, 1545), signIn);
        output.WriteLine($"same route again: {again}");
        Assert.Equal(FsaRouteEditOutcome.AlreadyCurrent, again);

        var back = new FsaPlanEdit(original, int.Parse(before.Value("deptime")), int.Parse(before.Value("arrtime")));
        var (restore, rd) = await web.UpdateFromPlanAsync(va, pilot, route, back, signIn);
        output.WriteLine($"put back \"{original}\" {back.DepTime:0000}-{back.ArrTime:0000}: {restore} {rd}");
        Assert.Equal(FsaRouteEditOutcome.Updated, restore);
        var (end, _) = await web.GetRouteEditFormAsync(va, pilot, route.Id, signIn);
        Assert.Equal(before.Fields, end!.Fields);
    }
}
