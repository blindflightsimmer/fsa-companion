using System.Text.Json;
using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>
/// Manual, and it MOVES an aircraft and costs the airline: FSA_LIVE=1 FSA_TRANSFER="aircraftId:ICAO[:instant]" quotes
/// the move through the app's own code, does it, and checks the website's aircraft list shows it there (instant) or
/// on its way. Run 2026-11-29 on Declan's word: ZS-BVI (171607) HKJK to FACT, instant.
/// </summary>
public class AircraftTransferLiveChange(ITestOutputHelper output)
{
    [Fact]
    public async Task Move_an_aircraft()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1" || Environment.GetEnvironmentVariable("FSA_TRANSFER") is not { Length: > 0 } spec) return;
        var parts = spec.Split(':');
        int id = int.Parse(parts[0]);
        string icao = parts[1].ToUpperInvariant();
        bool instant = parts.Length > 2 && parts[2] == "instant";
        string app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FSACompanion");
        var s = JsonDocument.Parse(File.ReadAllText(Path.Combine(app, "settings.json"))).RootElement;
        var web = new FsaWebsite();
        string user = s.GetProperty("FsAirlinesUsername").GetString() ?? "";
        string pw = FsaSecret.Unprotect(s.GetProperty("FsAirlinesPasswordProtected").GetString() ?? "");
        Func<Task<bool>> signIn = () => web.SignInAsync(user, pw);
        int va = FsaDefaults.VaId, pilot = int.Parse(Environment.GetEnvironmentVariable("FSA_PILOT_ID") ?? "107385");

        var (before, e0) = await web.GetAircraftCsvAsync(va, signIn);
        var was = before?.FirstOrDefault(a => a.Id == id);
        output.WriteLine($"before: {was?.Registration} at {was?.Location}, {was?.StatusText} ({e0})");

        var (quote, error) = await web.QuoteAircraftTransferAsync(va, pilot, id, icao, signIn);
        Assert.True(quote != null, error);
        output.WriteLine($"quote: {quote}");
        Assert.Equal(icao, quote!.Icao);
        Assert.True(quote.InstantCost > 0 && quote.StandardCost > 0 && quote.DistanceNm > 0);

        var (sent, words) = await web.ConfirmAircraftTransferAsync(va, pilot, id, icao, instant, signIn);
        output.WriteLine($"confirm: {sent} {words}");
        Assert.True(sent);

        var (after, e1) = await web.GetAircraftCsvAsync(va, signIn);
        var now = after?.FirstOrDefault(a => a.Id == id);
        output.WriteLine($"after: {now?.Registration} at {now?.Location}, {now?.StatusText} ({e1})");
        Assert.NotNull(now);
        if (instant) Assert.Equal(icao, now!.Location);
        else Assert.True(now!.Location == icao || now.StatusText.Contains("Transfer", StringComparison.OrdinalIgnoreCase));
    }
}
