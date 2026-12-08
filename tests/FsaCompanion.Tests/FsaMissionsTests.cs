using FsaCompanion.Services;
using Xunit;

namespace FsaCompanion.Tests;

public class FsaMissionsTests
{
    private const string File = """
        {"generated":"2026-12-08T13:34:20Z","date":"2026-12-08","missions":[
         {"id":"2026-12-08-1","title":"Southern US Tornado Relief","why":"Severe tornadoes have hit southern states.","task":"Fly relief supplies into Jackson","kind":"cargo","from":"","to":"KJAN","to_name":"Jackson","source":"x"},
         {"id":"2026-12-08-2","title":"Champions League Night in Birmingham","why":"Aston Villa face Paris St-Germain tonight.","task":"Fly supporters from Paris to Birmingham.","kind":"passengers","from":"LFPG","to":"EGBB","to_name":"Birmingham Airport","source":"y"},
         {"id":"2026-12-08-3","title":"No airport","why":"w","task":"t","kind":"passengers","from":"","to":"","to_name":"","source":"z"}]}
        """;

    [Fact]
    public void Todays_file_gives_its_missions_and_skips_one_without_an_airport()
    {
        var ms = FsaMissions.Parse(File, new DateTime(2026, 12, 8, 20, 0, 0, DateTimeKind.Utc));
        Assert.Equal(2, ms.Count);
        Assert.True(ms[0].Cargo);
        Assert.Equal("", ms[0].From);
        Assert.Equal("LFPG", ms[1].From);
    }

    [Fact]
    public void Yesterdays_file_still_counts_but_an_older_one_does_not()
    {
        Assert.Equal(2, FsaMissions.Parse(File, new DateTime(2026, 12, 9, 3, 0, 0, DateTimeKind.Utc)).Count);
        Assert.Empty(FsaMissions.Parse(File, new DateTime(2026, 12, 10, 3, 0, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void A_line_says_what_is_happening_what_to_fly_and_where()
    {
        var ms = FsaMissions.Parse(File, new DateTime(2026, 12, 8, 20, 0, 0, DateTimeKind.Utc));
        Assert.Equal("Mission: Southern US Tornado Relief. Severe tornadoes have hit southern states. Fly relief supplies into Jackson. To Jackson (KJAN), from any airport you like. Cargo.",
            FsaMissions.Line(ms[0], c => c == "KJAN" ? "Jackson (KJAN)" : c));
        Assert.EndsWith("LFPG to EGBB.", FsaMissions.Line(ms[1], c => c));
    }

    [Fact]
    public void The_days_missions_are_named_once()
    {
        var ms = FsaMissions.Parse(File, new DateTime(2026, 12, 8, 20, 0, 0, DateTimeKind.Utc));
        Assert.Equal("2 missions today: Southern US Tornado Relief and Champions League Night in Birmingham. Flight suggestions has them, under Show, Today's missions.", FsaMissions.Today(ms));
        Assert.Equal("", FsaMissions.Today(new List<FsaMission>()));
        var many = Enumerable.Range(1, 5).Select(i => ms[0] with { Title = "M" + i }).ToList();
        Assert.Equal("5 missions today: M1, M2, M3 and 2 more. Flight suggestions has them, under Show, Today's missions.", FsaMissions.Today(many));
    }
}
