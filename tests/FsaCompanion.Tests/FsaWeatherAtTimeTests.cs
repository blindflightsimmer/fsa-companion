using FsaCompanion.NavData;
using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>The forecast at a landing or departure time: which source is used, what counts as prevailing (EASA's
/// rule), how certain each finding is, the crosswind against the likely runway, and the words.</summary>
public class FsaWeatherAtTimeTests
{
    private static readonly DateTime Day = new(2026, 12, 12, 0, 0, 0, DateTimeKind.Utc);
    private static DateTime H(double hour) => Day.AddHours(hour);
    private static readonly DateTime At1420 = Day.AddHours(14).AddMinutes(20);

    private static FsaTafPeriod P(FsaTafPeriodKind kind, double from, double to, int? dir = null, int? kts = null, int? gust = null,
        int? vis = null, string wx = "", int? ceiling = null, string cover = "", bool cb = false, int? prob = null, double? becomes = null, int? shear = null) =>
        new(H(from), H(to), becomes is double b ? H(b) : null, kind, prob, dir, kts, gust, vis, wx, ceiling, cb, cover, shear);

    private static FsaTafPeriod Base(int? dir = 240, int? kts = 10, int? gust = null, int? vis = 9999, string wx = "", int? ceiling = null,
        string cover = "", bool cb = false, int? shear = null, double to = 24) =>
        P(FsaTafPeriodKind.Base, 0, to, dir, kts, gust, vis, wx, ceiling, cover, cb, shear: shear);

    private static FsaTaf Taf(params FsaTafPeriod[] periods) => new("EGLL", "", H(0), H(0), H(24), periods);

    private static Runway Rwy(string id, double heading, bool ils = false) =>
        new() { RunwayID = id, Heading = heading, Length = 9000, ILSFreq = ils ? 110.3 : 0, ILSHasGlideslope = ils };

    private static readonly List<Runway> EastWest = new() { Rwy("09R", 90), Rwy("27L", 270, ils: true) };

    private static WeatherAtTime Landing(FsaTaf? taf, DateTime? when = null, string? metar = null, List<Runway>? runways = null, DateTime? now = null) =>
        FsaWeatherAtTime.Assess(taf, metar, when ?? At1420, now ?? H(8), runways, "A320", arrival: true);

    private static WeatherAtTime Departure(FsaTaf? taf, string? metar = null, DateTime? when = null, DateTime? now = null) =>
        FsaWeatherAtTime.Assess(taf, metar, when ?? At1420, now ?? H(14), null, null, arrival: false);

    // ---- the description ----

    [Fact]
    public void The_forecast_for_the_hour_is_one_plain_line()
    {
        var w = Landing(Taf(Base(240, 18, 32, 9999, "RA", 1200, "BKN")));
        Assert.Equal(WeatherAtTimeSource.Forecast, w.Source);
        Assert.Equal(new[] { "Forecast for 14:20 UTC: wind 240 degrees at 18 knots gusting 32, rain, broken cloud at 1,200 feet." }, w.Lines);
        Assert.Empty(w.Findings);
    }

    [Fact]
    public void Temporary_and_probable_changes_each_get_a_line_with_only_what_changes()
    {
        var w = Landing(Taf(Base(),
            P(FsaTafPeriodKind.Temporary, 12, 16, wx: "+TSRA"),
            P(FsaTafPeriodKind.Probable, 13, 18, vis: 3000, wx: "BR", prob: 30),
            P(FsaTafPeriodKind.Temporary, 14, 18, 280, 20, 35, ceiling: 400, cover: "OVC", prob: 40)));
        Assert.Equal(new[]
        {
            "Forecast for 14:20 UTC: wind 240 degrees at 10 knots.",
            "At times: heavy thunderstorm with rain.",
            "30 percent chance: visibility 3,000 metres, mist.",
            "40 percent chance, at times: wind 280 degrees at 20 knots gusting 35, overcast at 400 feet.",
        }, w.Lines);
    }

    [Fact]
    public void Calm_variable_obscured_and_wind_shear_have_their_words()
    {
        Assert.Equal("Forecast for 14:20 UTC: wind calm, visibility 200 metres, fog, sky obscured, vertical visibility 100 feet.",
            Landing(Taf(Base(0, 0, null, 200, "FG", 100, "VV"))).Lines[0]);
        Assert.Equal("Forecast for 14:20 UTC: variable wind at 4 knots, thunderstorm cloud, wind shear at 1,500 feet.",
            Landing(Taf(Base(-1, 4, cb: true, shear: 1500))).Lines[0]);
    }

    // ---- which source ----

    [Fact]
    public void Outside_the_forecast_but_within_two_hours_the_latest_report_is_the_prevailing_condition()
    {
        var w = Landing(null, metar: "EGLL 121350Z 24018G32KT 3000 RA BKN012 08/06 Q1002 TEMPO 0800 +TSRA", now: H(13));
        Assert.Equal(WeatherAtTimeSource.CurrentReport, w.Source);
        Assert.Equal(new[] { "Latest report, used for 14:20 UTC: wind 240 degrees at 18 knots gusting 32, visibility 3,000 metres, rain, broken cloud at 1,200 feet." }, w.Lines);
        Assert.Empty(w.Findings);
    }

    [Fact]
    public void A_forecast_that_has_run_out_gives_way_to_the_report()
    {
        var old = new FsaTaf("EGLL", "", H(0), H(0), H(12), new[] { Base(to: 12, wx: "TSRA") });
        var w = Landing(old, metar: "EGLL 121350Z 24008KT 9999 FEW030 08/06 Q1002", now: H(13));
        Assert.Equal(WeatherAtTimeSource.CurrentReport, w.Source);
        Assert.Equal("Latest report, used for 14:20 UTC: wind 240 degrees at 8 knots.", w.Lines[0]);
    }

    [Fact]
    public void The_forecast_wins_over_the_report_when_it_covers_the_time()
    {
        var w = Landing(Taf(Base()), metar: "EGLL 121350Z 24018G32KT 3000 RA BKN012 08/06 Q1002", now: H(14));
        Assert.Equal(WeatherAtTimeSource.Forecast, w.Source);
    }

    [Fact]
    public void A_report_more_than_two_hours_from_the_time_is_not_a_forecast()
    {
        var w = Landing(null, metar: "EGLL 121350Z 24018KT 9999 08/06 Q1002", now: H(12));
        Assert.Equal(WeatherAtTimeSource.None, w.Source);
        Assert.Null(w.Prevailing);
        Assert.Empty(w.Findings);
        Assert.Equal(new[] { "No forecast covers your landing time." }, w.Lines);
    }

    [Fact]
    public void With_nothing_at_all_a_departure_is_told_so_in_its_own_words()
    {
        var w = Departure(null);
        Assert.Equal(WeatherAtTimeSource.None, w.Source);
        Assert.Equal(new[] { "No forecast covers your departure time." }, w.Lines);
        Assert.False(w.DeIcingLikely);
    }

    // ---- certainty ----

    [Theory]
    [InlineData(FsaTafPeriodKind.Temporary, null, WeatherCertainty.Temporary, "At times: thunderstorm with rain.")]
    [InlineData(FsaTafPeriodKind.Temporary, 40, WeatherCertainty.Probable40, "40 percent chance, at times: thunderstorm with rain.")]
    [InlineData(FsaTafPeriodKind.Probable, 40, WeatherCertainty.Probable40, "40 percent chance: thunderstorm with rain.")]
    [InlineData(FsaTafPeriodKind.Probable, 30, WeatherCertainty.Probable30, "30 percent chance: thunderstorm with rain.")]
    [InlineData(FsaTafPeriodKind.Temporary, 30, WeatherCertainty.Probable30Temporary, "30 percent chance, at times: thunderstorm with rain.")]
    public void A_thunderstorm_is_as_certain_as_its_period(FsaTafPeriodKind kind, int? prob, WeatherCertainty certainty, string words)
    {
        var w = Landing(Taf(Base(), P(kind, 12, 16, wx: "TSRA", prob: prob)));
        Assert.Equal(new[] { new WeatherFinding(WeatherFindingKind.Thunderstorm, certainty, words) }, w.Findings);
    }

    [Fact]
    public void A_prevailing_thunderstorm_is_prevailing_and_a_thunderstorm_cloud_counts_as_one()
    {
        Assert.Equal(new[] { new WeatherFinding(WeatherFindingKind.Thunderstorm, WeatherCertainty.Prevailing, "Thunderstorm with rain.") },
            Landing(Taf(Base(wx: "TSRA"))).Findings);
        Assert.Equal(new[] { new WeatherFinding(WeatherFindingKind.Thunderstorm, WeatherCertainty.Prevailing, "Thunderstorm cloud.") },
            Landing(Taf(Base(cb: true))).Findings);
    }

    [Fact]
    public void One_kind_at_several_certainties_keeps_only_the_most_certain()
    {
        var w = Landing(Taf(Base(),
            P(FsaTafPeriodKind.Probable, 12, 16, wx: "+TSRA", prob: 30),
            P(FsaTafPeriodKind.Temporary, 13, 16, wx: "TS")));
        Assert.Equal(new[] { new WeatherFinding(WeatherFindingKind.Thunderstorm, WeatherCertainty.Temporary, "At times: thunderstorm.") }, w.Findings);
    }

    [Fact]
    public void Steady_snow_in_a_temporary_period_is_persistent_so_it_counts_as_prevailing()
    {
        var w = Landing(Taf(Base(), P(FsaTafPeriodKind.Temporary, 12, 16, wx: "SN")));
        Assert.Equal(new[] { new WeatherFinding(WeatherFindingKind.Snow, WeatherCertainty.Prevailing, "At times: snow.") }, w.Findings);
    }

    [Fact]
    public void Snow_showers_are_not_persistent_and_neither_is_anything_in_a_probable_temporary_period()
    {
        Assert.Equal(new[] { new WeatherFinding(WeatherFindingKind.Snow, WeatherCertainty.Temporary, "At times: heavy snow showers.") },
            Landing(Taf(Base(), P(FsaTafPeriodKind.Temporary, 12, 16, wx: "+SHSN"))).Findings);
        Assert.Equal(new[] { new WeatherFinding(WeatherFindingKind.Snow, WeatherCertainty.Probable30Temporary, "30 percent chance, at times: snow.") },
            Landing(Taf(Base(), P(FsaTafPeriodKind.Temporary, 12, 16, wx: "SN", prob: 30))).Findings);
    }

    [Fact]
    public void Freezing_rain_and_blowing_snow_are_found_and_light_drizzle_is_not_snow()
    {
        var w = Landing(Taf(Base(wx: "-FZRA BLSN -DZ")));
        Assert.Equal(new[]
        {
            new WeatherFinding(WeatherFindingKind.Snow, WeatherCertainty.Prevailing, "Blowing snow."),
            new WeatherFinding(WeatherFindingKind.FreezingRain, WeatherCertainty.Prevailing, "Light freezing rain."),
        }, w.Findings);
        Assert.Empty(Landing(Taf(Base(wx: "-DZ"))).Findings);
    }

    [Fact]
    public void Weather_in_the_vicinity_is_not_at_the_airport()
    {
        var w = Landing(Taf(Base(wx: "VCTS")));
        Assert.Empty(w.Findings);
        Assert.Equal("Forecast for 14:20 UTC: wind 240 degrees at 10 knots, thunderstorm in the vicinity.", w.Lines[0]);
    }

    // ---- EASA: from, becoming, and the hour either side ----

    [Fact]
    public void A_becoming_deterioration_applies_from_the_start_of_its_change()
    {
        var taf = Taf(Base(to: 12), P(FsaTafPeriodKind.Becoming, 12, 24, 240, 10, vis: 9999, wx: "TSRA", becomes: 14));
        Assert.Empty(Landing(taf, H(10.5)).Findings);                    // the hour after 10:30 ends before the change begins
        Assert.Single(Landing(taf, H(11.5)).Findings);                   // 12:00 is within the hour after
        Assert.Equal(WeatherCertainty.Prevailing, Landing(taf, H(12.5)).Findings[0].Certainty);
        Assert.Equal("Forecast for 12:30 UTC: wind 240 degrees at 10 knots, thunderstorm with rain.", Landing(taf, H(12.5)).Lines[0]);
    }

    [Fact]
    public void A_becoming_improvement_applies_only_from_the_end_of_its_change()
    {
        var taf = Taf(Base(wx: "TSRA", to: 12), P(FsaTafPeriodKind.Becoming, 12, 24, 240, 10, vis: 9999, becomes: 14));
        Assert.Single(Landing(taf, H(13)).Findings);                     // still changing: the thunderstorm counts
        Assert.Single(Landing(taf, H(14.75)).Findings);                  // the hour before 14:45 reaches into the change
        Assert.Empty(Landing(taf, H(15)).Findings);                      // a full hour after the change is complete
    }

    [Fact]
    public void While_becoming_the_worse_of_old_and_new_counts_element_by_element()
    {
        var taf = Taf(Base(240, 10, null, 9999, "", 300, "OVC", to: 12),
            P(FsaTafPeriodKind.Becoming, 12, 24, 300, 25, 40, vis: 2000, wx: "RA", ceiling: 1500, cover: "BKN", becomes: 14));
        Assert.Equal("Forecast for 13:00 UTC: wind 300 degrees at 25 knots gusting 40, visibility 2,000 metres, rain, overcast at 300 feet.",
            Landing(taf, H(13)).Lines[0]);
        Assert.Equal("Forecast for 16:00 UTC: wind 300 degrees at 25 knots gusting 40, visibility 2,000 metres, rain, broken cloud at 1,500 feet.",
            Landing(taf, H(16)).Lines[0]);
    }

    [Fact]
    public void A_base_period_given_the_end_of_the_whole_forecast_still_ends_where_the_next_period_begins()
    {
        // as the service gives a base period that a BECMG follows at once (YSSY, 2026-12-11)
        var taf = Taf(Base(180, 8, null, 9999, "", 1300, "BKN", to: 24), P(FsaTafPeriodKind.Becoming, 0, 6, 90, 10, vis: 9999, becomes: 1));
        Assert.Equal("Forecast for 00:30 UTC: wind 090 degrees at 10 knots, broken cloud at 1,300 feet.", Landing(taf, H(0.5)).Lines[0]);
        Assert.Equal("Forecast for 03:00 UTC: wind 090 degrees at 10 knots.", Landing(taf, H(3)).Lines[0]);
    }

    [Fact]
    public void A_from_period_applies_from_its_start_and_counts_within_the_hour_before_it()
    {
        var taf = Taf(Base(to: 16), P(FsaTafPeriodKind.From, 16, 24, 240, 10, vis: 9999, wx: "TSRA"));
        Assert.Empty(Landing(taf, H(15)).Findings);
        Assert.Single(Landing(taf, H(15.5)).Findings);
        Assert.Single(Landing(taf, H(18)).Findings);
    }

    [Fact]
    public void A_temporary_period_counts_from_one_hour_before_it_to_one_hour_after_it()
    {
        var taf = Taf(Base(), P(FsaTafPeriodKind.Temporary, 16, 18, wx: "TSRA"));
        Assert.Empty(Landing(taf, H(15)).Findings);
        Assert.Single(Landing(taf, H(15.5)).Findings);
        Assert.Single(Landing(taf, H(18.5)).Findings);
        Assert.Empty(Landing(taf, H(19)).Findings);
        Assert.Equal(new[] { "Forecast for 19:00 UTC: wind 240 degrees at 10 knots." }, Landing(taf, H(19)).Lines);
    }

    // ---- runway and crosswind ----

    [Fact]
    public void The_likely_runway_is_named_with_its_ils_and_the_crosswind_comes_from_the_gust()
    {
        var w = Landing(Taf(Base(240, 18, 32)), runways: EastWest);
        Assert.Equal("27L", w.LikelyRunway);
        Assert.True(w.LikelyRunwayHasIls);
        Assert.Equal(16, w.CrosswindKts);
        Assert.Equal("Likely runway 27 left, with an ILS. Crosswind 16 knots in gusts.", w.Lines[^1]);
        Assert.Empty(w.Findings);
    }

    [Fact]
    public void A_crosswind_within_five_knots_of_the_dry_limit_is_near_it()
    {
        var w = Landing(Taf(Base(220, 25, 40)), runways: EastWest);
        Assert.Equal(new[] { new WeatherFinding(WeatherFindingKind.CrosswindNearLimit, WeatherCertainty.Prevailing,
            "Crosswind 31 knots in gusts on runway 27 left, near the 35 knot limit.") }, w.Findings);
        Assert.Equal("Likely runway 27 left, with an ILS. Crosswind 31 knots in gusts.", w.Lines[^1]);
    }

    [Fact]
    public void The_same_crosswind_with_rain_forecast_is_over_the_wet_limit()
    {
        var w = Landing(Taf(Base(220, 25, 40, wx: "-RA")), runways: EastWest);
        Assert.Equal(new[] { new WeatherFinding(WeatherFindingKind.CrosswindOverLimit, WeatherCertainty.Prevailing,
            "Crosswind 31 knots in gusts on runway 27 left, over the 30 knot limit for a wet runway.") }, w.Findings);
    }

    [Fact]
    public void Without_a_gust_the_mean_wind_is_used()
    {
        var w = Landing(Taf(Base(200, 34)), runways: EastWest);
        Assert.Equal(new[] { new WeatherFinding(WeatherFindingKind.CrosswindNearLimit, WeatherCertainty.Prevailing,
            "Crosswind 32 knots on runway 27 left, near the 35 knot limit.") }, w.Findings);
    }

    [Fact]
    public void A_temporary_gust_over_the_limit_is_found_at_its_own_certainty_beside_the_prevailing_one()
    {
        var w = Landing(Taf(Base(220, 25, 40), P(FsaTafPeriodKind.Temporary, 12, 16, 210, 30, 48)), runways: EastWest);
        Assert.Equal(new[]
        {
            new WeatherFinding(WeatherFindingKind.CrosswindNearLimit, WeatherCertainty.Prevailing, "Crosswind 31 knots in gusts on runway 27 left, near the 35 knot limit."),
            new WeatherFinding(WeatherFindingKind.CrosswindOverLimit, WeatherCertainty.Temporary, "At times: crosswind 42 knots in gusts on runway 27 left, over the 35 knot limit."),
            new WeatherFinding(WeatherFindingKind.StrongWind, WeatherCertainty.Temporary, "At times: wind 210 degrees at 30 knots gusting 48."),
        }, w.Findings);
    }

    [Fact]
    public void Temporary_rain_lowers_the_limit_for_the_prevailing_wind()
    {
        var w = Landing(Taf(Base(220, 25, 40), P(FsaTafPeriodKind.Temporary, 12, 16, wx: "SHRA")), runways: EastWest);
        Assert.Equal(new[]
        {
            new WeatherFinding(WeatherFindingKind.CrosswindNearLimit, WeatherCertainty.Prevailing, "Crosswind 31 knots in gusts on runway 27 left, near the 35 knot limit."),
            new WeatherFinding(WeatherFindingKind.CrosswindOverLimit, WeatherCertainty.Temporary, "At times: crosswind 31 knots in gusts on runway 27 left, over the 30 knot limit for a wet runway."),
        }, w.Findings);
    }

    [Fact]
    public void A_likely_runway_without_an_ils_is_said_plainly()
    {
        var w = Landing(Taf(Base(110, 10)), runways: new List<Runway> { Rwy("09", 90), Rwy("27", 270) });
        Assert.Equal("09", w.LikelyRunway);
        Assert.False(w.LikelyRunwayHasIls);
        Assert.Equal(3, w.CrosswindKts);
        Assert.Equal("Likely runway 09. Runway 09 has no ILS.", w.Lines[^1]);
    }

    [Fact]
    public void A_localizer_without_a_glideslope_is_not_an_ils()
    {
        var w = Landing(Taf(Base(110, 10)), runways: new List<Runway> { new() { RunwayID = "09", Heading = 90, Length = 9000, ILSFreq = 110.3, ILSHasGlideslope = false } });
        Assert.Equal("Likely runway 09. Runway 09 has no ILS.", w.Lines[^1]);
    }

    [Fact]
    public void A_variable_wind_picks_the_ils_runway_and_gives_no_crosswind()
    {
        var w = Landing(Taf(Base(-1, 12)), runways: EastWest);
        Assert.Null(w.CrosswindKts);
        Assert.Equal("Likely runway 27 left, with an ILS.", w.Lines[^1]);
    }

    [Fact]
    public void A_closed_runway_is_not_the_likely_one_and_a_departure_is_not_told_about_the_ils()
    {
        var runways = new List<Runway> { Rwy("09R", 90), Rwy("27L", 270, ils: true), Rwy("27R", 270, ils: true) };
        runways[1].IsClosed = true;
        Assert.Equal("27R", Landing(Taf(Base(270, 10)), runways: runways).LikelyRunway);
        var d = FsaWeatherAtTime.Assess(Taf(Base(270, 10)), null, At1420, H(8), runways, null, arrival: false);
        Assert.Equal("Likely runway 27 right.", d.Lines[^1]);
    }

    [Fact]
    public void Without_runway_data_there_is_no_runway_line()
    {
        var w = Landing(Taf(Base(220, 25, 40)));
        Assert.Null(w.LikelyRunway);
        Assert.Empty(w.Findings);
        Assert.Single(w.Lines);
    }

    // ---- wind, wind shear ----

    [Fact]
    public void Thirty_five_knots_or_gusts_of_forty_five_are_a_strong_wind()
    {
        Assert.Equal(new[] { new WeatherFinding(WeatherFindingKind.StrongWind, WeatherCertainty.Prevailing, "Wind 240 degrees at 38 knots gusting 50.") },
            Landing(Taf(Base(240, 38, 50))).Findings);
        Assert.Single(Landing(Taf(Base(240, 35))).Findings);
        Assert.Single(Landing(Taf(Base(240, 20, 45))).Findings);
        Assert.Empty(Landing(Taf(Base(240, 34, 44))).Findings);
    }

    [Fact]
    public void Wind_shear_in_the_forecast_or_the_report_is_a_finding()
    {
        Assert.Equal(new[] { new WeatherFinding(WeatherFindingKind.Windshear, WeatherCertainty.Prevailing, "Wind shear at 1,500 feet.") },
            Landing(Taf(Base(shear: 1500))).Findings);
        var report = Landing(null, metar: "EGLL 121350Z 24010KT 9999 FEW030 08/06 Q1002 WS R27L", now: H(14));
        Assert.Equal(new[] { new WeatherFinding(WeatherFindingKind.Windshear, WeatherCertainty.Prevailing, "Wind shear.") }, report.Findings);
        Assert.Equal("Latest report, used for 14:20 UTC: wind 240 degrees at 10 knots, wind shear.", report.Lines[0]);
    }

    // ---- low visibility: information only ----

    [Fact]
    public void Low_visibility_is_one_calm_line_about_the_autoland_and_nothing_else()
    {
        var w = Landing(Taf(Base(240, 5, null, 300, "FG")));
        Assert.Equal(new[] { new WeatherFinding(WeatherFindingKind.AutolandNeeded, WeatherCertainty.Prevailing, "Visibility 300 metres: an autoland will be needed.") }, w.Findings);
    }

    [Fact]
    public void A_low_ceiling_needs_an_autoland_too_and_the_limits_are_under_550_metres_and_under_200_feet()
    {
        Assert.Equal("Cloud at 100 feet: an autoland will be needed.", Landing(Taf(Base(vis: 5000, ceiling: 100, cover: "OVC"))).Findings[0].Words);
        Assert.Equal("Visibility 200 metres and cloud at 100 feet: an autoland will be needed.", Landing(Taf(Base(vis: 200, ceiling: 100, cover: "VV"))).Findings[0].Words);
        Assert.Empty(Landing(Taf(Base(vis: 550, ceiling: 200, cover: "OVC"))).Findings);
    }

    [Fact]
    public void Fog_at_times_is_persistent_and_fog_with_showers_is_not()
    {
        Assert.Equal(new[] { new WeatherFinding(WeatherFindingKind.AutolandNeeded, WeatherCertainty.Prevailing, "30 percent chance: visibility 300 metres: an autoland will be needed.") },
            Landing(Taf(Base(), P(FsaTafPeriodKind.Probable, 12, 16, vis: 300, wx: "FG", prob: 30))).Findings);
        var showers = Landing(Taf(Base(), P(FsaTafPeriodKind.Temporary, 12, 16, vis: 400, wx: "+SHRA")));
        Assert.Equal(WeatherCertainty.Temporary, Assert.Single(showers.Findings).Certainty);
    }

    [Fact]
    public void A_departure_is_not_told_about_an_autoland()
    {
        Assert.Empty(Departure(Taf(Base(240, 5, null, 300, "FG"))).Findings);
    }

    // ---- de-icing (departures) ----

    [Fact]
    public void Snow_or_freezing_rain_at_departure_means_de_icing_is_likely()
    {
        Assert.True(Departure(Taf(Base(wx: "-SN"))).DeIcingLikely);
        Assert.True(Departure(Taf(Base(), P(FsaTafPeriodKind.Temporary, 12, 16, wx: "FZDZ"))).DeIcingLikely);
        Assert.True(Departure(Taf(Base(), P(FsaTafPeriodKind.Probable, 12, 16, wx: "SHSN", prob: 40))).DeIcingLikely);
        Assert.False(Departure(Taf(Base(), P(FsaTafPeriodKind.Probable, 12, 16, wx: "SHSN", prob: 30))).DeIcingLikely);
        Assert.False(Departure(Taf(Base(wx: "RA"))).DeIcingLikely);
    }

    [Fact]
    public void Rain_or_freezing_fog_at_one_degree_or_less_means_de_icing_and_the_temperature_comes_from_the_report()
    {
        Assert.True(Departure(Taf(Base(wx: "RA")), "EGLL 121350Z 24010KT 6000 RA BKN012 01/00 Q1002").DeIcingLikely);
        Assert.True(Departure(Taf(Base(wx: "FZFG")), "EGLL 121350Z 24010KT 0300 FZFG VV001 M02/M02 Q1002").DeIcingLikely);
        Assert.False(Departure(Taf(Base(wx: "RA")), "EGLL 121350Z 24010KT 6000 RA BKN012 02/00 Q1002").DeIcingLikely);
        Assert.False(Departure(Taf(Base()), "EGLL 121350Z 24010KT 9999 FEW030 M05/M09 Q1002").DeIcingLikely);
        // a report from hours before the departure says nothing about the temperature then
        Assert.False(Departure(Taf(Base(wx: "RA")), "EGLL 121350Z 24010KT 6000 RA BKN012 01/00 Q1002", now: H(8)).DeIcingLikely);
    }

    [Fact]
    public void De_icing_is_never_flagged_for_an_arrival()
    {
        Assert.False(Landing(Taf(Base(wx: "+SN"))).DeIcingLikely);
    }

    // ---- a model forecast standing in for a TAF ----

    [Fact]
    public void A_model_forecast_is_assessed_like_a_forecast()
    {
        var taf = FsaTaf.FromForecast("BIKF", H(14), 240, 18, 30, thunder: true, snow: false, freezingRain: false, visibilityMetres: 9999);
        var w = Landing(taf, runways: EastWest);
        Assert.Equal(WeatherAtTimeSource.Forecast, w.Source);
        Assert.Equal(new[]
        {
            "Forecast for 14:20 UTC: wind 240 degrees at 18 knots gusting 30, thunderstorm.",
            "Likely runway 27 left, with an ILS. Crosswind 15 knots in gusts.",
        }, w.Lines);
        Assert.Equal(new[] { new WeatherFinding(WeatherFindingKind.Thunderstorm, WeatherCertainty.Prevailing, "Thunderstorm.") }, w.Findings);
    }

    [Theory]
    [InlineData("27L", "27 left")]
    [InlineData("09R", "09 right")]
    [InlineData("18C", "18 centre")]
    [InlineData("04", "04")]
    public void Runway_sides_are_spoken_as_words(string id, string words) => Assert.Equal(words, FsaWeatherAtTime.RunwayWords(id));
}
