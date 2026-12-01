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

    [Fact]
    public void The_booking_line_notifies_rather_than_warns()
    {
        using var doc = JsonDocument.Parse(Feed);
        var atc = VatsimAtc.Parse(doc.RootElement, IsAirport);
        Assert.Equal("Delivery, ground and tower online on VATSIM at EGLL.", VatsimAtc.Line(atc, "EGLL", Name));
        Assert.Equal("No tower, ground or approach online on VATSIM at EGKK right now.", VatsimAtc.Line(atc, "EGKK", Name));
    }
}
