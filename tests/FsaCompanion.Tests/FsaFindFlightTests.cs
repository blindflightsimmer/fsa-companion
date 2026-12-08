using FsaCompanion.Services;
using Xunit;

namespace FsaCompanion.Tests;

public class FsaFindFlightTests
{
    [Theory]
    [InlineData("", null)]
    [InlineData("Any airport", null)]
    [InlineData("Any destination", null)]
    [InlineData("My airport (EIDW)", "EIDW")]
    [InlineData(" klax ", "KLAX")]
    public void A_box_means_an_airport_or_any(string text, string? expected) =>
        Assert.Equal(expected, FsaFindFlight.Airport(text, "eidw"));

    [Fact]
    public void My_airport_with_no_known_position_is_any() => Assert.Null(FsaFindFlight.Airport("My airport (EIDW)", null));

    [Fact]
    public void Flights_found_say_how_many_and_that_a_charter_is_there_too() =>
        Assert.Equal("3 scheduled flights from EIDW to KLAX that you can book now. Press Enter on one to book it, or book a charter.",
            FsaFindFlight.Status(3, "EIDW", "KLAX", true, true, true));

    [Fact]
    public void No_flight_between_two_airports_offers_the_charter_and_the_new_route()
    {
        Assert.Equal("The airline has no scheduled flight from EIDW to EFRO. Book a charter, or add it to the airline schedule.",
            FsaFindFlight.Status(0, "EIDW", "EFRO", false, false, true));
        Assert.Equal("The airline has no scheduled flight to EFRO. Book a charter.", FsaFindFlight.Status(0, null, "EFRO", false, false, false));
    }

    [Fact]
    public void A_flight_hidden_by_the_filters_is_not_called_missing() =>
        Assert.Equal("The airline flies from EIDW to KLAX, but no flight matches the filters or can be booked now. Change the filters, or book a charter.",
            FsaFindFlight.Status(0, "EIDW", "KLAX", true, true, true));

    [Fact]
    public void Nothing_found_with_no_destination_asks_for_one() =>
        Assert.Equal("No scheduled flight from EIDW matches. Change the filters, or type a destination in To for a charter.",
            FsaFindFlight.Status(0, "EIDW", null, false, false, true));
}
