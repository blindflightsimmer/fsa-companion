using FsaCompanion.Services;
using Act = FsaCompanion.Services.FsaHardLandingAbort.Act;
using Stage = FsaCompanion.Services.FsaHardLandingAbort.Stage;

namespace FsaCompanion.Tests;

public class FsaHardLandingAbortTests
{
    private static readonly DateTime T0 = new(2026, 11, 28, 14, 0, 0, DateTimeKind.Utc);
    private static readonly string[] YesNo = { "&Yes", "&No" };

    private static FsaHardLandingAbort Armed(int fpm = -850)
    {
        var r = new FsaHardLandingAbort();
        r.Arm(fpm, 800, T0);
        return r;
    }

    [Theory]
    [InlineData(-801, 800, true)]
    [InlineData(-800, 800, false)]   // the limit itself is allowed: "heavier than -800"
    [InlineData(-650, 800, false)]
    [InlineData(-2000, 0, false)]    // 0 switches the rule off
    public void Over_the_limit_is_strictly_harder(int fpm, int limit, bool over) =>
        Assert.Equal(over, FsaHardLandingAbort.OverLimit(fpm, limit));

    [Fact]
    public void Nothing_happens_until_armed()
    {
        var r = new FsaHardLandingAbort();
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
        Assert.Equal(Act.Failed, r.Step(T0.AddSeconds(30), true, true, exitAvailable: false, null).act);
        Assert.Contains("Exit button", r.FailReason);
        Assert.True(r.BlocksEndFlight);
        Assert.False(r.Active);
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
    public void A_bounce_keeps_the_harder_touchdown_and_does_not_restart()
    {
        var r = Armed(-820);
        r.Step(T0.AddSeconds(30), true, true, true, null);
        r.Arm(-900, 800, T0.AddSeconds(31));
        Assert.Equal(-900, r.TouchdownFpm);
        Assert.Equal(Stage.ExitPressed, r.Current);
    }

    [Fact]
    public void Reset_clears_the_rule_for_a_new_flight()
    {
        var r = Armed();
        r.Step(T0.AddSeconds(30), true, true, false, null);
        r.Reset();
        Assert.Equal(Stage.Idle, r.Current);
        Assert.False(r.BlocksEndFlight);
    }

    [Fact]
    public void The_pilot_hears_why_and_what_happens_to_the_booking()
    {
        Assert.Equal("FSA Companion exited the FS Airlines client because FS Airlines recorded a touchdown of 850 feet per minute, " +
                     "harder than the airline's limit of 800. The flight was not submitted. Your booking is kept, back in the hangar at KBOS.",
            FsaHardLandingAbort.ClosedText(-850, 800, "KBOS"));
        Assert.StartsWith("FSA Companion could not exit the FS Airlines client: its Exit button is not showing. Do not end the flight.",
            FsaHardLandingAbort.FailedText("its Exit button is not showing"));
        Assert.Equal(0, FsaHardLandingAbort.Affirmative(new[] { "&Yes", "&No" }));
        Assert.Equal(1, FsaHardLandingAbort.Affirmative(new[] { "Cancel", "OK" }));
        Assert.Equal(-1, FsaHardLandingAbort.Affirmative(new[] { "&No" }));
    }
}
