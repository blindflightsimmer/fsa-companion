using System.Text.Json;
using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>Manual, read-only: FSA_LIVE=1 reads the website's Packages page with the saved sign-in (no API call),
/// searched for FSA_PKG_TO (default EFRO), and prints what waits at the pilot's airport for it.</summary>
public class PackagesToLiveProbe(ITestOutputHelper output)
{
    [Fact]
    public async Task Packages_waiting_for_a_destination()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1") return;
        string app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FSACompanion");
        var s = JsonDocument.Parse(File.ReadAllText(Path.Combine(app, "settings.json"))).RootElement;
        var pilot = JsonDocument.Parse(File.ReadAllText(Path.Combine(app, "pilot.json"))).RootElement;
        var web = new FsaWebsite();
        string user = s.GetProperty("FsAirlinesUsername").GetString() ?? "";
        string pw = FsaSecret.Unprotect(s.GetProperty("FsAirlinesPasswordProtected").GetString() ?? "");
        int me = int.Parse(Environment.GetEnvironmentVariable("FSA_PILOT_ID") ?? "107385");
        string to = Environment.GetEnvironmentVariable("FSA_PKG_TO") ?? "EFRO";
        output.WriteLine($"pilot is at: {(pilot.TryGetProperty("at", out var at) ? at.ToString() : "?")}");
        var (page, error) = await web.GetPackagesAsync(FsaDefaults.VaId, me, to, 100000, () => web.SignInAsync(user, pw));
        if (page == null) { output.WriteLine("error: " + error); return; }
        var forIt = page.Packages.Where(p => p.Destination.EndsWith(to, StringComparison.OrdinalIgnoreCase)).ToList();
        output.WriteLine($"aircraft that can load here: {page.Aircraft.Count}; packages listed: {page.Packages.Count}; for {to}: {forIt.Count}, {forIt.Sum(p => p.SizeKg)} kg, paying {forIt.Sum(p => p.Payment):N0}");
        foreach (var p in forIt.Take(8)) output.WriteLine($"  {p.Destination} {p.SizeKg} kg {p.Payment:N0}");
    }
}
