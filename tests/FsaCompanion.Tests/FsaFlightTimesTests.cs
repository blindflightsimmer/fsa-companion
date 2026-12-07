using FsaCompanion.Services;
using Xunit;

namespace FsaCompanion.Tests;

public class FsaFlightTimesTests
{
    private static FsaAirlineFlight F(int id, int pilot, string dep, string arr, DateTime when, double hours) =>
        new(id, pilot, "P", "BVI1", dep, arr, when, "A359", hours, 1000, 0, 0, 0, 0, 0, 100, 0);

    private static readonly DateTime Filed = new(2026, 12, 7, 22, 24, 51, DateTimeKind.Utc);

    [Fact]
    public void The_pilots_own_flight_takes_the_recorded_block_time_not_FS_Airlines_hours()
    {
        // live 2026-12-07: EGLL-KLAX blocked 11:41-22:24 UTC, filed by FS Airlines as 16.1 hours (a jumping sim clock)
        var flights = new[] { F(1, 7, "EGLL", "KLAX", Filed, 16.1), F(2, 9, "EGLL", "KLAX", Filed, 16.1) };
        var record = new[] { new FsaFlightTimeEntry(Filed.AddSeconds(5), "BVI3485", "EGLL", "KLAX", 643) };

        var out_ = FsaFlightTimes.Apply(flights, 7, record);

        Assert.Equal(643 / 60.0, out_[0].Hours, 6);
        Assert.Equal(16.1, out_[1].Hours);   // another pilot's flight keeps FS Airlines' figure
    }

    [Fact]
    public void A_recording_fits_only_the_same_airports_filed_near_it()
    {
        var flights = new[]
        {
            F(1, 7, "EGLL", "KJFK", Filed, 8.0),                 // other airports
            F(2, 7, "EGLL", "KLAX", Filed.AddHours(-30), 11.0),  // an earlier flight of the same route
        };
        var record = new[] { new FsaFlightTimeEntry(Filed, "BVI3485", "EGLL", "KLAX", 643) };

        var out_ = FsaFlightTimes.Apply(flights, 7, record);

        Assert.Equal(8.0, out_[0].Hours);
        Assert.Equal(11.0, out_[1].Hours);
    }

    [Fact]
    public void Each_recording_fits_one_report_the_nearest()
    {
        var flights = new[] { F(1, 7, "EGLL", "KLAX", Filed.AddHours(2), 5.0), F(2, 7, "EGLL", "KLAX", Filed.AddMinutes(1), 16.1) };
        var record = new[] { new FsaFlightTimeEntry(Filed, "BVI3485", "EGLL", "KLAX", 643) };

        var out_ = FsaFlightTimes.Apply(flights, 7, record);

        Assert.Equal(5.0, out_[0].Hours);
        Assert.Equal(643 / 60.0, out_[1].Hours, 6);
    }

    [Fact]
    public void Without_a_known_pilot_nothing_changes()
    {
        var flights = new[] { F(1, 7, "EGLL", "KLAX", Filed, 16.1) };
        var record = new[] { new FsaFlightTimeEntry(Filed, "BVI3485", "EGLL", "KLAX", 643) };
        Assert.Equal(16.1, FsaFlightTimes.Apply(flights, 0, record)[0].Hours);
    }
}
