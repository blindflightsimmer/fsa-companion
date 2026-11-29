using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>The website check that saves re-reading the airline's 2,000-flight log: it may only say "nothing new"
/// when the airline page's last flights are the kept log's newest, row for row.</summary>
public class AirlineLogCheckTests
{
    // the real rows of 29 Nov 2026: the kept log (API) and the airline page (website), as read
    private const string Log = """
        [{"id":4728761,"dep":"KBOS","arr":"KORD","ts":1795910922,"pic":"Declan Webster"},
         {"id":4728509,"dep":"KATL","arr":"KBOS","ts":1795895604,"pic":"Robin Kipp"},
         {"id":4728458,"dep":"KBOS","arr":"KMEM","ts":1795893172,"pic":"Gus Pacleb"},
         {"id":4727473,"dep":"CYUL","arr":"KBOS","ts":1795838342,"pic":"Gus Pacleb"},
         {"id":4727416,"dep":"CYYZ","arr":"CYUL","ts":1795831703,"pic":"Gus Pacleb"},
         {"id":4727393,"dep":"CYYZ","arr":"CYUL","ts":1795829962,"pic":"Robin Kipp"}]
        """;

    private static List<FsaRecentFlight> Page() => new()
    {
        new("KBOS", "KORD", "Nov 29, 00:08", "B739", "752nm", "Declan Webster", "100%"),
        new("KATL", "KBOS", "Nov 28, 19:53", "A320", "822nm", "Robin Kipp", "100%"),
        new("KBOS", "KMEM", "Nov 28, 19:12", "A320", "990nm", "Gus Pacleb", "100%"),
        new("CYUL", "KBOS", "Nov 28, 03:59", "A320", "221nm", "Gus Pacleb", "100%"),
        new("CYYZ", "CYUL", "Nov 28, 02:08", "A320", "274nm", "Gus Pacleb", "100%"),
    };

    [Fact]
    public void The_same_five_flights_mean_nothing_new() => Assert.True(FsaLiveFlights.RecentMatchesLog(Page(), Log));

    [Fact]
    public void A_flight_filed_since_is_never_missed()
    {
        var page = Page();
        page.Insert(0, new("EIDW", "EKCH", "Nov 29, 18:40", "A320", "670nm", "Marshall Fairbrother", "100%"));
        page.RemoveAt(page.Count - 1);
        Assert.False(FsaLiveFlights.RecentMatchesLog(page, Log));
    }

    [Fact]
    public void The_same_pilot_on_the_same_route_again_the_same_day_is_still_caught()
    {
        // a repeat of the newest flight a few hours later: the time differs, and every row below shifts
        var page = Page();
        page.Insert(0, new("KBOS", "KORD", "Nov 29, 05:30", "B739", "752nm", "Declan Webster", "100%"));
        page.RemoveAt(page.Count - 1);
        Assert.False(FsaLiveFlights.RecentMatchesLog(page, Log));
    }

    [Theory]
    [InlineData(0, "Nov 29, 00:09")]    // a minute out
    [InlineData(2, "Nov 27, 19:12")]    // a day out
    [InlineData(1, "garbled")]
    public void Any_difference_reads_the_log_from_FS_Airlines(int row, string arrival)
    {
        var page = Page();
        page[row] = page[row] with { Arrival = arrival };
        Assert.False(FsaLiveFlights.RecentMatchesLog(page, Log));
    }

    [Fact]
    public void Too_little_to_go_on_reads_the_log_from_FS_Airlines()
    {
        Assert.False(FsaLiveFlights.RecentMatchesLog(Page().Take(2).ToList(), Log));
        Assert.False(FsaLiveFlights.RecentMatchesLog(null, Log));
        Assert.False(FsaLiveFlights.RecentMatchesLog(Page(), null));
        Assert.False(FsaLiveFlights.RecentMatchesLog(Page(), "[]"));
        Assert.False(FsaLiveFlights.RecentMatchesLog(Page(), "not json"));
    }

    [Fact]
    public async Task A_confirmed_log_is_used_without_a_call_and_a_refresh_still_reads()
    {
        var now = new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
        int sent = 0;
        var gate = new FsaCallGate((f, a) => { sent++; return Task.FromResult(new FsaCallGate.Answer("SUCCESS", "[{\"id\":1}]", null)); }, () => now);
        var args = new Dictionary<string, string> { ["count"] = "2000" };
        await gate.CallAsync("getFlightReports", args);
        now = now.AddHours(2);
        Assert.False(gate.IsCurrent("getFlightReports", args));
        gate.Confirm("getFlightReports", args);
        Assert.True(gate.IsCurrent("getFlightReports", args));
        await gate.CallAsync("getFlightReports", args);
        Assert.Equal(1, sent);
        now = now.AddSeconds(30);   // a Refresh takes only an answer under 20 seconds old
        using (FsaCallGate.Fresh())
        {
            Assert.False(gate.IsCurrent("getFlightReports", args));
            await gate.CallAsync("getFlightReports", args);
        }
        Assert.Equal(2, sent);
    }
}
