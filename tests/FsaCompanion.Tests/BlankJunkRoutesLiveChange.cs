using System.Text.Json;
using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>
/// Manual, and it CHANGES the airline's schedule: FSA_LIVE=1 FSA_BLANK_ROUTES=1 [FSA_BLANK_LIMIT=n] empties the
/// route string of every scheduled flight whose route is FS Airlines' made-up default ("ANK5E DKB GED1E", 1,197 routes
/// on 2026-11-29) or plain words that are no route ("what ever", "random"), so SimBrief plans its own instead of
/// taking it. Each goes through the app's own route edit, which checks every other field came back unchanged. The
/// schedule export (route strings by number and airports) is read first and saved; a result line per route is
/// written to FSA_PROBE_OUT. Run on Declan's word, 2026-11-29.
/// </summary>
public class BlankJunkRoutesLiveChange(ITestOutputHelper output)
{
    public static readonly string[] Junk = { "ANK5E DKB GED1E", "WHAT EVER", "FUCK IT", "RANDOM" };

    [Fact]
    public async Task Blank_junk_routes()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1" || Environment.GetEnvironmentVariable("FSA_BLANK_ROUTES") != "1") return;
        int limit = int.TryParse(Environment.GetEnvironmentVariable("FSA_BLANK_LIMIT"), out int l) ? l : int.MaxValue;
        string dir = Environment.GetEnvironmentVariable("FSA_PROBE_OUT") ?? Path.GetTempPath();
        Directory.CreateDirectory(dir);
        string app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FSACompanion");
        var s = JsonDocument.Parse(File.ReadAllText(Path.Combine(app, "settings.json"))).RootElement;
        var web = new FsaWebsite();
        string user = s.GetProperty("FsAirlinesUsername").GetString() ?? "";
        string pw = FsaSecret.Unprotect(s.GetProperty("FsAirlinesPasswordProtected").GetString() ?? "");
        Func<Task<bool>> signIn = () => web.SignInAsync(user, pw);
        int va = FsaDefaults.VaId, pilot = int.Parse(Environment.GetEnvironmentVariable("FSA_PILOT_ID") ?? "107385");

        // the route ids: the API's route list as FSA Companion keeps it (no call)
        var cache = Directory.GetFiles(Path.Combine(app, "apicache"), "getRouteList_*.json").Single();
        var doc = JsonDocument.Parse(File.ReadAllText(cache)).RootElement.GetProperty("data");
        if (doc.ValueKind == JsonValueKind.String) doc = JsonDocument.Parse(doc.GetString()!).RootElement;
        var routes = doc.EnumerateArray().Select(r => new FsaRoute(
            int.Parse(r.GetProperty("id").ToString()), r.GetProperty("number").GetString()!, r.GetProperty("dep").GetString()!, "",
            r.GetProperty("arr").GetString()!, "", 0, 0, 16, "", 0, 0,
            int.TryParse(r.GetProperty("ac_id").ToString(), out int ac) ? ac : 0, "")).ToList();

        // the route strings: the schedule export, read fresh
        await signIn();
        var http = (System.Net.Http.HttpClient)typeof(FsaWebsite).GetField("_http", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(web)!;
        string csv = await http.GetStringAsync($"https://www.fsairlines.net/crewcenter/fp_download.php?id={va}&type=txt");
        File.WriteAllText(Path.Combine(dir, "schedule_before.csv"), csv);
        var lines = csv.Split('\n').Select(x => x.TrimEnd('\r')).Where(x => x.Length > 0).ToList();
        var head = lines[0].Split(',');
        int iNum = Array.IndexOf(head, "Number"), iDep = Array.IndexOf(head, "Dep"), iArr = Array.IndexOf(head, "Arr"), iRoute = Array.IndexOf(head, "Route");
        var todo = new List<FsaRoute>();
        foreach (var line in lines.Skip(1))
        {
            var c = line.Split(',');
            if (c.Length <= iRoute) continue;
            if (!Junk.Contains(FsaRouteEditParser.Normalise(c[iRoute]))) continue;
            var match = routes.Where(r => r.Number == c[iNum] && r.Dep == c[iDep] && r.Arr == c[iArr]).ToList();
            if (match.Count == 1) todo.Add(match[0]);
            else output.WriteLine($"skip {c[iNum]} {c[iDep]}-{c[iArr]}: {match.Count} matching route ids");
        }
        output.WriteLine($"{todo.Count} routes to blank");
        string log = Path.Combine(dir, "blank_results.csv");
        int updated = 0, current = 0, failed = 0;
        foreach (var r in todo.Take(limit))
        {
            var (outcome, detail) = await web.UpdateRouteFieldsAsync(va, pilot, r, new Dictionary<string, string> { ["route"] = "" }, signIn);
            File.AppendAllText(log, $"{r.Id},{r.Number},{r.Dep},{r.Arr},{outcome},\"{detail.Replace("\"", "'")}\"\n");
            if (outcome == FsaRouteEditOutcome.Updated) updated++;
            else if (outcome == FsaRouteEditOutcome.AlreadyCurrent) current++;
            else { failed++; output.WriteLine($"{r.Number} {r.Dep}-{r.Arr}: {outcome} {detail}"); }
            if (failed >= 5 && updated == 0) break;   // something is wrong with every edit: stop, don't keep trying
            if (outcome == FsaRouteEditOutcome.ChangedOthers)
            {
                // a route with a fixed aircraft: any save narrows its type list to that aircraft's own type (the
                // website's doing, measured on BVI0023 / I-lKok A320) — expected; anything else stops the run
                string others = detail[(detail.IndexOf("also changed:", StringComparison.Ordinal) + 13)..];
                if (r.AircraftId > 0 && others.Split(';').All(x => x.Trim().StartsWith("aircraft[]", StringComparison.Ordinal))) { failed--; updated++; continue; }
                break;
            }
            await Task.Delay(300);
        }
        output.WriteLine($"updated {updated}, already empty {current}, failed {failed}");
        Assert.Equal(0, failed);
    }
}
