using FsaCompanion.Forms;

namespace FsaCompanion.Tests;

public class ComboTypeAheadTests
{
    private static readonly string[] Airports = { "Anywhere", "At my airport (EGNX)", "EGLL", "EKCH", "LEBL", "LPFR", "LPPT" };

    [Theory]
    [InlineData("lp", "LPFR")]        // the first that starts with the letters
    [InlineData("lpp", "LPPT")]
    [InlineData("LPPT", "LPPT")]      // the whole code lands on it
    [InlineData("eg", "EGLL")]
    [InlineData("egnx", "At my airport (EGNX)")]   // no choice starts with it: a word inside one does
    [InlineData("a", "Anywhere")]
    public void Typed_letters_find_the_choice(string typed, string expected) =>
        Assert.Equal(expected, Airports[ComboTypeAhead.Find(Airports, typed)]);

    [Theory]
    [InlineData("zz")]
    [InlineData("")]
    [InlineData("gll")]   // the middle of a word is not a match
    public void No_match_is_minus_one(string typed) => Assert.Equal(-1, ComboTypeAhead.Find(Airports, typed));

    [Fact]
    public void The_same_letter_again_steps_through_the_choices_that_start_with_it()
    {
        // Airports: Anywhere(0), At my airport(1), EGLL(2), EKCH(3), LEBL(4), LPFR(5), LPPT(6)
        Assert.Equal(4, ComboTypeAhead.Next(Airports, "l", 0));    // the first L
        Assert.Equal(5, ComboTypeAhead.Next(Airports, "ll", 4));   // the next
        Assert.Equal(6, ComboTypeAhead.Next(Airports, "lll", 5));
        Assert.Equal(4, ComboTypeAhead.Next(Airports, "llll", 6)); // and round again
        Assert.Equal(5, ComboTypeAhead.Next(Airports, "l", 4));    // one letter on a choice that starts with it moves on
        Assert.Equal(3, ComboTypeAhead.Next(Airports, "e", 2));
        Assert.Equal(5, ComboTypeAhead.Next(Airports, "lp", 0));   // different letters are still a search
        Assert.Equal(-1, ComboTypeAhead.Next(Airports, "z", 0));
        Assert.Equal(1, ComboTypeAhead.Next(new[] { "All types", "BBJ", "Boeing 737" }, "bb", 0));   // a choice really starting BB wins
    }

    [Fact]
    public void A_word_inside_a_type_name_matches() =>
        Assert.Equal(1, ComboTypeAhead.Find(new[] { "All types", "Boeing 777-300ER", "Airbus A320" }, "777"));
}

public class LighterAircraftAndNoRoomTests
{
    private static FsaCompanion.Services.FsaReadyInputs Charter(double simZfw) =>
        new("A319", "Airbus A319-100", "A319", 0, "NZAA", 13000, 12562, simZfw, 58384, simZfw + 13000, 75500)
        { SimEmptyKg = 41721, ExpectedDowKg = 40800, MaxZeroFuelKg = 58500 };

    [Fact]
    public void A_lighter_aircraft_on_a_booking_at_the_maximum_is_told_it_may_fly()
    {
        var w = FsaCompanion.Services.FsaReadyCheck.Evaluate(Charter(53400));
        Assert.Single(w);
        Assert.Contains("lighter", w[0]);
        Assert.Contains("FS Airlines loaded this booking to the aircraft's maximum zero fuel weight (58,500 kg)", w[0]);
        // the "paid in full" claim was never measured and sat in a box headed "FS Airlines may not accept this"
        Assert.DoesNotContain("pays for the booked load", w[0]);
    }

    [Fact]
    public void A_lighter_aircraft_on_a_booking_well_under_the_maximum_gets_no_maximum_note()
    {
        var w = FsaCompanion.Services.FsaReadyCheck.Evaluate(Charter(53400) with { MaxZeroFuelKg = 62500 });
        Assert.DoesNotContain("loaded this booking to", w[0]);
        Assert.DoesNotContain("pays for the booked load", w[0]);
    }

    [Fact]
    public void An_aircraft_not_loaded_yet_or_a_booking_over_the_maximum_gets_no_maximum_note()
    {
        Assert.DoesNotContain("loaded this booking to", FsaCompanion.Services.FsaReadyCheck.Evaluate(Charter(41721))[0]);   // nothing on board
        Assert.DoesNotContain("loaded this booking to", FsaCompanion.Services.FsaReadyCheck.Evaluate(Charter(53400) with { MaxZeroFuelKg = 55000 })[0]);
    }

    [Fact]
    public void A_heavier_aircraft_gets_no_note() =>
        Assert.DoesNotContain("fly it lighter", FsaCompanion.Services.FsaReadyCheck.Evaluate(Charter(63400))[0]);

    [Fact]
    public void No_package_fits_says_why_and_what_to_do_on_a_charter()
    {
        string s = FsaCompanion.Services.FsaPayloadRoom.NoneFitWords("NTAA", 66, 58500, "SimBrief's A319", 58384, charter: true);
        Assert.Equal("No packages to NTAA fit: only 66 kg is left under the maximum zero fuel weight of 58,500 kg (SimBrief's A319), " +
                     "because the booking's own passengers and cargo already come to 58,384 kg. To carry packages on a charter, book it with less cargo.", s);
        Assert.DoesNotContain("charter", FsaCompanion.Services.FsaPayloadRoom.NoneFitWords("NTAA", 66, 58500, "", 58384, charter: false));
    }
}

public class PreBookingRoomTests
{
    [Fact]
    public void A_777_300ER_with_450_seats_has_room_for_about_23_tonnes()
    {
        // FS Airlines: MZFW 237,683, DOW 167,829; 450 seats x 102 kg, 9 crew x 85 kg; the log shows 23,189 kg filled
        double? room = FsaCompanion.Services.FsaPayloadRoom.PreBookingRoom(237683, 237682, 167829, 450, null);
        Assert.Equal(237682 - 167829 - 45900 - 765 - 250, room);
    }

    [Fact]
    public void The_lower_maximum_wins_and_a_plan_caps_it()
    {
        Assert.Equal(1000 - 250, FsaCompanion.Services.FsaPayloadRoom.PreBookingRoom(90000, 61000, 50000, 100, null) - (61000 - 50000 - 10200 - 170 - 1000));
        Assert.Equal(3000, FsaCompanion.Services.FsaPayloadRoom.PreBookingRoom(237683, null, 167829, 450, 3000));
        Assert.Equal(4000, FsaCompanion.Services.FsaPayloadRoom.PreBookingRoom(null, null, null, null, 4000.7));
        Assert.Null(FsaCompanion.Services.FsaPayloadRoom.PreBookingRoom(237683, null, null, 450, null));
    }
}

public class AircraftSeatsTests
{
    [Fact]
    public void The_layout_in_use_is_read_from_the_configurations_box()
    {
        const string box = "AircraftConfigCheck.capacity = 550;\n AircraftConfigCheck.first = 13;\n AircraftConfigCheck.business = 125;\n AircraftConfigCheck.economy = 248;";
        Assert.Equal((248, 125, 13), FsaCompanion.Services.FsaWebsite.ParseAircraftSeats(box));
        Assert.Null(FsaCompanion.Services.FsaWebsite.ParseAircraftSeats("<html>sign in</html>"));
    }
}
