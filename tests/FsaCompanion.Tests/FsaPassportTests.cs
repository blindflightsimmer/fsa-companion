using System.Text.Json;
using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>The pilot's passport, type hours and what a flight adds to them; and VATSIM's airport controllers.</summary>
public class FsaPassportTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 18, 0, 0, DateTimeKind.Utc);

    private static FsaAirlineFlight F(int id, string dep, string arr, DateTime when, string type = "B752", double hours = 2, int pax = 150) =>
        new(id, 1, "Declan Webster", "BVI0001", dep, arr, when, type, hours, 600, pax, 0, 0, 1000, 500_000, 100, -150);

    private static string Name(string icao) => icao;
    private static string? Country(string icao) => FsaChallenges.CountryForCount(icao);

    // a year and a bit of flying: Denmark, the UK and Ireland, one 757 flight in March
    private static readonly List<FsaAirlineFlight> History = new()
    {
        F(1, "EKCH", "EGLL", new DateTime(2025, 11, 20, 10, 0, 0, DateTimeKind.Utc)),
        F(2, "EGLL", "EIDW", new DateTime(2025, 11, 21, 10, 0, 0, DateTimeKind.Utc)),
        F(3, "EIDW", "EKCH", new DateTime(2026, 3, 1, 10, 0, 0, DateTimeKind.Utc), type: "A359"),
        F(4, "EKCH", "EGKK", new DateTime(2026, 11, 10, 10, 0, 0, DateTimeKind.Utc)),
    };

    [Fact]
    public void Passport_counts_airports_and_countries_with_the_first_visit()
    {
        var airports = FsaPassport.Airports(History);
        Assert.Equal(new[] { "EGLL", "EKCH", "EIDW", "EGKK" }, airports.Select(a => a.Key));
        Assert.Equal(3, airports.Single(a => a.Key == "EKCH").Flights);
        var countries = FsaPassport.Countries(History, Country);
        Assert.Equal(3, countries.Count);
        Assert.Equal(new[] { "EGLL", "EGKK" }, countries.Single(c => c.Airports.Contains("EGLL")).Airports);
        var lines = FsaPassport.PassportLines(History, Country, Name);
        Assert.Equal("4 airports in 3 countries, since 20 November 2025.", lines[0]);
        Assert.Equal(4, lines.Count);
    }

    [Fact]
    public void A_new_airport_and_country_are_counted_and_new_pilots_hear_no_firsts()
    {
        var mine = F(5, "EKCH", "LPPT", Now);
        var news = FsaPassport.FlightNews(History.Append(mine).ToList(), mine, Country, Name);
        Assert.Contains("A new airport for you: LPPT, your 5th.", news);
        Assert.Contains(news, s => s.StartsWith("Your first time in ") && s.EndsWith("your 4th country."));
        // a pilot with too few flights: every flight would be a first, so none are said
        var newPilot = new List<FsaAirlineFlight> { History[0], mine };
        Assert.DoesNotContain(FsaPassport.FlightNews(newPilot, mine, Country, Name), s => s.StartsWith("A new airport"));
    }

    [Fact]
    public void Back_in_a_type_after_two_months_and_hours_on_a_type()
    {
        var mine = F(5, "EKCH", "EGLL", Now, type: "A359", hours: 9);   // the only other A350 flight was in March
        var news = FsaPassport.FlightNews(History.Append(mine).ToList(), mine, Country, Name);
        Assert.Contains("Back in the A359 after 9 months.", news);
        Assert.Contains("Milestone: 10 hours on the A359!", news);
        var first = F(6, "EKCH", "EGLL", Now, type: "B77W");
        Assert.Contains("Your first flight in the B77W.", FsaPassport.FlightNews(History.Append(first).ToList(), first, Country, Name));
    }

    [Fact]
    public void An_anniversary_is_said_once_on_the_first_flight_after_it()
    {
        // first flight 20 November 2025; the last before this one was 10 November 2026, so this is the first after
        var mine = F(5, "EGKK", "EKCH", Now);
        var news = FsaPassport.FlightNews(History.Append(mine).ToList(), mine, Country, Name);
        Assert.Contains("One year with the airline: your first flight was on 20 November 2025.", news);
        var later = F(6, "EKCH", "EGLL", Now.AddDays(1));
        Assert.DoesNotContain(FsaPassport.FlightNews(History.Append(mine).Append(later).ToList(), later, Country, Name), s => s.Contains("with the airline:"));
    }

    [Fact]
    public void Passenger_milestones_are_crossed_by_this_flight_only()
    {
        var many = History.Select(f => f with { Passengers = 2_490 }).ToList();   // 9,960 before
        var mine = F(5, "EKCH", "EGLL", Now, pax: 100);
        Assert.Contains("Milestone: 10,000 passengers carried with the airline!", FsaPassport.FlightNews(many.Append(mine).ToList(), mine, Country, Name));
    }

    [Fact]
    public void Type_lines_put_the_most_hours_first()
    {
        var lines = FsaPassport.TypeLines(History, Now);
        Assert.StartsWith("B752: ", lines[0]);
        Assert.Contains("3 flights", lines[0]);
        Assert.EndsWith("last flown 9 months ago.", lines[1]);
    }

    [Theory]
    [InlineData(1, "1st")] [InlineData(2, "2nd")] [InlineData(3, "3rd")] [InlineData(11, "11th")] [InlineData(12, "12th")]
    [InlineData(13, "13th")] [InlineData(21, "21st")] [InlineData(112, "112th")] [InlineData(1001, "1,001st")]
    public void Ordinals(int n, string expected) => Assert.Equal(expected, FsaPassport.Ordinal(n));

    // ------------------------------------------------------------------ VATSIM ATC

    private const string Feed = """
        {"controllers":[
          {"callsign":"EGLL_N_TWR","facility":4},
          {"callsign":"EGLL_GND","facility":3},
          {"callsign":"EGLL_DEL","facility":2},
          {"callsign":"JFK_TWR","facility":4},
          {"callsign":"LON_S_CTR","facility":6},
          {"callsign":"EKCH_APP","facility":5},
          {"callsign":"EDDF_TWR","facility":0},
          {"callsign":"EGKK_SUP","facility":4},
          {"callsign":"ZZZ_TWR","facility":4}
        ],"atis":[{"callsign":"EGLL_ATIS"}]}
        """;

    private static bool IsAirport(string icao) => icao is "EGLL" or "KJFK" or "EKCH" or "EDDF" or "EGKK";

    [Fact]
    public void Airport_controllers_are_found_by_callsign_and_centres_observers_and_atis_are_not()
    {
        using var doc = JsonDocument.Parse(Feed);
        var atc = VatsimAtc.Parse(doc.RootElement, IsAirport);
        Assert.Equal(new[] { "EGLL", "EKCH", "KJFK" }, atc.Keys.OrderBy(k => k));
        Assert.Equal("delivery, ground and tower", atc["EGLL"].Words);
        Assert.Equal("tower", atc["KJFK"].Words);           // JFK_TWR, the three-letter US form
        Assert.Equal("approach", atc["EKCH"].Words);
        Assert.False(atc.ContainsKey("EDDF"));                // an observer
        Assert.False(atc.ContainsKey("EGKK"));                // a supervisor
    }

    // a made-up map: a "London" centre over a square of England, split into a south sector; an approach area round
    // Heathrow and London City; a region-wide controller made of London and Scottish
    private const string Vatspy = """
        [Airports]
        EGLL|London Heathrow|51.4775|-0.461389|LHR|EGTT|0
        EGLC|London City|51.505278|0.055278|LCY|EGTT|0
        EGPH|Edinburgh|55.95|-3.3725|EDI|EGPX|0
        EKCH|Copenhagen-Kastrup|55.617917|12.655972|CPH|EKDK|0
        [FIRs]
        EGTT|London|LON|EGTT
        EGTT-S|London ACC (South) - London|LON_S|EGTT-S
        EGPX|Scottish|SCO|EGPX
        [UIRs]
        EURW|Europe West|EGTT,EGPX
        """;
    private const string Firs = """
        {"features":[
          {"properties":{"id":"EGTT"},"geometry":{"type":"Polygon","coordinates":[[[-6,50],[2,50],[2,55],[-6,55],[-6,50]]]}},
          {"properties":{"id":"EGTT-S"},"geometry":{"type":"Polygon","coordinates":[[[-6,50],[2,50],[2,52],[-6,52],[-6,50]]]}},
          {"properties":{"id":"EGPX"},"geometry":{"type":"MultiPolygon","coordinates":[[[[-8,55],[0,55],[0,61],[-8,61],[-8,55]]]]}}
        ]}
        """;
    private const string Tracons = """
        {"features":[
          {"properties":{"id":"THAMES","prefix":["THAMES","LTC"],"name":"Thames Director"},"geometry":{"type":"Polygon","coordinates":[[[-1,51.2],[0.5,51.2],[0.5,51.8],[-1,51.8],[-1,51.2]]]}}
        ]}
        """;
    private static readonly VatsimMapData Map = VatsimMapData.Parse(Vatspy, Firs, Tracons);

    private static VatsimAtcNow AtcWith(params string[] callsigns)
    {
        string feed = "{\"controllers\":[" + string.Join(",", callsigns.Select(c => $"{{\"callsign\":\"{c}\",\"facility\":5}}")) + "]}";
        using var doc = JsonDocument.Parse(feed);
        return VatsimAtcNow.Build(doc.RootElement.Clone(), Map, icao => Map.Airports.ContainsKey(icao), null);
    }

    [Fact]
    public void A_centre_covers_the_airports_under_its_sector()
    {
        var atc = AtcWith("LON_S_CTR");
        Assert.Equal(new[] { "London Control" }, atc.At("EGLL")!.Above);   // the south sector takes in Heathrow (51.5 N)
        Assert.Null(atc.At("EGPH"));                                          // Edinburgh is not under it
        Assert.Equal("No controller at EGLL, but London Control is covering it from above on VATSIM.", VatsimAtc.Line(atc, "EGLL", Name));
        Assert.Equal("No ATC on VATSIM covering EGPH right now.", VatsimAtc.Line(atc, "EGPH", Name));
    }

    [Fact]
    public void An_approach_area_covers_its_airports_and_a_tower_keeps_its_own_words()
    {
        var atc = AtcWith("EGLL_TWR", "THAMES_APP", "LON_CTR");
        Assert.Equal("tower, with Thames Director and London Control above", atc.At("EGLL")!.Words);
        Assert.Equal("Thames Director and London Control from above", atc.At("EGLC")!.Words);
        Assert.Equal("Tower online on VATSIM at EGLL, with Thames Director and London Control above.", VatsimAtc.Line(atc, "EGLL", Name));
    }

    [Fact]
    public void A_region_wide_controller_covers_every_centre_it_is_made_of()
    {
        var atc = AtcWith("EURW_FSS");
        Assert.Equal(new[] { "Europe West" }, atc.At("EGPH")!.Above);
        Assert.Equal(new[] { "Europe West" }, atc.At("EGLL")!.Above);
        Assert.Null(atc.At("EKCH"));
    }

    [Fact]
    public void Without_the_map_data_a_missing_tower_is_not_called_no_atc()
    {
        using var doc = JsonDocument.Parse(Feed);
        var atc = VatsimAtcNow.Build(doc.RootElement.Clone(), null, IsAirport, null);
        Assert.Equal("Delivery, ground and tower online on VATSIM at EGLL.", VatsimAtc.Line(atc, "EGLL", Name));
        Assert.Equal("No tower, ground or approach online on VATSIM at EGKK; a centre may still be covering it.", VatsimAtc.Line(atc, "EGKK", Name));
    }

    [Fact]
    public void Prefixes_run_longest_first() => Assert.Equal(new[] { "NY_CAM", "NY" }, VatsimAtcNow.Prefixes("NY_CAM"));
}
