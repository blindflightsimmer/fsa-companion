using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>
/// Manual: FSA_LIVE=1 fetches the decoded TAFs of four airports from aviationweather.gov (one request, no FS Airlines
/// call) and prints what <see cref="FsaWeatherAtTime"/> says about landing there three hours from now. FSA_TAF_IDS
/// replaces the airports (comma-separated).
/// </summary>
public class WeatherAtTimeLiveProbe(ITestOutputHelper output)
{
    [Fact]
    public async Task Print_the_weather_three_hours_from_now()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1") return;
        string[] ids = (Environment.GetEnvironmentVariable("FSA_TAF_IDS") is { Length: > 0 } s ? s : "EGLL,KJFK,OMDB,YSSY").Split(',');
        var now = DateTime.UtcNow;
        var when = now.AddHours(3);
        var tafs = await PublicMetar.GetTafsDecodedAsync(ids);
        foreach (var (icao, taf) in tafs)
        {
            output.WriteLine($"== {icao}: {(taf == null ? "no TAF" : $"{taf.Periods.Count} periods, {taf.Raw}")}");
            var w = FsaWeatherAtTime.Assess(taf, null, when, now, null, null, arrival: true);
            output.WriteLine($"source {w.Source}");
            foreach (var line in w.Lines) output.WriteLine(line);
            foreach (var f in w.Findings) output.WriteLine($"[{f.Kind}, {f.Certainty}] {f.Words}");
        }
    }
}
