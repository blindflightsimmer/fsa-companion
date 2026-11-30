using System.Text.Json;
using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

public class AircraftRepairTests
{
    // the Repair aircraft page as the website wrote it on 2026-11-30 (D-FIBB at EGSS), cut to three centres
    private const string Page = """
        <table class=table_filled_sm><tr><td>Aircraft<td> Cessna 208 Caravan D-FIBB</tr><tr><td>Location<td> EGSS London</tr><tr><td>Fleet<td>general aviation</td></tr><tr><td>Balance<td>370,413,926 v$</td></tr><tr><td>Status<td>93.8 %</td></tr><tr><td>Aircraft needs<td> B-Check (3 Days)</tr><tr><td>Standard Cost<td> 424,710 v$</tr><tr><td>Aircraft size factor<td> 2</tr></table><br><table class='table_filled_sm'><tr><th>Airline<th>Description<th>Size<th>Costs<th>Working<th>Waiting<th>Select</tr><tr><td><a href='index.php?status=va&va=34136&p=107385'>A British Virtual Group</a></td><td><a href='index.php?status=centers_info&id=686&status2=logged&va=47011&p=107385'>BVG Extra Large Maintenance London Stansted Airport (EGSS) --- www.abvg.co.uk</a><td>Extra Large Maintenance (12)</td><td >148,649 v$<td align='center'>0<td align='center'>2<td align='center'><a href='index.php?status=aircraft_maintenance&id=181196&confirm=686&status2=logged&va=47011&p=107385'><i class='fa fa-wrench' title = 'repair' ></i></a></tr><tr><td><a href='index.php?status=va&va=48029&p=107385'>Southern Express</a></td><td><a href='index.php?status=centers_info&id=4658&status2=logged&va=47011&p=107385'>Southern Express Avionics & Maintenance Center</a><td>Extra Large Maintenance (12)</td>Closed<td>&nbsp;<td>&nbsp;<td>&nbsp;</tr><tr><td>FSA Aviation Inc<td>Aircraft Maintenance Services<td>-<td >424,710 v$<td align='center'>-<td align='center'>-<td align='center'><a href='index.php?status=aircraft_maintenance&id=181196&confirm=0&status2=logged&va=47011&p=107385'><i class='fa fa-wrench' title = 'repair' ></i></a></tr></table>
        """;

    [Fact]
    public void Quote_ReadsTheSummaryAndTheOpenCentres()
    {
        var q = FsaAircraftRepairParser.Quote(Page, 181196);
        Assert.NotNull(q);
        Assert.Equal("Cessna 208 Caravan D-FIBB", q!.Aircraft);
        Assert.Equal("EGSS London", q.Location);
        Assert.Equal(93.8, q.ConditionPercent);
        Assert.Equal("B-Check (3 Days)", q.Needs);
        Assert.Equal(424710, q.StandardCost);
        Assert.Equal(370413926, q.Balance);
        Assert.Equal(2, q.Centres.Count);   // the closed centre is not offered
        Assert.Equal((686, 148649L, 0, 2), (q.Centres[0].Id, q.Centres[0].Cost, q.Centres[0].Working, q.Centres[0].Waiting));
        Assert.Equal("A British Virtual Group", q.Centres[0].Airline);
        Assert.True(q.Centres[1].IsFsa);
        Assert.Equal(424710, q.Centres[1].Cost);
        Assert.Equal(686, q.Cheapest!.Id);
    }

    [Fact]
    public void Quote_IsNullWithoutTheRepairTables()
    {
        Assert.Null(FsaAircraftRepairParser.Quote("<div id=\"MainText\">You are not allowed to do this.</div>", 181196));
        // another aircraft's links are never taken for this one's
        Assert.Null(FsaAircraftRepairParser.Quote(Page, 999));
    }

    [Fact]
    public void NeedsSpoken_SaysTheDays()
    {
        Assert.Equal("B-Check, 3 days out of service", FsaAircraftRepairParser.NeedsSpoken("B-Check (3 Days)"));
        Assert.Equal("A-Check, 1 day out of service", FsaAircraftRepairParser.NeedsSpoken("A-Check (1 Days)"));
    }
}

/// <summary>
/// Manual, and it REPAIRS an aircraft and costs the airline: FSA_LIVE=1 FSA_REPAIR="aircraftId" reads the quote
/// through the app's own code; with FSA_REPAIR="aircraftId:go" it also repairs at the cheapest centre and reads the
/// page again.
/// </summary>
public class AircraftRepairLiveChange(ITestOutputHelper output)
{
    [Fact]
    public async Task Repair_an_aircraft()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1" || Environment.GetEnvironmentVariable("FSA_REPAIR") is not { Length: > 0 } spec) return;
        var parts = spec.Split(':');
        int id = int.Parse(parts[0]);
        bool go = parts.Length > 1 && parts[1] == "go";
        string app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FSACompanion");
        var s = JsonDocument.Parse(File.ReadAllText(Path.Combine(app, "settings.json"))).RootElement;
        var web = new FsaWebsite();
        string user = s.GetProperty("FsAirlinesUsername").GetString() ?? "";
        string pw = FsaSecret.Unprotect(s.GetProperty("FsAirlinesPasswordProtected").GetString() ?? "");
        Func<Task<bool>> signIn = () => web.SignInAsync(user, pw);
        int va = FsaDefaults.VaId, pilot = int.Parse(Environment.GetEnvironmentVariable("FSA_PILOT_ID") ?? "107385");

        var (quote, error) = await web.GetRepairQuoteAsync(va, pilot, id, signIn);
        Assert.True(quote != null, error);
        output.WriteLine($"quote: {quote!.Aircraft} at {quote.Location}, {quote.ConditionPercent} %, needs {quote.Needs}, standard {quote.StandardCost}, balance {quote.Balance}");
        foreach (var c in quote.Centres) output.WriteLine("  " + c.Id + ": " + c.Line);
        if (!go) return;

        var centre = quote.Cheapest!;
        var (sent, words) = await web.RepairAircraftAsync(va, pilot, id, centre.Id, signIn);
        output.WriteLine($"repair at {centre.Id} ({centre.Cost}): {sent} {words}");
        Assert.True(sent);

        var (after, e2) = await web.GetRepairQuoteAsync(va, pilot, id, signIn);
        output.WriteLine(after != null
            ? $"after: {after.ConditionPercent} %, needs {after.Needs}, balance {after.Balance} (was {quote.Balance}, down {quote.Balance - after.Balance})"
            : $"after: no quote ({e2})");
        var (list, _) = await web.GetAircraftCsvAsync(va, signIn);
        var now = list?.FirstOrDefault(a => a.Id == id);
        output.WriteLine($"fleet list: {now?.Registration} at {now?.Location}, {now?.StatusText}");
    }
}
