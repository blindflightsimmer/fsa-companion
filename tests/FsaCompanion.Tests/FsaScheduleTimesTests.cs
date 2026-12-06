using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaScheduleTimesTests
{
    [Fact]
    public void Times_that_are_not_times_get_an_estimated_arrival()
    {
        // BVI0090, Heathrow to Lanzarote, 1,477 nm: 13:30 to "50:20"
        Assert.True(FsaScheduleTimes.IsJunk(1330, 5020, 1477));
        Assert.Equal((1330, 1715), FsaScheduleTimes.Corrected(1330, 5020, 1477));   // 226 min, to 225
        // BVI0457: a departure run together with another time keeps its first four digits
        Assert.Equal(2230, FsaScheduleTimes.Corrected(22300930, 230, 1500)!.Value.dep);
    }

    [Theory]
    [InlineData(930, 1020, 8647, true)]    // New York to Sydney in 50 minutes: FS Airlines' default slot
    [InlineData(930, 1020, 540, true)]     // Newcastle to Munich in 50 minutes: the default slot at exactly half (needs ~100)
    [InlineData(930, 1020, 180, false)]    // the default slot on a flight that really takes about 50 minutes
    [InlineData(1000, 1050, 540, false)]   // any other 50-minute slot still gets the half-to-twice test only
    [InlineData(0, 0, 18, true)]           // Fort Lauderdale to Miami in 24 hours
    [InlineData(1330, 1730, 1477, false)]  // a sound 4-hour block for 1,477 nm
    [InlineData(1330, 1600, 1477, false)]  // 2.5 hours: tight, but over half the estimate
    public void Implausible_block_times_are_found(int dep, int arr, double nm, bool junk) =>
        Assert.Equal(junk, FsaScheduleTimes.IsJunk(dep, arr, nm));

    [Fact]
    public void Without_a_distance_only_non_times_are_found_and_nothing_is_guessed()
    {
        Assert.False(FsaScheduleTimes.IsJunk(930, 1020, null));
        Assert.True(FsaScheduleTimes.IsJunk(1330, 5020, null));
        Assert.Null(FsaScheduleTimes.Corrected(1330, 5020, null));
    }

    [Fact]
    public void An_estimate_past_midnight_wraps()
    {
        var t = FsaScheduleTimes.Corrected(2230, 2300, 4000)!.Value;   // 570 min
        Assert.Equal((2230, 800), t);
    }

    [Fact]
    public void The_simbrief_link_gets_the_estimated_arrival()
    {
        const string fsa = "http://www.simbrief.com/system/dispatch.php?orig=EGLL&dest=GCRR&deph=13&depm=30&steh=50&stem=20&pax=152";
        Assert.Equal("http://www.simbrief.com/system/dispatch.php?orig=EGLL&dest=GCRR&deph=13&depm=30&pax=152&steh=17&stem=15",
            FsaPlanMatch.WithScheduledArrival(fsa, 1715));
    }
}
