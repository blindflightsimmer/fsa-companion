using FsaCompanion.NavData;
using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>The stand fixes of the 2026-12-06 review: own-callsign lag, SI misses, and the words.</summary>
public class StandReviewFixTests
{
    private const double Lat = 53.0, Lon0 = -6.0;
    private static double LonAt(double metresEast) => Lon0 + metresEast / (111320 * Math.Cos(Lat * Math.PI / 180));

    private static VatsimPilot Pilot(string cs, double eastM, int alt, string arrival = "", int gs = 0) =>
        new(cs, Lat, LonAt(eastM), alt, gs, "") { Arrival = arrival };

    private static NavStand Stand(int number, string type = "GM", bool jetway = false) =>
        new("G", number, "", type, Lat, Lon0, 0, 60, jetway, "");

    [Fact]
    public void Own_callsign_found_by_filed_destination_when_the_feed_lags_behind_a_fast_aircraft()
    {
        // at 400 kt the feed's position is up to ~12 km behind; the close 1 nm radius finds nobody
        var pilots = new[] { Pilot("ME1", -9000, 35000, "EGLL", gs: 410), Pilot("OTHER", -5000, 35000, "LFPG", gs: 400) };
        Assert.Equal("ME1", StandPicker.OwnCallsign(pilots, Lat, Lon0, 35000, onGround: false, groundSpeedKts: 400, destination: "EGLL"));
        // without the speed or the destination the old rule stands: nobody within 1 nm, no answer
        Assert.Null(StandPicker.OwnCallsign(pilots, Lat, Lon0, 35000, onGround: false));
        Assert.Null(StandPicker.OwnCallsign(pilots, Lat, Lon0, 35000, onGround: false, groundSpeedKts: 400));
    }

    [Fact]
    public void Own_callsign_lag_match_refuses_two_candidates_and_a_slow_aircraft()
    {
        var two = new[] { Pilot("A1", -4000, 35000, "EGLL", gs: 400), Pilot("A2", -6000, 35000, "EGLL", gs: 400) };
        Assert.Null(StandPicker.OwnCallsign(two, Lat, Lon0, 35000, onGround: false, groundSpeedKts: 400, destination: "EGLL"));
        // taxiing at 15 kt: about 460 m of lag, so a filed pilot 300 m away is taken, one 800 m away is not
        var taxi = new[] { Pilot("ME1", 300, 200, "EGLL", gs: 12) };
        Assert.Equal("ME1", StandPicker.OwnCallsign(taxi, Lat, Lon0, 200, onGround: true, groundSpeedKts: 15, destination: "EGLL"));
        Assert.Null(StandPicker.OwnCallsign(new[] { Pilot("ME1", 800, 200, "EGLL", gs: 12) }, Lat, Lon0, 200, onGround: true, groundSpeedKts: 15, destination: "EGLL"));
        // stopped: no lag, only the 25 m rule
        Assert.Null(StandPicker.OwnCallsign(taxi, Lat, Lon0, 200, onGround: true, groundSpeedKts: 0, destination: "EGLL"));
    }

    [Fact]
    public void Lag_distance_is_a_minute_of_ground_speed()
    {
        Assert.Equal(1852, StandPicker.LagMetres(60), 3);
        Assert.Equal(0, StandPicker.LagMetres(-5));
    }

    [Fact]
    public void One_failed_SayIntentions_read_keeps_the_assigned_stand()
    {
        Assert.True(SayIntentionsStand.StillAssigned(1, running: true));
        Assert.True(SayIntentionsStand.StillAssigned(2, running: true));
        Assert.False(SayIntentionsStand.StillAssigned(3, running: true));
        Assert.False(SayIntentionsStand.StillAssigned(1, running: false));
    }

    [Fact]
    public void No_stand_words_name_the_real_cause()
    {
        Assert.Equal("No free stand at ESNQ fits a 35.8 metre wingspan.", StandAdvisor.NoStandWords("ESNQ", 35.8, vatsimChecked: false));
        Assert.Equal("No free stand at ESNQ: every stand is taken on VATSIM.", StandAdvisor.NoStandWords("ESNQ", null, vatsimChecked: true));
        Assert.DoesNotContain("may be taken", StandAdvisor.NoStandWords("ESNQ", 35.8, vatsimChecked: false));
    }

    [Fact]
    public void Kind_words_do_not_repeat_the_stand_name()
    {
        Assert.Equal("Gate Medium with jetway", StandAdvisor.KindWords(Stand(1, jetway: true)));
        Assert.Equal("Ramp Cargo", StandAdvisor.KindWords(Stand(2, "RC")));
    }

    [Fact]
    public void Parked_line_says_assigned_or_suggested()
    {
        var a = Stand(1);
        var b = Stand(2);
        Assert.Equal("At stand Gate 1.", StandAdvisor.ParkedLine(a, a, assigned: true));
        Assert.Equal("At stand Gate 1.", StandAdvisor.ParkedLine(a, null, assigned: false));
        Assert.Equal("At stand Gate 1. The assigned stand was Gate 2.", StandAdvisor.ParkedLine(a, b, assigned: true));
        Assert.Equal("At stand Gate 1. The suggested stand was Gate 2.", StandAdvisor.ParkedLine(a, b, assigned: false));
    }

    [Fact]
    public void Event_times_use_singular_and_plural()
    {
        Assert.Equal("in 1 hour", VatsimEvents.Until(TimeSpan.FromMinutes(75)));
        Assert.Equal("in 2 hours", VatsimEvents.Until(TimeSpan.FromMinutes(110)));
        Assert.Equal("in 1 minute", VatsimEvents.Until(TimeSpan.FromSeconds(20)));
        Assert.Equal("in 45 minutes", VatsimEvents.Until(TimeSpan.FromMinutes(45)));
        Assert.Equal("in 3 days", VatsimEvents.Until(TimeSpan.FromDays(3)));
        var start = new DateTime(2026, 12, 6, 18, 0, 0, DateTimeKind.Utc);
        var now = start.AddMinutes(-(45 + 60 + 1));   // leave 45 min prep, 60 min block: lands 1 minute before the start
        Assert.Equal((1, "you would land about 17:59 UTC, 1 minute before the event starts"),
            VatsimFlights.EventTiming(now, 60, start, start.AddHours(3), into: true));
    }
}
