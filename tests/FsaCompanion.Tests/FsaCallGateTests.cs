using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>The gate every FS Airlines call goes through: the developer key's small daily allowance is shared by
/// every copy, so what it keeps, shares and holds back decides how many calls a pilot's day costs.</summary>
public class FsaCallGateTests
{
    private sealed class Fake
    {
        public DateTime Now = new(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc);
        public readonly List<string> Sent = new();
        public Func<string, IDictionary<string, string>, FsaCallGate.Answer> Reply = (f, a) => new("SUCCESS", Rows(a), null);
        public TaskCompletionSource? Hold;

        public FsaCallGate Gate(string? folder = null) => new(async (f, a) =>
        {
            Sent.Add(f + (a.TryGetValue("count", out var c) ? ":" + c : ""));
            if (Hold != null) await Hold.Task;
            return Reply(f, a);
        }, () => Now, folder);

        /// <summary>A list of <c>count</c> rows numbered newest first (or one row when there is no count).</summary>
        public static string Rows(IDictionary<string, string> a) =>
            a.TryGetValue("count", out var c) ? "[" + string.Join(",", Enumerable.Range(1, int.Parse(c)).Select(i => $"{{\"id\":{i}}}")) + "]" : "{\"id\":1}";
    }

    private static Dictionary<string, string> Args(params (string k, string v)[] kv) => kv.ToDictionary(x => x.k, x => x.v);

    [Fact]
    public async Task A_kept_answer_is_used_until_it_is_too_old()
    {
        var f = new Fake();
        var g = f.Gate();
        await g.CallAsync("getBookedFlights", Args());
        f.Now = f.Now.AddMinutes(2);
        await g.CallAsync("getBookedFlights", Args());
        Assert.Single(f.Sent);
        f.Now = f.Now.AddMinutes(29);   // past thirty minutes
        await g.CallAsync("getBookedFlights", Args());
        Assert.Equal(2, f.Sent.Count);
    }

    [Fact]
    public async Task A_shorter_list_is_taken_from_a_longer_one()
    {
        var f = new Fake();
        var g = f.Gate();
        await g.CallAsync("getFlightReports", Args(("count", "2000")));
        var a = await g.CallAsync("getFlightReports", Args(("count", "3")));
        Assert.Single(f.Sent);
        Assert.Equal("[{\"id\":1},{\"id\":2},{\"id\":3}]", a.DataJson);   // the newest three
    }

    [Fact]
    public async Task A_longer_list_than_was_kept_is_fetched()
    {
        var f = new Fake();
        var g = f.Gate();
        await g.CallAsync("getFlightReports", Args(("count", "10")));
        await g.CallAsync("getFlightReports", Args(("count", "500")));
        Assert.Equal(2, f.Sent.Count);
    }

    [Fact]
    public async Task A_complete_short_history_answers_any_longer_request()
    {
        // a pilot with 3 flights asked for 5000 got all there is: asking for 10 must not fetch again
        var f = new Fake { Reply = (fn, a) => new("SUCCESS", "[{\"id\":1},{\"id\":2},{\"id\":3}]", null) };
        var g = f.Gate();
        await g.CallAsync("getFlightReports", Args(("pilot_id", "7"), ("count", "10")));
        await g.CallAsync("getFlightReports", Args(("pilot_id", "7"), ("count", "5000")));
        Assert.Single(f.Sent);
    }

    [Fact]
    public async Task Different_arguments_are_different_answers()
    {
        var f = new Fake();
        var g = f.Gate();
        await g.CallAsync("getFlightReports", Args(("count", "2000")));
        await g.CallAsync("getFlightReports", Args(("pilot_id", "7"), ("count", "1")));
        await g.CallAsync("getMetar", Args(("icao", "EGLL")));
        await g.CallAsync("getMetar", Args(("icao", "KJFK")));
        Assert.Equal(4, f.Sent.Count);
    }

    [Fact]
    public async Task Callers_asking_at_the_same_time_share_one_request()
    {
        var f = new Fake { Hold = new TaskCompletionSource() };
        var g = f.Gate();
        var a = g.CallAsync("getFlightReports", Args(("count", "2000")));
        var b = g.CallAsync("getFlightReports", Args(("count", "500")));
        var c = g.CallAsync("getFlightReports", Args(("count", "2000")));
        f.Hold.SetResult();
        await Task.WhenAll(a, b, c);
        Assert.Single(f.Sent);
        Assert.Equal(500, System.Text.Json.JsonDocument.Parse((await b).DataJson!).RootElement.GetArrayLength());
    }

    [Fact]
    public async Task Pilot_actions_are_never_kept()
    {
        var f = new Fake();
        var g = f.Gate();
        foreach (var fn in new[] { "pilotLogin", "bookFlight", "bookFlight", "cancelFlight", "transferPilot", "getBookableRoutes", "getBookableRoutes", "getTransferCost" })
            await g.CallAsync(fn, Args(("pilot_id", "7")));
        Assert.Equal(8, f.Sent.Count);
    }

    [Fact]
    public async Task A_fresh_read_skips_the_kept_answer_unless_it_is_seconds_old()
    {
        var f = new Fake();
        var g = f.Gate();
        await g.CallAsync("getRouteList", Args());
        f.Now = f.Now.AddSeconds(10);
        using (FsaCallGate.Fresh()) await g.CallAsync("getRouteList", Args());
        Assert.Single(f.Sent);   // a second F5 straight after the first
        f.Now = f.Now.AddMinutes(1);
        using (FsaCallGate.Fresh()) await g.CallAsync("getRouteList", Args());
        Assert.Equal(2, f.Sent.Count);
        await g.CallAsync("getRouteList", Args());   // outside the scope: kept again
        Assert.Equal(2, f.Sent.Count);
    }

    [Fact]
    public async Task Forgetting_a_function_makes_the_next_read_fetch()
    {
        var f = new Fake();
        var g = f.Gate();
        await g.CallAsync("getBookedFlights", Args());
        await g.CallAsync("getRouteList", Args());
        g.Forget(FsaApiClient.FlightState);
        await g.CallAsync("getBookedFlights", Args());
        await g.CallAsync("getRouteList", Args());
        Assert.Equal(3, f.Sent.Count);   // the booking again, the schedule still kept
    }

    [Fact]
    public async Task After_a_refusal_the_gate_holds_back_and_answers_from_what_it_kept()
    {
        var f = new Fake();
        var g = f.Gate();
        DateTime? blocked = null;
        g.Blocked += until => blocked = until;
        await g.CallAsync("getRouteList", Args());
        f.Now = f.Now.AddDays(8);   // the schedule is old now
        f.Reply = (fn, a) => new("DEVELOPER RATE LIMIT EXCEEDED", null, null);
        var a = await g.CallAsync("getRouteList", Args());
        Assert.Equal("SUCCESS", a.Status);              // the old schedule rather than nothing
        Assert.Equal(f.Now + FsaCallGate.BlockFor, blocked);
        var b = await g.CallAsync("getBookedFlights", Args());   // nothing kept: refused without asking
        Assert.True(FsaCallGate.IsRateLimit(b.Status));
        await g.CallAsync("getRouteList", Args());
        Assert.Equal(2, f.Sent.Count);
        f.Now = f.Now + FsaCallGate.BlockFor;   // asks again once the hold is over
        f.Reply = (fn, a2) => new("SUCCESS", "[]", null);
        await g.CallAsync("getBookedFlights", Args());
        Assert.Equal(3, f.Sent.Count);
    }

    [Fact]
    public async Task Pilot_actions_still_go_out_while_held_back()
    {
        // FS Airlines does not count booking calls: the sign-in kept working through today's refusals
        var f = new Fake { Reply = (fn, a) => new("DEVELOPER RATE LIMIT EXCEEDED", null, null) };
        var g = f.Gate();
        await g.CallAsync("getRouteList", Args());
        f.Reply = (fn, a) => new("SUCCESS", "{}", null);
        var a = await g.CallAsync("pilotLogin", Args());
        Assert.Equal("SUCCESS", a.Status);
    }

    [Fact]
    public async Task Kept_answers_and_the_hold_survive_a_restart()
    {
        string dir = Path.Combine(Path.GetTempPath(), "fsagate-" + Guid.NewGuid().ToString("N"));
        try
        {
            var f = new Fake();
            await f.Gate(dir).CallAsync("getFlightReports", Args(("count", "2000")));
            var again = await f.Gate(dir).CallAsync("getFlightReports", Args(("count", "500")));
            Assert.Single(f.Sent);
            Assert.Equal(500, System.Text.Json.JsonDocument.Parse(again.DataJson!).RootElement.GetArrayLength());

            f.Reply = (fn, a) => new("DEVELOPER RATE LIMIT EXCEEDED", null, null);
            await f.Gate(dir).CallAsync("getBookedFlights", Args());
            Assert.True(f.Gate(dir).IsBlocked);
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Fact]
    public async Task While_the_airlines_flights_are_watched_the_fleet_is_kept_past_half_an_hour()
    {
        var f = new Fake();
        var g = f.Gate();
        DateTime? since = f.Now.AddMinutes(-1);
        g.WatchedSince = () => since;
        await g.CallAsync("getAircraftList", Args());
        f.Now = f.Now.AddMinutes(90);
        await g.CallAsync("getAircraftList", Args());
        Assert.Single(f.Sent);                      // nothing started or ended: still current
        f.Now = f.Now.AddMinutes(31);               // past the two-hour backstop
        await g.CallAsync("getAircraftList", Args());
        Assert.Equal(2, f.Sent.Count);
    }

    [Fact]
    public async Task A_flight_starting_or_ending_forgets_the_watched_fleet_at_once()
    {
        var f = new Fake();
        var g = f.Gate();
        g.WatchedSince = () => f.Now.AddHours(-1);
        await g.CallAsync("getAircraftList", Args());
        f.Now = f.Now.AddMinutes(3);
        g.Forget("getAircraftList");                // what the service does when the Flight Monitor shows a change
        await g.CallAsync("getAircraftList", Args());
        Assert.Equal(2, f.Sent.Count);
    }

    [Fact]
    public async Task Without_the_watch_or_from_before_it_the_old_time_limits_stand()
    {
        var f = new Fake();
        var g = f.Gate();
        await g.CallAsync("getAircraftList", Args());
        await g.CallAsync("getFlightReports", Args(("count", "2000")));
        // the watch began AFTER these answers came in: a flight may have ended unseen before it
        DateTime? since = f.Now.AddMinutes(1);
        g.WatchedSince = () => since;
        f.Now = f.Now.AddMinutes(31);
        await g.CallAsync("getAircraftList", Args());
        Assert.Equal(3, f.Sent.Count);
        f.Now = f.Now.AddMinutes(30);               // the airline log: past its old hour
        await g.CallAsync("getFlightReports", Args(("count", "2000")));
        Assert.Equal(4, f.Sent.Count);
        // the watch stops (the website did not answer): back to the half hour
        since = null;
        f.Now = f.Now.AddMinutes(31);
        await g.CallAsync("getAircraftList", Args());
        Assert.Equal(5, f.Sent.Count);
    }

    [Fact]
    public async Task The_pilots_own_history_and_the_booking_are_not_affected_by_the_watch()
    {
        var f = new Fake();
        var g = f.Gate();
        g.WatchedSince = () => f.Now.AddHours(-1);
        await g.CallAsync("getBookedFlights", Args());
        f.Now = f.Now.AddMinutes(31);
        await g.CallAsync("getBookedFlights", Args());
        Assert.Equal(2, f.Sent.Count);
        Assert.Null(FsaCallGate.WatchedTtl("getFlightReports", Args(("pilot_id", "1"))));
    }

    [Fact]
    public async Task A_transfer_price_asked_twice_is_one_call()
    {
        var f = new Fake();
        var g = f.Gate();
        await g.CallAsync("getTransferCost", Args(("dep", "KORD"), ("arr", "EIDW")));
        f.Now = f.Now.AddMinutes(9);
        await g.CallAsync("getTransferCost", Args(("dep", "KORD"), ("arr", "EIDW")));
        await g.CallAsync("getTransferCost", Args(("dep", "KORD"), ("arr", "EGLL")));
        Assert.Equal(2, f.Sent.Count);
        Assert.Equal(f.Now.AddMinutes(-9), g.KeptAt("getTransferCost", Args(("dep", "KORD"), ("arr", "EIDW"))));
    }
}

public class FsaCallGatePeekTests
{
    [Fact]
    public async Task Forgetting_tells_listeners_and_peek_never_asks()
    {
        int sent = 0;
        var g = new FsaCallGate((f, a) => { sent++; return Task.FromResult(new FsaCallGate.Answer("SUCCESS", "[{\"id\":9}]", null)); });
        string[]? heard = null;
        g.Forgotten += f => heard = f;
        Assert.Null(g.Peek("getFlightReports", new Dictionary<string, string> { ["pilot_id"] = "7" }));
        await g.CallAsync("getFlightReports", new Dictionary<string, string> { ["pilot_id"] = "7", ["count"] = "5000" });
        Assert.Equal("[{\"id\":9}]", g.Peek("getFlightReports", new Dictionary<string, string> { ["pilot_id"] = "7", ["count"] = "1" }));
        g.Forget("getFlightReports");
        Assert.Equal(new[] { "getFlightReports" }, heard);
        Assert.Equal(1, sent);
    }
}

public class FsaFiledFlightMergeTests
{
    private static FsaApiClient Client() => new(() => (1, "k"));   // memory only; the tests never reach the network

    [Fact]
    public void A_filed_flight_from_the_airline_log_is_added_to_the_kept_history()
    {
        var api = Client();
        var me = new Dictionary<string, string> { ["pilot_id"] = "7" };
        api.Gate.ReplaceKept("getFlightReports", me, "[{\"id\":10,\"pilot_id\":7},{\"id\":4,\"pilot_id\":7}]", 5000);
        api.Gate.ReplaceKept("getFlightReports", FsaApiClient.AirlineLogArgs,
            "[{\"id\":13,\"pilot_id\":9},{\"id\":12,\"pilot_id\":7},{\"id\":11,\"pilot_id\":7},{\"id\":10,\"pilot_id\":7},{\"id\":3,\"pilot_id\":7}]", 2000);
        api.MergeNewPilotFlights(7);
        string merged = api.Gate.Peek("getFlightReports", me)!;
        var ids = System.Text.Json.JsonDocument.Parse(merged).RootElement.EnumerateArray().Select(r => r.GetProperty("id").GetInt32()).ToList();
        Assert.Equal(new[] { 12, 11, 10, 4 }, ids);   // the two new ones on top, nobody else's, nothing twice
        Assert.Equal(12, api.KeptNewestReportId(7));
    }

    [Fact]
    public void Nothing_is_merged_without_a_kept_history()
    {
        var api = Client();
        api.Gate.ReplaceKept("getFlightReports", FsaApiClient.AirlineLogArgs, "[{\"id\":12,\"pilot_id\":7}]", 2000);
        api.MergeNewPilotFlights(7);
        Assert.Null(api.Gate.Peek("getFlightReports", new Dictionary<string, string> { ["pilot_id"] = "7" }));
        Assert.Equal(12, api.KeptNewestReportId(7));   // the airline log still says which flight was newest
    }

    [Fact]
    public void A_pilot_history_is_trusted_for_a_day_the_airline_log_for_an_hour()
    {
        Assert.Equal(TimeSpan.FromHours(24), FsaCallGate.Ttl("getFlightReports", new Dictionary<string, string> { ["pilot_id"] = "7" }));
        Assert.Equal(TimeSpan.FromHours(1), FsaCallGate.Ttl("getFlightReports", new Dictionary<string, string>()));
    }

    [Fact]
    public void Forgetting_the_airline_log_keeps_the_pilot_history()
    {
        var api = Client();
        var me = new Dictionary<string, string> { ["pilot_id"] = "7" };
        api.Gate.ReplaceKept("getFlightReports", me, "[{\"id\":10}]", 5000);
        api.Gate.ReplaceKept("getFlightReports", FsaApiClient.AirlineLogArgs, "[{\"id\":10,\"pilot_id\":7}]", 2000);
        api.Gate.ForgetKey("getFlightReports", FsaApiClient.AirlineLogArgs);
        Assert.NotNull(api.Gate.Peek("getFlightReports", me));
        Assert.Null(api.Gate.Peek("getFlightReports", FsaApiClient.AirlineLogArgs));
    }
}
