using FsaCompanion.Services;
using Act = FsaCompanion.Services.FsaPolicyExit.Act;
using Stage = FsaCompanion.Services.FsaPolicyExit.Stage;

namespace FsaCompanion.Tests;

public class FsaPolicyExitTests
{
    private static readonly DateTime T0 = new(2026, 11, 28, 14, 0, 0, DateTimeKind.Utc);
    private static readonly string[] YesNo = { "&Yes", "&No" };
    private static readonly string Hard = FsaPolicy.HardLandingReason(-850, 800);

    private static FsaPolicyExit Armed(string? reason = null)
    {
        var r = new FsaPolicyExit();
        Assert.True(r.Arm(reason ?? Hard, T0));
        return r;
    }

    [Theory]
    [InlineData(-801, 800, true)]
    [InlineData(-800, 800, false)]   // the limit itself is allowed: "harder than 800"
    [InlineData(-650, 800, false)]
    [InlineData(-2000, 0, false)]    // 0 switches the rule off
    public void Over_the_limit_is_strictly_harder(int fpm, int limit, bool over) =>
        Assert.Equal(over, FsaPolicyExit.OverLimit(fpm, limit));

    [Fact]
    public void Nothing_happens_until_armed()
    {
        var r = new FsaPolicyExit();
        Assert.Equal((Act.None, -1), r.Step(T0, true, true, true, null));
        Assert.False(r.BlocksEndFlight);
    }

    [Fact]
    public void It_waits_out_the_landing_roll_then_exits_answers_yes_and_sees_the_client_close()
    {
        var r = Armed();
        Assert.True(r.BlocksEndFlight);
        Assert.Equal(Act.None, r.Step(T0.AddSeconds(5), true, slowOnGround: false, true, null).act);   // still rolling fast
        Assert.Equal(Act.PressExit, r.Step(T0.AddSeconds(20), true, slowOnGround: true, true, null).act);
        Assert.Equal(Stage.ExitPressed, r.Current);
        Assert.Equal((Act.AnswerQuestion, 0), r.Step(T0.AddSeconds(21), true, true, true, YesNo));
        Assert.Equal(Act.None, r.Step(T0.AddSeconds(22), true, true, true, null).act);
        Assert.Equal(Act.Closed, r.Step(T0.AddSeconds(23), clientAlive: false, true, true, null).act);
        Assert.Equal(Stage.Closed, r.Current);
        Assert.False(r.BlocksEndFlight);
    }

    [Fact]
    public void The_clients_own_abort_after_our_exit_counts_as_done_even_if_it_stays_open()
    {
        var r = Armed();
        Assert.False(r.MarkAborted());   // before Exit an abort is the client's own doing, not ours
        r.Step(T0.AddSeconds(20), true, true, true, null);
        r.Step(T0.AddSeconds(21), true, true, true, YesNo);
        Assert.True(r.MarkAborted());
        Assert.Equal(Stage.Closed, r.Current);
        Assert.Equal(Act.None, r.Step(T0.AddSeconds(40), true, true, true, null).act);   // no "did not close" failure later
    }

    [Fact]
    public void Without_a_sim_reading_it_does_not_wait()
    {
        Assert.Equal(Act.PressExit, Armed().Step(T0.AddSeconds(1), true, slowOnGround: null, true, null).act);
    }

    [Fact]
    public void After_a_touch_and_go_it_waits_in_the_air_for_as_long_as_it_takes()
    {
        var r = Armed();
        Assert.Equal(Act.None, r.Step(T0.AddMinutes(20), true, slowOnGround: false, true, null).act);
        Assert.Equal(Stage.WaitingToSlow, r.Current);
        Assert.Equal(Act.PressExit, r.Step(T0.AddMinutes(25), true, slowOnGround: true, true, null).act);
    }

    [Fact]
    public void A_question_of_the_clients_own_is_left_to_the_pilot_before_exit()
    {
        Assert.Equal(Act.None, Armed().Step(T0.AddSeconds(30), true, true, true, YesNo).act);
    }

    [Fact]
    public void No_exit_button_fails_and_still_blocks_end_flight()
    {
        var r = Armed();
        // one read that misses the button (a busy client) is not the end: it is looked for for ten seconds
        Assert.Equal(Act.None, r.Step(T0.AddSeconds(30), true, true, exitAvailable: false, null).act);
        Assert.True(r.Active);
        Assert.Equal(Act.Failed, r.Step(T0.AddSeconds(41), true, true, exitAvailable: false, null).act);
        Assert.Contains("Exit button", r.FailReason);
        Assert.True(r.BlocksEndFlight);
        Assert.False(r.Active);
    }

    [Fact]
    public void An_exit_button_missed_on_one_read_is_pressed_on_the_next()
    {
        var r = Armed();
        Assert.Equal(Act.None, r.Step(T0.AddSeconds(30), true, true, exitAvailable: false, null).act);
        Assert.Equal(Act.PressExit, r.Step(T0.AddSeconds(31), true, true, exitAvailable: true, null).act);
    }

    [Fact]
    public void Exit_is_pressed_twice_at_most_when_the_client_does_not_ask()
    {
        var r = Armed();
        Assert.Equal(Act.PressExit, r.Step(T0.AddSeconds(30), true, true, true, null).act);
        Assert.Equal(Act.None, r.Step(T0.AddSeconds(37), true, true, true, null).act);
        Assert.Equal(Act.PressExit, r.Step(T0.AddSeconds(39), true, true, true, null).act);
        Assert.Equal(Act.Failed, r.Step(T0.AddSeconds(48), true, true, true, null).act);
        Assert.Contains("did not respond", r.FailReason);
    }

    [Fact]
    public void An_unrecognised_question_is_not_answered()
    {
        var r = Armed();
        r.Step(T0.AddSeconds(30), true, true, true, null);
        Assert.Equal(Act.Failed, r.Step(T0.AddSeconds(31), true, true, true, new[] { "Save", "Discard" }).act);
    }

    [Fact]
    public void A_client_that_stays_open_after_the_answer_fails()
    {
        var r = Armed();
        r.Step(T0.AddSeconds(30), true, true, true, null);
        r.Step(T0.AddSeconds(31), true, true, true, YesNo);
        Assert.Equal(Act.None, r.Step(T0.AddSeconds(40), true, true, true, null).act);
        Assert.Equal(Act.Failed, r.Step(T0.AddSeconds(44), true, true, true, null).act);
        Assert.Contains("did not close", r.FailReason);
    }

    [Fact]
    public void A_second_question_is_answered_too_but_not_endlessly()
    {
        var r = Armed();
        r.Step(T0.AddSeconds(30), true, true, true, null);
        Assert.Equal(Act.AnswerQuestion, r.Step(T0.AddSeconds(31), true, true, true, YesNo).act);
        Assert.Equal(Act.None, r.Step(T0.AddSeconds(32), true, true, true, YesNo).act);   // the answer is given time
        Assert.Equal(Act.AnswerQuestion, r.Step(T0.AddSeconds(35), true, true, true, new[] { "OK" }).act);
        Assert.Equal(Act.AnswerQuestion, r.Step(T0.AddSeconds(39), true, true, true, YesNo).act);
        Assert.Equal(Act.Failed, r.Step(T0.AddSeconds(43), true, true, true, YesNo).act);
    }

    [Fact]
    public void A_second_reason_is_added_not_restarted_and_a_known_one_is_not_repeated()
    {
        var r = Armed();
        r.Step(T0.AddSeconds(30), true, true, true, null);
        Assert.True(r.Arm(FsaPolicy.PenaltyReason("wrong airport"), T0.AddSeconds(31)));
        Assert.Equal(Stage.ExitPressed, r.Current);
        Assert.Equal("the touchdown of 850 feet per minute was harder than the airline's limit of 800, and FS Airlines gave a wrong airport penalty", r.Reason);
        Assert.False(r.Arm(FsaPolicy.PenaltyReason("wrong airport"), T0.AddSeconds(32)));
    }

    [Fact]
    public void Nothing_arms_once_the_client_has_been_exited()
    {
        var r = Armed();
        r.Step(T0.AddSeconds(30), false, true, true, null);
        Assert.False(r.Arm(FsaPolicy.PenaltyReason("crash"), T0.AddSeconds(31)));
        Assert.Equal(Stage.Closed, r.Current);
    }

    [Fact]
    public void Reset_clears_the_rule_for_a_new_flight()
    {
        var r = Armed();
        r.Step(T0.AddSeconds(30), true, true, false, null);
        r.Reset();
        Assert.Equal(Stage.Idle, r.Current);
        Assert.Equal("", r.Reason);
        Assert.False(r.BlocksEndFlight);
    }

    [Fact]
    public void The_pilot_hears_why_and_what_happens_to_the_booking()
    {
        Assert.Equal("The touchdown of 850 feet per minute was harder than the airline's limit of 800, so under the airline's policy this flight must not be submitted. " +
                     "Once you have slowed down, FSA Companion will exit the FS Airlines client. Your booking is kept.",
            FsaPolicyExit.ArmedText(Hard));
        Assert.Equal("FSA Companion exited the FS Airlines client because FS Airlines gave a wrong airport penalty. The flight was not submitted. " +
                     "Your booking is kept. Start the FS Airlines client again and press Delete Flight if it offers it, then fly the flight again from KBOS. " +
                     "Do not press Continue Flight.",
            FsaPolicyExit.ClosedText(FsaPolicy.PenaltyReason("wrong airport"), "KBOS"));
        Assert.Equal("FSA Companion exited the FS Airlines client because FS Airlines gave a crash penalty. The flight was not submitted. " +
                     "Your booking is kept. FSA Companion is starting the client again, and deletes the aborted flight if the client has saved it, so you can fly it again from KBOS.",
            FsaPolicyExit.ClosedText(FsaPolicy.PenaltyReason("crash"), "KBOS", startsClient: true));
        Assert.StartsWith("FSA Companion could not exit the FS Airlines client: its Exit button is not showing. Do not end the flight.",
            FsaPolicyExit.FailedText("its Exit button is not showing"));
        Assert.Equal(0, FsaPolicyExit.Affirmative(new[] { "&Yes", "&No" }));
        Assert.Equal(1, FsaPolicyExit.Affirmative(new[] { "Cancel", "OK" }));
        Assert.Equal(-1, FsaPolicyExit.Affirmative(new[] { "&No" }));
    }
}

public class FsaPolicyTests
{
    [Theory]
    [InlineData("Wrong airport", "wrong airport")]
    [InlineData("Wrong airport (in red)", "wrong airport")]
    [InlineData("Crash", "crash")]
    [InlineData("Very hard landing", "very hard landing")]
    [InlineData("Gear up landing", "gear up landing")]
    [InlineData("Water landing", "water landing")]
    [InlineData("Serious ground accident", "serious ground accident")]
    [InlineData("Exhausted fuel supply", "exhausted fuel supply")]
    [InlineData("Hard landing", null)]            // under the limit: a note, not an exit
    [InlineData("Ground accident", null)]         // only the serious one
    [InlineData("Low altitude", null)]
    [InlineData("Taxi speed above 25 knots", null)]
    public void Only_the_policys_never_submit_penalties_count(string penalty, string? expected) =>
        Assert.Equal(expected, FsaPolicy.NeverSubmitPenalty(penalty));

    [Fact]
    public void Every_never_submit_name_is_one_the_client_really_uses()
    {
        // FSAirlines.exe v2.6.2 "Penalty - …" identifiers
        var client = new[] { "wrong airport", "very hard landing", "crash", "gear up landing", "water landing", "serious ground accident", "exhausted fuel supply" };
        Assert.Equal(client.OrderBy(x => x), FsaPolicy.NeverSubmit.OrderBy(x => x));
    }

    [Fact]
    public void Nothing_to_judge_before_landing()
    {
        Assert.Null(FsaPolicy.Check(null, 800, Array.Empty<string>(), false));
        Assert.Null(FsaPolicy.Check(null, 800, new[] { "Taxi speed above 25 knots" }, false));
    }

    [Fact]
    public void A_clean_landing_is_fine_to_submit()
    {
        Assert.Equal("Policy check: nothing against the airline's policy. End the flight once parked with the parking brake set.",
            FsaPolicy.Check(-320, 800, new[] { "Taxi speed above 25 knots" }, false));
    }

    [Fact]
    public void Breaches_say_do_not_submit_and_list_every_reason()
    {
        Assert.Equal("Policy check: do not submit this flight: touchdown 850 feet per minute, harder than the airline's limit of 800, wrong airport.",
            FsaPolicy.Check(-850, 800, new[] { "Wrong airport" }, false));
        Assert.Equal("Policy check: do not submit this flight: exhausted fuel supply.",   // even before landing
            FsaPolicy.Check(null, 800, new[] { "Exhausted fuel supply" }, false));
        Assert.StartsWith("Policy check: nothing against", FsaPolicy.Check(-850, 0, Array.Empty<string>(), false));   // limit switched off
    }

    [Fact]
    public void A_hard_landing_under_the_limit_and_an_overweight_landing_are_notes()
    {
        Assert.Equal("Policy check: fine to submit, but FS Airlines penalised a hard landing, which the policy accepts only with a good reason, such as no ILS approach; " +
                     "and FS Airlines logged a landing over the maximum landing weight, which costs the airline if it is by more than a couple of hundred pounds.",
            FsaPolicy.Check(-650, 800, new[] { "Hard landing" }, overweight: true));
        Assert.Contains("maximum landing weight", FsaPolicy.Check(-300, 800, new[] { "Exceeded maximum landing weight" }, false));
    }

    [Fact]
    public void A_submitted_report_is_worded_in_the_past()
    {
        Assert.Equal("Policy check: this flight broke the airline's policy: touchdown 1020 feet per minute, harder than the airline's limit of 800.",
            FsaPolicy.Check(-1020, 800, Array.Empty<string>(), false, submitted: true));
        Assert.Equal("Policy check: nothing against the airline's policy.", FsaPolicy.Check(null, 800, Array.Empty<string>(), false, submitted: true));
        Assert.StartsWith("Policy check: within the policy, but", FsaPolicy.Check(-700, 800, new[] { "Hard landing (-10%)" }, false, submitted: true));
    }

    private static readonly DateTime Now = new(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void The_activity_reminder_waits_until_a_month_before_the_deadline()
    {
        Assert.Null(FsaPolicy.ActivityReminder(null, Now));
        Assert.Null(FsaPolicy.ActivityReminder(Now.AddDays(-40), Now));
        Assert.Equal("Your last FS Airlines flight was 71 days ago. Fly before 18 December to stay active: after 3 months without a flight, the airline puts you back in training.",
            FsaPolicy.ActivityReminder(new DateTime(2026, 9, 18, 10, 0, 0, DateTimeKind.Utc), Now));
        Assert.Equal("Your last FS Airlines flight was 95 days ago, more than 3 months. Under the airline's policy you go back to training and fly the training flights again.",
            FsaPolicy.ActivityReminder(Now.AddDays(-95), Now));
    }

    [Fact]
    public void A_crash_exits_at_once_without_waiting_to_slow()
    {
        var r = new FsaPolicyExit();
        var T0 = new DateTime(2026, 11, 28, 14, 0, 0, DateTimeKind.Utc);
        Assert.True(r.Arm(FsaPolicy.PenaltyReason("crash"), T0, immediate: true));
        // still moving, not on the ground: Exit is pressed anyway
        Assert.Equal(Act.PressExit, r.Step(T0.AddSeconds(1), true, slowOnGround: false, true, null).act);
        Assert.Equal(Stage.ExitPressed, r.Current);
        Assert.Contains("exiting the FS Airlines client now", FsaPolicyExit.ArmedText("x", immediate: true));
    }

    [Fact]
    public void A_crash_after_another_reason_stops_the_wait()
    {
        var r = new FsaPolicyExit();
        var T0 = new DateTime(2026, 11, 28, 14, 0, 0, DateTimeKind.Utc);
        r.Arm(FsaPolicy.PenaltyReason("wrong airport"), T0);
        Assert.Equal(Act.None, r.Step(T0.AddSeconds(1), true, slowOnGround: false, true, null).act);
        Assert.True(r.Arm(FsaPolicy.PenaltyReason("crash"), T0.AddSeconds(2), immediate: true));
        Assert.Equal(Act.PressExit, r.Step(T0.AddSeconds(3), true, slowOnGround: false, true, null).act);
    }

    [Fact]
    public void Every_never_submit_reason_exits_at_once_even_in_the_landing_roll()
    {
        // the client has been known to submit a report by itself, so nothing waits for the aircraft to slow
        foreach (var p in FsaPolicy.NeverSubmit) Assert.True(FsaPolicy.ExitsAtOnce(p));
        var r = new FsaPolicyExit();
        var T0 = new DateTime(2026, 12, 8, 14, 0, 0, DateTimeKind.Utc);
        Assert.True(r.Arm(FsaPolicy.HardLandingReason(-1000, 800), T0, immediate: true));
        Assert.Equal(Act.PressExit, r.Step(T0.AddSeconds(1), true, slowOnGround: false, true, null).act);   // still rolling at 120 knots
    }
}
