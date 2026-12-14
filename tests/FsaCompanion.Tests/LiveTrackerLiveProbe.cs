using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>Manual: FSA_LIVE=1 runs the real tracker over the real public map, with the crew-centre pages given from
/// captured ones, so the booked list is checked even when nobody has a flight booked.</summary>
public class LiveTrackerLiveProbe
{
    private static FsaLiveTracker Tracker(Func<Task<string?>> airline, Func<int, Task<string?>> profile) =>
        new(() => FsaDefaults.VaId, () => null, () => null, () => null, _ => { }, () => false, airline)
        {
            ProfilePage = profile, Own = () => (107385, 0, ""), TabShown = true,
            Fleet = _ => Task.FromResult<IReadOnlyList<FsaAircraft>?>(new[] { new FsaAircraft(10, "B752", "N752AA", "", "FKKD", 100, 0, 0, 3, null) { StatusText = "Booked" } }),
        };

    [Fact]
    public async Task The_booked_list_comes_from_the_pilots_profiles()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1") return;
        using var t = Tracker(() => Task.FromResult<string?>(FsaBookedPilotsTests.PilotTable),
            id => Task.FromResult<string?>(id == 107418 ? FsaBookedPilotsTests.Profile : "<p>no booking</p>"));
        await t.RefreshAsync(force: true);
        Assert.Null(t.LastError);
        var row = Assert.Single(t.Booked!);
        Assert.Equal("CHARTER, Douala to Entebbe, scheduled 19:04 UTC, booked by bob sample, 757-200 N752AA, in the hangar (not started yet)",
            FsaLiveFlights.BookedLine(row, t.BookedBy[FsaBookedPilots.Key(row)], FsaLiveTracker.ShortTypeName));
    }

    [Fact]
    public async Task Profiles_that_cannot_be_read_are_not_no_bookings_and_no_sign_in_is_not_either()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1") return;
        using var t = Tracker(() => Task.FromResult<string?>(FsaBookedPilotsTests.PilotTable), _ => Task.FromResult<string?>(null));
        await t.RefreshAsync(force: true);
        Assert.Null(t.Booked);
        using var signedOut = Tracker(() => Task.FromResult<string?>(null), _ => Task.FromResult<string?>(null));
        await signedOut.RefreshAsync(force: true);
        Assert.Null(signedOut.Booked);
        Assert.NotNull(signedOut.Flights);
    }
}
