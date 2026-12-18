using System.Text.Json;
using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>
/// Manual, and it CHANGES an aircraft: FSA_LIVE=1 FSA_HOLD=aircraftId releases the aircraft if it is on hold, places
/// it on hold, checks the fleet list says "On Hold", then releases it again and checks it is free for booking — all
/// through the app's own code. Run 2026-12-18 on Declan's word on D-FIBB (181196).
/// </summary>
public class AircraftHoldLiveChange(ITestOutputHelper output)
{
    [Fact]
    public async Task Hold_and_release_an_aircraft()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1" || Environment.GetEnvironmentVariable("FSA_HOLD") is not { Length: > 0 } spec) return;
        int id = int.Parse(spec);
        string app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FSACompanion");
        var s = JsonDocument.Parse(File.ReadAllText(Path.Combine(app, "settings.json"))).RootElement;
        var web = new FsaWebsite();
        string user = s.GetProperty("FsAirlinesUsername").GetString() ?? "";
        string pw = FsaSecret.Unprotect(s.GetProperty("FsAirlinesPasswordProtected").GetString() ?? "");
        Func<Task<bool>> signIn = () => web.SignInAsync(user, pw);
        int va = FsaDefaults.VaId, pilot = int.Parse(Environment.GetEnvironmentVariable("FSA_PILOT_ID") ?? "107385");

        async Task<FsaAircraft> Now() => (await web.GetAircraftCsvAsync(va, signIn)).aircraft!.Single(a => a.Id == id);
        async Task Set(bool release)
        {
            var (offer, err) = await web.HoldOfferAsync(va, pilot, id, signIn);
            Assert.True(offer == (release ? FsaHoldOffer.Release : FsaHoldOffer.Hold), $"{offer} {err}");
            var (sent, words) = await web.SetHoldAsync(va, pilot, id, release, signIn);
            output.WriteLine($"{(release ? "release" : "hold")} answer: {sent} {words}");
            var now = await Now();
            output.WriteLine($"  fleet list: {now.StatusText}");
            Assert.Equal(!release, FsaAircraftHoldParser.IsOnHold(now));
            if (release) Assert.True(now.FreeForBooking);
        }
        var before = await Now();
        output.WriteLine($"before: {before.Registration} {before.StatusText}");
        if (FsaAircraftHoldParser.IsOnHold(before)) await Set(release: true);
        await Set(release: false);
        await Set(release: true);
    }
}
