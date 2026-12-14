using FsaCompanion.NavData;
using FsaCompanion.Services;
using Xunit;

namespace FsaCompanion.Tests;

/// <summary>The Live flights tab's reading of FS Airlines' public Flight Monitor, shaped on pages captured
/// 2026-11-29 (Robin Kipp on BVI3480, Boston to Hong Kong, over Siberia).</summary>
public class FsaLiveFlightsTests
{
    private const string MapPage = """
        <script>
        function initMap() {
            var flightPlanCoordinates = [[{"lat":42.3643,"lng":-71.0052},{"lat":22.3089,"lng":113.915}],[{"lat":35.0424,"lng":-89.9767},{"lat":31.1434,"lng":121.805}]];
            var markerList = [{"desc":"<font size-1><b>BVI3480<\/b><br>Boston - Hong Kong \/ A359<br>BVI virtual<br>Robin Kipp<\/font>","point":{"lat":53.023103,"lng":104.208259},"other":{"heading":154,"image":"plane"}},{"desc":"<font size-1><b>CHARTER<\/b><br>Dallas-Ft Worth - Shanghai \/ B77W<br>BVI virtual<br>Gus Pacleb<\/font>","point":{"lat":31.0,"lng":121.7},"other":{"heading":45,"image":"plane"}}];
            var map = new google.maps.Map(document.getElementById('map'), {});
        """;

    /// <summary>The new website's Flightradar feed, shaped as captured 2026-12-14 (names changed).</summary>
    private const string Feed = """
        {"flights":[{"aircraft":"Airbus A350-900","arrCity":"Hong Kong","arrIcao":"VHHH","arrLat":22.3089,"arrLon":113.915,"currentLat":53.02,"currentLon":104.2,"depCity":"Boston","depIcao":"KBOS","depLat":42.36,"depLon":-71.0,"depTime":0,"flightState":"Cruise","id":5842279,"pilot":"Robin Kipp","pilotId":107419,"ts":1796195420,"vaCode":"BVI","vaId":47011,"vaName":"BVI virtual"},
        {"aircraft":"Boeing 777-300ER","arrCity":"Tokyo","arrIcao":"RJTT","depCity":"Dallas-Ft Worth","depIcao":"KDFW","depTime":0,"flightState":"Taxi","id":5860346,"pilot":"Gus Pacleb","pilotId":10328,"vaCode":"BVI","vaId":47011,"vaName":"BVI virtual"}],"total":2}
        """;

    private const string AirlinePage = """
        <h3>Last 5 flights</h3>
        <table><tr><th>From</th><th>To</th><th>Arrival</th><th>PAX</th><th>A/C</th><th>Dist.</th><th>PIC</th><th>Rating</th><th>Income</th></tr>
        <tr><td>KBOS</td><td>KORD</td><td>Nov 29, 00:08</td><td>177</td><td>B739</td><td>752nm</td><td>Declan Webster</td><td>100%</td><td>790.325v$</td></tr>
        <tr><td>KATL</td><td>KBOS</td><td>Nov 28, 19:53</td><td>148</td><td>A320</td><td>822nm</td><td>Robin Kipp</td><td>100%</td><td>1.083.150v$</td></tr>
        </table>
        <h3>Pilots</h3>
        <table><tr><td>Pilot ID</td><td>Name</td><td>VA Rank</td><td>Location</td><td>Last Active</td></tr>
        <tr><td>BVI101</td><td>Declan Webster</td><td>CEO</td><td>Chicago OHare Intl</td><td>Nov 29, 11:41</td></tr>
        <tr><td>BVI107</td><td>Robin Kipp</td><td>Manager</td><td>Logan Intl</td><td>Nov 29, 11:39</td></tr>
        <tr><td>BVI108</td><td>Gus Pacleb</td><td>Captain</td><td>Memphis Intl</td><td>Nov 29, 10:02</td></tr>
        </table>
        """;

    private static readonly Airport Irkutsk = new("UIII", "Irkutsk", "", "", 52.268, 104.389, 1675, 0);
    private static readonly Airport Hkg = new("VHHH", "Hong Kong Intl", "", "", 22.3089, 113.915, 28, 0);
    private static readonly Airport Bos = new("KBOS", "Logan Intl", "", "", 42.3643, -71.0052, 20, 0);

    private static (string dep, string arr)? Schedule(string number, string dep, string arr) =>
        (number, dep, arr) == ("BVI3480", "KBOS", "VHHH") ? ("0045", "1630") : null;

    private static FsaLiveFlights.Placed RobinPlaced()
    {
        var f = FsaLiveFlights.WithPhases(FsaLiveFlights.ParseMap(MapPage)!, FsaLiveFlights.ParsePhases(Feed), Schedule)[0];
        return FsaLiveFlights.Place(f, (lat, lon) => FsaLiveFlights.WhereFromAirports(lat, lon, (a, o, r) => r >= 80 ? Irkutsk : null),
            (lat, lon) => lat > 40 ? Bos : Hkg);
    }

    [Fact]
    public void The_map_gives_each_flight_its_pilot_route_type_position_and_end_points()
    {
        var flights = FsaLiveFlights.ParseMap(MapPage)!;
        Assert.Equal(2, flights.Count);
        var r = flights[0];
        Assert.Equal(("BVI3480", "Boston", "Hong Kong", "A359", "BVI virtual", "Robin Kipp"), (r.Number, r.From, r.To, r.AircraftType, r.Airline, r.Pilot));
        Assert.Equal(154, r.Heading);
        Assert.Equal(53.023103, r.Lat, 5);
        Assert.Equal(22.3089, r.ArrLat!.Value, 4);
        // a city's own hyphen is not the route's separator
        Assert.Equal(("Dallas-Ft Worth", "Shanghai"), (flights[1].From, flights[1].To));
    }

    [Fact]
    public void A_page_without_the_map_is_unreadable_not_empty()
    {
        Assert.Null(FsaLiveFlights.ParseMap("<html>Maintenance</html>"));
        Assert.Empty(FsaLiveFlights.ParseMap("var markerList = [];\nvar x;")!);
    }

    [Fact]
    public void The_feed_adds_the_phase_by_pilot_and_both_cities()
    {
        var merged = FsaLiveFlights.WithPhases(FsaLiveFlights.ParseMap(MapPage)!, FsaLiveFlights.ParsePhases(Feed));
        Assert.Equal("Cruise", merged[0].Phase);
        Assert.Null(merged[1].Phase);   // the same pilot on another route: no phase is borrowed from another flight
    }

    [Fact]
    public void The_times_come_from_the_schedule_by_number_and_both_airports()
    {
        var f = FsaLiveFlights.WithPhases(FsaLiveFlights.ParseMap(MapPage)!, FsaLiveFlights.ParsePhases(Feed), Schedule);
        Assert.Equal(("0045", "1630"), (f[0].DepTime, f[0].ArrTime));
        Assert.Null(f[1].DepTime);
    }

    [Fact]
    public void Two_feed_flights_alike_give_no_phase()
    {
        var one = new FsaLivePhase("Robin Kipp", "Boston", "Hong Kong", "Cruise");
        Assert.Null(FsaLiveFlights.WithPhases(FsaLiveFlights.ParseMap(MapPage)!, new[] { one, one with { Phase = "Taxi" } })[0].Phase);
    }

    [Fact]
    public void An_answer_that_is_not_the_feed_is_null_not_empty()
    {
        Assert.Null(FsaLiveFlights.ParsePhases("<html>Flightradar</html>"));
        Assert.Null(FsaLiveFlights.ParsePhases("{\"error\":\"unavailable\"}"));
        Assert.Null(FsaLiveFlights.ParsePhases(""));
        Assert.Empty(FsaLiveFlights.ParsePhases("{\"flights\":[],\"total\":0}")!);
    }

    [Fact]
    public void The_pilots_own_flight_takes_the_phase_their_client_reports_now()
    {
        // the website still said Taxi in the climb (BVI0948, 2026-11-29): the client's log is the live answer
        var stale = FsaLiveFlights.WithPhases(FsaLiveFlights.ParseMap(MapPage)!, FsaLiveFlights.ParsePhases(Feed));
        var mine = stale[0];
        var merged = FsaLiveFlights.WithOwnPhase(stale, mine.Pilot, null, "Climb");
        Assert.Equal("Climb", merged[0].Phase);
        Assert.Equal(stale[1].Phase, merged[1].Phase);   // nobody else's phase is touched
        Assert.Equal("Cruise", FsaLiveFlights.WithOwnPhase(stale, mine.Pilot, null, null)[0].Phase);   // no live phase: the website's
        Assert.Equal("Cruise", FsaLiveFlights.WithOwnPhase(stale, "Someone Else", null, "Climb")[0].Phase);   // not mine
    }

    [Fact]
    public void A_booked_flight_is_in_the_hangar_and_names_no_pilot_when_nobody_can_be_told() =>
        Assert.Equal("BVI0805, Memphis to Toronto, scheduled 09:30 UTC, in the hangar (not started yet)",
            FsaLiveFlights.BookedLine(new FsaBookedLive("BVI0805", "Memphis", "Toronto", "0930", "")));

    [Fact]
    public void The_last_flights_read_with_airport_names()
    {
        var recent = FsaLiveFlights.ParseRecent(AirlinePage)!;
        Assert.Equal(2, recent.Count);
        string line = FsaLiveFlights.RecentLine(recent[0], icao => icao == "KBOS" ? "Logan Intl (KBOS)" : icao, t => t == "B739" ? "737-900 (B739)" : t);
        Assert.Equal("Declan Webster, Logan Intl (KBOS) to KORD, 737-900 (B739), arrived Nov 29, 00:08 UTC, rating 100 percent, 752 nautical miles", line);
    }

    [Fact]
    public void Where_a_flight_is_reads_from_the_nearest_landmark_with_its_country()
    {
        var p = RobinPlaced();
        Assert.Equal("46 nautical miles north of Irkutsk (UIII), Russia", p.Where);
        Assert.Equal("at Logan International (KBOS), United States", FsaLiveFlights.Where(42.36, -71.0, Bos));
        Assert.Equal("more than 800 nautical miles from any airport", FsaLiveFlights.Where(0, -30, null, 800));
        // without a navigation database: its coordinates, never "far from any airport"
        var robin = FsaLiveFlights.ParseMap(MapPage)![0];
        Assert.Equal("at 53.02 north, 104.21 east", FsaLiveFlights.Place(robin, null, (_, _) => null).Where);
    }

    [Fact]
    public void The_list_line_and_the_details()
    {
        var p = RobinPlaced();
        string line = FsaLiveFlights.ListLine(p, mine: false, t => t == "A359" ? "A350-900 (A359)" : t);
        Assert.StartsWith("Robin Kipp, BVI3480, Boston to Hong Kong, A350-900 (A359), cruise, 46 nautical miles north of Irkutsk (UIII), Russia, ", line);
        Assert.EndsWith(" nautical miles to go", line);
        var details = FsaLiveFlights.Details(p, new DateTime(2026, 11, 29, 11, 40, 0, DateTimeKind.Utc), t => t);
        Assert.Contains("Route: Boston (KBOS) to Hong Kong (VHHH)", details);
        Assert.Contains("Heading: 154 degrees, south-east", details);
        Assert.Contains("Scheduled arrival: 16:30 UTC, in 4 hours 50 minutes", details);
        Assert.Contains(details, l => l.StartsWith("Progress: ", StringComparison.Ordinal) && l.EndsWith("percent of the way", StringComparison.Ordinal));
    }

    [Fact]
    public void Scheduled_times_wrap_midnight_to_the_nearest()
    {
        var now = new DateTime(2026, 11, 29, 23, 30, 0, DateTimeKind.Utc);
        Assert.Equal("in 1 hour", FsaLiveFlights.Until("0030", now));
        Assert.Equal("30 minutes ago", FsaLiveFlights.Until("2300", now));
        Assert.Null(FsaLiveFlights.Until("25xx", now));
    }

    [Fact]
    public void Notices_wait_for_a_baseline_and_two_misses_and_never_name_the_pilot_themselves()
    {
        var robin = FsaLiveFlights.ParseMap(MapPage)![0];
        var changes = new FsaLiveChanges();
        Assert.Empty(changes.Step(new[] { robin }).started);           // already flying at start: not announced
        Assert.Empty(changes.Step(null).ended);                         // a failed read changes nothing
        var near = robin with { Lat = 22.4, Lon = 113.9 };
        Assert.Empty(changes.Step(new[] { near }).ended);
        Assert.Empty(changes.Step(Array.Empty<FsaLiveFlight>()).ended); // missing once: not yet
        var ended = changes.Step(Array.Empty<FsaLiveFlight>()).ended;   // missing twice: it ended, last seen near Hong Kong
        var said = FsaLiveFlights.Notices(Array.Empty<FsaLiveFlight>(), ended, _ => false, t => "A350-900");
        Assert.Equal(new[] { "Robin Kipp has landed in Hong Kong." }, said);
        // the landing's report will be read out: the landed notice is left out, not said twice
        Assert.Empty(FsaLiveFlights.Notices(Array.Empty<FsaLiveFlight>(), ended, _ => false, t => t, reportFollows: true));
        Assert.Empty(FsaLiveFlights.Notices(new[] { robin }, ended, _ => true, t => t));
        var started = FsaLiveFlights.Notices(new[] { robin }, Array.Empty<FsaLiveFlight>(), _ => false, t => "A350-900 (A359)");
        Assert.Equal(new[] { "Robin Kipp has started BVI3480, Boston to Hong Kong, A350-900 (A359)." }, started);
    }

    [Fact]
    public void A_flight_back_after_one_missed_read_is_not_announced_again()
    {
        var robin = FsaLiveFlights.ParseMap(MapPage)![0];
        var changes = new FsaLiveChanges();
        changes.Step(new[] { robin });
        changes.Step(Array.Empty<FsaLiveFlight>());
        var (started, ended) = changes.Step(new[] { robin });
        Assert.Empty(started);
        Assert.Empty(ended);
    }

    [Fact]
    public void A_flight_gone_far_from_its_destination_has_ended_not_landed()
    {
        var robin = FsaLiveFlights.ParseMap(MapPage)![0];
        var said = FsaLiveFlights.Notices(Array.Empty<FsaLiveFlight>(), new[] { robin }, _ => false, t => t);
        Assert.Equal(new[] { "Robin Kipp's flight BVI3480 to Hong Kong has ended." }, said);
    }

    [Fact]
    public void A_flight_that_stops_and_is_booked_again_is_back_in_the_hangar()
    {
        // 2026-11-29 11:46: BVI3480 left the map 1,822 nm short of Hong Kong and reappeared in the booked list
        var robin = FsaLiveFlights.ParseMap(MapPage)![0];
        var booked = new[] { new FsaBookedLive("BVI3480", "Boston", "Hong Kong", "0045", "1630") };
        var said = FsaLiveFlights.Notices(Array.Empty<FsaLiveFlight>(), new[] { robin }, _ => false, t => t,
            f => FsaLiveFlights.IsBookedAgain(f, booked));
        Assert.Equal(new[] { "Robin Kipp's flight BVI3480 to Hong Kong stopped before landing and is back in the hangar." }, said);
        Assert.False(FsaLiveFlights.IsBookedAgain(robin, new[] { new FsaBookedLive("BVI3480", "Boston", "Tokyo", "0045", "1630") }));
    }

    [Fact]
    public void The_airline_name_comes_from_the_airline_pages_heading()
    {
        Assert.Equal("BVI virtual", FsaLiveFlights.ParseAirlineName("<h2>BVI virtual [47011]</h2>", 47011));
        Assert.Null(FsaLiveFlights.ParseAirlineName("<h2>Other [12]</h2>", 47011));
    }

    [Fact]
    public void The_pilots_own_flight_is_found_by_name_then_by_booked_number()
    {
        var flights = FsaLiveFlights.ParseMap(MapPage)!;
        Assert.Equal("BVI3480", FsaLiveFlights.Mine(flights, "robin kipp", null)!.Number);
        Assert.Equal("BVI3480", FsaLiveFlights.Mine(flights, "Someone Else", "BVI3480")!.Number);
        Assert.Null(FsaLiveFlights.Mine(flights, "Someone Else", "CHARTER"));
    }

    [Fact]
    public void Lists_name_the_aircraft_once_and_the_details_keep_the_code()
    {
        Assert.Equal("A350-900", FsaLiveTracker.ShortTypeName("A359"));
        Assert.Equal("A320", FsaLiveTracker.ShortTypeName("A320"));
        Assert.Equal("ZZZZ", FsaLiveTracker.ShortTypeName("ZZZZ"));
        Assert.Equal("A350-900 (A359)", FsaLiveTracker.AircraftTypeName("A359"));
        Assert.Equal("A320", FsaLiveTracker.AircraftTypeName("A320"));
    }

    [Fact]
    public void Countries_come_from_the_icao_code_and_the_specific_prefix_wins()
    {
        Assert.Equal("Russia", IcaoCountries.CountryOf("UIII"));
        Assert.Equal("Ukraine", IcaoCountries.CountryOf("UKBB"));
        Assert.Equal("the United States", IcaoCountries.CountryOf("KBOS"));
        Assert.Equal("Hong Kong", IcaoCountries.CountryOf("VHHH"));
        Assert.Null(IcaoCountries.CountryOf("X12"));
    }

    [Fact]
    public void The_in_flight_list_carries_the_live_map_line_after_the_flights_own_figures()
    {
        var input = new FsaInFlightInput("BVI3480", "KBOS", "VHHH", "Cruise", Array.Empty<string>(), Array.Empty<(DateTime, string)>(),
            "VHHH", "Hong Kong Intl (VHHH)", 1897, 160, null, null, null, null, false, null, DateTime.UtcNow,
            LiveMap: "Live map: FS Airlines shows you 46 nautical miles north of Irkutsk (UIII), Russia",
            OthersFlying: new[] { "Also flying: Gus Pacleb, CHARTER, Dallas-Ft Worth to Shanghai, 5 nautical miles east of you" });
        var lines = FsaInFlight.Lines(input);
        Assert.StartsWith("Phase: ", lines[0]);
        Assert.Equal("Live map: FS Airlines shows you 46 nautical miles north of Irkutsk (UIII), Russia", lines[^2]);
        Assert.Equal("Also flying: Gus Pacleb, CHARTER, Dallas-Ft Worth to Shanghai, 5 nautical miles east of you", lines[^1]);
    }

    [Fact]
    public void Your_own_flight_is_found_from_the_name_and_booking_known_now()
    {
        var all = FsaLiveFlights.ParseMap(MapPage)!.Select(f => FsaLiveFlights.Place(f, null, (_, _) => null)).ToList();
        // before the sign-in and the booking are known nobody is "you"; once either is, the same list finds you
        Assert.Null(FsaLiveFlights.MinePlaced(all, null, null));
        Assert.Same(all[0], FsaLiveFlights.MinePlaced(all, all[0].Flight.Pilot, null));
        Assert.Same(all[0], FsaLiveFlights.MinePlaced(all, null, all[0].Flight.Number));
    }

    [Fact]
    public void Other_pilots_are_told_from_your_aircraft_nearest_first()
    {
        var all = FsaLiveFlights.ParseMap(MapPage)!.Select(f => FsaLiveFlights.Place(f, null, (_, _) => null)).ToList();
        // you over Shanghai: Gus (31.0, 121.7) is nearest, then Robin over Siberia
        var lines = FsaLiveFlights.OthersLines(all, (31.2, 121.5));
        Assert.Equal("Also flying: Gus Pacleb, CHARTER, Dallas-Ft Worth to Shanghai, 16 nautical miles south-east of you", lines[0]);
        Assert.StartsWith("Also flying: Robin Kipp, BVI3480, Boston to Hong Kong, ", lines[1]);
        Assert.EndsWith("north-west of you", lines[1]);
        // no sim position: where they are instead
        Assert.Equal("Also flying: Robin Kipp, BVI3480, Boston to Hong Kong, at 53.02 north, 104.21 east", FsaLiveFlights.OthersLines(all, null)[0]);
        // more than five: the rest are counted
        var many = Enumerable.Range(0, 7).Select(i => all[0] with { Flight = all[0].Flight with { Number = $"BVI{i}" } }).ToList();
        var capped = FsaLiveFlights.OthersLines(many, null);
        Assert.Equal(6, capped.Count);
        Assert.Equal("Also flying: 2 more pilots (Live flights tab)", capped[^1]);
    }
}
