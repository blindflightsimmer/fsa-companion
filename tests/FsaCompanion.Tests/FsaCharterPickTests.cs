using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaCharterPickTests
{
    private static readonly List<FsaCharterAircraft> List =
    [
        new(1, "A320", "G-AAAA", "99%", "", "1000 kg"),
        new(2, "A359", "G-BBBB", "97%", "", "5000 kg"),
        new(3, "A359", "G-CCCC", "95%", "", "4000 kg"),
    ];

    [Fact]
    public void The_simulators_type_is_picked_not_the_first_row() =>
        Assert.Equal(1, FsaCharterPick.Choose(List, null, null, "A359"));

    [Fact]
    public void Nothing_is_picked_when_no_aircraft_matches() =>
        Assert.Equal(-1, FsaCharterPick.Choose(List, null, null, "B738"));

    [Fact]
    public void Nothing_is_picked_without_a_simulator_type() =>
        Assert.Equal(-1, FsaCharterPick.Choose(List, null, null, ""));

    [Fact]
    public void A_reload_keeps_the_pilots_choice() =>
        Assert.Equal(2, FsaCharterPick.Choose(List, null, 3, "A320"));

    [Fact]
    public void An_aircraft_asked_for_from_the_fleet_wins() =>
        Assert.Equal(0, FsaCharterPick.Choose(List, 1, 3, "A359"));

    [Fact]
    public void A_choice_no_longer_listed_falls_back_to_the_simulators_type() =>
        Assert.Equal(1, FsaCharterPick.Choose(List, 9, 8, "a359"));
}
