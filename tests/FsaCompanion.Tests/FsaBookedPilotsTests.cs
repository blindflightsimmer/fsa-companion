using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>Who booked the hangar flights: the airline page's pilot list, a profile's booked-flight box (both shaped
/// exactly as captured from the website on 2026-12-03, names changed), and the matching.</summary>
public class FsaBookedPilotsTests
{
    internal const string PilotTable =
        "<table class='table_filled_sm' id=\"tablePilots\"><tr><th >Pilot ID</th><th >Name</th><th >VA Rank</th><th >Location</th><th >Last Active</th><th ></th><th ></th><th ></th></tr>" +
        "<tr><td  >BVI101</td><td  >Ann Example</td><td  >CEO</td><td  >Kastrup</td><td  >Dec 03, 08:34</td><td title='Flight booked PLATINUM Account' width='1'  ><nobr><i class='fa fa-circle red'  title = 'Flight booked' ></i><i class='fa Fa-Star-O'  title = 'platinum' ></i></nobr></td><td  ><a href='index.php?status=profile&status2=logged&va=47011&p=107385'><i class='fa fa-info-circle'  title = 'info' ></i></a></td><td  ><a title='send message' href='index.php?status=msg_send&p=107385&status2=logged&va=47011&id=107385'><i class='fa fa-envelope-o'  title = 'pm' ></i></a></td></tr>" +
        "<tr><td  >BVI106</td><td  >bob sample</td><td  >Manager</td><td  >Douala</td><td  >Dec 03, 07:10</td><td title='Flight booked' width='1'  ><nobr><i class='fa fa-circle red'  title = 'Flight booked' ></i></nobr></td><td  ><a href='index.php?status=profile&status2=logged&va=47011&p=107418'><i class='fa fa-info-circle'  title = 'info' ></i></a></td><td  ><a title='send message' href='index.php?status=msg_send&p=107385&status2=logged&va=47011&id=107418'><i class='fa fa-envelope-o'  title = 'pm' ></i></a></td></tr>" +
        "<tr><td  >BVI107</td><td  >Cara Test</td><td  >Manager</td><td  >Ibiza</td><td  >Dec 02, 22:25</td><td title='Hanging around GOLD Account' width='1'  ><nobr><i class='fa fa-circle green'  title = 'Hanging around' ></i><i class='fa Fa-Star orange'  title = 'gold' ></i></nobr></td><td  ><a href='index.php?status=profile&status2=logged&va=47011&p=107419'><i class='fa fa-info-circle'  title = 'info' ></i></a></td><td  ></td></tr>" +
        "</table>";

    internal const string Profile =
        "<tr>\n            <td>Location</td>\n            <td><a href='index.php?status=db_apt_info&apt=FKKD&status2=logged&va=47011&p=107418'>Douala<br>Douala/FKKD</a></td>\n        </tr>\n" +
        "<p align='right'>\n<i align='right'>Settings:</i> UTC | lbs | en</p>\n<h3>Booked flight</h3>\n<table class=\"flightpass\">\n<tr>\n<td>\n<td colspan=\"2\">\n<td>\n<td width=\"100\">\n<span>In Hangar</span>\n<td>\n</tr>\n" +
        "<tr>\n<td width=\"90\">CHARTER<td width=\"65\">02Dec<td width=\"75\">19.04<td width=\"70\">B752<td colspan=\"2\">BVI virtual</tr>\n<tr>\n<td colspan=\"2\">Douala<td colspan=\"2\">Entebbe</tr>\n<tr>\n<td>&nbsp;</tr>\n</table>\n" +
        "<a href='index.php?status=book_flight&status2=logged&status2=logged&va=47011&p=107418'>Briefing Document</a>\n<h3>\n    Flight Activity</h3>";

    [Fact]
    public void Pilot_list_gives_each_pilot_and_their_mark()
    {
        var pilots = FsaBookedPilots.ParsePilotList(PilotTable)!;
        Assert.Equal(3, pilots.Count);
        Assert.Equal(new FsaPilotState(107418, "BVI106", "bob sample", "Douala", "Flight booked") { Rank = "Manager", LastActive = "Dec 03, 07:10" }, pilots[1]);
        Assert.True(pilots[0].HasBooked);   // "Flight booked PLATINUM Account"
        Assert.False(pilots[2].HasBooked);
    }

    [Fact]
    public void A_page_without_the_pilot_list_is_null_not_empty() =>
        Assert.Null(FsaBookedPilots.ParsePilotList("<html><body>Please sign in</body></html>"));

    [Fact]
    public void Profile_gives_the_booked_flight_and_the_pilots_airport()
    {
        var b = FsaBookedPilots.ParseProfileBooking(107418, Profile)!;
        Assert.Equal(new FsaProfileBooking(107418, "CHARTER", "B752", "Douala", "Entebbe", "FKKD") { DepTime = "1904" }, b);
    }

    [Fact]
    public void The_hangar_list_is_the_bookings_by_departure_time()
    {
        var rows = FsaBookedPilots.Rows(new[] { FsaBookedPilots.ParseProfileBooking(107418, Profile)!,
            new FsaProfileBooking(1, "BVI2872", "B752", "Copenhagen", "Vienna", "EKCH") { DepTime = "0930" } });
        Assert.Equal(new[] { "BVI2872", "CHARTER" }, rows.Select(r => r.Number));
        Assert.Equal("CHARTER, Douala to Entebbe, scheduled 19:04 UTC, in the hangar (not started yet)", FsaLiveFlights.BookedLine(rows[1]));
    }

    [Fact]
    public void Profile_without_a_booked_flight_is_null() =>
        Assert.Null(FsaBookedPilots.ParseProfileBooking(1, "<h3>Last 5 flights</h3><table><tr><td>EKCH</td></tr></table>"));

    private static FsaAircraft Ac(int id, string icao, string reg, string at, string status) =>
        new(id, icao, reg, "", at, 100, 0, 0, status == "Booked" ? 3 : 0, null) { StatusText = status };

    private static readonly Dictionary<int, string> Names = new() { [1] = "Ann Example", [2] = "bob sample", [3] = "Cara Test" };

    [Fact]
    public void A_booked_flight_is_named_with_the_one_booked_aircraft_of_its_type_there()
    {
        var rows = new[] { new FsaBookedLive("CHARTER", "Douala", "Entebbe", "1904", "2200") };
        var bookings = new[] { new FsaProfileBooking(2, "CHARTER", "B752", "Douala", "Entebbe", "FKKD") };
        var fleet = new[] { Ac(10, "B752", "N752AA", "FKKD", "Booked"), Ac(11, "B752", "N752BB", "FKKD", "Free For Booking"), Ac(12, "B752", "N752CC", "EKCH", "Booked") };
        var by = FsaBookedPilots.Match(rows, bookings, Names, fleet)[FsaBookedPilots.Key(rows[0])];
        Assert.Equal(new FsaBookedBy("bob sample", "B752", "N752AA") { PilotId = 2 }, by);
        Assert.Equal("CHARTER, Douala to Entebbe, scheduled 19:04 UTC, booked by bob sample, 757-200 N752AA, in the hangar (not started yet)",
            FsaLiveFlights.BookedLine(rows[0], by, _ => "757-200"));
    }

    [Fact]
    public void Two_booked_aircraft_of_the_type_there_give_the_type_only()
    {
        var rows = new[] { new FsaBookedLive("BVI0805", "Memphis", "Toronto", "0930", "1120") };
        var bookings = new[] { new FsaProfileBooking(2, "BVI0805", "A320", "Memphis", "Toronto", "KMEM") };
        var fleet = new[] { Ac(10, "A320", "N1", "KMEM", "Booked"), Ac(11, "A320", "N2", "KMEM", "Booked") };
        Assert.Equal("", FsaBookedPilots.Match(rows, bookings, Names, fleet)[FsaBookedPilots.Key(rows[0])].Registration);
    }

    [Fact]
    public void Two_profiles_matching_one_flight_name_nobody()
    {
        var rows = new[] { new FsaBookedLive("CHARTER", "Douala", "Entebbe", "1904", "2200") };
        var bookings = new[] { new FsaProfileBooking(2, "CHARTER", "B752", "Douala", "Entebbe", "FKKD"), new FsaProfileBooking(3, "CHARTER", "A320", "Douala", "Entebbe", "FKKD") };
        Assert.Empty(FsaBookedPilots.Match(rows, bookings, Names, null));
    }

    [Fact]
    public void The_pilots_own_booking_is_named_you_with_their_aircraft()
    {
        var rows = new[] { new FsaBookedLive("BVI2872", "Copenhagen", "Vienna", "1330", "1530"), new FsaBookedLive("CHARTER", "Douala", "Entebbe", "1904", "2200") };
        var bookings = new[] { new FsaProfileBooking(1, "BVI2872", "B752", "Copenhagen", "Vienna", "EKCH"), new FsaProfileBooking(2, "CHARTER", "B752", "Douala", "Entebbe", "FKKD") };
        var fleet = new[] { Ac(20, "B752", "OY-ABC", "EKCH", "Booked"), Ac(10, "B752", "N752AA", "FKKD", "Booked") };
        var by = FsaBookedPilots.Match(rows, bookings, Names, fleet, ownPilotId: 1, ownAircraftId: 20, ownRegistration: "OY-ABC");
        Assert.True(by[FsaBookedPilots.Key(rows[0])].Mine);
        Assert.StartsWith("BVI2872, Copenhagen to Vienna, scheduled 13:30 UTC, booked by you, B752 OY-ABC",
            FsaLiveFlights.BookedLine(rows[0], by[FsaBookedPilots.Key(rows[0])]));
        Assert.Equal("N752AA", by[FsaBookedPilots.Key(rows[1])].Registration);
    }

    [Fact]
    public void A_stale_fleet_list_without_the_aircraft_booked_gives_the_type_only()
    {
        var rows = new[] { new FsaBookedLive("CHARTER", "Douala", "Entebbe", "1904", "2200") };
        var bookings = new[] { new FsaProfileBooking(2, "CHARTER", "B752", "Douala", "Entebbe", "FKKD") };
        var fleet = new[] { Ac(10, "B752", "N752AA", "FKKD", "Free For Booking") };
        var by = FsaBookedPilots.Match(rows, bookings, Names, fleet)[FsaBookedPilots.Key(rows[0])];
        Assert.Equal(("bob sample", "B752", ""), (by.Pilot, by.AircraftType, by.Registration));
    }
}

/// <summary>The Airline tab's Pilots list.</summary>
public class FsaPilotListTests
{
    private static readonly DateTime Now = new(2026, 12, 3, 9, 0, 0, DateTimeKind.Utc);

    private static FsaPilotState P(int id, string name, string rank, string at, string state, string last) =>
        new(id, "BVI" + id, name, at, state) { Rank = rank, LastActive = last };

    [Fact]
    public void Flying_first_then_booked_then_most_recently_active()
    {
        var pilots = new[]
        {
            P(1, "Ann Example", "CEO", "Kastrup", "Hanging around GOLD Account", "Dec 03, 08:34"),
            P(2, "bob sample", "Manager", "Douala", "Flight booked PLATINUM Account", "Dec 03, 07:10"),
            P(3, "Cara Test", "Trainee", "Ibiza", "Hanging around", "08 Jul 2026"),
            P(4, "Dan Demo", "Captain", "", "Enroute", "Dec 03, 08:50"),
            P(5, "Eve Echo", "Captain", "Heathrow", "Hanging around", "Dec 02, 22:25"),
        };
        var lines = FsaPilotList.Lines(pilots, 1, Now,
            p => p.Name == "Dan Demo" ? "BVI0805, Memphis to Toronto, 757-200" : null,
            p => p.PilotId == 2 ? "CHARTER, Douala to Entebbe, 757-200 N752AA" : null);
        Assert.Equal(new[]
        {
            "Dan Demo, Captain, flying BVI0805, Memphis to Toronto, 757-200, last active Dec 03, 08:50",
            "bob sample, Manager, booked CHARTER, Douala to Entebbe, 757-200 N752AA, at Douala, last active Dec 03, 07:10",
            "Ann Example (you), CEO, on the ground, at Kastrup, last active Dec 03, 08:34",
            "Eve Echo, Captain, on the ground, at Heathrow, last active Dec 02, 22:25",
            "Cara Test, Trainee, on the ground, at Ibiza, last active 08 Jul 2026",
        }, lines);
    }

    [Fact]
    public void A_date_without_a_year_in_the_future_is_last_years()
    {
        Assert.Equal(new DateTime(2025, 12, 30, 10, 0, 0, DateTimeKind.Utc), FsaPilotList.LastActive("Dec 30, 10:00", new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(new DateTime(2026, 7, 8, 0, 0, 0, DateTimeKind.Utc), FsaPilotList.LastActive("08 Jul 2026", Now));
        Assert.Null(FsaPilotList.LastActive("", Now));
    }

    [Fact]
    public void A_booked_pilot_whose_flight_was_not_matched_still_says_flight_booked() =>
        Assert.Equal("bob sample, Manager, flight booked, at Douala, last active Dec 03, 07:10",
            FsaPilotList.Lines(new[] { P(2, "bob sample", "Manager", "Douala", "Flight booked", "Dec 03, 07:10") }, 0, Now, _ => null, _ => null).Single());
}
