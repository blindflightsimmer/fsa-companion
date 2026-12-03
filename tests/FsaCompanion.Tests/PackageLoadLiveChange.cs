using System.Text.Json;
using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>
/// Manual, and the later steps CHANGE the pilot's account: FSA_LIVE=1 FSA_PKG_STEP=look|book|load|unload|cancel.
/// look: where the pilot is, their booking, the Packages page (read only). book: FSA_ROUTE + FSA_AC books that route.
/// load: FSA_DEST (+ FSA_AC_ID) picks packages exactly as the app does and loads them, then reads back what the
/// aircraft carries and prints the website's whole reply. unload: releases this pilot's packages on FSA_AC_ID.
/// cancel: cancels the booking (a fine). Written 2026-12-03 to see why a pilot's 33 packages were not loaded.
/// </summary>
public class PackageLoadLiveChange(ITestOutputHelper output)
{
    [Fact]
    public async Task Packages_step()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1" || Environment.GetEnvironmentVariable("FSA_PKG_STEP") is not { Length: > 0 } step) return;
        string app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FSACompanion");
        var s = JsonDocument.Parse(File.ReadAllText(Path.Combine(app, "settings.json"))).RootElement;
        string user = s.GetProperty("FsAirlinesUsername").GetString() ?? "";
        string pw = FsaSecret.Unprotect(s.GetProperty("FsAirlinesPasswordProtected").GetString() ?? "");
        int va = FsaDefaults.VaId;
        string cache = Path.Combine(Path.GetTempPath(), "fsa-pkg-probe-cache");
        Directory.CreateDirectory(cache);
        var api = new FsaApiClient(() => (va, FsaDefaults.ApiKey), cache);
        var web = new FsaWebsite();
        Func<Task<bool>> signIn = () => web.SignInAsync(user, pw);
        var login = await api.LoginAsync(user, pw);
        Assert.True(login.Ok, login.Explain());
        var p = login.Data!;
        output.WriteLine($"pilot {p.PilotId} {p.Name} {p.Surname}, rank {p.Rank}, at {p.Location}, budget {p.Budget}, unit '{p.WeightUnit}'");
        var status = await api.GetPilotStatusAsync(p.PilotId);
        output.WriteLine($"status: {(status.Ok ? status.Data.ToString() : status.Explain())}");

        switch (step)
        {
            case "look":
            {
                var (page, err) = await web.GetPackagesAsync(va, p.PilotId, null, 0, signIn);
                Assert.True(page != null, err);
                foreach (var a in page!.Aircraft) output.WriteLine($"aircraft {a.AircraftId} '{a.Label}' action {a.Action} free {a.AvailableKg} max pkg {a.MaxPackageKg}");
                foreach (var g in page.Packages.GroupBy(x => x.Destination).OrderByDescending(g => g.Count()).Take(15))
                    output.WriteLine($"  {g.Key}: {g.Count()} packages, {g.Sum(x => x.SizeKg)} kg");
                output.WriteLine($"loaded on aircraft here: {page.LoadedPackages.Count}");
                var routes = await api.GetBookableRoutesAsync(p);
                if (routes.Ok) foreach (var r in routes.Data!.Take(40)) output.WriteLine($"route {r}");
                break;
            }
            case "book":
            {
                int route = int.Parse(Environment.GetEnvironmentVariable("FSA_ROUTE")!);
                var acs = await api.GetBookableAircraftAsync(p, route);
                Assert.True(acs.Ok, acs.Explain());
                foreach (var a in acs.Data!) output.WriteLine($"bookable aircraft {a}");
                if (Environment.GetEnvironmentVariable("FSA_AC") is not { Length: > 0 } acText) break;
                var r = await api.BookFlightAsync(p, route, int.Parse(acText));
                output.WriteLine($"book: {r.Status} '{r.Data}' {r.Explain()}");
                break;
            }
            case "load":
            {
                string dest = Environment.GetEnvironmentVariable("FSA_DEST")!.ToUpperInvariant();
                var (page, err) = await web.GetPackagesAsync(va, p.PilotId, dest, 100000, signIn);
                Assert.True(page != null, err);
                int? want = Environment.GetEnvironmentVariable("FSA_AC_ID") is { Length: > 0 } t ? int.Parse(t) : null;
                var ac = want is int id ? page!.Aircraft.First(a => a.AircraftId == id) : page!.Aircraft.First();
                var candidates = page.Packages.Where(x => x.Destination.EndsWith(dest, StringComparison.OrdinalIgnoreCase)).ToList();
                double limit = Environment.GetEnvironmentVariable("FSA_LIMIT") is { Length: > 0 } l ? double.Parse(l) : ac.AvailableKg;
                var chosen = FsaPackagePicker.Pick(candidates, limit, ac.MaxPackageKg);
                output.WriteLine($"aircraft {ac.AircraftId} '{ac.Label}' free {ac.AvailableKg}; {candidates.Count} candidates, chose {chosen.Count} = {chosen.Sum(x => x.SizeKg)} kg under {limit}");
                var (ok, message) = await web.LoadPackagesAsync(va, p.PilotId, ac.Action, chosen.Select(x => x.Id), signIn);
                output.WriteLine($"website ok {ok}; reply: {message}");
                var onBoard = await api.GetAircraftPackagesAsync(ac.AircraftId);
                output.WriteLine(onBoard.Ok
                    ? $"read-back: {onBoard.Data!.Count} on board, {onBoard.Data.Count(x => chosen.Any(c => c.Id == x.Id))} of the {chosen.Count} asked for"
                    : $"read-back failed: {onBoard.Explain()}");
                break;
            }
            case "unload":
            {
                int id = int.Parse(Environment.GetEnvironmentVariable("FSA_AC_ID")!);
                var (page, err) = await web.GetPackagesAsync(va, p.PilotId, null, 0, signIn);
                Assert.True(page != null, err);
                string me = $"{p.Name} {p.Surname}".Trim();
                var mine = page!.LoadedPackages.Where(x => x.Pilot.Length == 0 || x.Pilot.Equals(me, StringComparison.OrdinalIgnoreCase)).ToList();
                output.WriteLine($"{page.LoadedPackages.Count} loaded here, {mine.Count} mine, release value {mine.Sum(x => x.ReleaseValue)}");
                foreach (var g in mine.GroupBy(x => x.Aircraft)) output.WriteLine($"  {g.Key}: {g.Count()}");
                if (mine.Count > 0)
                {
                    var (ok, message) = await web.ReleasePackagesAsync(va, p.PilotId, mine.Select(x => x.Package.Id), signIn);
                    output.WriteLine($"release ok {ok}; reply: {message}");
                    api.Gate.Forget(FsaApiClient.PackageState);
                }
                var onBoard = await api.GetAircraftPackagesAsync(id);
                output.WriteLine(onBoard.Ok ? $"read-back: {onBoard.Data!.Count} on board" : $"read-back failed: {onBoard.Explain()}");
                break;
            }
            case "other":
            {
                // read only: another pilot's aircraft and recent flights (FSA_OTHER_PILOT, FSA_OTHER_AC = ids, comma-separated)
                foreach (var a in (Environment.GetEnvironmentVariable("FSA_OTHER_AC") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    var on = await api.GetAircraftPackagesAsync(int.Parse(a));
                    output.WriteLine(on.Ok ? $"aircraft {a}: {on.Data!.Count} packages on board, {on.Data.Sum(x => x.SizeKg)} kg: {string.Join(", ", on.Data.GroupBy(x => x.Arrival).Select(g => $"{g.Count()} to {g.Key}"))}" : $"aircraft {a}: {on.Explain()}");
                }
                int other = int.Parse(Environment.GetEnvironmentVariable("FSA_OTHER_PILOT") ?? "0");
                if (other == 0) break;
                var flights = await api.GetPilotFlightsAsync(other, 8);
                if (!flights.Ok) { output.WriteLine(flights.Explain()); break; }
                foreach (var f in flights.Data!) output.WriteLine($"flight {f}");
                break;
            }
            case "cancel":
            {
                var r = await api.CancelFlightAsync(p);
                output.WriteLine($"cancel: {r.Status} loss {r.Data} {r.Explain()}");
                break;
            }
        }
    }
}
