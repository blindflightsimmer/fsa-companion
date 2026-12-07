using FsaCompanion.NavData;
using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>The stand and VATSIM fixes of the 2026-12-07 review. The rule behind all of them: never offer a stand
/// somebody may be on; when it cannot be told, it is "taken" or "could not be checked".</summary>
public class StandFixes2Tests
{
    private const double Lat = 53.0, Lon0 = -6.0;
    private static double LonAt(double metresEast) => Lon0 + metresEast / (111320 * Math.Cos(Lat * Math.PI / 180));

    private static NavStand Stand(int number, double eastM, double radiusM = 20) =>
        new("G", number, "", "GM", Lat, LonAt(eastM), 0, radiusM / 0.3048, false, "");

    private static readonly Airport Field = new("EXXX", "Test", "", "", Lat, Lon0, 200, 0);

    private static VatsimPilot Pilot(string cs, double eastM, int gs, string arrival = "", string type = "", int alt = 200) =>
        new(cs, Lat, LonAt(eastM), alt, gs, type) { Arrival = arrival };

    // ---- 1: the feed-lag rule never takes a parked stranger for us

    [Fact]
    public void The_lag_rule_never_takes_a_parked_aircraft_for_our_own()
    {
        // we taxi at 15 kt; a stranger with the same destination filed is PARKED 300 m away
        var parked = new[] { Pilot("STRANGER", 300, 0, "EGLL") };
        Assert.Null(StandPicker.OwnCallsign(parked, Lat, Lon0, 200, onGround: true, out bool byLag, groundSpeedKts: 15, destination: "EGLL"));
        Assert.False(byLag);
        // pushing back at 4 kt is still parked
        Assert.Null(StandPicker.OwnCallsign(new[] { Pilot("PUSH", 300, 4, "EGLL") }, Lat, Lon0, 200, true, out _, groundSpeedKts: 15, destination: "EGLL"));
        // moving at about our speed: taken, and marked as a guess
        Assert.Equal("ME1", StandPicker.OwnCallsign(new[] { Pilot("ME1", 300, 12, "EGLL") }, Lat, Lon0, 200, true, out byLag, groundSpeedKts: 15, destination: "EGLL"));
        Assert.True(byLag);
        // found by position: not a guess
        Assert.Equal("ME1", StandPicker.OwnCallsign(new[] { Pilot("ME1", 5, 0) }, Lat, Lon0, 200, true, out byLag));
        Assert.False(byLag);
    }

    [Fact]
    public void The_lag_rule_wants_a_speed_like_ours()
    {
        Assert.True(StandPicker.SpeedLikeOurs(410, 400));
        Assert.False(StandPicker.SpeedLikeOurs(150, 400));   // someone slow in the same sky
        Assert.False(StandPicker.SpeedLikeOurs(5, 15));      // at the parked limit
        Assert.True(StandPicker.SpeedLikeOurs(30, 15));
    }

    // ---- 2: a feed that cannot be trusted is "not checked", never "everything free"

    private static string Feed(string timestamp, string pilots) =>
        "{\"general\":{\"version\":3,\"update_timestamp\":\"" + timestamp + "\"},\"pilots\":" + pilots + "}";
    private const string OnePilot = "[{\"callsign\":\"EIN1\",\"latitude\":53.42,\"longitude\":-6.25,\"altitude\":240,\"groundspeed\":0}]";

    [Fact]
    public void A_feed_with_no_pilots_is_not_an_empty_apron()
    {
        Assert.Null(VatsimStandData.ParsePilots("{\"general\":{}}"));
        Assert.Null(VatsimStandData.ParsePilots("{\"general\":{},\"pilots\":[]}"));
        Assert.Null(VatsimStandData.ParsePilots("{\"general\":{},\"pilots\":null}"));
        Assert.Null(VatsimStandData.ParsePilots("[]"));
        Assert.Single(VatsimStandData.ParsePilots("{\"pilots\":" + OnePilot + "}")!);
    }

    [Fact]
    public void A_feed_minutes_old_or_with_no_timestamp_is_not_checked()
    {
        var now = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
        Assert.Single(VatsimStandData.ParsePilots(Feed("2026-12-07T11:59:30.1234567Z", OnePilot), now)!);
        Assert.Single(VatsimStandData.ParsePilots(Feed("2026-12-07T11:57:30Z", OnePilot), now)!);
        Assert.Null(VatsimStandData.ParsePilots(Feed("2026-12-07T11:56:00Z", OnePilot), now));
        Assert.Null(VatsimStandData.ParsePilots("{\"pilots\":" + OnePilot + "}", now));          // no timestamp
        Assert.Null(VatsimStandData.ParsePilots(Feed("not a time", OnePilot), now));
    }

    // ---- 6: a VATSIM UK stand with no status is not free

    [Fact]
    public void A_VATSIM_UK_stand_with_no_status_is_not_free()
    {
        var uk = VatsimStandData.ParseUkStands("""
            {"stands":[{"identifier":"1","latitude":"53.0","longitude":"-6.0"},
                       {"identifier":"2","latitude":"53.0","longitude":"-6.1","status":"available"}]}
            """);
        Assert.False(uk[0].Free);
        Assert.Equal(UkStand.UnknownStatus, uk[0].Status);
        Assert.True(uk[1].Free);
        var stands = new[] { Stand(1, 0) };
        var blocked = StandPicker.Blocked(stands, Field, null, new[] { uk[0] with { Latitude = Lat, Longitude = Lon0 } }, null);
        Assert.Contains(stands[0], blocked.Keys);
    }

    // ---- 8: unknown type, and stands with no position

    [Fact]
    public void A_parked_aircraft_of_unknown_type_is_sized_as_a_wide_body()
    {
        // 45 m from a 20 m stand: an A320's wings do not reach it, an unknown aircraft's may (20 + 32.5 - 3 = 49.5)
        var stands = new[] { Stand(1, 0), Stand(2, 45), Stand(3, 120) };
        Assert.DoesNotContain(stands[1], StandPicker.Blocked(stands, Field, new[] { Pilot("A", 0, 0, type: "A320") }, null, null).Keys);
        var blocked = StandPicker.Blocked(stands, Field, new[] { Pilot("NOPLAN", 0, 0) }, null, null);
        Assert.Contains(stands[1], blocked.Keys);
        Assert.DoesNotContain(stands[2], blocked.Keys);
        // on a stand wider than the default, it is taken to be as wide as that stand
        var big = new[] { Stand(1, 0, radiusM: 40), Stand(2, 55) };
        Assert.Contains(big[1], StandPicker.Blocked(big, Field, new[] { Pilot("NOPLAN", 0, 0, type: "ZZZZ") }, null, null).Keys);   // 55 < 20 + 40 - 3
    }

    [Fact]
    public void A_stand_with_no_position_is_never_picked()
    {
        var nowhere = new NavStand("G", 9, "", "GM", 0, 0, 0, 20 / 0.3048, false, "");
        Assert.False(nowhere.IsParkable);
        var stands = new[] { nowhere, Stand(1, 0) };
        var pick = StandPicker.Pick(stands, 35.8, false, "seed", new Dictionary<NavStand, StandBlock>(), null);
        Assert.Equal(1, pick!.Stand.Number);
        Assert.Null(StandPicker.Pick(new[] { nowhere }, 35.8, false, "seed", new Dictionary<NavStand, StandBlock>(), null, keep: nowhere));
        Assert.Null(StandPicker.StandAt(new[] { nowhere }, 0, 0));
    }

    // ---- 3, 4, 5: the words

    [Fact]
    public void An_assigned_stand_somebody_is_on_is_said_so()
    {
        Assert.Equal("VATSIM UK has assigned you stand 509, but BAW21N is parked on it.",
            StandAdvisor.AssignedTakenWords("509", new StandBlock("occupied", "BAW21N")));
        Assert.Equal("VATSIM UK has assigned you stand 509, but it is closed.", StandAdvisor.AssignedTakenWords("509", new StandBlock("closed", null)));
        Assert.Equal("VATSIM UK has assigned you stand 509, but it is not free.", StandAdvisor.AssignedTakenWords("509", new StandBlock("unknown", null)));
    }

    [Fact]
    public void A_departure_stand_taken_with_no_other_free_is_said()
    {
        Assert.Equal("Your departure stand Gate 5 at EIDW is now occupied by EIN1, and no other free stand fits.",
            StandAdvisor.DepartureGoneWords("Gate 5", "EIDW", "now occupied by EIN1"));
    }

    [Fact]
    public void A_recheck_that_never_worked_is_said_once()
    {
        Assert.Equal("Your arrival stand Gate 5 could not be rechecked on VATSIM, so it may be taken.", StandAdvisor.RecheckFailedWords("Gate 5", feedFailed: true));
        Assert.Contains("VATSIM UK's stand list", StandAdvisor.RecheckFailedWords("Gate 5", feedFailed: false));
    }

    // ---- 9: old traffic is not "now"

    [Fact]
    public void Traffic_from_a_failed_read_stands_in_for_ten_minutes_only()
    {
        var read = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
        Assert.True(VatsimActivity.StillUsable(read, read.AddMinutes(9)));
        Assert.False(VatsimActivity.StillUsable(read, read.AddMinutes(11)));
        Assert.False(VatsimActivity.StillUsable(default, read));   // never read
    }

    // ---- 10: a charter between the training airports is not a training flight

    private static readonly List<FsaRoute> Routes = new()
    {
        new(1, "BVI0103", "EGLL", "", "EDDF", "", 930, 1020, 16, "1234567", 126, 1, 0, "-1"),
        new(2, "BVI0104", "EDDF", "", "EGLL", "", 930, 1020, 16, "1234567", 126, 1, 0, "-1"),
    };

    private static FsaAirlineFlight Flown(int id, string number, string dep, string arr, int daysAgo) =>
        new(id, 9, "Sam", number, dep, arr, new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc).AddDays(-daysAgo), "B738", 1, 354, 150, 0, 0, 0, 0, 100, -150);

    [Fact]
    public void A_charter_between_the_training_airports_does_not_pass_training()
    {
        var history = new List<FsaAirlineFlight> { Flown(2, "BVI9001", "EDDF", "EGLL", 0), Flown(1, "BVI0103", "EGLL", "EDDF", 1) };
        var p = FsaTraining.Progress(history, Routes, traineeRank: true);
        Assert.Equal((1, 1), (p.Flown, p.Passed));
        Assert.True(p.NeedsTraining);
        Assert.False(p.JustCompleted);
        // a row with no flight number is still told by its airports, as before
        var blank = new List<FsaAirlineFlight> { Flown(2, "", "EDDF", "EGLL", 0), Flown(1, "BVI0103", "EGLL", "EDDF", 1) };
        Assert.True(FsaTraining.Progress(blank, Routes).JustCompleted);
    }

    [Theory]
    [InlineData("BVI0103", "bvi 0103", true)]
    [InlineData("BVI0103", "0103", true)]
    [InlineData("BVI0103", "103", true)]
    [InlineData("BVI0103", "BVI0104", false)]
    [InlineData("BVI0103", "XYZ0103", false)]
    [InlineData("BVI0103", "CHARTER", false)]
    public void Flight_numbers_match_whatever_the_spacing(string scheduled, string flown, bool same) =>
        Assert.Equal(same, FsaTraining.SameNumber(scheduled, flown));

    // ---- 12: nearby airports across the date line

    [Fact]
    public void An_airport_across_the_date_line_is_near()
    {
        Assert.Equal(0.5, NavDatabase.NearnessScore(-17, 179.8, -17, -179.7), 6);
        Assert.Equal(3, NavDatabase.NearnessScore(50, 0, 51, 2), 6);
    }

    // ---- 13: a decimal point is not a thousands separator

    [Theory]
    [InlineData("102.5 kg", 102.5)]
    [InlineData("5,474.8 kg", 5474.8)]
    [InlineData("1.234,5 kg", 1234.5)]
    [InlineData("1.222 kg", 1222)]
    [InlineData("1,222 kg", 1222)]
    [InlineData("1.234.567 kg", 1234567)]
    [InlineData("75 kg", 75)]
    [InlineData("0.5 kg", 0.5)]
    public void A_weight_with_a_decimal_point_is_read_as_one(string text, double kg) =>
        Assert.Equal(kg, FsaWeight.ParseKg(text)!.Value, 3);
}
