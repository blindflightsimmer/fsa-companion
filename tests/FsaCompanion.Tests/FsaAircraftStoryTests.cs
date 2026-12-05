using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>The Fleet tab's "Aircraft's story": lines from one fleet row and the airline's kept logbook.</summary>
public class FsaAircraftStoryTests
{
    private static readonly DateTime Now = new(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);
    private static DateTime D(int y, int m, int d) => new(y, m, d, 10, 0, 0, DateTimeKind.Utc);

    private static FsaAircraft Plane(int id = 7, string loc = "EKCH", DateTime? lastFlight = null) =>
        new(id, "A20N", "N0332YR", "", loc, 97, 3, 5000, 0, null, 21)
        { FleetName = "Europe", StatusText = "Free For Booking", LastFlightUtc = lastFlight };

    private static FsaAirlineFlight F(int id, string dep, string arr, DateTime? when, int pilotId = 1, string pilot = "Declan Webster",
        double hours = 2, double nm = 600, double earned = 500_000, int vs = -150, int aircraft = 7) =>
        new(id, pilotId, pilot, "BVI0001", dep, arr, when, "A20N", hours, nm, 150, 0, 0, 1000, earned, 100, vs) { AircraftId = aircraft };

    private static readonly Dictionary<string, (double lat, double lon)> Pos = new()
    {
        ["EKCH"] = (55.6, 12.6), ["EGLL"] = (51.5, -0.5), ["EIDW"] = (53.4, -6.3), ["LEMD"] = (40.5, -3.6), ["ENGM"] = (60.2, 11.1),
        ["RJTT"] = (35.5, 139.8), ["NFFN"] = (-17.8, 177.4), ["PHNL"] = (21.3, -157.9), ["KJFK"] = (40.6, -73.8), ["VIDP"] = (28.6, 77.1),
    };

    private static AircraftStoryPlaces Places(bool positions = true) => new(
        c => c,
        c => positions && Pos.TryGetValue(c, out var p) ? p : null,
        FsaChallenges.CountryForCount,
        FsaChallenges.ContinentOf);

    private static List<string> Story(FsaAircraft a, List<FsaAirlineFlight>? log, bool positions = true) =>
        FsaAircraftStory.Lines(a, "Airbus A320neo", "Europe", log, Now, Places(positions));

    [Fact]
    public void No_flights_says_so_with_what_the_fleet_row_gives()
    {
        // another aircraft's flights are in the logbook; none of this one's
        var log = new List<FsaAirlineFlight> { F(1, "EGLL", "EKCH", D(2025, 6, 1), aircraft: 99) };
        var l = Story(Plane(lastFlight: D(2025, 4, 22)), log);
        Assert.Equal("N0332YR, Airbus A320neo, in the Europe fleet. Standing at EKCH. Condition 97 percent.", l[0]);
        Assert.Equal("FS Airlines gives no build or purchase date, so its true age is not known.", l[1]);
        Assert.Equal("It has no flights in the airline's logbook, which goes back to 1 June 2025.", l[2]);
        Assert.Equal("FS Airlines says it last flew on 22 April 2025.", l[3]);
        Assert.Equal("It has not flown for a year and is waiting at EKCH. It could do with a flight.", l[4]);
        Assert.Equal(5, l.Count);
    }

    [Fact]
    public void A_logbook_that_could_not_be_read_is_said_and_nothing_is_made_up()
    {
        var l = Story(Plane(), null);
        Assert.Equal(3, l.Count);
        Assert.Equal("The airline's logbook could not be read, so there is no more to tell for now.", l[2]);
    }

    [Fact]
    public void Flights_are_matched_by_aircraft_id_never_by_type_or_registration()
    {
        var log = new List<FsaAirlineFlight>
        {
            F(1, "EGLL", "EKCH", D(2026, 11, 1), aircraft: 8),   // same type, another airframe
            F(2, "EKCH", "EGLL", D(2026, 11, 2)),
        };
        var l = Story(Plane(loc: "EGLL"), log);
        Assert.Contains("In the logbook it has flown 1 flight, 2 hours and 600 nautical miles.", l);
    }

    [Fact]
    public void One_flight_gives_the_facts_and_no_averages_or_records()
    {
        var log = new List<FsaAirlineFlight> { F(1, "EIDW", "EKCH", D(2026, 12, 1), aircraft: 99), F(2, "EGLL", "EKCH", D(2026, 12, 3)) };
        var l = Story(Plane(), log);
        Assert.Equal(new[]
        {
            "N0332YR, Airbus A320neo, in the Europe fleet. Standing at EKCH. Condition 97 percent.",
            "FS Airlines gives no build or purchase date, so its true age is not known.",
            "First seen in the airline's logbook on 3 December 2026. The logbook only goes back to 1 December 2026, so it may well be older.",
            "In the logbook it has flown 1 flight, 2 hours and 600 nautical miles.",
            "It earned the airline 500,000 v$.",
            "Only Declan Webster has flown it, last on 3 December 2026.",
            "Its one recorded landing: 150 feet per minute, by Declan Webster at EKCH on 3 December 2026.",
            "It has been to 2 airports in 2 countries, all in Europe.",
            "Furthest north: EKCH. Furthest south: EGLL.",
            "Furthest east: EKCH. Furthest west: EGLL.",
        }, l);
    }

    [Fact]
    public void Many_flights_tell_work_people_landings_and_places()
    {
        var log = new List<FsaAirlineFlight>
        {
            F(1, "EKCH", "EGLL", D(2026, 3, 1), vs: -90),
            F(2, "EGLL", "EKCH", D(2026, 3, 2), pilotId: 2, pilot: "Gus Pacleb", vs: -420),
            F(3, "EKCH", "EGLL", D(2026, 3, 3), vs: 0),   // not recorded
            F(4, "EGLL", "LEMD", D(2026, 3, 4), hours: 2.5, nm: 680),
            F(5, "LEMD", "ENGM", D(2026, 11, 30), pilotId: 2, pilot: "Gus Pacleb", hours: 3.5, nm: 1290, earned: 1_234_567.4),
        };
        var l = Story(Plane(loc: "ENGM", lastFlight: D(2026, 11, 30)), log);
        Assert.Contains("In the logbook it has flown 5 flights, 12 hours and 3,770 nautical miles.", l);
        Assert.Contains("It earned the airline 3,234,567 v$.", l);
        Assert.Contains("Its average flight is 2 hours 24 minutes, 754 nautical miles.", l);
        Assert.Contains("2 different pilots have flown it, Declan Webster most, 3 flights.", l);
        Assert.Contains("Last flown by Gus Pacleb on 30 November 2026.", l);
        Assert.Contains("Smoothest recorded landing: 90 feet per minute, by Declan Webster at EGLL on 1 March 2026.", l);
        Assert.Contains("Hardest recorded landing: 420 feet per minute, by Gus Pacleb at EKCH on 2 March 2026.", l);
        Assert.Contains("It has been to 4 airports in 4 countries, all in Europe.", l);
        Assert.Contains("Furthest north: ENGM. Furthest south: LEMD.", l);
        Assert.Contains("Furthest east: EKCH. Furthest west: LEMD.", l);
        Assert.Contains("Its longest flight: LEMD to ENGM, 1,290 nautical miles, 3 hours 30 minutes, on 30 November 2026.", l);
        Assert.Contains("Its most-flown route is between EGLL and EKCH, 3 times.", l);
        Assert.Contains("It lands most often at EGLL, 2 times.", l);
        Assert.Contains("Lately: EGLL to EKCH, then to EGLL, then to LEMD, then to ENGM.", l);
        // five days idle, and not a busy aircraft: no closing line
        Assert.DoesNotContain(l, x => x.Contains("homesick") || x.Contains("busy") || x.Contains("could do with"));
    }

    [Fact]
    public void Two_pilots_sharing_a_name_are_counted_apart_and_told_apart()
    {
        var log = new List<FsaAirlineFlight>
        {
            F(1, "EKCH", "EGLL", D(2026, 11, 1), pilotId: 11, pilot: "John Smith"),
            F(2, "EGLL", "EKCH", D(2026, 11, 2), pilotId: 22, pilot: "John Smith"),
            F(3, "EKCH", "EGLL", D(2026, 11, 3), pilotId: 22, pilot: "John Smith"),
        };
        var l = Story(Plane(loc: "EGLL"), log);
        Assert.Contains("2 different pilots have flown it, John Smith (pilot 22) most, 2 flights.", l);
        Assert.Contains("Last flown by John Smith (pilot 22) on 3 November 2026.", l);
    }

    [Fact]
    public void A_tie_for_most_flights_names_them_all()
    {
        var log = new List<FsaAirlineFlight>
        {
            F(1, "EKCH", "EGLL", D(2026, 11, 1)), F(2, "EGLL", "EKCH", D(2026, 11, 2), pilotId: 2, pilot: "Gus Pacleb"),
            F(3, "EKCH", "EGLL", D(2026, 11, 3)), F(4, "EGLL", "EKCH", D(2026, 11, 4), pilotId: 2, pilot: "Gus Pacleb"),
        };
        var l = Story(Plane(), log);
        Assert.Contains("2 different pilots have flown it, Gus Pacleb and Declan Webster most, 2 flights each.", l);
        // each airport landed at twice: the one landed at most recently
        Assert.Contains("It lands most often at EKCH, 2 times.", l);
    }

    [Fact]
    public void Pilots_with_one_flight_each_are_not_ranked()
    {
        var log = new List<FsaAirlineFlight>
        {
            F(1, "EKCH", "EGLL", D(2026, 11, 1)), F(2, "EGLL", "EIDW", D(2026, 11, 2), pilotId: 2, pilot: "Gus Pacleb"),
        };
        var l = Story(Plane(loc: "EIDW"), log);
        Assert.Contains("2 different pilots have flown it, each of them once.", l);
        // every route once, every airport landed at once: neither is called the most
        Assert.DoesNotContain(l, x => x.StartsWith("Its most-flown route") || x.StartsWith("It lands most often"));
    }

    [Fact]
    public void A_touchdown_of_zero_is_not_recorded_and_never_the_smoothest()
    {
        var log = new List<FsaAirlineFlight>
        {
            F(1, "EKCH", "EGLL", D(2026, 11, 1), vs: 0), F(2, "EGLL", "EKCH", D(2026, 11, 2), vs: -200), F(3, "EKCH", "EGLL", D(2026, 11, 3), vs: 0),
        };
        var l = Story(Plane(loc: "EGLL"), log);
        Assert.Contains("Its one recorded landing: 200 feet per minute, by Declan Webster at EKCH on 2 November 2026.", l);
        Assert.DoesNotContain(l, x => x.Contains("Smoothest"));

        var none = Story(Plane(loc: "EGLL"), log.Select(f => f with { LandingVs = 0 }).ToList());
        Assert.DoesNotContain(none, x => x.Contains("landing"));
    }

    [Fact]
    public void Tied_landings_go_to_the_earlier_flight_and_equal_ones_get_one_line()
    {
        var log = new List<FsaAirlineFlight>
        {
            F(1, "EKCH", "EGLL", D(2026, 11, 1), vs: -100), F(2, "EGLL", "EKCH", D(2026, 11, 2), vs: 100, pilotId: 2, pilot: "Gus Pacleb"),
            F(3, "EKCH", "EGLL", D(2026, 11, 3), vs: -300),
        };
        Assert.Contains("Smoothest recorded landing: 100 feet per minute, by Declan Webster at EGLL on 1 November 2026.", Story(Plane(loc: "EGLL"), log));
        var same = Story(Plane(), log.Take(2).ToList());
        Assert.Contains("Every one of its 2 recorded landings was at 100 feet per minute.", same);
    }

    [Fact]
    public void Without_positions_the_codes_still_give_countries_and_continents()
    {
        var log = new List<FsaAirlineFlight> { F(1, "EKCH", "KJFK", D(2026, 11, 1), nm: 3340, hours: 8), F(2, "KJFK", "EGLL", D(2026, 11, 3), nm: 3000, hours: 7) };
        var l = Story(Plane(loc: "EGLL"), log, positions: false);
        Assert.Contains("It has been to 3 airports in 3 countries, on 2 continents: Europe and North America.", l);
        Assert.DoesNotContain(l, x => x.StartsWith("Furthest"));
        Assert.Contains("Its longest flight: EKCH to KJFK, 3,340 nautical miles, 8 hours, on 1 November 2026.", l);
    }

    [Fact]
    public void An_airport_without_a_position_is_left_out_of_the_extremes_only()
    {
        var log = new List<FsaAirlineFlight> { F(1, "EKCH", "EGLL", D(2026, 11, 1)), F(2, "EGLL", "XXXX", D(2026, 11, 2)) };
        var l = Story(Plane(loc: "XXXX"), log);
        Assert.Contains("It has been to 3 airports in 2 countries, all in Europe.", l);
        Assert.Contains("Furthest north: EKCH. Furthest south: EGLL.", l);
    }

    [Fact]
    public void East_and_west_are_told_across_the_date_line()
    {
        // Tokyo, Fiji, Honolulu: Honolulu (157.9 W) is EAST of Fiji (177.4 E) across the date line, Tokyo furthest west
        var log = new List<FsaAirlineFlight> { F(1, "RJTT", "NFFN", D(2026, 11, 1)), F(2, "NFFN", "PHNL", D(2026, 11, 2)) };
        var l = Story(Plane(loc: "PHNL"), log);
        Assert.Contains("Furthest east: PHNL. Furthest west: RJTT.", l);
        Assert.Contains("Furthest north: RJTT. Furthest south: NFFN.", l);
    }

    [Fact]
    public void An_aircraft_that_has_been_right_round_the_world_has_no_east_or_west()
    {
        var log = new List<FsaAirlineFlight>
        {
            F(1, "EGLL", "VIDP", D(2026, 11, 1)), F(2, "VIDP", "RJTT", D(2026, 11, 2)), F(3, "RJTT", "PHNL", D(2026, 11, 3)),
            F(4, "PHNL", "KJFK", D(2026, 11, 4)), F(5, "KJFK", "EGLL", D(2026, 11, 5)),
        };
        var l = Story(Plane(loc: "EGLL"), log);
        Assert.Contains("It has been right round the world, so it has no furthest east or west.", l);
        Assert.Contains("It has been to 5 airports in 4 countries, on 4 continents: Europe, Asia, Oceania and 1 other.", l);
    }

    [Fact]
    public void The_most_flown_route_counts_both_directions_and_a_tie_goes_to_the_latest()
    {
        var log = new List<FsaAirlineFlight>
        {
            F(1, "EKCH", "EGLL", D(2026, 11, 1)), F(2, "EGLL", "EKCH", D(2026, 11, 2)),
            F(3, "EKCH", "EIDW", D(2026, 11, 3)), F(4, "EIDW", "EKCH", D(2026, 11, 4)),
        };
        Assert.Contains("Its most-flown route is between EIDW and EKCH, 2 times.", Story(Plane(), log));
    }

    [Fact]
    public void A_lately_trail_names_a_jump_between_flights()
    {
        var log = new List<FsaAirlineFlight>
        {
            F(1, "EKCH", "EGLL", D(2026, 11, 1)), F(2, "EIDW", "LEMD", D(2026, 11, 2)),   // moved from EGLL to EIDW in between
        };
        Assert.Contains("Lately: EKCH to EGLL, then from EIDW to LEMD.", Story(Plane(loc: "LEMD"), log));
    }

    [Fact]
    public void The_closing_line_needs_real_dates_behind_it()
    {
        var log = new List<FsaAirlineFlight>
        {
            F(1, "EKCH", "EGLL", D(2026, 9, 1)), F(2, "EGLL", "EKCH", D(2026, 9, 2)), F(3, "EKCH", "EGLL", D(2026, 9, 3)),
            F(4, "EGLL", "LEMD", D(2026, 10, 1)),
        };
        // nine weeks at Madrid, away from Heathrow where it lands most
        var l = Story(Plane(loc: "LEMD"), log);
        Assert.Equal("It has not flown for 2 months and is away from EGLL, where it lands most. It may be homesick.", l[^1]);
        // standing AT the airport it lands at most, three weeks: nothing to say
        var home = Story(Plane(loc: "EGLL"), log.Take(3).Select(f => f with { When = f.When!.Value.AddDays(72) }).ToList());
        Assert.DoesNotContain(home, x => x.Contains("homesick") || x.Contains("could do with"));
        // busy: ten flights and one yesterday
        var busy = Enumerable.Range(0, 10).Select(i => F(i + 1, i % 2 == 0 ? "EKCH" : "EGLL", i % 2 == 0 ? "EGLL" : "EKCH", Now.AddDays(-10 + i).AddHours(-1))).ToList();
        Assert.Equal("A busy aircraft: it flew within the last two days.", Story(Plane(), busy)[^1]);
    }

    [Fact]
    public void The_exports_totals_and_lease_are_told_but_never_as_an_age()
    {
        var a = Plane() with { TotalFlights = 1300, TotalHours = 2750.4, LeasedFrom = "Sky Lease" };
        var l = Story(a, new List<FsaAirlineFlight> { F(1, "EGLL", "EKCH", D(2026, 12, 3)) });
        Assert.Equal("FS Airlines gives no build or purchase date, so its true age is not known. FS Airlines counts 1,300 flights and 2,750 hours for it in all.", l[1]);
        Assert.Equal("It is leased from Sky Lease.", l[2]);
        Assert.DoesNotContain(l, x => x.Contains("years old") || x.Contains("joined"));
    }

    [Fact]
    public void The_export_gives_total_flights_hours_and_the_lessor()
    {
        const string csv =
            "id,manufacturer,type,acdb_id,icao,registration,name,fleet,location,value,status,fuel,state,last flight,total flights,total hours,last maintenance,leased from,lease expire\n" +
            "1,Boeing,737-800,9,B738,N0245PG,,training fleet,EGLL,1000,Free For Booking,5000,99.4,2025-11-06 00:00:22,192,400.5,,Sky Lease,2027-01-01\n" +
            "2,Airbus,A320-200,16,A320,RA-ELL,,training fleet,EGLL,1000,Booked,5000,98.8,,,,,,\n";
        var list = FsaAircraftCsv.Parse(csv);
        Assert.Equal((192, 400.5, "Sky Lease"), (list[0].TotalFlights, list[0].TotalHours, list[0].LeasedFrom));
        Assert.Equal((0, 0d, ""), (list[1].TotalFlights, list[1].TotalHours, list[1].LeasedFrom));
        Assert.Equal(1230.5, FsaAircraftCsv.TotalHours("1230:30"));
        Assert.Equal(0, FsaAircraftCsv.TotalHours("n/a"));
    }

    [Fact]
    public void A_fleet_already_called_a_fleet_is_not_said_twice_and_status_is_told_when_not_free()
    {
        var a = Plane() with { StatusText = "Mothballed", Name = "Vision One" };
        var l = FsaAircraftStory.Lines(a, "Airbus A320neo", "training fleet", new List<FsaAirlineFlight>(), Now, Places());
        Assert.Equal("N0332YR \"Vision One\", Airbus A320neo, in the training fleet. Standing at EKCH. Condition 97 percent. Status: mothballed.", l[0]);
        Assert.Equal("It has no flights in the airline's logbook.", l[2]);
    }
}
