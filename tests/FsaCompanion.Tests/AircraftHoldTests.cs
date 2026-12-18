using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>The Place on hold page, as read live 2026-12-18 (D-FIBB free and then held, EI-RER mothballed).</summary>
public class AircraftHoldTests
{
    private const string FreePage = """
        <div id="MainText"><h1>Place aircraft on hold</h1><table><tr><td>Aircraft</td></tr><tr><td>Registration<td>D-FIBB</tr></table>
        <form method=post><input type='submit' value='Confirm to place aircraft on hold' name='confirm_hold'>}'</form>
        <a href='index.php?status=aircraft_info&id=181196&status2=logged&va=47011&p=107385'>back</a></div><a href='logout'>Logout</a>
        """;

    private const string HeldPage = """
        <div id="MainText"><h1>Place aircraft on hold</h1><table><tr><td>Registration<td>EI-RER</tr></table>
        The aircraft status marks its as unavailable, reasons can include booked by another pilot, in maintenance or transferring.
        <a href='index.php?status=aircraft_info&id=3205&status2=logged&va=47011&p=107385'>back</a></div><a href='logout'>Logout</a>
        """;

    private const string ReleasePage = """
        <div id="MainText"><h1>Place aircraft on hold</h1><table><tr><td>Registration<td>D-FIBB</tr></table>
        <form method=post><input type='submit' value='Confirm to release aircraft hold' name='confirm_release'>}'</form></div><a href='logout'>Logout</a>
        """;

    [Fact]
    public void A_free_aircraft_page_offers_the_hold() => Assert.Equal(FsaHoldOffer.Hold, FsaAircraftHoldParser.Offer(FreePage));

    [Fact]
    public void A_held_aircraft_page_offers_the_release() => Assert.Equal(FsaHoldOffer.Release, FsaAircraftHoldParser.Offer(ReleasePage));

    [Fact]
    public void A_mothballed_aircraft_page_offers_nothing_and_says_why()
    {
        Assert.Equal(FsaHoldOffer.None, FsaAircraftHoldParser.Offer(HeldPage));
        Assert.Contains("mothballed", FsaAircraftHoldParser.Refusal(HeldPage));
    }

    private static FsaAircraft Plane(string status, int code = 0) =>
        new(1, "C208", "D-FIBB", "", "EGSS", 95, 1, 500, code, null) { StatusText = status };

    [Fact]
    public void On_hold_is_its_own_status_not_mothballed()
    {
        Assert.True(FsaAircraftHoldParser.IsOnHold(Plane("On Hold")));
        Assert.False(FsaAircraftHoldParser.IsOnHold(Plane("Mothballed")));
        Assert.False(FsaAircraftHoldParser.IsOnHold(Plane("", 8)));
        Assert.False(FsaAircraftHoldParser.IsOnHold(Plane("Free For Booking")));
        Assert.False(Plane("On Hold").FreeForBooking);
    }
}
