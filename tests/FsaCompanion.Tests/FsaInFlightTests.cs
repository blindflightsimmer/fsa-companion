using FsaCompanion.Forms;
using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaInFlightTests
{
    private static readonly DateTime Now = new(2026, 11, 28, 14, 0, 0, DateTimeKind.Utc);

    private static FsaInFlightInput Input(
        string? phase = "Cruise",
        IReadOnlyList<string>? penalties = null,
        IReadOnlyList<(DateTime, string)>? warnings = null,
        string dest = "CYHZ",
        double? dist = 123.4, double? brg = 45.2, double? fuel = 5432.6,
        double? simRate = 1, double? maxSimRate = 4,
        int? touchdown = null, bool endFlight = false, string? problem = null) =>
        new("BVI3479", "KBOS", "CYHZ", phase, penalties ?? Array.Empty<string>(), warnings ?? Array.Empty<(DateTime, string)>(),
            dest, dest == "CYHZ" ? "Halifax Stanfield (CYHZ)" : $"Elsewhere ({dest})", dist, brg, fuel, simRate, maxSimRate,
            touchdown, endFlight, problem, Now);

    [Fact]
    public void Status_says_the_phase_and_that_nothing_is_recorded()
    {
        Assert.Equal("Flying BVI3479, KBOS to CYHZ: Cruise. No penalties or events so far.", FsaInFlight.Status(Input()));
    }

    [Fact]
    public void Status_counts_penalties_and_names_a_diversion_and_end_flight()
    {
        Assert.Equal("Flying BVI3479, KBOS to CYHZ: Approach. 1 penalty or event so far.",
            FsaInFlight.Status(Input("Approach", new[] { "Low altitude" })));
        Assert.Equal("Flying BVI3479, KBOS to CYHZ: Landed. 2 penalties or events so far. Diverting to CYQM. End flight is available.",
            FsaInFlight.Status(Input("Landed", new[] { "a", "b" }, dest: "CYQM", endFlight: true)));
        Assert.Equal("Flying BVI3479, KBOS to CYHZ: under way. No penalties or events so far.", FsaInFlight.Status(Input(phase: null)));
    }

    [Fact]
    public void A_quiet_cruise_reads_in_a_few_lines()
    {
        Assert.Equal(new[]
        {
            "Phase: Cruise",
            "Destination Halifax Stanfield (CYHZ): 123 nautical miles, bearing 045 degrees true",
            "Fuel on board: 5,433 kg",
            "Penalties and events: none so far",
        }, FsaInFlight.Lines(Input()));
    }

    [Fact]
    public void Penalties_are_numbered_and_warnings_come_newest_first_three_at_most()
    {
        var warnings = new[]
        {
            (Now.AddMinutes(-40), "w1"), (Now.AddMinutes(-20), "w2"), (Now.AddMinutes(-5), "w3"), (Now.AddSeconds(-10), "w4"),
        };
        var lines = FsaInFlight.Lines(Input(penalties: new[] { "Hard landing", "Low altitude" }, warnings: warnings));
        Assert.Equal("Penalties and events so far: 2", lines[3]);
        Assert.Equal("Penalty or event 1: Hard landing", lines[4]);
        Assert.Equal("Penalty or event 2: Low altitude", lines[5]);
        Assert.Equal("Warning just now: w4", lines[6]);
        Assert.Equal("Warning 5 minutes ago: w3", lines[7]);
        Assert.Equal("Warning 20 minutes ago: w2", lines[8]);
        Assert.DoesNotContain(lines, l => l.Contains("w1"));
    }

    [Fact]
    public void Without_the_sim_the_destination_has_no_distance_and_there_is_no_fuel()
    {
        var lines = FsaInFlight.Lines(Input(dist: null, brg: null, fuel: null, simRate: null));
        Assert.Contains("Destination Halifax Stanfield (CYHZ)", lines);
        Assert.DoesNotContain(lines, l => l.StartsWith("Fuel"));
    }

    [Fact]
    public void Sim_rate_shows_only_when_raised_and_says_when_it_is_over_the_limit()
    {
        Assert.DoesNotContain(FsaInFlight.Lines(Input(simRate: 1)), l => l.StartsWith("Sim rate"));
        Assert.Contains("Sim rate: 4 times; this route allows 4", FsaInFlight.Lines(Input(simRate: 4)));
        Assert.Contains("Sim rate: 8 times; this route allows 4. Slow down the sim rate.", FsaInFlight.Lines(Input(simRate: 8)));
        Assert.Contains("Sim rate: 2 times", FsaInFlight.Lines(Input(simRate: 2, maxSimRate: null)));
    }

    [Fact]
    public void Touchdown_end_flight_and_an_unreadable_screen_each_get_a_line()
    {
        var lines = FsaInFlight.Lines(Input(touchdown: -650, endFlight: true, problem: "Could not read the FS Airlines client's window."));
        Assert.Equal("Touchdown 650 feet per minute, as FS Airlines recorded it. A hard landing", lines[0]);
        Assert.StartsWith("End flight is available", lines[1]);   // once landed, what the pilot does next leads
        Assert.Equal("Phase: Cruise", lines[2]);
        Assert.Equal("The client's screen could not be read (Could not read the FS Airlines client's window), so penalties come from its log only.", lines[^1]);
        Assert.Equal("Touchdown 230 feet per minute, as FS Airlines recorded it", FsaInFlight.Lines(Input(touchdown: -230))[0]);
    }

    [Fact]
    public void Once_landed_the_touchdown_leads_the_status()
    {
        Assert.Equal("Touchdown 497 feet per minute. BVI3479, KBOS to CYHZ: Landed. No penalties or events so far. End flight is available.",
            FsaInFlight.Status(Input("Landed", touchdown: -497, endFlight: true)));
        Assert.Equal("Touchdown 820 feet per minute, a hard landing. BVI3479, KBOS to CYHZ: On blocks. 1 penalty or event so far.",
            FsaInFlight.Status(Input("On blocks", new[] { "Hard landing" }, touchdown: -820)));
    }

    [Fact]
    public void The_hard_landing_rule_follows_the_touchdown_in_both_status_and_list()
    {
        var i = Input("Landed", touchdown: -850) with { RuleNote = "Harder than the airline's limit." };
        Assert.Equal("Touchdown 850 feet per minute, a hard landing. Harder than the airline's limit. BVI3479, KBOS to CYHZ: Landed. No penalties or events so far.",
            FsaInFlight.Status(i));
        Assert.Equal("Harder than the airline's limit.", FsaInFlight.Lines(i)[1]);
    }

    [Fact]
    public void The_policy_check_leads_the_list_and_follows_the_touchdown_in_the_status()
    {
        const string check = "Policy check: nothing against the airline's policy. End the flight once parked with the parking brake set.";
        var i = Input("Landed", touchdown: -320) with { PolicyCheck = check };
        Assert.Equal(check, FsaInFlight.Lines(i)[0]);
        Assert.Equal("Touchdown 320 feet per minute, as FS Airlines recorded it", FsaInFlight.Lines(i)[1]);
        Assert.Equal($"Touchdown 320 feet per minute. {check} BVI3479, KBOS to CYHZ: Landed. No penalties or events so far.", FsaInFlight.Status(i));
        // while the client is being exited, the rule's progress says more than the check
        Assert.StartsWith("Touchdown 320 feet per minute. Exiting.", FsaInFlight.Status(i with { RuleNote = "Exiting." }));
    }

    [Fact]
    public void A_diversion_names_the_new_airport()
    {
        Assert.StartsWith("Diverting to Elsewhere (CYQM)", FsaInFlight.Lines(Input(dest: "CYQM"))[1]);
    }

    [Fact]
    public void In_the_air_the_booking_facts_follow_the_live_figures()
    {
        var booking = new[] { "Flight BVI3479: Boston to Halifax", "Passengers 120, cargo 800 kg" };
        var lines = FsaInFlight.Lines(Input(penalties: new[] { "Low altitude" }) with { Booking = booking });
        Assert.Equal("Phase: Cruise", lines[0]);
        int penalty = lines.IndexOf("Penalty or event 1: Low altitude");
        Assert.Equal(booking, lines.Skip(penalty + 1).Take(2));
    }

    private const string L = "2026-11-28 - 14:00:00 Debug: ";

    [Fact]
    public void The_log_gives_back_a_flight_still_under_way_with_its_touchdown()
    {
        var lines = new[]
        {
            L + "Flight started!", L + "[CReport] Upload Tracker Data! (Cruise)", L + "Touchdown VS: -400", L + "Report uploaded successfully",
            L + "Flight started!", L + "[CReport] Upload Tracker Data! (Approach)", L + "Penalty - low altitiude",
            L + "Touchdown VS: -549 -501 -441", L + "[CReport] Upload Tracker Data! (Landed)",
        };
        var soFar = FsaLogParser.FlightSoFar(lines);
        Assert.NotNull(soFar);
        Assert.Equal("Landed", soFar!.Phase);
        Assert.Equal(-497, soFar.TouchdownFpm);
        Assert.Equal(new[] { "Low altitude" }, soFar.Penalties);
    }

    [Fact]
    public void A_finished_or_aborted_flight_is_not_under_way()
    {
        Assert.Null(FsaLogParser.FlightSoFar(new[] { L + "Flight started!", L + "Touchdown VS: -300", L + "Report uploaded successfully" }));
        Assert.Null(FsaLogParser.FlightSoFar(new[] { L + "Flight started!", L + "Aborting flight in progress" }));
        Assert.Null(FsaLogParser.FlightSoFar(new[] { L + "[CReport] Upload Tracker Data! (Cruise)" }));
        Assert.Null(FsaLogParser.FlightSoFar(Array.Empty<string>()));
    }

    [Fact]
    public void Log_history_is_read_up_to_where_following_started()
    {
        string dir = Path.Combine(Path.GetTempPath(), "fsa-history-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string older = Path.Combine(dir, "fsairlines_debug.v2.6.2.20261127.txt");
            string today = Path.Combine(dir, "fsairlines_debug.v2.6.2.20261128.txt");
            const string Crlf = "\r\n";
            File.WriteAllText(older, L + "Flight started!" + Crlf);
            File.SetLastWriteTimeUtc(older, DateTime.UtcNow.AddHours(-3));
            File.WriteAllText(today, L + "Touchdown VS: -650" + Crlf + L + "written after attaching" + Crlf);
            long offset = (L + "Touchdown VS: -650" + Crlf).Length;
            var history = FsaLogWatcher.ReadHistory(today, offset);
            Assert.Equal(-650, FsaLogParser.FlightSoFar(history)!.TouchdownFpm);   // the flight began in yesterday's file
            Assert.DoesNotContain(history, l => l.Contains("after attaching"));
        }
        finally { Directory.Delete(dir, true); }
    }

    private static FsaWord W(string t, int x, int y, bool red = false) => new(t, x, y, Math.Max(6, t.Length * 6), 12, red);

    [Fact]
    public void Penalties_come_off_the_flying_page_clean()
    {
        var words = new[]
        {
            W("Flying", 300, 89),
            W("Flight", 215, 177), W("State:", 250, 177), W("Cruise", 290, 177), W("Speed", 365, 177), W("(IAS):", 400, 177), W("280", 440, 177), W("knots", 465, 177),
            W("Destination", 215, 195), W(":", 280, 195), W("LFPG", 290, 195), W("Speed", 365, 195), W("(GS):", 400, 195), W("300", 440, 195), W("knots", 465, 195),
            W("Penalties/Events:", 215, 288),
            W("Hard", 215, 306, red: true), W("landing", 245, 306, red: true),
            W("Low", 215, 324, red: true), W("altitude", 240, 324, red: true),
            W("Hard", 215, 342, red: true), W("landing", 245, 342, red: true),
        };
        var page = FsaPageBuilder.Build(words, Array.Empty<FsaControl>());
        Assert.Equal("Flying", page.Title);
        Assert.Equal(new[] { "Hard landing", "Low altitude" }, FsaInFlight.PenaltiesFromPage(page));
        Assert.Equal("LFPG", FsaInFlight.DestinationFromPage(page));
        Assert.Equal("Cruise", FsaInFlight.PhaseFromPage(page));
    }

    [Fact]
    public void Landing_vs_is_a_record_not_a_penalty()
    {
        var page = new FsaPage("Flying", Array.Empty<string>(), new[]
        {
            new FsaLine("Penalties/Events:", 288, 300, "Penalties/Events"),
            new FsaLine("Landing VS: -300", 306, 318, "Landing VS"),
            new FsaLine("Hard landing (in red)", 324, 336, "Hard landing"),
        }, Array.Empty<FsaPageControl>());
        Assert.Equal(new[] { "Hard landing" }, FsaInFlight.PenaltiesFromPage(page));
        Assert.Equal(-300, FsaInFlight.LandingVsFromPage(page));
        Assert.True(FsaInFlight.IsRecordedEvent("Landing V/S: - 612"));
        Assert.False(FsaInFlight.IsRecordedEvent("Landing lights off below FL100"));
    }

    [Theory]
    [InlineData("Landing V5: -309", -309)]
    [InlineData("Landlng VS: -309", -309)]
    [InlineData("Landing US -309", -309)]
    [InlineData("· Landing VS: —309", -309)]
    [InlineData("- Landing VS: -282", -282)]
    [InlineData("Landing V S: -3O9", -309)]
    [InlineData("Landing: -309", -309)]
    [InlineData("Landing VS: -3O9", -309)]
    [InlineData("Landing V5: ~309", -309)]
    [InlineData("Landing V5: =309", -309)]
    [InlineData("Landing V5: -309 fpm", -309)]
    [InlineData("Landing V5: -3 09", -309)]
    [InlineData("Landing V5! -309", -309)]
    [InlineData("Land ing VS: -309", -309)]
    [InlineData("Landmg VS: -309", -309)]
    [InlineData("Larding VS: -309", -309)]
    [InlineData("Landing VS 309", -309)]
    public void A_misread_landing_vs_line_is_still_a_record(string read, int rate)
    {
        var page = new FsaPage("Flying", Array.Empty<string>(), new[]
        {
            new FsaLine("Penalties/Events:", 288, 300, "Penalties/Events"),
            new FsaLine(read, 306, 318, read),
        }, Array.Empty<FsaPageControl>());
        Assert.Empty(FsaInFlight.PenaltiesFromPage(page));
        Assert.Equal(rate, FsaInFlight.LandingVsFromPage(page));
    }

    [Theory]
    [InlineData("Hard landing")]
    [InlineData("Very hard landing")]
    [InlineData("Landing lights off below FL100")]
    [InlineData("Exceeded maximum landing weight")]
    [InlineData("Low altitude")]
    [InlineData("Overspeed taxi")]
    [InlineData("Landing roll")]
    [InlineData("Landing stall")]
    [InlineData("Landing wind 10")]
    [InlineData("Banking 30")]
    [InlineData("Low altitude 300")]
    [InlineData("Parking brakes not enabled")]
    [InlineData("Refueling during flight")]
    [InlineData("Still rolling when ending flight")]
    [InlineData("Overspeed under FL100")]
    public void Real_penalties_are_not_taken_for_the_landing_record(string penalty) =>
        Assert.False(FsaInFlight.IsRecordedEvent(penalty));

    [Fact]
    public void An_empty_penalty_list_and_figures_run_into_it_are_not_penalties()
    {
        var page = new FsaPage("Flying", Array.Empty<string>(), new[]
        {
            new FsaLine("Penalties/Events:", 288, 300, "Penalties/Events"),
            new FsaLine("None", 306, 318, "None"),
            new FsaLine("Landing Gear: Down", 324, 336, "Landing Gear"),
            new FsaLine("Overspeed taxi (in red)", 342, 354, "Overspeed taxi"),
        }, Array.Empty<FsaPageControl>());
        Assert.Equal(new[] { "Overspeed taxi" }, FsaInFlight.PenaltiesFromPage(page));
        Assert.Empty(FsaInFlight.PenaltiesFromPage(new FsaPage("Flying", Array.Empty<string>(), Array.Empty<FsaLine>(), Array.Empty<FsaPageControl>())));
    }

    [Fact]
    public void Flight_actions_put_end_flight_divert_and_high_speed_first_and_exit_last()
    {
        var names = new[] { "Exit", "Options", "High Speed Approved", "Home", "Divert!", "End flight" };
        Assert.Equal(new[] { "End flight", "Divert!", "High Speed Approved", "Options", "Home", "Exit" },
            names.OrderBy(FsAirlinesForm.FlightActionRank).ToArray());
    }

    [Fact]
    public void Brief_names_the_live_phase_never_a_bare_in_progress()
    {
        Assert.Equal(" In progress: Cruise.", FsaInFlight.BriefProgress("Cruise"));
        Assert.Equal(" In progress.", FsaInFlight.BriefProgress(null));
        Assert.Equal(" In progress.", FsaInFlight.BriefProgress("in progress"));
    }

    [Fact]
    public void A_reset_with_no_report_ends_the_flight_and_the_real_abort_line_is_read()
    {
        Assert.Null(FsaLogParser.FlightSoFar(new[] { L + "Flight started!", L + "[CReport] Upload Tracker Data! (Cruise)", L + "[CFlightSimulatorInterfaceUsingSdk] FlightTimer reset" }));
        var e = FsaLogParser.Parse("2026-10-30 - 18:39:24 Error: [CClient] Lost connection to Flight Simulator, flight aborted!");
        Assert.Equal(FsaLogEventKind.FlightAborted, e.Kind);
    }
}
