using System.Text.Json;
using FsaCompanion.Infrastructure;
using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>Review fixes in the data layer: the call gate's failure handling, the watch's coverage, the Edit Route
/// form's lists, the route insert's uncertain outcome, the updater's checksum, the airline-log check, the sign-in.</summary>
public class FsaReviewFixesDataTests
{
    private static readonly DateTime T0 = new(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);
    private static Dictionary<string, string> Args(params (string k, string v)[] kv) => kv.ToDictionary(x => x.k, x => x.v);

    // ---------------- the gate: no answer ----------------

    [Fact]
    public async Task No_answer_gives_the_kept_answer_and_is_not_asked_again_for_two_minutes()
    {
        var now = T0;
        int sent = 0;
        bool fail = false;
        var g = new FsaCallGate((f, a) =>
        {
            sent++;
            return Task.FromResult(fail ? new FsaCallGate.Answer("TIMEOUT", null, "FS Airlines did not answer in time") : new FsaCallGate.Answer("SUCCESS", "{\"id\":1}", null));
        }, () => now);
        await g.CallAsync("getBookedFlights", Args());
        now = now.AddMinutes(31);   // too old
        fail = true;
        var a = await g.CallAsync("getBookedFlights", Args());
        Assert.Equal("SUCCESS", a.Status);
        Assert.Equal("{\"id\":1}", a.DataJson);
        Assert.Equal(2, sent);
        now = now.AddSeconds(30);
        Assert.Equal("SUCCESS", (await g.CallAsync("getBookedFlights", Args())).Status);
        Assert.Equal(2, sent);   // held back
        now = now.AddMinutes(2);
        fail = false;
        await g.CallAsync("getBookedFlights", Args());
        Assert.Equal(3, sent);
    }

    [Fact]
    public async Task No_answer_with_nothing_kept_repeats_the_failure_without_asking_again()
    {
        var now = T0;
        int sent = 0;
        var g = new FsaCallGate((f, a) => { sent++; return Task.FromResult(new FsaCallGate.Answer("HTTP", null, "FS Airlines could not be reached (HTTP 503)")); }, () => now);
        var first = await g.CallAsync("getAircraftList", Args());
        var second = await g.CallAsync("getAircraftList", Args());
        Assert.Equal("HTTP", second.Status);
        Assert.Equal(first.Error, second.Error);
        Assert.Equal(1, sent);
        await g.CallAsync("getRouteList", Args());   // another call is not held back
        Assert.Equal(2, sent);
        now = now + FsaCallGate.BackOffFor + TimeSpan.FromSeconds(1);
        await g.CallAsync("getAircraftList", Args());
        Assert.Equal(3, sent);
    }

    [Fact]
    public async Task An_http_429_holds_every_call_back()
    {
        Assert.True(FsaCallGate.IsRateLimit(FsaApiClient.Http429Status));
        var now = T0;
        int sent = 0;
        var g = new FsaCallGate((f, a) => { sent++; return Task.FromResult(new FsaCallGate.Answer(FsaApiClient.Http429Status, null, null)); }, () => now);
        await g.CallAsync("getAircraftList", Args());
        Assert.True(g.IsBlocked);
        await g.CallAsync("getRouteList", Args());
        Assert.Equal(1, sent);
    }

    [Fact]
    public async Task A_larger_request_keeps_its_registration_when_the_smaller_one_finishes()
    {
        var holds = new List<TaskCompletionSource>();
        int sent = 0;
        var g = new FsaCallGate(async (f, a) =>
        {
            sent++;
            var h = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (holds) holds.Add(h);
            await h.Task;
            int n = int.Parse(a["count"]);
            return new FsaCallGate.Answer("SUCCESS", "[" + string.Join(",", Enumerable.Range(1, n)) + "]", null);
        }, () => T0);
        async Task WaitFor(int n) { for (int i = 0; i < 400 && Volatile.Read(ref sent) < n; i++) await Task.Delay(5); Assert.Equal(n, sent); }

        var small = g.CallAsync("getFlightReports", Args(("count", "10")));
        await WaitFor(1);
        var large = g.CallAsync("getFlightReports", Args(("count", "50")));   // replaces the registration
        await WaitFor(2);
        holds[0].SetResult();
        await small;
        await Task.Delay(30);   // the first fetch's clean-up has run
        var again = g.CallAsync("getFlightReports", Args(("count", "50")));   // shares the one still on its way
        await Task.Delay(50);
        Assert.Equal(2, sent);
        holds[1].SetResult();
        await Task.WhenAll(large, again);
        Assert.Equal(2, sent);
    }

    // ---------------- the watch ----------------

    [Fact]
    public void Coverage_starts_again_after_a_gap_with_no_read()
    {
        var since = T0;
        Assert.Equal(since, FsaLiveTracker.CoverageAfterGoodRead(since, T0.AddMinutes(10), T0.AddMinutes(12)));
        // the PC slept three hours: the next good read starts the coverage again
        Assert.Equal(T0.AddHours(3), FsaLiveTracker.CoverageAfterGoodRead(since, T0.AddMinutes(10), T0.AddHours(3)));
        Assert.Equal(T0.AddMinutes(5), FsaLiveTracker.CoverageAfterGoodRead(null, T0, T0.AddMinutes(5)));   // after a failed read
        Assert.Equal(T0, FsaLiveTracker.CoverageAfterGoodRead(null, null, T0));   // the first read
    }

    // ---------------- the Edit Route form's lists ----------------

    private static string Form(string controls) =>
        "<form method='post'><input type='text' name='route' value='DCT'>" + controls + "<input type='submit' name='valider' value='Edit'></form>";

    [Fact]
    public void A_multiple_list_posts_every_selected_option_and_nothing_when_none_is()
    {
        var f = FsaRouteEditParser.Parse(Form("<select name='fleets[]' multiple><option value='1' selected>a<option value='2'>b<option value=\"3\"selected>c</select>"))!;
        Assert.Null(f.NotUnderstood);
        Assert.Equal(new[] { "1", "3" }, f.Fields.Where(x => x.Key == "fleets[]").Select(x => x.Value));
        var none = FsaRouteEditParser.Parse(Form("<select name='fleets[]' multiple='multiple' size='4'><option value='1'>a<option value='2'>b</select>"))!;
        Assert.Null(none.NotUnderstood);
        Assert.DoesNotContain(none.Fields, x => x.Key == "fleets[]");
    }

    [Fact]
    public void A_single_list_posts_its_selected_option_else_its_first()
    {
        var f = FsaRouteEditParser.Parse(Form("<select name='t'><option value=\"0\">a<option value=\"1\"selected>b</select><select name='u'><option value='7'>x<option value='8'>y</select>"))!;
        Assert.Null(f.NotUnderstood);
        Assert.Equal("1", f.Value("t"));
        Assert.Equal("7", f.Value("u"));
    }

    [Fact]
    public void A_list_that_cannot_be_read_for_certain_marks_the_form()
    {
        Assert.NotNull(FsaRouteEditParser.Parse(Form("<select name='t'><option value='0' selected>a<option value='1' selected>b</select>"))!.NotUnderstood);
        Assert.NotNull(FsaRouteEditParser.Parse(Form("<select name='t'><option value='0' selected>a"))!.NotUnderstood);
    }

    // ---------------- route insert ----------------

    [Fact]
    public void Only_the_no_answer_message_is_uncertain()
    {
        Assert.True(FsaRouteInsertParser.IsUncertain(FsaRouteInsertParser.MayHaveBeenAdded));
        Assert.Contains("may have been added", FsaRouteInsertParser.MayHaveBeenAdded);
        Assert.False(FsaRouteInsertParser.IsUncertain("The FS Airlines website could not be reached"));
        Assert.False(FsaRouteInsertParser.IsUncertain(FsaRouteInsertParser.NoPermission));
        Assert.False(FsaRouteInsertParser.IsUncertain(null));
    }

    // ---------------- the updater ----------------

    [Fact]
    public void A_release_without_a_checksum_is_not_installed()
    {
        var ok = new UpdateChecker.Result(true, "2.0.0", true, "", "https://github.com/x/y.zip", new string('a', 64));
        Assert.Null(AutoUpdater.WhyNotInstallable(ok));
        Assert.Contains("checksum", AutoUpdater.WhyNotInstallable(ok with { Sha256 = "" }));
        Assert.NotNull(AutoUpdater.WhyNotInstallable(ok with { ZipUrl = "" }));
    }

    // ---------------- the airline log check ----------------

    [Theory]
    [InlineData("Nov 29, 00:08", 11, 29, 0, 8)]
    [InlineData("Dec 07, 09:05", 12, 7, 9, 5)]
    [InlineData("Dec 7,  9:05", 12, 7, 9, 5)]
    [InlineData("dec 7 09:05", 12, 7, 9, 5)]
    public void The_page_time_reads_with_either_padding(string text, int month, int day, int hour, int minute) =>
        Assert.Equal((month, day, hour, minute), FsaLiveFlights.ParsePageTime(text));

    [Theory]
    [InlineData("")]
    [InlineData("yesterday")]
    [InlineData("Foo 7, 09:05")]
    [InlineData("Dec 32, 09:05")]
    [InlineData("Dec 7, 24:05")]
    public void A_page_time_that_is_not_one_is_not_read(string text) => Assert.Null(FsaLiveFlights.ParsePageTime(text));

    [Fact]
    public void A_padded_day_and_a_text_ts_still_match()
    {
        // 2026-12-07 09:05:30, 08:04:00 and 07:03:59 UTC
        long a = new DateTimeOffset(2026, 12, 7, 9, 5, 30, TimeSpan.Zero).ToUnixTimeSeconds(), b = a - 3690, c = b - 3601;
        string log = $$"""
            [{"dep":"KBOS","arr":"KORD","ts":"{{a}}","pic":"Declan Webster"},
             {"dep":"KATL","arr":"KBOS","ts":{{b}},"pic":"Robin Kipp"},
             {"dep":"KBOS","arr":"KMEM","ts":"{{c}}","pic":"Gus Pacleb"}]
            """;
        var page = new List<FsaRecentFlight>
        {
            new("KBOS", "KORD", "Dec 07, 09:05", "B739", "752nm", "Declan Webster", "100%"),
            new("KATL", "KBOS", "Dec 7, 08:04", "A320", "822nm", "Robin Kipp", "100%"),
            new("KBOS", "KMEM", "Dec  7, 07:03", "A320", "990nm", "Gus Pacleb", "100%"),
        };
        Assert.True(FsaLiveFlights.RecentMatchesLog(page, log));
        page[1] = page[1] with { Arrival = "Dec 7, 08:05" };
        Assert.False(FsaLiveFlights.RecentMatchesLog(page, log));
    }

    [Fact]
    public void Ts_is_read_as_a_number_or_a_string()
    {
        static long? Of(string json) { using var d = JsonDocument.Parse(json); return FsaLiveFlights.UnixSeconds(d.RootElement); }
        Assert.Equal(1795910922, Of("1795910922"));
        Assert.Equal(1795910922, Of("\"1795910922\""));
        Assert.Equal(1795910922, Of("1795910922.0"));
        Assert.Null(Of("\"soon\""));
        Assert.Null(Of("null"));
    }

    // ---------------- the website sign-in ----------------

    [Fact]
    public void Only_the_login_form_or_the_sites_own_words_are_a_refusal()
    {
        Assert.Equal(FsaWebsite.SignInAnswer.SignedIn, FsaWebsite.ClassifySignIn(true, "<a href='?status=logout'>Logout</a>"));
        Assert.Equal(FsaWebsite.SignInAnswer.Refused, FsaWebsite.ClassifySignIn(true, "<form><input name=\"name\"><input type='password' name=\"pw\"></form>"));
        Assert.Equal(FsaWebsite.SignInAnswer.Refused, FsaWebsite.ClassifySignIn(true, "<p>Wrong username or password</p>"));
        Assert.Equal(FsaWebsite.SignInAnswer.NotAnswering, FsaWebsite.ClassifySignIn(true, "<h1>Down for maintenance</h1>"));
        Assert.Equal(FsaWebsite.SignInAnswer.NotAnswering, FsaWebsite.ClassifySignIn(true, ""));
        Assert.Equal(FsaWebsite.SignInAnswer.NotAnswering, FsaWebsite.ClassifySignIn(false, "<input name=\"pw\">"));
    }
}
