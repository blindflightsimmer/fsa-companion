using System.Text.Json;
using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>Manual: FSA_LIVE=1 FSA_QUOTE="REG:ICAO,REG:ICAO" asks the website what moving an aircraft would take, and
/// what it says when it gives no quote. Step 1 only: nothing moves and nothing is paid.</summary>
public class AircraftTransferQuoteLiveProbe(ITestOutputHelper output)
{
    [Fact]
    public async Task Quote_a_move()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1" || Environment.GetEnvironmentVariable("FSA_QUOTE") is not { Length: > 0 } spec) return;
        string app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FSACompanion");
        var s = JsonDocument.Parse(File.ReadAllText(Path.Combine(app, "settings.json"))).RootElement;
        var web = new FsaWebsite();
        string user = s.GetProperty("FsAirlinesUsername").GetString() ?? "";
        string pw = FsaSecret.Unprotect(s.GetProperty("FsAirlinesPasswordProtected").GetString() ?? "");
        Func<Task<bool>> signIn = () => web.SignInAsync(user, pw);
        int va = FsaDefaults.VaId, pilot = int.Parse(Environment.GetEnvironmentVariable("FSA_PILOT_ID") ?? "107385");
        var (fleet, e0) = await web.GetAircraftCsvAsync(va, signIn);
        output.WriteLine($"fleet {fleet?.Count} {e0}");
        foreach (var one in spec.Split(','))
        {
            var p = one.Split(':');
            var a = fleet?.FirstOrDefault(x => x.Registration == p[0]);
            output.WriteLine($"{a}");
            if (a == null) continue;
            var (quote, error) = await web.QuoteAircraftTransferAsync(va, pilot, a.Id, p[1], signIn);
            output.WriteLine($"  to {p[1]}: {quote} | {error}");
        }
    }
}
