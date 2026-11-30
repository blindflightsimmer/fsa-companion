using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

public class FsaWeatherCheckTests
{
    [Fact]
    public void GoodWeather_IsNotPoor_AndIsSummarised()
    {
        var w = FsaWeatherCheck.Assess("EGLL 301950Z AUTO 24012KT 9999 SCT025 BKN040 11/07 Q1013 NOSIG");
        Assert.NotNull(w);
        Assert.False(w!.Poor);
        Assert.Equal("visibility 10 kilometres or more, cloud at 4,000 feet, wind 240 at 12 knots", w.Summary);
    }

    [Fact]
    public void Cavok_IsGood()
    {
        var w = FsaWeatherCheck.Assess("LEMD 301930Z 02004KT CAVOK 09/01 Q1026 NOSIG");
        Assert.False(w!.Poor);
        Assert.Equal(9999, w.VisibilityMetres);
        Assert.Null(w.CeilingFeet);
        Assert.Equal("visibility 10 kilometres or more, no low cloud, wind 020 at 4 knots", w.Summary);
    }

    [Fact]
    public void Fog_IsPoor_OnVisibilityAndCeiling()
    {
        var w = FsaWeatherCheck.Assess("EGKK 300520Z 00000KT 0200 R26L/0325N FG VV001 03/03 Q1021");
        Assert.True(w!.Poor);
        Assert.Equal(new[] { "visibility 200 metres", "cloud at 100 feet" }, w.Reasons);
        Assert.Equal("visibility 200 metres, cloud at 100 feet, calm", w.Summary);
    }

    [Fact]
    public void StatuteMiles_AreRead_IncludingFractions()
    {
        Assert.Equal(402, FsaWeatherCheck.Assess("KJFK 301951Z 04008KT 1/4SM FG VV002 06/06 A3012 RMK AO2")!.VisibilityMetres);
        Assert.Equal(2414, FsaWeatherCheck.Assess("KBOS 301954Z 09010KT 1 1/2SM BR OVC008 05/04 A3001")!.VisibilityMetres);
        var clear = FsaWeatherCheck.Assess("KLAX 301953Z 25007KT 10SM FEW020 18/12 A2998 RMK AO2 SLP151");
        Assert.False(clear!.Poor);
        Assert.Equal(16093, clear.VisibilityMetres);
        Assert.True(FsaWeatherCheck.Assess("KJFK 301951Z 04008KT 1/4SM FG VV002 06/06 A3012")!.Poor);
        Assert.False(FsaWeatherCheck.Assess("KBOS 301954Z 09010KT 1 1/2SM BR OVC008 05/04 A3001")!.Poor);
    }

    [Fact]
    public void Wind_Gusts_AndThunderstorms_ArePoor()
    {
        var gusty = FsaWeatherCheck.Assess("EIDW 301930Z 24030G48KT 9999 BKN030 10/06 Q0985");
        Assert.Equal(new[] { "gusts of 48 knots" }, gusty!.Reasons);
        var windy = FsaWeatherCheck.Assess("BIKF 301930Z 15038KT 9999 BKN030 02/M02 Q0970");
        Assert.Equal(new[] { "38 knots of wind" }, windy!.Reasons);
        var storm = FsaWeatherCheck.Assess("KMIA 301953Z 18012KT 5SM +TSRA BKN015CB 26/24 A2990");
        Assert.True(storm!.Poor);
        Assert.Contains("a thunderstorm", storm.Reasons);
        // in the vicinity is not at the airport
        Assert.False(FsaWeatherCheck.Assess("KMIA 301953Z 18012KT 10SM VCTS BKN030 26/24 A2990")!.Poor);
        var ice = FsaWeatherCheck.Assess("ENGM 301920Z 02006KT 4000 FZRA OVC010 M01/M02 Q1002");
        Assert.Contains("freezing rain", ice!.Reasons);
        var mps = FsaWeatherCheck.Assess("UUEE 301930Z 24020MPS 9999 BKN030 M05/M10 Q1010");
        Assert.Equal(39, mps!.WindKts);
        Assert.True(mps.Poor);
    }

    [Fact]
    public void TheForecastPart_AndRemarks_AreNotThePresentWeather()
    {
        var w = FsaWeatherCheck.Assess("EGLL 301950Z 24012KT 9999 SCT025 11/07 Q1013 TEMPO 0300 FG VV001");
        Assert.False(w!.Poor);
        var r = FsaWeatherCheck.Assess("KJFK 301951Z 04008KT 10SM FEW250 06/01 A3012 RMK AO2 TSE32 SLP200");
        Assert.False(r!.Poor);
    }

    [Fact]
    public void NothingReadable_IsNull()
    {
        Assert.Null(FsaWeatherCheck.Assess(null));
        Assert.Null(FsaWeatherCheck.Assess(""));
        Assert.Null(FsaWeatherCheck.Assess("EGLL 301950Z NIL"));
    }

    [Fact]
    public void RunwayNeeded_FollowsTheShorterPlannedRunway()
    {
        Assert.Equal(8000, FsaDiversionAdvice.RunwayNeededFt(12000, 10000));
        Assert.Equal(4000, FsaDiversionAdvice.RunwayNeededFt(3000, null));
        Assert.Equal(6000, FsaDiversionAdvice.RunwayNeededFt(null, 0));
    }

    [Fact]
    public void Spoken_NamesTheReasonsAndTheAlternates()
    {
        var bad = FsaWeatherCheck.Assess("EGKK 300520Z 00000KT 0200 FG VV001 03/03 Q1021")!;
        var good = FsaWeatherCheck.Assess("EGLL 301950Z 24012KT 9999 SCT025 11/07 Q1013")!;
        string s = FsaDiversionAdvice.Spoken("London Gatwick", bad, new[] { new FsaAlternate("EGLL", "London Heathrow", 22, 12800, good) });
        Assert.Equal("Weather warning for London Gatwick: visibility 200 metres, cloud at 100 feet. You may need to divert. " +
                     "Better weather nearby: London Heathrow, EGLL, 22 miles from it, visibility 10 kilometres or more, no low cloud, wind 240 at 12 knots. " +
                     "To divert, press Divert on the Flight tab.", s);
        Assert.EndsWith("No airport with better weather and a long enough runway was found nearby.", FsaDiversionAdvice.Spoken("London Gatwick", bad, Array.Empty<FsaAlternate>()));
        Assert.Equal("Weather at London Gatwick: visibility 200 metres, cloud at 100 feet, calm. Poor: you may need to divert", FsaDiversionAdvice.ListLine("London Gatwick", bad));
    }
}

/// <summary>Manual: FSA_LIVE=1 FSA_WX="EGLL,KJFK,..." reads real METARs and prints what the check makes of them.</summary>
public class WeatherLiveProbe(ITestOutputHelper output)
{
    [Fact]
    public async Task Read_real_metars()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1" || Environment.GetEnvironmentVariable("FSA_WX") is not { Length: > 0 } list) return;
        var all = await PublicMetar.GetManyAsync(list.Split(','));
        foreach (var icao in list.Split(','))
        {
            string? metar = all.GetValueOrDefault(icao.Trim());
            var w = FsaWeatherCheck.Assess(metar);
            output.WriteLine($"{icao}: {metar ?? "(none)"}");
            output.WriteLine($"   -> {(w == null ? "unreadable" : (w.Poor ? "POOR: " + string.Join(", ", w.Reasons) + " | " : "ok | ") + w.Summary)}");
        }
    }
}

/// <summary>Manual: FSA_LIVE=1 FSA_ALT="DEP:DEST" finds the alternates the diversion helper would name for that
/// flight, from the real navigation database and real METARs.</summary>
public class AlternatesLiveProbe(ITestOutputHelper output)
{
    [Fact]
    public async Task Find_alternates()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1" || Environment.GetEnvironmentVariable("FSA_ALT") is not { Length: > 0 } spec) return;
        var db = FsaCompanion.NavData.NavDatabase.Find(null)!;
        foreach (var pair in spec.Split(','))
        {
            string dep = pair.Split(':')[0], dest = pair.Split(':')[1];
            var apt = db.GetAirport(dest)!;
            var weather = FsaWeatherCheck.Assess(await PublicMetar.GetAsync(dest));
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var found = await FsAirlinesService.AlternatesAsync(db, dep, dest, apt);
            output.WriteLine($"{dep}-{dest} ({sw.ElapsedMilliseconds} ms): {(weather == null ? "no weather" : FsaDiversionAdvice.ListLine(apt.Name, weather))}");
            foreach (var a in found) output.WriteLine("   alt: " + a.Line);
            if (weather != null) output.WriteLine("   spoken: " + FsaDiversionAdvice.Spoken(apt.Name, weather with { Poor = true, Reasons = weather.Reasons.Count > 0 ? weather.Reasons : new[] { "(test)" } }, found));
        }
    }
}
