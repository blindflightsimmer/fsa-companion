using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>The booked flight's SimBrief plan is remembered when the pilot then plans something else (2026-12-26).</summary>
public class SimBriefKeptPlanTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("fsac-kept-plan").FullName;
    private string PlanFile => Path.Combine(_dir, "plan.json");
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static readonly DateTime Now = new(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);
    private static readonly FsaBookedFlight Booked = new("BVI0090", "EGLL", "LFPG", 150, 150, 0, 0, 1000, 7, null, null);

    private static SimBriefPlan Plan(string dep, string arr, DateTime outUtc, string route = "BAKUR")
    {
        string T(double minutes) => outUtc.AddMinutes(minutes).ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
        string json = "{ \"fetch\": { \"status\": \"Success\" }, \"general\": { \"route\": \"" + route + "\" }, \"origin\": { \"icao_code\": \"" + dep +
            "\" }, \"destination\": { \"icao_code\": \"" + arr + "\" }, \"times\": { \"est_out\": \"" + T(0) + "\", \"est_off\": \"" + T(15) +
            "\", \"est_on\": \"" + T(65) + "\", \"est_in\": \"" + T(75) + "\" } }";
        return SimBriefPlans.Parse(json).plan! with { SourceJson = json };
    }

    private static readonly SimBriefPlan Mine = Plan("EGLL", "LFPG", Now.AddHours(3)), Other = Plan("KJFK", "KBOS", Now.AddHours(1));

    [Fact]
    public void A_plan_made_for_another_flight_leaves_the_booked_flights_plan_in_use()
    {
        var kept = new SimBriefKeptPlan(PlanFile);
        Assert.False(kept.Choose("pilot", Mine, null, Booked, Now).FromKept);
        var read = kept.Choose("pilot", Other, null, Booked, Now.AddMinutes(30));
        Assert.True(read.FromKept);
        Assert.Equal("EGLL", read.Plan!.Origin);
        Assert.Same(Other, read.Latest);
        Assert.Equal("Using your saved SimBrief plan for this flight, EGLL to LFPG. Your latest SimBrief plan is for KJFK to KBOS.", SimBriefKeptPlan.ReadyLine(read));
        // the times the pilot could not see any more
        Assert.Contains(FsaPreflightBrief.Lines(null, read.Plan, Booked, Now.AddMinutes(30)), l => l.StartsWith("Planned off blocks 15:00 UTC, in 2 hours 30 minutes"));
        Assert.Empty(FsaPlanMatch.Differences(read.Plan with { Passengers = 150, CargoKg = 1000 }, Booked, ""));
    }

    [Fact]
    public void An_updated_plan_for_the_booked_flight_always_replaces_the_saved_one()
    {
        var kept = new SimBriefKeptPlan(PlanFile);
        kept.Choose("pilot", Mine, null, Booked, Now);
        var updated = Plan("EGLL", "LFPG", Now.AddHours(5), "MODMI");
        var read = kept.Choose("pilot", updated, null, Booked, Now);
        Assert.False(read.FromKept);
        Assert.Same(updated, read.Plan);
        Assert.Null(SimBriefKeptPlan.ReadyLine(read));
        // also straight after the saved one was in use, and the updated one is what is saved from then on
        kept.Choose("pilot", Mine, null, Booked, Now);
        Assert.True(kept.Choose("pilot", Other, null, Booked, Now).FromKept);
        Assert.Same(updated, kept.Choose("pilot", updated, null, Booked, Now).Plan);
        Assert.Equal("MODMI", kept.Choose("pilot", Other, null, Booked, Now).Plan!.Route);
        Assert.Equal("MODMI", new SimBriefKeptPlan(PlanFile).Choose("pilot", Other, null, Booked, Now).Plan!.Route);
    }

    [Fact]
    public void The_saved_plan_survives_a_restart_and_simbrief_being_down()
    {
        new SimBriefKeptPlan(PlanFile).Choose("pilot", Mine, null, Booked, Now);
        var after = new SimBriefKeptPlan(PlanFile);
        Assert.Equal(Now.AddHours(3), after.Choose("Pilot ", Other, null, Booked, Now).Plan!.Times!.OutUtc);
        var down = after.Choose("pilot", null, "SimBrief could not be reached", Booked, Now);
        Assert.True(down.FromKept);
        Assert.Equal("SimBrief could not be read just now. Using your saved SimBrief plan for this flight.", SimBriefKeptPlan.ReadyLine(down));
    }

    [Fact]
    public void Only_the_booking_it_was_saved_for_uses_it()
    {
        var kept = new SimBriefKeptPlan(PlanFile);
        kept.Choose("pilot", Mine, null, Booked, Now);
        foreach (var b in new[] { Booked with { Number = "BVI0091" }, Booked with { Arr = "LFPO" }, Booked with { AircraftId = 8 } })
        {
            var read = kept.Choose("pilot", Other, null, b, Now);
            Assert.False(read.FromKept);
            Assert.Same(Other, read.Plan);
        }
        Assert.False(kept.Choose("someone else", Other, null, Booked, Now).FromKept);
        Assert.False(kept.Choose("pilot", Other, null, null, Now).FromKept);
        Assert.True(kept.Choose("pilot", Other, null, Booked with { AircraftId = 0 }, Now).FromKept);   // aircraft not known yet
    }

    [Fact]
    public void Flown_or_cancelled_it_is_gone()
    {
        var kept = new SimBriefKeptPlan(PlanFile);
        kept.Choose("pilot", Mine, null, Booked, Now);
        Assert.True(File.Exists(PlanFile));
        kept.Drop();
        Assert.False(File.Exists(PlanFile));
        Assert.False(kept.Choose("pilot", Other, null, Booked, Now).FromKept);
        // dropped straight after a start, before anything was read
        kept.Choose("pilot", Mine, null, Booked, Now);
        new SimBriefKeptPlan(PlanFile).Drop();
        Assert.False(File.Exists(PlanFile));
    }

    [Fact]
    public void An_old_saved_plan_is_not_used_before_the_flight_but_is_once_under_way()
    {
        var kept = new SimBriefKeptPlan(PlanFile);
        kept.Choose("pilot", Mine, null, Booked, Now);
        var later = Now.AddHours(3 + 13);   // 13 hours after the planned off blocks
        Assert.False(kept.Choose("pilot", Other, null, Booked, later).FromKept);
        Assert.True(kept.Choose("pilot", Other, null, Booked with { InProgressState = "in progress" }, later).FromKept);
    }

    [Fact]
    public void A_plan_for_the_day_after_tomorrow_is_saved_and_used_when_its_day_comes()
    {
        var kept = new SimBriefKeptPlan(PlanFile);
        kept.Choose("pilot", Plan("EGLL", "LFPG", Now.AddHours(40)), null, Booked, Now);
        Assert.False(kept.Choose("pilot", Other, null, Booked, Now).FromKept);
        Assert.True(kept.Choose("pilot", Other, null, Booked, Now.AddHours(20)).FromKept);
    }

    [Fact]
    public void A_latest_plan_long_past_for_the_booked_airports_wins_and_nothing_is_saved()
    {
        var kept = new SimBriefKeptPlan(PlanFile);
        kept.Choose("pilot", Mine, null, Booked, Now);
        var old = Plan("EGLL", "LFPG", Now.AddDays(-2));
        Assert.Same(old, kept.Choose("pilot", old, null, Booked, Now).Plan);
        Assert.False(File.Exists(PlanFile));
    }

    [Fact]
    public void A_broken_file_is_ignored()
    {
        File.WriteAllText(PlanFile, "{ half a fi");
        var kept = new SimBriefKeptPlan(PlanFile);
        Assert.Same(Other, kept.Choose("pilot", Other, null, Booked, Now).Plan);
        kept.Choose("pilot", Mine, null, Booked, Now);
        Assert.True(kept.Choose("pilot", Other, null, Booked, Now).FromKept);
    }
}
