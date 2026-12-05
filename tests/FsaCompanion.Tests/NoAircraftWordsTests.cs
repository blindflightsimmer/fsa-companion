using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>Why no aircraft is offered for a flight: BVI0367 from EGNX on 2026-12-05 allows the 737-800 only, and the
/// airport held other aircraft, so "No aircraft is available" on its own read as a fault.</summary>
public class NoAircraftWordsTests
{
    private static FsaRoute Route(string types) => new(18265717, "BVI0367", "EGNX", "", "GCLP", "", 930, 1335, 16, "------7", 260, 0, 159120, types);

    private static FsaAircraft Ac(int id, int typeId, string maker, string type, string at, string status = "Free For Booking") =>
        new(id, "", $"R{id}", "", at, 100, 0, 0, 0, null, typeId) { Manufacturer = maker, TypeName = type, StatusText = status };

    private static readonly List<FsaAircraft> Fleet =
    [
        Ac(159120, 8, "Boeing", "737-800", "LOWW", "Booked"),
        Ac(168819, 28, "McDonnell Douglas", "MD-11", "EGNX"),
        Ac(172732, 847, "Airbus", "A320neo", "EGNX"),
        Ac(1, 847, "Airbus", "A320neo", "EGNX"),
        Ac(2, 65, "Cessna", "182", "EGNX", "Booked"),
    ];

    [Fact]
    public void A_type_limited_flight_names_its_type_and_what_stands_there()
    {
        string s = FsaFlyNext.NoAircraftWords(Route("8"), "EGNX", Fleet, id => id == 8 ? "Boeing 737-800" : null);
        Assert.Equal("BVI0367 is only flown with the Boeing 737-800, and none is free at EGNX. " +
                     "The aircraft free there, McDonnell Douglas MD-11 or Airbus A320neo, cannot fly it.", s);
    }

    [Fact]
    public void The_type_name_falls_back_to_the_fleet_then_to_plain_words()
    {
        Assert.StartsWith("BVI0367 is only flown with the Boeing 737-800,", FsaFlyNext.NoAircraftWords(Route("8"), "EGNX", Fleet));
        Assert.StartsWith("BVI0367 is only flown with certain aircraft types,", FsaFlyNext.NoAircraftWords(Route("8,999"), "EGNX", Fleet));
    }

    [Fact]
    public void A_flight_open_to_every_type_keeps_the_plain_sentence()
    {
        Assert.Equal("No aircraft is free at EGNX for BVI0367.", FsaFlyNext.NoAircraftWords(Route("-1"), "EGNX", Fleet));
        Assert.Equal("No aircraft is free at EGNX for BVI0367.", FsaFlyNext.NoAircraftWords(Route(""), "EGNX", null));
    }
}
