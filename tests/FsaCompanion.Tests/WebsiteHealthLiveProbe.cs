using System.Reflection;
using System.Text.Json;
using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>
/// Manual, read-only: FSA_LIVE=1 reads every FS Airlines website page the app depends on and runs it through the app's
/// own parser, one line each, failing when any no longer reads. For the day FS Airlines changes its website (as on
/// 2026-12-13). Nothing is posted but the sign-in, no API call, and the Messages page is left out: opening it marks
/// messages read.
/// </summary>
public class WebsiteHealthLiveProbe(ITestOutputHelper output)
{
    [Fact]
    public async Task Every_page_the_app_reads_still_reads()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1") return;
        string app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FSACompanion");
        var s = JsonDocument.Parse(File.ReadAllText(Path.Combine(app, "settings.json"))).RootElement;
        string user = s.GetProperty("FsAirlinesUsername").GetString() ?? "", pw = FsaSecret.Unprotect(s.GetProperty("FsAirlinesPasswordProtected").GetString() ?? "");
        var web = new FsaWebsite();
        Func<Task<bool>> signIn = () => web.SignInAsync(user, pw);
        int va = FsaDefaults.VaId, me = int.Parse(Environment.GetEnvironmentVariable("FSA_PILOT_ID") ?? "107385");
        var failed = new List<string>();
        async Task Check(string what, Func<Task<(bool ok, string detail)>> read)
        {
            bool ok; string detail;
            try { (ok, detail) = await read(); } catch (Exception ex) { (ok, detail) = (false, ex.GetType().Name + " " + ex.Message); }
            output.WriteLine($"{(ok ? "OK    " : "BROKEN")} {what}: {detail}");
            if (!ok) failed.Add(what);
        }
        var page = typeof(FsaWebsite).GetMethod("GetPageAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        Task<(string? html, string? error)> Page(string q) => (Task<(string? html, string? error)>)page.Invoke(web, new object[] { va, me, q, signIn })!;
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("FSACompanion");

        await Check("live map", async () => { var f = FsaLiveFlights.ParseMap(await http.GetStringAsync(FsaLiveFlights.MapUrl(va))); return (f != null, $"{f?.Count} flying"); });
        await Check("live map, every airline, with phases", async () =>
        {
            var all = FsaLiveFlights.ParseMap(await http.GetStringAsync(FsaLiveFlights.MapUrl(va).Replace($"&va={va}", "")));
            var phases = FsaLiveFlights.ParsePhases(await http.GetStringAsync(FsaLiveFlights.PhasesUrl));
            int with = FsaLiveFlights.WithPhases(all ?? new(), phases).Count(f => f.Phase != null);
            return (all is { Count: > 0 } && with > all.Count * 0.9, $"{with} of {all?.Count} flights have a phase");
        });
        await Check("sign-in", async () => await signIn() ? (true, "signed in") : (false, web.SignInFailure));
        string airline = (await web.GetAirlinePageAsync(va, me, signIn)).html ?? "";
        var pilots = FsaBookedPilots.ParsePilotList(airline);
        await Check("airline page: pilots", () => Task.FromResult((pilots is { Count: > 0 }, $"{pilots?.Count} pilots, {pilots?.Count(p => p.HasBooked)} booked, {pilots?.Count(p => p.Flying)} flying")));
        await Check("airline page: last flights", () => { var r = FsaLiveFlights.ParseRecent(airline); return Task.FromResult((r is { Count: > 0 }, $"{r?.Count}")); });
        await Check("airline page: name", () => Task.FromResult((FsaLiveFlights.ParseAirlineName(airline, va) != null, FsaLiveFlights.ParseAirlineName(airline, va) ?? "")));
        await Check("airline page: unread messages", () => Task.FromResult((FsaMessages.UnreadCount(airline) != null, $"{FsaMessages.UnreadCount(airline)}")));
        foreach (var p in (pilots ?? new()).Where(p => p.HasBooked))
            await Check($"profile of a booked pilot ({p.PilotId})", async () => { var b = FsaBookedPilots.ParseProfileBooking(p.PilotId, (await web.GetProfilePageAsync(va, p.PilotId, signIn)).html); return (b != null, $"{b}"); });
        await Check("bank, 14 days", async () =>
        {
            var (tx, error) = await web.GetTransactionsAsync(va, me, DateTime.UtcNow.AddDays(-14), signIn);
            return (tx is { Count: > 30 }, tx == null ? error ?? "" : $"{tx.Count} transactions back to {tx.Min(t => t.WhenUtc):d MMM}");
        });
        List<FsaAircraft>? fleet = null;
        await Check("aircraft export", async () => { (fleet, var e) = await web.GetAircraftCsvAsync(va, signIn); return (fleet is { Count: > 0 }, $"{fleet?.Count} aircraft {e}"); });
        List<FsaAircraftType>? types = null;
        await Check("aircraft types", async () => { types = await web.GetAircraftTypesAsync(va, me, signIn); return (types is { Count: > 500 }, $"{types?.Count}"); });
        if (types is { Count: > 0 })
            await Check("type specifications", async () => { var (l, e) = await web.GetTypeSpecsAsync(va, me, types[0].Id, signIn); return (l is { Count: > 3 }, $"{l?.Count} lines {e}"); });
        if (fleet is { Count: > 0 })
        {
            var ac = fleet.First(a => a.StatusText.StartsWith("Free", StringComparison.OrdinalIgnoreCase) || a.Status == 0);
            await Check("aircraft seats", async () => { var seats = await web.GetAircraftSeatsAsync(va, me, ac.Id, signIn); return (seats != null, $"{seats}"); });
            await Check("repair page", async () => { var (q, e) = await web.GetRepairQuoteAsync(va, me, ac.Id, signIn); return (q != null, q != null ? $"{q.Centres.Count} centres" : e ?? ""); });
            await Check("transfer page", async () => { var (h, e) = await Page($"status=aircraft_transfer&id={ac.Id}"); return (h != null && (h.Contains("name=\"transfer\"") || h.Contains("name='transfer'")), e ?? "form there"); });
        }
        await Check("charter page", async () => { var (dep, list, e) = await web.GetCharterAircraftAsync(va, me, signIn); return (dep != null && list is { Count: > 0 }, $"{dep}, {list?.Count} aircraft {e}"); });
        await Check("packages page", async () => { var (pk, e) = await web.GetPackagesAsync(va, me, null, 0, signIn); return (pk != null, pk == null ? e ?? "" : $"{pk.Aircraft.Count} aircraft, {pk.Packages.Count} packages"); });
        await Check("add a route", async () => { var (f, e) = await web.GetRouteFormAsync(va, me, signIn); return (f != null, e ?? "form there"); });
        await Check("edit a route", async () => { var (f, e) = await web.GetRouteEditFormAsync(va, me, 27126182, signIn); return (f != null, e ?? "form there"); });
        await Check("booking page", async () => { var (h, e) = await Page("status=book_flight"); return (h != null && FsaWebsite.IsCrewCentrePage(h), e ?? $"{(FsaBriefingParser.Parse(h!) == null ? "no flight booked" : "briefing read")}"); });
        Assert.Empty(failed);
    }
}
