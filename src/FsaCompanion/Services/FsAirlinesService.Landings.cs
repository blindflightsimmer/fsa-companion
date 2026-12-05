using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

public sealed partial class FsAirlinesService
{
    private static string LandingRecordFile => Path.Combine(AppPaths.DataFolder, "landing-record.json");

    /// <summary>The pilot's own landing-conditions record (FsaLandingRecord; kept on this computer).</summary>
    public FsaLandingRecord LandingRecord() => FsaLandingRecord.Load(LandingRecordFile);

    /// <summary>A debriefed landing joins the record; what it added, for the debrief's "Your milestones".</summary>
    public List<string> RecordLanding(LandingFacts facts, string airportName)
    {
        var before = FsaLandingRecord.Load(LandingRecordFile);
        var (after, news) = FsaLandingRecord.Add(before, facts, airportName);
        if (!ReferenceEquals(after, before)) FsaLandingRecord.Save(LandingRecordFile, after);
        return news;
    }
}
