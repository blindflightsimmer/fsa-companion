using System.Text.Json;
using FsaCompanion.NavData;
using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>
/// Manual. FSA_LIVE=1 FSA_FIX_TIMES=1 lists every scheduled flight whose times cannot be right (FsaScheduleTimes: not
/// a time, or a block under half or over twice what the distance needs) with the times it would get, into
/// FSA_PROBE_OUT\fix_times_plan.csv, and changes NOTHING. Add FSA_FIX_TIMES_APPLY=1 (and optionally FSA_FIX_LIMIT=n)
/// to write them to the airline's schedule through the app's own route edit, which reads every route back and stops
/// if anything but the two times changed. Run only on Declan's word.
/// </summary>
public class FixScheduleTimesLiveChange(ITestOutputHelper output)
{
    [Fact]
    public async Task Fix_schedule_times()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1" || Environment.GetEnvironmentVariable("FSA_FIX_TIMES") != "1") return;
        bool apply = Environment.GetEnvironmentVariable("FSA_FIX_TIMES_APPLY") == "1";
        int limit = int.TryParse(Environment.GetEnvironmentVariable("FSA_FIX_LIMIT"), out int l) ? l : int.MaxValue;
        string dir = Environment.GetEnvironmentVariable("FSA_PROBE_OUT") ?? Path.GetTempPath();
        Directory.CreateDirectory(dir);
        string app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FSACompanion");
        var db = NavDatabase.Find(null) ?? throw new InvalidOperationException("no navigation database");

        // the route ids and times: the API's route list as FSA Companion keeps it (no call)
        var cache = Directory.GetFiles(Path.Combine(app, "apicache"), "getRouteList_*.json").Single();
        var doc = JsonDocument.Parse(File.ReadAllText(cache)).RootElement.GetProperty("data");
        if (doc.ValueKind == JsonValueKind.String) doc = JsonDocument.Parse(doc.GetString()!).RootElement;
        int I(JsonElement r, string n) => int.TryParse(r.GetProperty(n).ToString(), out int v) ? v : -1;
        var plan = new List<(FsaRoute route, int dep, int arr)>();
        int noDistance = 0;
        foreach (var r in doc.EnumerateArray())
        {
            var route = new FsaRoute(I(r, "id"), r.GetProperty("number").GetString()!, r.GetProperty("dep").GetString()!, "",
                r.GetProperty("arr").GetString()!, "", I(r, "deptime"), I(r, "arrtime"), 16, "", 0, 0, Math.Max(0, I(r, "ac_id")), "");
            double? nm = db.GetAirport(route.Dep) is { } a && db.GetAirport(route.Arr) is { } b
                ? FsaPenaltyGuard.DistanceNm(a.Latitude, a.Longitude, b.Latitude, b.Longitude) : null;
            if (nm == null) { noDistance++; continue; }
            if (FsaScheduleTimes.Corrected(route.DepTime, route.ArrTime, nm) is { } t) plan.Add((route, t.dep, t.arr));
        }
        string planFile = Path.Combine(dir, "fix_times_plan.csv");
        File.WriteAllLines(planFile, new[] { "id,number,dep,arr,old_deptime,old_arrtime,new_deptime,new_arrtime" }
            .Concat(plan.Select(p => $"{p.route.Id},{p.route.Number},{p.route.Dep},{p.route.Arr},{p.route.DepTime},{p.route.ArrTime},{p.dep:0000},{p.arr:0000}")));
        output.WriteLine($"{plan.Count} routes to fix ({noDistance} without a position in the navigation database), plan in {planFile}");
        if (!apply) return;

        var s = JsonDocument.Parse(File.ReadAllText(Path.Combine(app, "settings.json"))).RootElement;
        var web = new FsaWebsite();
        string user = s.GetProperty("FsAirlinesUsername").GetString() ?? "";
        string pw = FsaSecret.Unprotect(s.GetProperty("FsAirlinesPasswordProtected").GetString() ?? "");
        Func<Task<bool>> signIn = () => web.SignInAsync(user, pw);
        int va = FsaDefaults.VaId, pilot = int.Parse(Environment.GetEnvironmentVariable("FSA_PILOT_ID") ?? "107385");
        string log = Path.Combine(dir, "fix_times_results.csv");
        int updated = 0, current = 0, failed = 0;
        foreach (var (route, dep, arr) in plan.Take(limit))
        {
            var changes = new Dictionary<string, string> { ["deptime"] = dep.ToString("0000"), ["arrtime"] = arr.ToString("0000") };
            var (outcome, detail) = await web.UpdateRouteFieldsAsync(va, pilot, route, changes, signIn);
            File.AppendAllText(log, $"{route.Id},{route.Number},{route.Dep},{route.Arr},{outcome},\"{detail.Replace("\"", "'")}\"\n");
            if (outcome == FsaRouteEditOutcome.Updated) updated++;
            else if (outcome == FsaRouteEditOutcome.AlreadyCurrent) current++;
            else if (outcome == FsaRouteEditOutcome.ChangedOthers && route.AircraftId > 0
                     && detail[(detail.IndexOf("also changed:", StringComparison.Ordinal) + 13)..].Split(';').All(x => x.Trim().StartsWith("aircraft[]", StringComparison.Ordinal)))
                updated++;   // a fixed-aircraft route: any save narrows its type list to that aircraft's type (the website's doing)
            else { failed++; output.WriteLine($"{route.Number} {route.Dep}-{route.Arr}: {outcome} {detail}"); if (outcome == FsaRouteEditOutcome.ChangedOthers) break; }
            if (failed >= 5 && updated == 0) break;   // every edit failing: stop
            await Task.Delay(300);
        }
        output.WriteLine($"updated {updated}, already current {current}, failed {failed}");
        Assert.Equal(0, failed);
    }
}
