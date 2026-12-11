using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaCruiseGuessTests
{
    [Fact]
    public void Eastbound_tracks_get_odd_thousands_and_westbound_even()
    {
        Assert.Equal(37000, FsaCruiseGuess.For("A320", 900, 0).CruiseFt);
        Assert.Equal(37000, FsaCruiseGuess.For("A320", 900, 179.9).CruiseFt);
        Assert.Equal(38000, FsaCruiseGuess.For("A320", 900, 180).CruiseFt);
        Assert.Equal(38000, FsaCruiseGuess.For("A320", 900, 359).CruiseFt);
        Assert.Equal(37000, FsaCruiseGuess.For("A320", 900, 360).CruiseFt);
        Assert.Equal(38000, FsaCruiseGuess.For("A320", 900, -90).CruiseFt);
    }

    [Fact]
    public void The_level_goes_up_with_the_distance()
    {
        Assert.Equal(21000, FsaCruiseGuess.For("B738", 120, 90).CruiseFt);
        Assert.Equal(22000, FsaCruiseGuess.For("B738", 120, 270).CruiseFt);
        Assert.Equal(27000, FsaCruiseGuess.For("B738", 250, 90).CruiseFt);
        Assert.Equal(28000, FsaCruiseGuess.For("B738", 250, 270).CruiseFt);
        Assert.Equal(35000, FsaCruiseGuess.For("B738", 450, 90).CruiseFt);
        Assert.Equal(36000, FsaCruiseGuess.For("B738", 450, 270).CruiseFt);
        Assert.Equal(37000, FsaCruiseGuess.For("B738", 1500, 90).CruiseFt);
    }

    [Fact]
    public void A_long_haul_heavy_cruises_lower()
    {
        Assert.Equal(35000, FsaCruiseGuess.For("B77W", 3000, 90).CruiseFt);
        Assert.Equal(36000, FsaCruiseGuess.For("B77W", 3000, 288).CruiseFt);
        Assert.Equal(37000, FsaCruiseGuess.For("B77W", 1200, 90).CruiseFt);
        Assert.Equal(37000, FsaCruiseGuess.For("A21N", 3000, 90).CruiseFt);
    }

    [Fact]
    public void Types_have_their_typical_cruise_speeds()
    {
        Assert.Equal(new FsaCruise(450, 0.78, 37000, 12), FsaCruiseGuess.For("A20N", 900, 90));
        Assert.Equal((453, 0.79), (FsaCruiseGuess.For("b38m", 900, 90).TasKts, FsaCruiseGuess.For("b38m", 900, 90).Mach));
        Assert.Equal((460, 0.80), (FsaCruiseGuess.For("B752", 900, 90).TasKts, FsaCruiseGuess.For("B763", 900, 90).Mach));
        Assert.Equal((470, 0.82), (FsaCruiseGuess.For("A339", 900, 90).TasKts, FsaCruiseGuess.For("A346", 900, 90).Mach));
        Assert.Equal((485, 0.84), (FsaCruiseGuess.For("B77L", 900, 90).TasKts, FsaCruiseGuess.For("B772", 900, 90).Mach));
        Assert.Equal((488, 0.85), (FsaCruiseGuess.For("B789", 900, 90).TasKts, FsaCruiseGuess.For("A35K", 900, 90).Mach));
        Assert.Equal((490, 0.85), (FsaCruiseGuess.For("B748", 900, 90).TasKts, FsaCruiseGuess.For("A388", 900, 90).Mach));
        Assert.Equal((478, 0.83), (FsaCruiseGuess.For("MD11", 900, 90).TasKts, FsaCruiseGuess.For("MD11", 900, 90).Mach));
        Assert.Equal(447, FsaCruiseGuess.For("E190", 900, 90).TasKts);
        Assert.Equal(447, FsaCruiseGuess.For("CRJ9", 900, 90).TasKts);
        Assert.Equal(450, FsaCruiseGuess.For("BCS3", 900, 90).TasKts);
    }

    [Fact]
    public void An_unknown_or_missing_type_is_taken_as_a_narrow_body_jet()
    {
        Assert.Equal(new FsaCruise(450, 0.78, 38000, 12), FsaCruiseGuess.For("ZZZZ", 900, 200));
        Assert.Equal(new FsaCruise(450, 0.78, 38000, 12), FsaCruiseGuess.For(null, 900, 200));
    }

    [Fact]
    public void Pistons_and_turboprops_use_their_own_speeds_and_low_levels()
    {
        Assert.Equal(new FsaCruise(115, 0, 7000, 5), FsaCruiseGuess.For("C172", 200, 90));
        Assert.Equal(new FsaCruise(115, 0, 8000, 5), FsaCruiseGuess.For("C172", 200, 270));
        Assert.Equal(new FsaCruise(275, 0, 23000, 8), FsaCruiseGuess.For("AT76", 300, 90));
        Assert.Equal(new FsaCruise(330, 0, 16000, 8), FsaCruiseGuess.For("DH8D", 100, 270));
    }

    [Fact]
    public void Block_minutes_are_the_distance_at_the_ground_speed_plus_climb_and_descent()
    {
        Assert.Equal(132, FsaCruiseGuess.BlockMinutes(900, 450, 0));
        Assert.Equal(147, FsaCruiseGuess.BlockMinutes(900, 450, 50));
        Assert.Equal(120, FsaCruiseGuess.BlockMinutes(900, 450, -50));
        Assert.Equal(125, FsaCruiseGuess.BlockMinutes(900, 450, 0, 5));
        Assert.Equal(0, FsaCruiseGuess.BlockMinutes(0, 450, 0));
    }
}
