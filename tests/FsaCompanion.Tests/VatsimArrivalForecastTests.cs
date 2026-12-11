using System.Globalization;
using System.Text.Json;
using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class VatsimArrivalForecastTests
{
    private static readonly DateTime Now = new(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);
    private static readonly (double lat, double lon) Heathrow = (51.4775, -0.4614);
    private static (double lat, double lon)? Where(string icao) => icao == "EGLL" ? Heathrow : null;

    /// <summary>A pilot so many degrees of latitude north of Heathrow (a degree is 60.04 nautical miles).</summary>
    private static string Pilot(double degreesNorth, int groundSpeed, string plan = """{"departure":"EHAM","arrival":"EGLL","cruise_tas":"450"}""", string callsign = "BAW1") =>
        string.Create(CultureInfo.InvariantCulture, $$"""{"callsign":"{{callsign}}","latitude":{{Heathrow.lat + degreesNorth}},"longitude":{{Heathrow.lon}},"altitude":30000,"groundspeed":{{groundSpeed}},"flight_plan":{{plan}}}""");

    private static string Prefile(string deptime, string enroute, string updated = "2026-12-11T11:30:00.0000000Z", string dep = "EHAM", string arr = "EGLL") =>
        $$"""{"callsign":"PRE1","flight_plan":{"departure":"{{dep}}","arrival":"{{arr}}","deptime":"{{deptime}}","enroute_time":"{{enroute}}","cruise_tas":"450"},"last_updated":"{{updated}}"}""";

    private static JsonElement Feed(IEnumerable<string> pilots, IEnumerable<string>? prefiles = null, string time = "2026-12-11T12:00:00.0000000Z")
    {
        using var doc = JsonDocument.Parse($$"""{"general":{"update_timestamp":"{{time}}"},"pilots":[{{string.Join(",", pilots)}}],"prefiles":[{{string.Join(",", prefiles ?? Array.Empty<string>())}}]}""");
        return doc.RootElement.Clone();
    }

    private static double MinutesOut(string pilot) =>
        (Assert.Single(VatsimArrivalForecast.Etas(Feed(new[] { pilot }), "EGLL", Heathrow, Now)).etaUtc - Now).TotalMinutes;

    [Fact]
    public void A_pilot_still_on_the_ground_elsewhere_lands_after_taxi_the_flight_at_the_filed_speed_and_the_approach()
    {
        // 300.2 nautical miles: 15 minutes to get airborne, 40.0 at 450 knots, 10 to land
        Assert.Equal(65.0, MinutesOut(Pilot(5, 0)), 1);
        // no speed filed: 440 knots
        Assert.Equal(65.9, MinutesOut(Pilot(5, 12, """{"departure":"EHAM","arrival":"EGLL"}""")), 1);
        // a filed speed out of all reason is held to 500 knots, or up to 250
        Assert.Equal(61.0, MinutesOut(Pilot(5, 0, """{"departure":"EHAM","arrival":"EGLL","cruise_tas":"900"}""")), 1);
        Assert.Equal(97.0, MinutesOut(Pilot(5, 0, """{"departure":"EHAM","arrival":"EGLL","cruise_tas":"90"}""")), 1);
        Assert.Equal(1, Assert.Single(VatsimArrivalForecast.Etas(Feed(new[] { Pilot(5, 0) }), "EGLL", Heathrow, Now)).weight);
    }

    [Fact]
    public void An_airborne_pilot_lands_after_the_distance_at_the_ground_speed_and_the_approach()
    {
        // 600.4 nautical miles, 7 percent longer by the route, at 480 knots: 80.3 minutes, and 8 to land
        Assert.Equal(88.3, MinutesOut(Pilot(10, 480)), 1);
        // 120.1 nautical miles, no longer by the route, never slower than 250 knots: 28.8 minutes, and 8
        Assert.Equal(36.8, MinutesOut(Pilot(2, 200)), 1);
        Assert.Equal(26.0, MinutesOut(Pilot(2, 400)), 1);
        // 30 nautical miles out: never slower than 180 knots, 10.0 minutes, and 3
        Assert.Equal(13.0, MinutesOut(Pilot(0.5, 150)), 1);
    }

    [Fact]
    public void A_pilot_who_has_landed_or_is_filed_elsewhere_or_has_no_plan_or_is_the_user_is_not_counted()
    {
        var feed = Feed(new[]
        {
            Pilot(0.05, 12),                                                                    // taxiing in at Heathrow
            Pilot(2, 400, """{"departure":"EGLL","arrival":"EHAM"}"""),                         // outbound
            Pilot(2, 400, "null"),                                                              // no plan
            Pilot(2, 400, callsign: "OWN123"),
            """{"callsign":"NOPOS","groundspeed":400,"flight_plan":{"departure":"EHAM","arrival":"EGLL"}}""",
        });
        Assert.Empty(VatsimArrivalForecast.Etas(feed, "EGLL", Heathrow, Now, ownCallsign: "own123"));
        Assert.Single(VatsimArrivalForecast.Etas(feed, "EGLL", Heathrow, Now));
    }

    [Fact]
    public void A_prefiled_plan_due_off_soon_counts_as_half_an_aircraft()
    {
        List<(DateTime etaUtc, double weight)> Etas(string prefile, DateTime? now = null) =>
            VatsimArrivalForecast.Etas(Feed(Array.Empty<string>(), new[] { prefile }), "EGLL", Heathrow, now ?? Now);
        // off at 12:30, 15 minutes to get airborne, an hour's flight
        Assert.Equal((Now.AddMinutes(105), 0.5), Assert.Single(Etas(Prefile("1230", "0100"))));
        // due off from 30 minutes ago to 180 ahead
        Assert.Single(Etas(Prefile("1130", "0100")));
        Assert.Empty(Etas(Prefile("1129", "0100")));
        Assert.Single(Etas(Prefile("1500", "0100")));
        Assert.Empty(Etas(Prefile("1501", "0100")));
        // filed or changed under two hours ago
        Assert.Single(Etas(Prefile("1230", "0100", "2026-12-11T10:00:01.0000000Z")));
        Assert.Empty(Etas(Prefile("1230", "0100", "2026-12-11T10:00:00.0000000Z")));
        // a flight time of nothing, over 20 hours, or unreadable
        Assert.Empty(Etas(Prefile("1230", "0000")));
        Assert.Empty(Etas(Prefile("1230", "2001")));
        Assert.Single(Etas(Prefile("1230", "2000")));
        Assert.Empty(Etas(Prefile("1230", "1h")));
        Assert.Empty(Etas(Prefile("12:30", "0100")));
        Assert.Empty(Etas(Prefile("1230", "0100", arr: "EGKK")));
        // ten to midnight: 0010 is tomorrow, and at ten past midnight 2350 was yesterday
        var late = new DateTime(2026, 12, 11, 23, 50, 0, DateTimeKind.Utc);
        Assert.Equal(new DateTime(2026, 12, 12, 1, 25, 0, DateTimeKind.Utc), Assert.Single(Etas(Prefile("0010", "0100", "2026-12-11T23:00:00.0000000Z"), late)).etaUtc);
        var early = new DateTime(2026, 12, 12, 0, 10, 0, DateTimeKind.Utc);
        Assert.Equal(new DateTime(2026, 12, 12, 1, 5, 0, DateTimeKind.Utc), Assert.Single(Etas(Prefile("2350", "0100", "2026-12-11T23:00:00.0000000Z"), early)).etaUtc);
    }

    [Fact]
    public void The_levels_are_set_by_arrivals_an_hour()
    {
        Assert.Equal(VatsimTrafficLevel.Quiet, VatsimArrivalForecast.LevelOf(0));
        Assert.Equal(VatsimTrafficLevel.Quiet, VatsimArrivalForecast.LevelOf(7));
        Assert.Equal(VatsimTrafficLevel.Moderate, VatsimArrivalForecast.LevelOf(8));
        Assert.Equal(VatsimTrafficLevel.Moderate, VatsimArrivalForecast.LevelOf(17));
        Assert.Equal(VatsimTrafficLevel.Busy, VatsimArrivalForecast.LevelOf(18));
        Assert.Equal(VatsimTrafficLevel.Busy, VatsimArrivalForecast.LevelOf(29));
        Assert.Equal(VatsimTrafficLevel.VeryBusy, VatsimArrivalForecast.LevelOf(30));
        Assert.Equal(VatsimTrafficLevel.VeryBusy, VatsimArrivalForecast.LevelOf(41));
        Assert.Equal(VatsimTrafficLevel.Saturated, VatsimArrivalForecast.LevelOf(42));
    }

    /// <summary>So many pilots 30 nautical miles out (13 minutes from landing) and so many 600 out (88 minutes).</summary>
    private static JsonElement Traffic(int close, int far, int prefiled = 0) =>
        Feed(Enumerable.Repeat(Pilot(0.5, 150), close).Concat(Enumerable.Repeat(Pilot(10, 480), far)), Enumerable.Repeat(Prefile("1215", "0030"), prefiled));

    [Fact]
    public void The_outlook_counts_the_arrivals_in_the_hour_around_the_landing()
    {
        // landing at 13:30: the hour from 13:00 to 14:00 takes the 24 far ones (13:28), not the 5 landing at 12:13
        var o = VatsimArrivalForecast.Forecast(Traffic(5, 24), "egll", Now.AddMinutes(90), Where)!;
        Assert.Equal((VatsimTrafficLevel.Busy, 24, 5, VatsimTrafficLevel.Quiet), (o.Level, o.AtLanding, o.NextHour, o.NowLevel));
        Assert.Equal("About 24 arrivals an hour around your landing time: busy.", o.Words);
        Assert.Equal("Right now it is quiet: 5 arrivals due in the next hour.", o.NowWords);

        o = VatsimArrivalForecast.Forecast(Traffic(3, 24), "EGLL", Now.AddMinutes(20), Where)!;
        Assert.Equal((VatsimTrafficLevel.Quiet, 3), (o.Level, o.AtLanding));
        Assert.Equal("Quiet: 3 arrivals due around your landing time.", o.Words);

        Assert.Equal("Quiet: 1 arrival due around your landing time.", VatsimArrivalForecast.Forecast(Traffic(1, 0), "EGLL", Now.AddMinutes(20), Where)!.Words);
        Assert.Equal("Quiet: no arrivals due around your landing time.", VatsimArrivalForecast.Forecast(Traffic(0, 0), "EGLL", Now.AddMinutes(20), Where)!.Words);
        Assert.Equal("About 8 arrivals an hour around your landing time: moderate.", VatsimArrivalForecast.Forecast(Traffic(8, 0), "EGLL", Now.AddMinutes(20), Where)!.Words);
        Assert.Equal("About 30 arrivals an hour around your landing time: very busy.", VatsimArrivalForecast.Forecast(Traffic(30, 0), "EGLL", Now.AddMinutes(20), Where)!.Words);
        Assert.Equal("About 42 arrivals an hour around your landing time: saturated.", VatsimArrivalForecast.Forecast(Traffic(42, 0), "EGLL", Now.AddMinutes(20), Where)!.Words);
        // three prefiled plans landing at 13:00 are one and a half aircraft: said as 2 beside the 7 connected
        o = VatsimArrivalForecast.Forecast(Traffic(7, 0, prefiled: 3), "EGLL", Now.AddMinutes(30), Where)!;
        Assert.Equal((VatsimTrafficLevel.Moderate, 9), (o.Level, o.AtLanding));
        // a landing time already past is now; "now" is the feed's own time
        Assert.Equal(3, VatsimArrivalForecast.Forecast(Traffic(3, 24), "EGLL", Now.AddHours(-2), Where)!.AtLanding);
        Assert.Equal(Now, VatsimArrivalForecast.FeedTime(Traffic(0, 0)));
        Assert.Null(VatsimArrivalForecast.Forecast(Traffic(3, 24), "EGKK", Now.AddMinutes(20), Where));   // no position known
    }

    [Fact]
    public void A_landing_more_than_150_minutes_ahead_is_not_counted_but_right_now_still_is()
    {
        var o = VatsimArrivalForecast.Forecast(Traffic(24, 3), "EGLL", Now.AddMinutes(151), Where)!;
        Assert.Equal((VatsimTrafficLevel.Unknown, (int?)null, 24, VatsimTrafficLevel.Busy), (o.Level, o.AtLanding, o.NextHour, o.NowLevel));
        Assert.Equal("Your landing is too far ahead to count the traffic yet; this is checked again in flight.", o.Words);
        Assert.Equal("Right now about 24 arrivals an hour: busy.", o.NowWords);
        o = VatsimArrivalForecast.Forecast(Traffic(24, 3), "EGLL", Now.AddMinutes(150), Where)!;
        Assert.Equal((VatsimTrafficLevel.Quiet, 0), (o.Level, o.AtLanding));
    }

    [Fact]
    public void The_departure_queue_is_the_pilots_on_the_ground_there_and_half_the_plans_due_off_within_45_minutes()
    {
        const string leaving = """{"departure":"EGLL","arrival":"EHAM"}""";
        var feed = Feed(
            Enumerable.Repeat(Pilot(0.01, 0, leaving), 9).Concat(new[]
            {
                Pilot(0.03, 20, leaving),                                    // taxiing out
                Pilot(0.01, 0, leaving, callsign: "OWN123"),
                Pilot(0.02, 60, leaving),                                    // rolling: gone
                Pilot(0.01, 0),                                              // parked after arriving from Amsterdam
                Pilot(1, 0, leaving),                                        // on the ground 60 nautical miles away
                Pilot(0.01, 0, "null"),
            }),
            new[]
            {
                Prefile("1200", "0100", dep: "EGLL", arr: "EHAM"), Prefile("1245", "0100", dep: "EGLL", arr: "EHAM"),
                Prefile("1246", "0100", dep: "EGLL", arr: "EHAM"),           // too far ahead
                Prefile("1159", "0100", dep: "EGLL", arr: "EHAM"),           // already due
                Prefile("1230", "0100", "2026-12-11T09:00:00.0000000Z", dep: "EGLL", arr: "EHAM"),   // filed long ago
                Prefile("1230", "0100"),                                     // from Amsterdam
            });
        Assert.Equal(12, VatsimArrivalForecast.DepartureQueue(feed, "EGLL", Where));
        Assert.Equal(11, VatsimArrivalForecast.DepartureQueue(feed, "EGLL", Where, ownCallsign: "OWN123"));
        Assert.Null(VatsimArrivalForecast.DepartureQueue(feed, "EGKK", Where));
        Assert.Equal("12 aircraft on the ground waiting to depart.", VatsimArrivalForecast.QueueWords(12));
        Assert.Equal("1 aircraft on the ground waiting to depart.", VatsimArrivalForecast.QueueWords(1));
        Assert.Equal("No aircraft on the ground waiting to depart.", VatsimArrivalForecast.QueueWords(0));
    }

    [Fact]
    public void A_feed_with_nothing_in_it_is_quiet_not_an_error()
    {
        using var doc = JsonDocument.Parse("{}");
        var o = VatsimArrivalForecast.Forecast(doc.RootElement, "EGLL", Now.AddMinutes(30), Where, Now)!;
        Assert.Equal((VatsimTrafficLevel.Quiet, 0, 0), (o.Level, o.AtLanding, o.NextHour));
        Assert.Null(VatsimArrivalForecast.FeedTime(doc.RootElement));
    }
}
