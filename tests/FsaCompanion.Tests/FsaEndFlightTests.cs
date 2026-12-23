using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaEndFlightTests
{
    private static readonly DateTime T0 = new(2026, 12, 23, 23, 28, 14, DateTimeKind.Utc);
    private const string L = "2026-12-23 - 23:28:14 Debug: ";

    /// <summary>Second by second, as the service drives it: what was said and when.</summary>
    private static List<(int at, string line)> Run(int seconds, Dictionary<int, string[]> log, Func<int, bool> page, string button = "End flight")
    {
        var e = new FsaEndFlight();
        var said = new List<(int, string)>();
        for (int s = 0; s <= seconds; s++)
        {
            var now = T0.AddSeconds(s);
            foreach (var line in log.GetValueOrDefault(s, Array.Empty<string>())) e.OnLog(FsaLogParser.Parse(L + line).Kind, now);
            e.OnPage(page(s), page(s) ? button : "", now);
            if (e.Due(now, out _) is { } t) said.Add((s, t));
        }
        return said;
    }

    [Fact]
    public void The_flight_of_23_December_is_told_step_by_step()
    {
        // End flight 23:28:14, sent 23:28:52 with Next, frozen, uploaded 23:29:10
        var said = Run(200, new()
        {
            [0] = new[] { "[CUserInterface] Button clicked: End flight (ID=9)" },
            [38] = new[] { "[CUserInterface] Button clicked: Next (ID=10)", "[CReport] FlightTimer.dArriveSeconds = 5068" },
            [56] = new[] { "[CReport] Report uploaded successfully." },
        }, s => s is >= 1 and < 38, "Next");
        Assert.Equal(new[] { 1, 31, 38, 53 }, said.Select(x => x.at));
        Assert.Equal("The report is not sent yet. Add a comment if you like, then press Next to send it.", said[0].line);
        Assert.StartsWith("The report is still waiting: press Next to send it.", said[1].line);
        Assert.StartsWith("Sending the report.", said[2].line);
        Assert.StartsWith("Still sending.", said[3].line);
    }

    [Fact]
    public void A_quick_upload_says_only_the_page_and_the_sending()
    {
        var said = Run(200, new()
        {
            [0] = new[] { "[CUserInterface] Button clicked: End flight (ID=9)" },
            [20] = new[] { "[CUserInterface] Button clicked: End flight (ID=9)", "[CReport] FlightTimer.dArriveSeconds = 11544" },
            [23] = new[] { "[CReport] Report uploaded successfully." },
        }, s => s is >= 1 and < 20);
        Assert.Equal(new[] { 1, 20 }, said.Select(x => x.at));
        Assert.Contains("press End flight again to send it", said[0].line);
    }

    [Fact]
    public void Sent_uploaded_in_one_look_says_nothing_of_its_own()
    {
        var said = Run(30, new() { [0] = new[] { "Button clicked: End flight (ID=9)", "[CReport] FlightTimer.dArriveSeconds = 1", "[CReport] Report uploaded successfully." } }, _ => false);
        Assert.Empty(said);
    }

    [Fact]
    public void No_answer_is_said_once_after_two_minutes_even_with_events_silenced()
    {
        var e = new FsaEndFlight();
        e.OnLog(FsaLogEventKind.ReportSending, T0);
        Assert.NotNull(e.Due(T0, out bool first));
        Assert.False(first);
        Assert.NotNull(e.Due(T0.AddSeconds(15), out _));
        Assert.Null(e.Due(T0.AddSeconds(119), out _));
        Assert.True(e.Sending);
        Assert.Contains("may not have gone through", e.Due(T0.AddSeconds(120), out bool important));
        Assert.True(important);
        Assert.False(e.Sending);   // the pilot may press again now
        Assert.Null(e.Due(T0.AddSeconds(300), out _));
    }

    [Fact]
    public void Leaving_the_page_or_a_comment_box_without_End_flight_says_nothing_more()
    {
        Assert.Empty(Run(100, new(), _ => true));
        var said = Run(100, new() { [0] = new[] { "Button clicked: End flight (ID=9)" } }, s => s is >= 1 and < 10);
        Assert.Single(said);
    }

    [Fact]
    public void An_unread_button_is_not_named()
    {
        var said = Run(5, new() { [0] = new[] { "Button clicked: End flight (ID=9)" } }, s => s >= 1, "");
        Assert.EndsWith("then use the button that sends it.", said.Single().line);
    }
}
