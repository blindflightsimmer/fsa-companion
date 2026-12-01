using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaOnTimeRecordTests
{
    private static FsaOnTimeEntry E(int day, int late, string flight = "BVI0948") =>
        new(new DateTime(2026, 11, day, 12, 0, 0, DateTimeKind.Utc), flight, "EIDW", "EKCH", late);

    [Fact]
    public void A_new_arrival_goes_first_and_the_streak_counts_back_from_it()
    {
        var record = FsaOnTimeRecord.Add(new[] { E(28, 4), E(27, 31), E(26, -3) }, E(29, 10));
        Assert.Equal(29, record[0].DateUtc.Day);
        Assert.Equal(2, FsaOnTimeRecord.Streak(record));   // 10 and 4 late on time, then 31 late
        Assert.Equal("That is 2 on-time arrivals in a row, and 3 of your last 4.", FsaOnTimeRecord.AfterFlight(record));
    }

    [Fact]
    public void A_late_arrival_and_a_first_one_read_naturally()
    {
        Assert.Equal("2 of your last 3 arrivals were on time.", FsaOnTimeRecord.AfterFlight(new[] { E(29, 40), E(28, 0), E(27, 5) }));
        Assert.Equal("Your first on-time arrival recorded.", FsaOnTimeRecord.AfterFlight(new[] { E(29, 3) }));
        Assert.Null(FsaOnTimeRecord.AfterFlight(new[] { E(29, 30) }));
        Assert.Null(FsaOnTimeRecord.AfterFlight(Array.Empty<FsaOnTimeEntry>()));
    }

    [Fact]
    public void My_career_lists_the_share_the_average_the_streak_and_the_closest()
    {
        var lines = FsaOnTimeRecord.CareerLines(new[] { E(29, 2), E(28, 10, "BVI0090"), E(27, -9) });
        Assert.Equal("On-time arrivals: 3 of your last 3 (on blocks within 15 minutes of your SimBrief plan)", lines[0]);
        Assert.Equal("Average arrival: right on time", lines[1]);
        Assert.Contains("On-time streak: 3 in a row", lines);
        Assert.Contains("Closest to the plan: BVI0948, EIDW to EKCH, right on time", lines);
        Assert.StartsWith("On-time arrivals: none recorded yet", FsaOnTimeRecord.CareerLines(Array.Empty<FsaOnTimeEntry>())[0]);
    }

    [Fact]
    public void The_record_survives_a_restart()
    {
        string path = Path.Combine(Path.GetTempPath(), $"ontime-{Guid.NewGuid():N}.json");
        try
        {
            FsaOnTimeRecord.Save(path, new[] { E(29, 4) });
            var back = FsaOnTimeRecord.Load(path);
            Assert.Single(back);
            Assert.Equal(4, back[0].LateMinutes);
            Assert.Empty(FsaOnTimeRecord.Load(path + ".missing"));
        }
        finally { File.Delete(path); }
    }
}
