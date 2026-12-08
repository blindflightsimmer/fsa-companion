using FsaCompanion.Services;
using Act = FsaCompanion.Services.FsaPolicyHold.Act;

namespace FsaCompanion.Tests;

/// <summary>What follows a never-submit exit: the client back up, its saved flight deleted, never continued.</summary>
public class FsaPolicyHoldTests
{
    private static readonly DateTime T0 = new(2026, 12, 8, 14, 0, 0, DateTimeKind.Utc);
    private const string Reason = "FS Airlines gave a crash penalty";

    private static FsaPolicyHold Held()
    {
        var h = new FsaPolicyHold();
        h.Begin(Reason, "EGNX", T0);
        return h;
    }

    // Step(now, clientAlive, loginShowing, savedFlightPage, flightShowing, canStartClient)
    private static Act Gone(FsaPolicyHold h, int s, bool canStart = true) => h.Step(T0.AddSeconds(s), false, false, false, false, canStart);
    private static Act Login(FsaPolicyHold h, int s) => h.Step(T0.AddSeconds(s), true, true, false, false, true);
    private static Act Saved(FsaPolicyHold h, int s) => h.Step(T0.AddSeconds(s), true, false, true, false, true);
    private static Act Idle(FsaPolicyHold h, int s) => h.Step(T0.AddSeconds(s), true, false, false, false, true);
    private static Act Flying(FsaPolicyHold h, int s) => h.Step(T0.AddSeconds(s), true, false, false, true, true);

    [Fact]
    public void Nothing_happens_without_an_exit()
    {
        var h = new FsaPolicyHold();
        Assert.False(h.Active);
        Assert.Equal(Act.None, h.Step(T0, true, false, true, true, true));
        Assert.False(h.FlightStarted());
    }

    [Fact]
    public void The_client_is_started_again_and_its_saved_flight_deleted()
    {
        var h = Held();
        Assert.Equal(Act.None, Gone(h, 2));            // the old process is still closing
        Assert.Equal(Act.StartClient, Gone(h, 6));
        Assert.Equal(Act.None, Gone(h, 9));            // not started twice in a row
        Assert.Equal(Act.None, Login(h, 12));
        Assert.Equal(Act.PressDelete, Saved(h, 15));
        Assert.True(h.SawSavedFlight);
        Assert.Equal(Act.None, Saved(h, 16));          // the press is given time to land
        Assert.Equal(Act.None, Idle(h, 17));           // page gone: one more look before saying so
        Assert.Equal(Act.Deleted, Idle(h, 21));
        Assert.False(h.Active);
    }

    [Fact]
    public void A_client_that_does_not_come_up_is_started_three_times_at_most()
    {
        var h = Held();
        int starts = 0;
        for (int s = 0; s < 600; s++) if (Gone(h, s) == Act.StartClient) starts++;
        Assert.Equal(FsaPolicyHold.MaxStarts, starts);
        Assert.True(h.Active);   // still held: the saved flight is not settled
    }

    [Fact]
    public void A_pilot_who_starts_the_client_himself_is_not_started_for()
    {
        var h = Held();
        for (int s = 0; s < 120; s++) Assert.Equal(Act.None, Gone(h, s, canStart: false));
        Assert.Equal(Act.PressDelete, Saved(h, 130));   // but the saved flight is still deleted once he does
    }

    [Fact]
    public void With_nothing_saved_the_hold_ends_once_the_client_has_settled()
    {
        var h = Held();
        Assert.Equal(Act.StartClient, Gone(h, 6));
        Assert.Equal(Act.None, Login(h, 10));
        Assert.Equal(Act.None, Idle(h, 12));
        Assert.Equal(Act.None, Idle(h, 30));
        Assert.Equal(Act.Ready, Idle(h, 43));
        Assert.False(h.Active);
    }

    [Fact]
    public void Delete_flight_is_pressed_again_and_then_handed_to_the_pilot()
    {
        var h = Held();
        var acts = new List<Act>();
        for (int s = 10; s < 80; s++) { var a = Saved(h, s); if (a != Act.None) acts.Add(a); }
        Assert.Equal(new[] { Act.PressDelete, Act.PressDelete, Act.PressDelete, Act.DeleteFailed }, acts);
        Assert.True(h.Active);   // Continue Flight stays refused
    }

    [Fact]
    public void A_flight_under_way_again_is_exited_again()
    {
        var h = Held();
        Assert.Equal(Act.PressDelete, Saved(h, 15));
        Assert.Equal(Act.None, Flying(h, 20));     // too soon after the exit to be a continued flight
        Assert.Equal(Act.Rearm, Flying(h, 40));
    }

    [Fact]
    public void The_page_the_client_is_leaving_right_after_the_exit_is_not_a_continued_flight()
    {
        var h = Held();
        for (int s = 0; s < 29; s++) Assert.Equal(Act.None, Flying(h, s));
    }

    [Fact]
    public void Fly_is_a_new_flight_and_ends_the_hold_but_the_saved_flight_carried_on_does_not()
    {
        var fresh = Held();
        Idle(fresh, 10);
        Assert.False(fresh.FlightStarted());   // no saved flight was offered: this is Fly!, a new flight
        Assert.False(fresh.Active);

        var continued = Held();
        Saved(continued, 10);
        Assert.True(continued.FlightStarted()); // the saved flight was on offer and was not deleted: it is that flight
        Assert.True(continued.Active);
    }

    [Fact]
    public void A_hold_nobody_settles_lapses()
    {
        var h = Held();
        Assert.Equal(Act.None, h.Step(T0.AddHours(13), true, false, true, false, true));
        Assert.False(h.Active);
    }

    [Fact]
    public void The_sentences()
    {
        Assert.Equal("The flight that was not submitted has been deleted in the FS Airlines client, so your booking is back in the hangar at EGNX. " +
                     "Press Fly! when you are ready to fly it again.", FsaPolicyHold.DeletedText("EGNX"));
        Assert.Equal("This flight was continued, but FS Airlines gave a crash penalty, so it still must not be submitted. " +
                     "FSA Companion is exiting the FS Airlines client again.", FsaPolicyHold.ContinuedText(Reason));
        Assert.StartsWith("Not continued: FS Airlines gave a crash penalty", FsaPolicyHold.ContinueRefusedText(Reason));
    }

    [Theory]
    [InlineData(0, 47011, 800)]      // a BVI pilot who switched it off in the settings file: still 800
    [InlineData(3000, 47011, 800)]   // or loosened it
    [InlineData(500, 47011, 800)]
    [InlineData(0, 12345, 0)]        // another airline: the pilot's own choice
    [InlineData(600, 12345, 600)]
    public void BVI_virtuals_limit_is_not_the_pilots_to_change(int setting, int va, int limit) =>
        Assert.Equal(limit, FsaPolicy.HardLandingLimit(setting, va));

    [Fact]
    public void BVI_virtuals_penalty_rule_is_always_on()
    {
        Assert.True(FsaPolicy.ExitOnPenalty(false, FsaPolicy.BviVaId));
        Assert.False(FsaPolicy.ExitOnPenalty(false, 12345));
        Assert.Equal(FsaDefaults.VaId, FsaPolicy.BviVaId);
    }

    [Fact]
    public void The_clients_continue_and_delete_presses_are_read_from_its_log()
    {
        Assert.Equal(FsaLogEventKind.FlightContinued,
            FsaLogParser.Parse("2026-12-08 - 16:41:29 Debug: [CUserInterface] Button clicked: Continue Flight (ID=31)").Kind);
        Assert.Equal(FsaLogEventKind.FlightDeleted,
            FsaLogParser.Parse("2026-12-08 - 16:41:29 Debug: [CUserInterface] Button clicked: Delete Flight (ID=33)").Kind);
    }
}
