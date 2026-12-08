using FsaCompanion.Services;
using Xunit;

namespace FsaCompanion.Tests;

public class FsaShareTests
{
    [Fact]
    public void Updates_come_fast_when_low_or_taxiing_and_slowly_in_the_cruise()
    {
        Assert.Equal(5, FsaShare.Interval(onGround: true, gsKts: 12, aglFt: 0).TotalSeconds);
        Assert.Equal(30, FsaShare.Interval(onGround: true, gsKts: 0, aglFt: 0).TotalSeconds);
        Assert.Equal(5, FsaShare.Interval(onGround: false, gsKts: 150, aglFt: 1200).TotalSeconds);
        Assert.Equal(20, FsaShare.Interval(onGround: false, gsKts: 450, aglFt: 36000).TotalSeconds);
    }

    [Fact]
    public void The_update_carries_the_flight_and_never_a_name()
    {
        string json = FsaShare.Json(new FsaShare.State("BVI123", "Airbus A320", "LFPG", "Paris Charles de Gaulle", "EGBB", "Birmingham",
            49.0097, 2.5479, 52.4539, -1.748, 50.9, 0.6, 34000, 430, 318, 0, 130, 265, false, true, "over Kent", Fresh: true));
        Assert.Contains("\"flight\":\"BVI123\"", json);
        Assert.Contains("\"toGo\":130", json);
        Assert.Contains("\"fresh\":true", json);
        Assert.DoesNotContain("pilot", json);
    }

    [Fact]
    public void Missing_airport_positions_are_left_out()
    {
        string json = FsaShare.Json(new FsaShare.State("CHARTER", "", "XXXX", "", "YYYY", "", null, null, null, null, 1, 2, 0, 0, 0, 0, null, null, true, false, ""));
        Assert.DoesNotContain("depLat", json);
        Assert.DoesNotContain("toGo", json);
    }

    [Fact]
    public void A_start_answer_gives_the_link()
    {
        var s = FsaShare.ParseStart("{\"id\":\"3yqwkmup7v\",\"key\":\"abcdefghijklmnopqrstuvwxyz0123456789abcd\"}");
        Assert.NotNull(s);
        Assert.Equal("https://fsa-share.fsacompanion.workers.dev/f/3yqwkmup7v", FsaShare.Link(s!.Value.Id));
        Assert.Null(FsaShare.ParseStart("<html>"));
        Assert.Null(FsaShare.ParseStart("{\"id\":\"short\"}"));
    }
}
