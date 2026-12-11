using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class VatsimEventImpactTests
{
    private static DateTime At(int day, int hour, int minute = 0) => new(2026, 12, day, hour, minute, 0, DateTimeKind.Utc);

    private static VatsimEvent Ev(string name, DateTime start, DateTime end, string[] airports, string type = "Event", string description = "", bool byVatsim = false, int id = 1) =>
        new(id, name, type, start, end, airports, Array.Empty<(string, string)>(), "", "") { Description = description, OrganisedByVatsim = byVatsim };

    private static VatsimEvent Evening(string name, string description = "", string type = "Event", bool byVatsim = false, params string[] airports) =>
        Ev(name, At(12, 18), At(12, 22), airports.Length > 0 ? airports : new[] { "LFPG" }, type, description, byVatsim);

    private static readonly Dictionary<string, (double lat, double lon)> Positions = new()
    {
        ["EGLL"] = (51.4775, -0.4614), ["EHAM"] = (52.308, 4.764), ["EHRD"] = (51.957, 4.437), ["EDDF"] = (50.033, 8.570),
        ["LFPG"] = (49.010, 2.548), ["KJFK"] = (40.640, -73.779), ["CYUL"] = (45.470, -73.741), ["EBBR"] = (50.901, 4.484),
    };
    private static (double lat, double lon)? Where(string icao) => Positions.TryGetValue(icao, out var p) ? p : null;

    [Fact]
    public void The_calendars_description_and_organiser_are_read()
    {
        var events = VatsimEvents.Parse("""
        {"data":[
         {"id":1,"type":"Event","name":"Cross the Pond","airports":[{"icao":"EGLL"}],"routes":[],
          "organisers":[{"region":null,"division":null,"subdivision":null,"organised_by_vatsim":true}],
          "start_time":"2026-12-12T10:00:00.000000Z","end_time":"2026-12-12T20:00:00.000000Z","short_description":"Short.","description":"Book a slot\n at booking.vatsim.net."},
         {"id":2,"type":"Event","name":"Zurich Night","airports":[{"icao":"LSZH"}],"routes":[],
          "organisers":[{"region":"EMEA","division":"EUD","subdivision":"SUI","organised_by_vatsim":false}],
          "start_time":"2026-12-12T18:00:00.000000Z","end_time":"2026-12-12T21:00:00.000000Z"}
        ]}
        """);
        Assert.True(events[0].OrganisedByVatsim);
        Assert.Equal("Book a slot at booking.vatsim.net.", events[0].Description);
        Assert.Equal("Short.", events[0].Summary);
        Assert.False(events[1].OrganisedByVatsim);
        Assert.Equal("", events[1].Description);
    }

    [Theory]
    [InlineData("Cross the Pond Westbound 2026")]
    [InlineData("CTP Eastbound")]
    [InlineData("WorldFlight 2026")]
    [InlineData("Cross the Land: Westbound")]
    [InlineData("24h of Schiphol")]
    [InlineData("24 hours of Schiphol")]
    [InlineData("The 24 Hour Marathon")]
    public void A_network_event_is_known_by_its_name(string name) =>
        Assert.Equal(VatsimEventSize.Network, VatsimEventImpact.SizeOf(Evening(name)));

    [Fact]
    public void An_event_VATSIM_itself_organises_at_four_or_more_airports_is_a_network_event()
    {
        Assert.Equal(VatsimEventSize.Network, VatsimEventImpact.SizeOf(Evening("Winter Gathering", byVatsim: true, airports: new[] { "EGLL", "EHAM", "EDDF", "LFPG" })));
        Assert.Equal(VatsimEventSize.Small, VatsimEventImpact.SizeOf(Evening("Winter Gathering", byVatsim: true, airports: new[] { "EGLL", "EHAM", "EDDF" })));
        Assert.Equal(VatsimEventSize.Small, VatsimEventImpact.SizeOf(Evening("Winter Gathering", byVatsim: false, airports: new[] { "EGLL", "EHAM", "EDDF", "LFPG" })));
    }

    [Theory]
    [InlineData("Frankfurt Real Ops")]
    [InlineData("ZNY FNO")]
    [InlineData("Friday Night Ops: Denver")]
    [InlineData("Berlin Overload")]
    [InlineData("Copenhagen Live")]
    [InlineData("ZLA Live 2026")]
    [InlineData("Light Up America")]
    public void A_regional_event_is_known_by_its_name(string name) =>
        Assert.Equal(VatsimEventSize.Regional, VatsimEventImpact.SizeOf(Evening(name)));

    [Fact]
    public void A_regional_event_is_also_known_by_slots_length_or_event_bookings()
    {
        Assert.Equal(VatsimEventSize.Regional, VatsimEventImpact.SizeOf(Evening("Paris By Night", "Departure slots are handed out on the day.")));
        Assert.Equal(VatsimEventSize.Regional, VatsimEventImpact.SizeOf(Evening("Paris By Night", "You will get a CTOT.")));
        Assert.Equal(VatsimEventSize.Regional, VatsimEventImpact.SizeOf(Evening("Paris By Night", "Book at https://booking.vatsim.net/")));
        Assert.Equal(VatsimEventSize.Regional, VatsimEventImpact.SizeOf(Evening("Paris By Night", "We have limited slots.")));
        Assert.Equal(VatsimEventSize.Small, VatsimEventImpact.SizeOf(Evening("Paris By Night", "No slots required, just turn up.")));
        Assert.False(VatsimEventImpact.MentionsSlots(Evening("Paris By Night", "No slots required, just turn up.")));
        Assert.Equal(VatsimEventSize.Regional, VatsimEventImpact.SizeOf(Ev("Paris All Day", At(12, 12), At(12, 18), new[] { "LFPG" })));
        Assert.Equal(VatsimEventSize.Small, VatsimEventImpact.SizeOf(Ev("Paris Afternoon", At(12, 12), At(12, 17, 59), new[] { "LFPG" })));
        Assert.Equal(VatsimEventSize.Regional, VatsimEventImpact.SizeOf(Evening("Paris By Night"), eventBookings: 4));
        Assert.Equal(VatsimEventSize.Small, VatsimEventImpact.SizeOf(Evening("Paris By Night"), eventBookings: 3));
    }

    [Fact]
    public void Controllers_booked_for_an_event_at_its_airports_during_it_are_counted()
    {
        var bookings = VatsimBookings.Parse("""
        [{"id":1,"type":"event","callsign":"LFPG_TWR","start":"2026-12-12 18:00:00","end":"2026-12-12 22:00:00"},
         {"id":2,"type":"event","callsign":"LFPG_GND","start":"2026-12-12 17:00:00","end":"2026-12-12 19:00:00"},
         {"id":3,"type":"event","callsign":"LFPG_N_APP","start":"2026-12-12 18:00:00","end":"2026-12-12 22:00:00"},
         {"id":4,"type":"event","callsign":"LFPG_DEL","start":"2026-12-12 21:00:00","end":"2026-12-12 23:00:00"},
         {"id":5,"type":"booking","callsign":"LFPG_S_TWR","start":"2026-12-12 18:00:00","end":"2026-12-12 22:00:00"},
         {"id":6,"type":"event","callsign":"LFPO_TWR","start":"2026-12-12 18:00:00","end":"2026-12-12 22:00:00"},
         {"id":7,"type":"event","callsign":"LFPG_E_GND","start":"2026-12-12 22:00:00","end":"2026-12-12 23:00:00"},
         {"id":8,"type":"event","callsign":"LFPG_TWR","start":"2026-12-12 20:00:00","end":"2026-12-12 22:00:00"}]
        """);
        var e = Evening("Paris By Night");
        Assert.Equal(4, VatsimEventImpact.EventBookings(e, bookings));
        Assert.Equal(VatsimEventSize.Regional, VatsimEventImpact.SizeOf(e, VatsimEventImpact.EventBookings(e, bookings)));
    }

    [Theory]
    [InlineData("Spilled Milk Run Monday")]
    [InlineData("London to Amsterdam City Link")]
    [InlineData("Split Fly-in")]
    [InlineData("Cross the Ditch")]              // "cross the" alone is not Cross the Pond
    [InlineData("Twilight Upgrade Night")]       // not "light up"
    [InlineData("Friday Flyin at Liverpool")]    // not "live", and a fly-in is small
    [InlineData("Live from Oslo")]               // "Live" is the event's kind only after a place
    [InlineData("Overloaded Wednesday")]
    [InlineData("Factp Regional Night")]         // "ctp" inside a word
    public void An_ordinary_or_lookalike_name_is_a_small_event(string name) =>
        Assert.Equal(VatsimEventSize.Small, VatsimEventImpact.SizeOf(Evening(name)));

    [Fact]
    public void A_controller_examination_is_never_sized_from_its_words()
    {
        var exam = Evening("[EDDF_TWR] | Cross the Pond Real Ops Exam", "Slots at booking.vatsim.net", "Controller Examination", byVatsim: true, airports: new[] { "EDDF", "EGLL", "EHAM", "LFPG" });
        Assert.Equal(VatsimEventSize.Small, VatsimEventImpact.SizeOf(exam, eventBookings: 9));
        Assert.False(VatsimEventImpact.MentionsSlots(exam));
        Assert.False(VatsimEventImpact.IsCrossThePond(exam));
    }

    [Fact]
    public void An_event_at_the_arrival_is_said_with_its_size_the_landing_time_and_slots()
    {
        var e = Evening("Paris By Night", "Book a slot.");
        var hit = Assert.Single(VatsimEventImpact.Affecting(new[] { e }, "EGLL", "LFPG", null, At(12, 18, 30), At(12, 19, 40), null, null));
        Assert.Equal((VatsimEventWhere.Arrival, VatsimEventSize.Regional, true), (hit.Where, hit.Size, hit.MentionsSlots));
        Assert.Same(e, hit.Event);
        Assert.Equal("Event at your arrival: Paris By Night, 18:00 to 22:00 UTC, a large event. You land at 19:40. Slot booking is mentioned: traffic without a slot is delayed.", hit.Words);
    }

    [Fact]
    public void The_arrival_counts_from_30_minutes_before_the_event_to_90_after()
    {
        var e = new[] { Evening("Paris By Night") };
        int Hits(DateTime arr) => VatsimEventImpact.Affecting(e, "EGLL", "LFPG", null, arr.AddHours(-1.5), arr, null, null).Count;
        Assert.Equal(0, Hits(At(12, 17, 29)));
        Assert.Equal(1, Hits(At(12, 17, 30)));
        Assert.Equal(1, Hits(At(12, 23, 30)));
        Assert.Equal(0, Hits(At(12, 23, 31)));
        Assert.Equal(0, Hits(At(13, 19, 40)));   // the same clock time a day later
    }

    [Fact]
    public void An_event_at_the_departure_counts_from_30_minutes_before_to_30_after()
    {
        var e = new[] { Evening("Paris By Night") };
        List<VatsimEventHit> Hits(DateTime dep) => VatsimEventImpact.Affecting(e, "lfpg", "EGLL", null, dep, dep.AddHours(8), null, null);
        Assert.Empty(Hits(At(12, 17, 29)));
        Assert.Empty(Hits(At(12, 22, 31)));
        Assert.Single(Hits(At(12, 22, 30)));
        var hit = Assert.Single(Hits(At(12, 17, 30)));
        Assert.Equal(VatsimEventWhere.Departure, hit.Where);
        Assert.Equal("Event at your departure: Paris By Night, 18:00 to 22:00 UTC, an event. You leave at 17:30.", hit.Words);
    }

    [Fact]
    public void An_event_at_an_alternate_counts_in_the_arrivals_hours()
    {
        var e = new[] { Evening("Paris By Night") };
        var hit = Assert.Single(VatsimEventImpact.Affecting(e, "EGLL", "LFPO", new[] { "EBBR", "lfpg" }, At(12, 18), At(12, 19, 40), null, Where, icao => icao == "LFPG" ? "Paris Charles de Gaulle" : icao));
        Assert.Equal(VatsimEventWhere.Alternate, hit.Where);
        Assert.Equal("Event at your alternate Paris Charles de Gaulle: Paris By Night, 18:00 to 22:00 UTC, an event.", hit.Words);
        Assert.Empty(VatsimEventImpact.Affecting(e, "EGLL", "LFPO", new[] { "LFPG" }, At(12, 22), At(12, 23, 31), null, null));
    }

    [Fact]
    public void An_event_at_another_airport_within_60_nautical_miles_is_near()
    {
        var e = new[] { Evening("Rotterdam Night", airports: new[] { "EHRD" }) };
        var hit = Assert.Single(VatsimEventImpact.Affecting(e, "EGLL", "EHAM", null, At(12, 18, 40), At(12, 19, 40), null, Where));
        Assert.Equal(VatsimEventWhere.NearArrival, hit.Where);
        Assert.Equal("Event near your arrival: Rotterdam Night at EHRD, 20 nautical miles away, 18:00 to 22:00 UTC, an event. You land at 19:40.", hit.Words);
        hit = Assert.Single(VatsimEventImpact.Affecting(e, "EHAM", "EGLL", null, At(12, 22, 30), At(12, 23, 40), null, Where));
        Assert.Equal(VatsimEventWhere.NearDeparture, hit.Where);
        Assert.Equal("Event near your departure: Rotterdam Night at EHRD, 20 nautical miles away, 18:00 to 22:00 UTC, an event. You leave at 22:30.", hit.Words);
        // the departure's hours, not the arrival's
        Assert.Empty(VatsimEventImpact.Affecting(e, "EHAM", "EGLL", null, At(12, 22, 31), At(12, 23, 40), null, Where));
        // Frankfurt is far from Rotterdam: not near; and with no positions nothing can be near
        Assert.Empty(VatsimEventImpact.Affecting(e, "EGLL", "EDDF", null, At(12, 18, 40), At(12, 19, 40), null, Where));
        Assert.Empty(VatsimEventImpact.Affecting(e, "EGLL", "EHAM", null, At(12, 18, 40), At(12, 19, 40), null, null));
    }

    private static List<(double lat, double lon, DateTime passUtc)> Eastbound(double lat) => new()
    {
        (lat, 2.0, At(12, 14, 50)), (lat, 4.764, At(12, 15, 12)), (lat, 7.5, At(12, 15, 30)),
    };

    [Fact]
    public void An_event_within_100_nautical_miles_of_the_route_as_it_passes_is_said_with_its_side()
    {
        var e = new[] { Ev("24 hours of Schiphol", At(12, 0), At(13, 0), new[] { "EHAM" }) };
        string Name(string icao) => icao == "EHAM" ? "Amsterdam" : icao;
        var hit = Assert.Single(VatsimEventImpact.Affecting(e, "EGLL", "EDDF", null, At(12, 14), At(12, 16), Eastbound(51.3), Where, Name));
        Assert.Equal((VatsimEventWhere.EnRoute, VatsimEventSize.Network), (hit.Where, hit.Size));
        Assert.Equal("Event near your route: 24 hours of Schiphol at Amsterdam, 60 nautical miles left of track, as you pass around 15:10 UTC, a very large event.", hit.Words);
        // the same route flown the other way has Amsterdam on the right
        var westbound = Eastbound(51.3).AsEnumerable().Reverse().Select((p, i) => (p.lat, p.lon, At(12, 15, i * 10))).ToList();
        hit = Assert.Single(VatsimEventImpact.Affecting(e, "EDDF", "EGLL", null, At(12, 14), At(12, 16), westbound, Where, Name));
        Assert.Equal("Event near your route: 24 hours of Schiphol at Amsterdam, 60 nautical miles right of track, as you pass around 15:10 UTC, a very large event.", hit.Words);
        // over the airport
        hit = Assert.Single(VatsimEventImpact.Affecting(e, "EGLL", "EDDF", null, At(12, 14), At(12, 16), Eastbound(52.3), Where, Name));
        Assert.Equal("Event near your route: 24 hours of Schiphol at Amsterdam, on your route, as you pass around 15:10 UTC, a very large event.", hit.Words);
        // 130 nautical miles south of it: too far
        Assert.Empty(VatsimEventImpact.Affecting(e, "EGLL", "EDDF", null, At(12, 14), At(12, 16), Eastbound(50.1), Where, Name));
    }

    [Fact]
    public void The_route_counts_from_60_minutes_before_the_event_to_90_after_by_the_time_it_passes()
    {
        int Hits(DateTime start, DateTime end) =>
            VatsimEventImpact.Affecting(new[] { Ev("Schiphol Night", start, end, new[] { "EHAM" }) }, "EGLL", "EDDF", null, At(12, 14), At(12, 16), Eastbound(51.3), Where).Count;
        Assert.Equal(1, Hits(At(12, 16, 12), At(12, 19)));   // passed at 15:12, an hour before it starts
        Assert.Equal(0, Hits(At(12, 16, 13), At(12, 19)));
        Assert.Equal(1, Hits(At(12, 10), At(12, 13, 42)));   // an hour and a half after it ends
        Assert.Equal(0, Hits(At(12, 10), At(12, 13, 41)));
    }

    [Fact]
    public void An_event_already_at_an_end_of_the_flight_is_not_also_said_as_near_the_route()
    {
        var e = new[] { Ev("Amsterdam and Rotterdam Night", At(12, 14), At(12, 18), new[] { "EHAM", "EHRD" }) };
        var hits = VatsimEventImpact.Affecting(e, "EGLL", "EHAM", null, At(12, 14), At(12, 15, 30), Eastbound(52.0), Where);
        Assert.Equal(new[] { VatsimEventWhere.Arrival }, hits.Select(h => h.Where));
    }

    private static readonly VatsimEvent Pond = Ev("Cross the Pond Westbound 2026", At(12, 10), At(12, 20), new[] { "EGLL", "EHAM", "KJFK", "KBOS" }, id: 7);
    private static List<(double lat, double lon, DateTime passUtc)> Atlantic(int day) => new()
    {
        (50.0, -5.0, At(day, 12)), (52.0, -30.0, At(day, 14)), (48.0, -55.0, At(day, 16)),
    };

    [Fact]
    public void Cross_the_Pond_warns_any_flight_over_the_North_Atlantic_that_day()
    {
        var hit = Assert.Single(VatsimEventImpact.Affecting(new[] { Pond }, "LFPG", "CYUL", null, At(12, 11), At(12, 18), Atlantic(12), Where));
        Assert.Equal((VatsimEventWhere.Oceanic, VatsimEventSize.Network), (hit.Where, hit.Size));
        Assert.Equal("Cross the Pond Westbound 2026 is on. Traffic without a slot is held on the ground, kept at low levels around flight level 280, and may get no oceanic ATC.", hit.Words);
        // the day after, or a route that stays clear of the ocean: nothing
        Assert.Empty(VatsimEventImpact.Affecting(new[] { Pond }, "LFPG", "CYUL", null, At(13, 11), At(13, 18), Atlantic(13), Where));
        Assert.Empty(VatsimEventImpact.Affecting(new[] { Pond }, "LFPG", "EDDF", null, At(12, 11), At(12, 12), new[] { (49.5, 5.0, At(12, 11, 30)) }, Where));
        // another network event is not Cross the Pond
        var world = Ev("WorldFlight 2026", At(12, 10), At(12, 20), new[] { "YSSY" });
        Assert.Empty(VatsimEventImpact.Affecting(new[] { world }, "LFPG", "CYUL", null, At(12, 11), At(12, 18), Atlantic(12), Where));
        Assert.True(VatsimEventImpact.OverNorthAtlantic(40, -60));
        Assert.True(VatsimEventImpact.OverNorthAtlantic(68, -10));
        Assert.False(VatsimEventImpact.OverNorthAtlantic(39.9, -30));
        Assert.False(VatsimEventImpact.OverNorthAtlantic(50, -9.9));
    }

    [Fact]
    public void Hits_are_ordered_most_serious_first_and_the_bigger_event_first()
    {
        var events = new[]
        {
            Ev("Rotterdam Night", At(12, 10), At(12, 20), new[] { "EHRD" }, id: 1),                      // near the departure
            Ev("Schiphol Morning", At(12, 10), At(12, 14), new[] { "EHAM" }, id: 2),                     // at the departure, small
            Ev("New York Milk Run", At(12, 17), At(12, 20), new[] { "KJFK" }, id: 3),                    // at the arrival, small
            Ev("New York Real Ops", At(12, 17), At(12, 20), new[] { "KJFK" }, id: 4),                    // at the arrival, regional
            Pond,                                                                                       // oceanic, arrival and departure
            Ev("[KJFK_TWR] | S2 Exam", At(12, 17), At(12, 20), new[] { "KJFK" }, "Controller Examination", id: 5),
        };
        var hits = VatsimEventImpact.Affecting(events, "EHAM", "KJFK", null, At(12, 11), At(12, 18), Atlantic(12), Where);
        Assert.Equal(new[] { (7, VatsimEventWhere.Oceanic), (7, VatsimEventWhere.Arrival), (4, VatsimEventWhere.Arrival), (3, VatsimEventWhere.Arrival),
                             (7, VatsimEventWhere.Departure), (2, VatsimEventWhere.Departure), (1, VatsimEventWhere.NearDeparture) },
            hits.Select(h => (h.Event.Id, h.Where)));
    }

    [Fact]
    public void An_event_days_ahead_is_found_from_the_calendar_alone()
    {
        var e = new[] { Ev("New York Real Ops", new DateTime(2026, 12, 19, 17, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 19, 23, 0, 0, DateTimeKind.Utc), new[] { "KJFK" }) };
        var hit = Assert.Single(VatsimEventImpact.Affecting(e, "EGLL", "KJFK", null, new DateTime(2026, 12, 19, 11, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 19, 18, 45, 0, DateTimeKind.Utc), null, null));
        Assert.Equal("Event at your arrival: New York Real Ops, 17:00 to 23:00 UTC, a large event. You land at 18:45.", hit.Words);
    }

    [Fact]
    public void A_controller_examination_gives_a_mild_note_and_never_a_hit()
    {
        var exam = new[] { Ev("[ENBR_TWR] | S2 Exam", At(12, 9), At(12, 12), new[] { "ENBR" }, "Controller Examination") };
        Assert.Empty(VatsimEventImpact.Affecting(exam, "ENGM", "ENBR", null, At(12, 9), At(12, 10), null, null));
        Assert.Equal(new[] { "A trainee is being examined on Tower at ENBR at your arrival time; expect slower service." },
            VatsimEventImpact.ExamNotes(exam, "ENGM", "ENBR", At(12, 9), At(12, 10)));
        Assert.Equal(new[] { "A trainee is being examined on Tower at Bergen at your departure time; expect slower service." },
            VatsimEventImpact.ExamNotes(exam, "ENBR", "ENGM", At(12, 12, 30), At(12, 13, 30), icao => icao == "ENBR" ? "Bergen" : icao));
        Assert.Empty(VatsimEventImpact.ExamNotes(exam, "ENGM", "ENBR", At(12, 11, 30), At(12, 12, 31)));
        Assert.Empty(VatsimEventImpact.ExamNotes(exam, "ENGM", "ENZV", At(12, 9), At(12, 10)));
        // an examination that names no position, and an ordinary event, which is no examination
        var bare = new[] { Ev("S3 Exam]", At(12, 9), At(12, 12), new[] { "ENBR" }, "Controller Examination"), Evening("Bergen Night", airports: new[] { "ENBR" }) };
        Assert.Equal(new[] { "A trainee is being examined at ENBR at your arrival time; expect slower service." },
            VatsimEventImpact.ExamNotes(bare, "ENGM", "ENBR", At(12, 9), At(12, 10)));
        var approach = new[] { Ev("[JFK_APP] | S3 Exam", At(12, 9), At(12, 12), Array.Empty<string>(), "Controller Examination") };
        Assert.Equal(new[] { "A trainee is being examined on Approach at KJFK at your arrival time; expect slower service." },
            VatsimEventImpact.ExamNotes(approach, "KBOS", "KJFK", At(12, 9), At(12, 10)));
    }

    [Fact]
    public void A_United_States_event_on_a_Friday_evening_there_is_large_whatever_it_is_called()
    {
        // 11 December 2026 is a Friday
        VatsimEvent Us(DateTime start, DateTime end, string division = "USA") =>
            Ev("GTOUT 2026", start, end, new[] { "KMCO" }) with { Divisions = new[] { division } };
        var fri = new DateTime(2026, 12, 11, 23, 59, 0, DateTimeKind.Utc);
        Assert.Equal(VatsimEventSize.Regional, VatsimEventImpact.SizeOf(Us(fri, fri.AddHours(4))));
        // just after midnight UTC, so Saturday by the clock
        Assert.Equal(VatsimEventSize.Regional, VatsimEventImpact.SizeOf(Us(fri.AddMinutes(61), fri.AddHours(5))));
        // a short one, another night, or another division: as its name says
        Assert.Equal(VatsimEventSize.Small, VatsimEventImpact.SizeOf(Us(fri, fri.AddHours(2))));
        Assert.Equal(VatsimEventSize.Small, VatsimEventImpact.SizeOf(Us(fri.AddDays(-1), fri.AddDays(-1).AddHours(4))));
        Assert.Equal(VatsimEventSize.Small, VatsimEventImpact.SizeOf(Us(fri, fri.AddHours(4), "EUD")));
    }
}
