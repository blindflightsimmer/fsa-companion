using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>A pilot's FS Airlines client log, 2026-11-29: stuck 23 minutes on the descent, then caught up and reset to
/// its start with no report — the flight was no longer tracked, and nothing said "Aborting flight".</summary>
public class ClientResetTests
{
    [Fact]
    public void The_stall_and_the_reset_are_read()
    {
        var caught = FsaLogParser.Parse("2026-11-29 - 20:51:09 Warn: [CFlightSimulatorInterfaceUsingSdk] FlightTimer raised too fast: InitValue += 1360.77");
        Assert.Equal(FsaLogEventKind.TrackingCaughtUp, caught.Kind);
        Assert.Equal(1361, caught.Value);
        Assert.Equal(FsaLogEventKind.ClientReset, FsaLogParser.Parse("2026-11-29 - 21:00:37 Debug: [CFlightSimulatorInterfaceUsingSdk] FlightTimer reset").Kind);
        // the normal end still reads as the report
        Assert.Equal(FsaLogEventKind.ReportUploaded, FsaLogParser.Parse("2026-11-29 - 17:48:53 Debug: [CReport] Report uploaded successfully.").Kind);
    }
}

public class TraineeRankTests
{
    private static readonly Dictionary<int, string> Ranks = new()
    {
        [203446] = "Chief Executive Officer", [203447] = "First Officer", [203489] = "captain", [203490] = "trusted manager", [204720] = "pilot school",
    };

    [Fact]
    public void The_rank_says_whether_training_is_over()
    {
        Assert.True(FsaTraining.IsTraineeRank(204720, "", Ranks));
        Assert.False(FsaTraining.IsTraineeRank(203447, "", Ranks));
        Assert.True(FsaTraining.IsTraineeRank(0, "pilot school", Ranks));
        Assert.True(FsaTraining.IsTraineeRank(0, "204720", Ranks));       // a rank given as its number
        Assert.False(FsaTraining.IsTraineeRank(0, "captain", null));
        Assert.Null(FsaTraining.IsTraineeRank(0, "", Ranks));
    }

    private static readonly List<FsaRoute> Routes = new()
    {
        new(1, "BVI0103", "EGLL", "", "EDDF", "", 930, 1020, 16, "1234567", 126, 1, 0, "-1"),
        new(2, "BVI0104", "EDDF", "", "EGLL", "", 930, 1020, 16, "1234567", 126, 1, 0, "-1"),
    };

    private static FsaAirlineFlight F(int id, string dep, string arr, double rating) =>
        new(id, 9, "Sam", dep == "EDDF" ? "BVI0104" : "BVI0103", dep, arr, new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc).AddDays(-id), "B738", 1, 354, 150, 0, 0, 0, 0, rating, -150);

    [Fact]
    public void A_promoted_rank_ends_training_whatever_the_flights_say()
    {
        Assert.False(FsaTraining.Progress(new List<FsaAirlineFlight>(), Routes, traineeRank: false).NeedsTraining);
        Assert.True(FsaTraining.Progress(new List<FsaAirlineFlight>(), Routes, traineeRank: true).NeedsTraining);
    }

    [Fact]
    public void A_trainee_who_also_flew_a_charter_is_still_training()
    {
        var history = new List<FsaAirlineFlight> { F(1, "EGLL", "EDDF", 100), F(2, "EGLL", "EGKK", 100) };
        Assert.False(FsaTraining.Progress(history, Routes).NeedsTraining);                 // without the rank: promoted
        Assert.True(FsaTraining.Progress(history, Routes, traineeRank: true).NeedsTraining); // the rank says otherwise
    }

    [Fact]
    public void Completing_training_asks_them_to_confirm_with_a_manager()
    {
        string text = FsaTraining.Congratulations("Sam", "BVI virtual");
        Assert.Contains("Please ask a manager to confirm your training is complete", text);
        Assert.Contains("the whole schedule is open to you here", text);
        var done = new List<FsaAirlineFlight> { F(1, "EDDF", "EGLL", 100), F(2, "EGLL", "EDDF", 100) };
        var p = FsaTraining.Progress(done, Routes, traineeRank: true);   // the rank has not caught up yet
        Assert.False(p.NeedsTraining);
        Assert.True(p.JustCompleted);
    }
}
