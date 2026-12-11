using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class VatsimBookingsTests
{
    private const string Json = """
    [
     {"id":1,"cid":100,"type":"booking","callsign":"EGLL_N_TWR","start":"2026-12-11 18:00:00","end":"2026-12-11 21:00:00","division":"GBR","subdivision":null},
     {"id":2,"cid":101,"type":"booking","callsign":"EGLL_F_APP","start":"2026-12-11 18:00:00","end":"2026-12-11 22:00:00","division":"GBR","subdivision":null},
     {"id":3,"cid":102,"type":"exam","callsign":"EGLL_1_GND","start":"2026-12-11 19:00:00","end":"2026-12-11 20:30:00","division":"GBR","subdivision":null},
     {"id":4,"cid":1551156,"type":"booking","callsign":"JFK_TWR","start":"2026-12-10 23:00:00","end":"2026-12-11 03:00:00","division":"USA","subdivision":"ZNY"},
     {"id":5,"cid":103,"type":"booking","callsign":"LON_S_CTR","start":"2026-12-11 18:00:00","end":"2026-12-11 21:00:00","division":"GBR","subdivision":null},
     {"id":6,"cid":104,"type":"training","callsign":"EGLL_S_TWR","start":"2026-12-11 21:00:00","end":"2026-12-11 23:00:00","division":"GBR","subdivision":null},
     {"id":7,"cid":105,"type":"booking","callsign":"EGLL_DEL","start":"not a time","end":"2026-12-11 23:00:00"},
     {"id":8,"cid":106,"type":"booking","callsign":"EGLL_S_TWR","start":"2026-12-11 20:00:00","end":"2026-12-11 22:30:00","division":"GBR","subdivision":null},
     {"id":9,"cid":107,"type":"booking","start":"2026-12-11 20:00:00","end":"2026-12-11 22:30:00"}
    ]
    """;

    private static DateTime At(int day, int hour, int minute = 0) => new(2026, 12, day, hour, minute, 0, DateTimeKind.Utc);

    [Fact]
    public void Bookings_are_read_with_their_times_as_UTC_and_unreadable_ones_left_out()
    {
        var all = VatsimBookings.Parse(Json);
        Assert.Equal(new[] { 4, 2, 1, 5, 3, 8, 6 }, all.Select(b => b.Id));   // earliest first, then by callsign
        var jfk = all.First(b => b.Id == 4);
        Assert.Equal(At(10, 23), jfk.StartUtc);
        Assert.Equal(DateTimeKind.Utc, jfk.StartUtc.Kind);
        Assert.Equal(At(11, 3), jfk.EndUtc);
        Assert.Equal(("JFK_TWR", "booking", "USA", "ZNY"), (jfk.Callsign, jfk.Type, jfk.Division, jfk.Subdivision));
        Assert.Equal("", all.First(b => b.Id == 1).Subdivision);
        Assert.True(all.First(b => b.Id == 3).IsTrainee);
        Assert.True(all.First(b => b.Id == 6).IsTrainee);
        Assert.False(jfk.IsTrainee);
        Assert.Empty(VatsimBookings.Parse("{\"error\":\"down\"}"));
    }

    [Fact]
    public void An_airports_bookings_are_those_of_its_own_positions_that_overlap_the_window()
    {
        var all = VatsimBookings.Parse(Json);
        // the centre is nobody's own position; the booking starting as the window ends does not overlap
        Assert.Equal(new[] { 2, 1, 3, 8 }, VatsimBookings.ForAirport(all, "EGLL", At(11, 19, 30), At(11, 21)).Select(b => b.Id));
        Assert.Equal(new[] { 8, 6 }, VatsimBookings.ForAirport(all, "egll", At(11, 22, 15), At(11, 23, 30)).Select(b => b.Id));
        // the booking ending as the window starts does not overlap either
        Assert.Equal(new[] { 6 }, VatsimBookings.ForAirport(all, "EGLL", At(11, 22, 30), At(11, 23, 30)).Select(b => b.Id));
        Assert.Empty(VatsimBookings.ForAirport(all, "EGLL", At(12, 6), At(12, 8)));
        Assert.Empty(VatsimBookings.ForAirport(all, "EGKK", At(11, 19), At(11, 21)));
    }

    [Fact]
    public void A_three_letter_American_callsign_is_its_K_airport()
    {
        var all = VatsimBookings.Parse(Json);
        Assert.Equal(new[] { 4 }, VatsimBookings.ForAirport(all, "KJFK", At(11, 0), At(11, 1)).Select(b => b.Id));
        Assert.Equal(new[] { 4 }, VatsimBookings.ForAirport(all, "KJFK", At(11, 0), At(11, 1), icao => icao == "KJFK").Select(b => b.Id));
        // told which airports exist, JFK is KJFK and so not a Canadian CJFK
        Assert.Empty(VatsimBookings.ForAirport(all, "CJFK", At(11, 0), At(11, 1), icao => icao == "KJFK"));
        Assert.True(VatsimBookings.IsAt("HNL_TWR", "PHNL"));
        Assert.True(VatsimBookings.IsAt("YYZ_GND", "CYYZ"));
        Assert.False(VatsimBookings.IsAt("JFK_TWR", "EJFK"));    // only K, C and P airports are called by three letters
        Assert.False(VatsimBookings.IsAt("JFK_TWR", "KLGA"));
        Assert.False(VatsimBookings.IsAt("NY_CTR", "KJFK"));
        Assert.False(VatsimBookings.IsAt("EGLL_ATIS", "EGLL"));
    }

    [Fact]
    public void The_bookings_are_worded_from_the_ground_up_with_a_trainee_said_as_one()
    {
        var all = VatsimBookings.Parse(Json);
        Assert.Equal("Booked for your arrival: Tower from 18:00 to 21:00 UTC, Approach from 18:00 to 22:00 UTC.",
            VatsimBookings.Words(all.Where(b => b.Id is 1 or 2)));
        // two tower bookings that overlap read as one
        Assert.Equal("Booked for your arrival: Ground, a trainee under examination, from 19:00 to 20:30 UTC, Tower from 18:00 to 22:30 UTC, Approach from 18:00 to 22:00 UTC.",
            VatsimBookings.Words(VatsimBookings.ForAirport(all, "EGLL", At(11, 19, 30), At(11, 21))));
        Assert.Equal("Booked for your departure: Tower from 20:00 to 22:30 UTC, Tower, a trainee in training, from 21:00 to 23:00 UTC.",
            VatsimBookings.Words(VatsimBookings.ForAirport(all, "EGLL", At(11, 22, 15), At(11, 23, 30)), "your departure"));
        Assert.Equal("Booked for your arrival: Tower from 23:00 to 03:00 UTC.", VatsimBookings.Words(all.Where(b => b.Id == 4)));
    }

    [Fact]
    public void Nothing_booked_is_said_as_no_bookings_listed_and_never_as_no_ATC_expected()
    {
        string words = VatsimBookings.Words(Array.Empty<VatsimBooking>());
        Assert.Equal("No controller bookings listed.", words);
        Assert.DoesNotContain("expected", words, StringComparison.OrdinalIgnoreCase);
        // a centre alone is not the airport's booking
        Assert.Equal("No controller bookings listed.", VatsimBookings.Words(VatsimBookings.Parse(Json).Where(b => b.Id == 5)));
    }

    [Fact]
    public void A_kept_answer_stands_in_for_half_an_hour_after_a_failed_read()
    {
        var read = At(11, 12);
        Assert.True(VatsimBookings.StillUsable(read, read.AddMinutes(30)));
        Assert.False(VatsimBookings.StillUsable(read, read.AddMinutes(31)));
    }
}
