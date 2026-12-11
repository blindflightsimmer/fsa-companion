using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class OpenMeteoWindsTests
{
    private static readonly DateTime Noon = new(2026, 12, 12, 12, 10, 0, DateTimeKind.Utc);

    [Fact]
    public void The_two_levels_either_side_of_the_cruise_level_are_asked_for()
    {
        Assert.Equal([250, 225], OpenMeteoWinds.LevelsFor(36000));
        Assert.Equal([200, 175], OpenMeteoWinds.LevelsFor(39000));
        Assert.Equal([400, 350], OpenMeteoWinds.LevelsFor(25000));
        Assert.Equal([500], OpenMeteoWinds.LevelsFor(10000));
        Assert.Equal([150], OpenMeteoWinds.LevelsFor(60000));
    }

    [Fact]
    public void A_time_is_read_at_the_nearest_forecast_hour()
    {
        Assert.Equal("2026-12-12T12:00", OpenMeteoWinds.Hour(new DateTime(2026, 12, 12, 12, 29, 0, DateTimeKind.Utc)));
        Assert.Equal("2026-12-12T13:00", OpenMeteoWinds.Hour(new DateTime(2026, 12, 12, 12, 30, 0, DateTimeKind.Utc)));
        Assert.Equal("2026-12-13T00:00", OpenMeteoWinds.Hour(new DateTime(2026, 12, 12, 23, 45, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void The_aloft_request_lists_every_point_asks_for_knots_and_spans_the_hours()
    {
        var points = new List<WindPoint> { new(51.468, -0.46, Noon), new(55, -20, Noon.AddHours(2).AddMinutes(30)) };
        Assert.Equal("https://api.open-meteo.com/v1/gfs?latitude=51.47,55.00&longitude=-0.46,-20.00" +
            "&hourly=wind_speed_250hPa,wind_direction_250hPa,temperature_250hPa,wind_speed_225hPa,wind_direction_225hPa,temperature_225hPa" +
            "&wind_speed_unit=kn&timezone=GMT&start_hour=2026-12-12T12:00&end_hour=2026-12-12T15:00",
            OpenMeteoWinds.AloftUrl(points, OpenMeteoWinds.LevelsFor(36000)));
    }

    [Fact]
    public void The_surface_request_asks_for_one_hour_in_knots()
    {
        Assert.Equal("https://api.open-meteo.com/v1/forecast?latitude=64.13&longitude=-21.94" +
            "&hourly=wind_speed_10m,wind_direction_10m,wind_gusts_10m,weather_code,snowfall,visibility,temperature_2m,precipitation" +
            "&wind_speed_unit=kn&models=gfs_seamless&timezone=GMT&start_hour=2026-12-12T12:00&end_hour=2026-12-12T12:00",
            OpenMeteoWinds.SurfaceUrl(64.13, -21.94, Noon));
    }

    [Fact]
    public void More_than_20_points_are_thinned_evenly_keeping_both_ends()
    {
        var points = Enumerable.Range(0, 39).Select(i => new WindPoint(50, -i, Noon)).ToList();
        var kept = OpenMeteoWinds.Thin(points, 20);
        Assert.Equal(20, kept.Count);
        Assert.Equal(0, kept[0].Lon);
        Assert.Equal(-38, kept[^1].Lon);
        Assert.Equal(-2, kept[1].Lon);
        Assert.Same(points, OpenMeteoWinds.Thin(points, 39));
    }

    private const string Single = """
        {"latitude":51.5,"longitude":-0.5,"hourly_units":{"time":"iso8601","wind_speed_250hPa":"kn"},
         "hourly":{"time":["2026-12-12T11:00","2026-12-12T12:00","2026-12-12T13:00"],
          "wind_speed_250hPa":[10.0,80.0,30.0],"wind_direction_250hPa":[100,270,120],"temperature_250hPa":[-40.0,-50.0,-41.0],
          "wind_speed_225hPa":[11.0,80.0,31.0],"wind_direction_225hPa":[101,270,121],"temperature_225hPa":[-44.0,-54.0,-45.0]}}
        """;

    [Fact]
    public void A_single_point_answer_is_one_object_read_at_the_points_own_hour()
    {
        var winds = OpenMeteoWinds.ParseAloft(Single, [new WindPoint(51.47, -0.46, Noon)], 36000)!;
        var w = Assert.Single(winds);
        Assert.Equal(51.47, w.Lat);
        Assert.Equal(-0.46, w.Lon);
        Assert.Equal(Noon, w.WhenUtc);
        Assert.Equal(270, w.DirFromTrue, 3);
        Assert.Equal(80, w.Kts, 3);
        // flight level 360 is about 227 hectopascals: nine tenths of the way from 250 to 225
        Assert.InRange(w.TempC, -53.8, -53.4);
    }

    private const string Several = """
        [{"latitude":51.5,"longitude":-0.5,
          "hourly":{"time":["2026-12-12T12:00","2026-12-12T13:00","2026-12-12T14:00"],
           "wind_speed_300hPa":[100.0,1.0,1.0],"wind_direction_300hPa":[350,1,1],"temperature_300hPa":[-45.0,0,0],
           "wind_speed_200hPa":[100.0,1.0,1.0],"wind_direction_200hPa":[10,1,1],"temperature_200hPa":[-55.0,0,0]}},
         {"latitude":53.0,"longitude":-10.0,
          "hourly":{"time":["2026-12-12T12:00","2026-12-12T13:00","2026-12-12T14:00"],
           "wind_speed_300hPa":[1.0,null,1.0],"wind_direction_300hPa":[1,null,1],"temperature_300hPa":[0,null,0],
           "wind_speed_200hPa":[1.0,null,1.0],"wind_direction_200hPa":[1,null,1],"temperature_200hPa":[0,null,0]}},
         {"latitude":55.0,"longitude":-20.0,
          "hourly":{"time":["2026-12-12T12:00","2026-12-12T13:00","2026-12-12T14:00"],
           "wind_speed_300hPa":[1.0,1.0,60.0],"wind_direction_300hPa":[1,1,240],"temperature_300hPa":[0,0,-44.0],
           "wind_speed_200hPa":[1.0,1.0,null],"wind_direction_200hPa":[1,1,null],"temperature_200hPa":[0,0,null]}}]
        """;

    [Fact]
    public void A_several_point_answer_is_an_array_each_read_at_its_own_hour_with_null_values_skipped()
    {
        var points = new List<WindPoint> { new(51.47, -0.46, Noon), new(53, -10, Noon.AddHours(1)), new(55, -20, Noon.AddHours(2)) };
        int cruise = 34100; // close to half way between 300 and 200 hectopascals
        var winds = OpenMeteoWinds.ParseAloft(Several, points, cruise)!;
        Assert.Equal(2, winds.Count); // the second point's hour is all null
        Assert.Equal(51.47, winds[0].Lat);
        Assert.True(Math.Min(winds[0].DirFromTrue, 360 - winds[0].DirFromTrue) < 1.5, $"direction {winds[0].DirFromTrue}");
        Assert.InRange(winds[0].Kts, 98, 99); // through north, never from the south as averaging 350 and 010 would give
        Assert.InRange(winds[0].TempC, -50.5, -49);
        // the third point has only its lower level at that hour: used as it is
        Assert.Equal(55, winds[1].Lat);
        Assert.Equal(240, winds[1].DirFromTrue, 3);
        Assert.Equal(60, winds[1].Kts, 3);
        Assert.Equal(-44, winds[1].TempC, 3);
    }

    [Fact]
    public void An_answer_for_a_different_number_of_points_or_a_missing_hour_gives_nothing()
    {
        Assert.Null(OpenMeteoWinds.ParseAloft(Single, [new WindPoint(51.47, -0.46, Noon), new WindPoint(53, -10, Noon)], 36000));
        Assert.Empty(OpenMeteoWinds.ParseAloft(Single, [new WindPoint(51.47, -0.46, Noon.AddDays(1))], 36000)!);
        Assert.Empty(OpenMeteoWinds.ParseAloft("""{"error":true,"reason":"x"}""", [new WindPoint(51.47, -0.46, Noon)], 36000)!);
    }

    [Fact]
    public void A_surface_answer_gives_wind_gusts_weather_visibility_and_temperature()
    {
        const string json = """
            {"latitude":64.1,"longitude":-21.9,
             "hourly":{"time":["2026-12-12T12:00"],"wind_speed_10m":[22.4],"wind_direction_10m":[310],"wind_gusts_10m":[35.6],
              "weather_code":[73],"snowfall":[0.4],"visibility":[1800.0],"temperature_2m":[-3.2],"precipitation":[0.5]}}
            """;
        Assert.Equal(new SurfaceForecast(310, 22, 36, false, true, false, 1800, -3.2), OpenMeteoWinds.ParseSurface(json, Noon));
    }

    [Fact]
    public void A_surface_answer_with_null_extras_keeps_the_wind_and_one_with_no_wind_gives_nothing()
    {
        const string json = """
            {"hourly":{"time":["2026-12-12T12:00"],"wind_speed_10m":[8.0],"wind_direction_10m":[360],"wind_gusts_10m":[null],
              "weather_code":[95],"snowfall":[null],"visibility":[null],"temperature_2m":[null],"precipitation":[null]}}
            """;
        Assert.Equal(new SurfaceForecast(0, 8, null, true, false, false, null, null), OpenMeteoWinds.ParseSurface(json, Noon));
        Assert.Null(OpenMeteoWinds.ParseSurface("""{"hourly":{"time":["2026-12-12T12:00"],"wind_speed_10m":[null],"wind_direction_10m":[null]}}""", Noon));
        Assert.Null(OpenMeteoWinds.ParseSurface(json, Noon.AddHours(3)));
    }

    [Fact]
    public void Weather_codes_map_to_thunder_snow_and_freezing_rain()
    {
        foreach (int c in new[] { 95, 96, 99 }) Assert.True(OpenMeteoWinds.IsThunder(c));
        foreach (int c in new[] { 71, 73, 75, 77, 85, 86 }) Assert.True(OpenMeteoWinds.IsSnow(c));
        foreach (int c in new[] { 56, 57, 66, 67 }) Assert.True(OpenMeteoWinds.IsFreezingRain(c));
        foreach (int c in new[] { 0, 3, 45, 61, 65, 80, 82 })
        {
            Assert.False(OpenMeteoWinds.IsThunder(c));
            Assert.False(OpenMeteoWinds.IsSnow(c));
            Assert.False(OpenMeteoWinds.IsFreezingRain(c));
        }
        Assert.False(OpenMeteoWinds.IsSnow(95));
        Assert.False(OpenMeteoWinds.IsThunder(86));
    }

    [Fact]
    public void The_attribution_is_there_for_the_window_to_show()
    {
        Assert.Equal("Wind forecast by Open-Meteo.com", OpenMeteoWinds.Attribution);
    }
}
