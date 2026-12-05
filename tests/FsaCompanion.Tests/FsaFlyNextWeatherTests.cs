using FsaCompanion.NavData;
using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>Weather as a reason to fly: what counts as challenging, what as calm, and that a poor airport or one
/// with no report is never offered.</summary>
public class FsaFlyNextWeatherTests
{
    private static Runway Rwy(string id, double heading, double length = 9000, bool ils = false) =>
        new() { RunwayID = id, Heading = heading, Length = length, ILSFreq = ils ? 110.3 : 0, ILSHasGlideslope = ils };

    private static readonly List<Runway> EastWest = new() { Rwy("10R", 100), Rwy("28L", 280) };

    private static FlyNextWeather? Judge(string metar, List<Runway>? runways = null) =>
        FsaFlyNextWeather.Judge(metar, runways == null ? null : () => runways);

    // ---- no report, unreadable, missing fields ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("EIDW 051200Z")]
    public void No_readable_report_is_not_judged(string? metar) => Assert.Null(FsaFlyNextWeather.Judge(metar));

    [Fact]
    public void A_report_without_a_wind_is_neither() =>
        Assert.Equal(WeatherAppeal.Neither, Judge("EIDW 051200Z 9999 OVC030 12/08 Q1015")!.Appeal);

    [Fact]
    public void A_report_without_a_visibility_is_neither_however_strong_the_wind() =>
        Assert.Equal(WeatherAppeal.Neither, Judge("EIDW 051200Z 24025KT BKN030 12/08 Q1015")!.Appeal);

    // ---- poor is never a challenge ----

    [Theory]
    [InlineData("EIDW 051200Z 24035KT 9999 FEW030 12/08 Q1015")]         // 35 knots of wind: poor
    [InlineData("EIDW 051200Z 24025G45KT 9999 FEW030 12/08 Q1015")]      // gusts of 45: poor
    [InlineData("EIDW 051200Z 24010KT 0700 FG VV001 12/12 Q1015")]       // under 800 metres
    [InlineData("EIDW 051200Z 24010KT 5000 OVC001 12/12 Q1015")]         // ceiling under 200 feet
    [InlineData("EIDW 051200Z 24022G35KT 9999 TSRA BKN030CB 12/08 Q1015")] // a thunderstorm
    [InlineData("EIDW 051200Z 24022KT 3000 FZRA OVC008 M01/M02 Q1015")]  // freezing rain
    public void Poor_weather_is_never_offered(string metar)
    {
        Assert.True(FsaWeatherCheck.Assess(metar)!.Poor);
        var w = Judge(metar, EastWest)!;
        Assert.Equal(WeatherAppeal.Neither, w.Appeal);
        Assert.Equal("", w.Words);
    }

    [Theory]
    [InlineData("EIDW 051200Z 24034KT 9999 FEW030 12/08 Q1015")]         // one knot under the poor wind
    [InlineData("EIDW 051200Z 24025G44KT 9999 FEW030 12/08 Q1015")]      // one knot under the poor gusts
    [InlineData("EIDW 051200Z 24010KT 0800 BR FEW030 12/12 Q1015")]      // exactly 800 metres: not poor
    [InlineData("EIDW 051200Z 24010KT 5000 OVC002 12/12 Q1015")]         // a ceiling of exactly 200 feet: not poor
    public void Just_inside_the_poor_limits_is_a_challenge(string metar)
    {
        Assert.False(FsaWeatherCheck.Assess(metar)!.Poor);
        Assert.Equal(WeatherAppeal.Challenging, Judge(metar)!.Appeal);
    }

    // ---- the challenge thresholds ----

    [Theory]
    [InlineData("24020KT", WeatherAppeal.Challenging)]      // 20 knots: strong
    [InlineData("24019KT", WeatherAppeal.Neither)]
    [InlineData("24012G25KT", WeatherAppeal.Challenging)]   // gusts of 25
    [InlineData("24012G24KT", WeatherAppeal.Neither)]
    [InlineData("VRB20KT", WeatherAppeal.Challenging)]
    [InlineData("24010MPS", WeatherAppeal.Neither)]            // 19 knots
    [InlineData("24011MPS", WeatherAppeal.Challenging)]        // 21 knots
    public void Wind_and_gusts_without_runway_data(string wind, WeatherAppeal expected) =>
        Assert.Equal(expected, Judge($"EIDW 051200Z {wind} 9999 FEW030 12/08 Q1015")!.Appeal);

    [Theory]
    [InlineData("OVC004", WeatherAppeal.Challenging)]       // under 500 feet
    [InlineData("BKN005", WeatherAppeal.Neither)]           // 500 feet is not under it
    [InlineData("VV003", WeatherAppeal.Challenging)]
    [InlineData("SCT003", WeatherAppeal.Neither)]           // scattered is not a ceiling
    public void Low_cloud(string cloud, WeatherAppeal expected) =>
        Assert.Equal(expected, Judge($"EIDW 051200Z 24010KT 9000 {cloud} 12/08 Q1015")!.Appeal);

    [Theory]
    [InlineData("1900", WeatherAppeal.Challenging)]
    [InlineData("2000", WeatherAppeal.Neither)]
    public void Reduced_visibility(string vis, WeatherAppeal expected) =>
        Assert.Equal(expected, Judge($"EIDW 051200Z 24010KT {vis} BR SCT030 12/08 Q1015")!.Appeal);

    [Fact]
    public void Statute_miles_are_judged_too() =>
        Assert.Equal(WeatherAppeal.Challenging, Judge("KBOS 051154Z 04010KT 1SM BR OVC004 03/02 A2992")!.Appeal);

    // ---- crosswind ----

    [Theory]
    [InlineData(190, 12, 100, 12)]   // straight across
    [InlineData(280, 30, 280, 0)]    // down the runway
    [InlineData(240, 22, 280, 14.14)]
    [InlineData(10, 20, 350, 6.84)]  // across north
    public void Crosswind_component(double from, double kts, double heading, double expected) =>
        Assert.Equal(expected, FsaFlyNextWeather.CrosswindComponent(from, kts, heading), 2);

    [Fact]
    public void Crosswind_is_measured_on_the_runway_into_wind()
    {
        var c = FsaFlyNextWeather.Crosswind(EastWest, 240, 22)!;
        Assert.Equal("28L", c.Runway);
        Assert.Equal(14, c.Knots);
    }

    [Fact]
    public void No_crosswind_without_runways_a_direction_or_a_real_wind()
    {
        Assert.Null(FsaFlyNextWeather.Crosswind(null, 240, 22));
        Assert.Null(FsaFlyNextWeather.Crosswind(new List<Runway>(), 240, 22));
        Assert.Null(FsaFlyNextWeather.Crosswind(EastWest, -1, 22));
        Assert.Null(FsaFlyNextWeather.Crosswind(EastWest, 240, 3));
    }

    [Fact]
    public void A_crosswind_of_twelve_knots_makes_a_moderate_wind_a_challenge()
    {
        // 15 knots at 54 degrees to runway 28L: 12 across. Without runway data the same report is nothing special.
        const string metar = "EIDW 051200Z 22615KT 9999 FEW030 12/08 Q1015";
        var w = Judge(metar, EastWest)!;
        Assert.Equal(WeatherAppeal.Challenging, w.Appeal);
        Assert.Equal("wind 226 at 15 knots, about 12 knots across runway 28L", w.Words);
        Assert.Equal(WeatherAppeal.Neither, Judge(metar)!.Appeal);
    }

    [Fact]
    public void Eleven_knots_across_is_not_a_challenge() =>
        Assert.Equal(WeatherAppeal.Neither, Judge("EIDW 051200Z 23015KT 9999 FEW030 12/08 Q1015", EastWest)!.Appeal);   // 50 degrees off: 11.5, said as 11

    [Fact]
    public void Runways_are_not_asked_for_when_the_wind_is_too_light_to_matter()
    {
        bool asked = false;
        FsaFlyNextWeather.Judge("EIDW 051200Z 19011KT 9999 FEW030 12/08 Q1015", () => { asked = true; return EastWest; });
        Assert.False(asked);
    }

    [Fact]
    public void A_strong_wind_down_the_runway_says_nothing_about_a_crosswind()
    {
        var w = Judge("EIDW 051200Z 28022G35KT 9999 FEW030 12/08 Q1015", EastWest)!;
        Assert.Equal(WeatherAppeal.Challenging, w.Appeal);
        Assert.Equal("wind 280 at 22 knots gusting 35", w.Words);
    }

    [Fact]
    public void A_variable_wind_is_never_given_a_crosswind()
    {
        var w = Judge("EIDW 051200Z VRB22KT 9999 FEW030 12/08 Q1015", EastWest)!;
        Assert.Equal("variable wind at 22 knots", w.Words);
    }

    // ---- the words ----

    [Fact]
    public void Challenge_words_give_the_wind_the_crosswind_the_cloud_and_the_visibility()
    {
        var w = Judge("EIDW 051200Z 24022G35KT 1800 RA BKN004 12/11 Q0995", EastWest)!;
        Assert.Equal("wind 240 at 22 knots gusting 35, about 14 knots across runway 28L, cloud at 400 feet, visibility 1,800 metres", w.Words);
    }

    [Fact]
    public void With_no_runway_data_nothing_is_said_about_runways()
    {
        var w = Judge("EIDW 051200Z 24022G35KT 9999 FEW030 12/08 Q1015")!;
        Assert.Equal("wind 240 at 22 knots gusting 35", w.Words);
        Assert.DoesNotContain("runway", w.Words);
    }

    [Fact]
    public void The_trend_is_not_the_weather_now()
    {
        // the wind now is light; the 30 knots is forecast
        var w = Judge("EIDW 051200Z 24006KT 9999 FEW030 12/08 Q1015 TEMPO 27030G40KT 2000 SHRA")!;
        Assert.Equal(WeatherAppeal.Calm, w.Appeal);
        Assert.Equal("wind 240 at 6 knots, visibility 10 kilometres or more", w.Words);
    }

    // ---- calm ----

    [Theory]
    [InlineData("24008KT 9999 FEW030", WeatherAppeal.Calm)]
    [InlineData("24009KT 9999 FEW030", WeatherAppeal.Neither)]       // over 8 knots
    [InlineData("24006G18KT 9999 FEW030", WeatherAppeal.Neither)]    // any gusts
    [InlineData("24006KT 5000 FEW030", WeatherAppeal.Calm)]          // 5 kilometres is enough
    [InlineData("24006KT 4900 FEW030", WeatherAppeal.Neither)]
    [InlineData("24006KT 9999 BKN010", WeatherAppeal.Calm)]          // a ceiling at 1,000 feet is enough
    [InlineData("24006KT 9999 BKN009", WeatherAppeal.Neither)]
    [InlineData("24006KT CAVOK", WeatherAppeal.Calm)]
    [InlineData("VRB03KT 9999 SKC", WeatherAppeal.Calm)]
    [InlineData("00000KT 9999 NSC", WeatherAppeal.Calm)]
    public void Calm_thresholds(string body, WeatherAppeal expected) =>
        Assert.Equal(expected, Judge($"LFMN 051200Z {body} 18/09 Q1020")!.Appeal);

    [Theory]
    [InlineData("LFMN 051200Z 24003KT CAVOK 18/09 Q1020", "wind 240 at 3 knots, visibility 10 kilometres or more")]
    [InlineData("LFMN 051200Z VRB03KT 9999 FEW040 18/09 Q1020", "variable wind at 3 knots, visibility 10 kilometres or more")]
    [InlineData("LFMN 051200Z 00000KT 8000 FEW040 18/09 Q1020", "no wind to speak of, visibility 8 kilometres")]
    public void Calm_words(string metar, string words) => Assert.Equal(words, Judge(metar)!.Words);

    [Fact]
    public void Numbers_do_not_follow_the_computer_s_language()
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Equal("wind 240 at 10 knots, visibility 1,800 metres", Judge("EIDW 051200Z 24010KT 1800 BR SCT030 12/11 Q0995")!.Words);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }
}
