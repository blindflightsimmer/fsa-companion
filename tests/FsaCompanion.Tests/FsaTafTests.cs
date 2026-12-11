using System.Text.Json;
using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>The Aviation Weather Center's decoded TAF (JSON) read into periods, and the one-period stand-in made
/// from a model forecast.</summary>
public class FsaTafTests
{
    // EGLL as served 2026-12-11 17:12 UTC, shortened to four of its periods
    private const string Egll = """
        [{"icaoId":"EGLL","issueTime":"2026-12-11T16:56:00.000Z","validTimeFrom":1797012000,"validTimeTo":1797120000,
        "rawTAF":"TAF EGLL 111656Z 1118/1224 35002KT 9999 FEW025 PROB30 1118/1124 8000 BECMG 1210/1213 BKN014 PROB40 TEMPO 1215/1220 3000 RADZ BKN004",
        "fcsts":[
        {"timeFrom":1797012000,"timeTo":1797069600,"timeBec":null,"fcstChange":null,"probability":null,"wdir":350,"wspd":2,"wgst":null,"wshearHgt":null,"visib":"6+","vertVis":null,"wxString":null,"clouds":[{"cover":"FEW","base":2500,"type":null}]},
        {"timeFrom":1797012000,"timeTo":1797033600,"timeBec":null,"fcstChange":"PROB","probability":30,"wdir":null,"wspd":null,"wgst":null,"wshearHgt":null,"visib":4.97,"vertVis":null,"wxString":null,"clouds":[]},
        {"timeFrom":1797069600,"timeTo":1797076800,"timeBec":1797080400,"fcstChange":"BECMG","probability":null,"wdir":350,"wspd":2,"wgst":null,"wshearHgt":null,"visib":"6+","vertVis":null,"wxString":null,"clouds":[{"cover":"BKN","base":1400,"type":null}]},
        {"timeFrom":1797087600,"timeTo":1797105600,"timeBec":null,"fcstChange":"TEMPO","probability":40,"wdir":null,"wspd":null,"wgst":null,"wshearHgt":null,"visib":1.86,"vertVis":null,"wxString":"RA DZ","clouds":[{"cover":"BKN","base":400,"type":null}]}
        ]}]
        """;

    private static DateTime Utc(int day, int hour, int minute = 0) => new(2026, 12, day, hour, minute, 0, DateTimeKind.Utc);

    private static FsaTaf One(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return FsaTaf.Parse(doc.RootElement[0])!;
    }

    [Fact]
    public void The_header_is_read_with_its_times_in_utc()
    {
        var taf = One(Egll);
        Assert.Equal("EGLL", taf.Icao);
        Assert.StartsWith("TAF EGLL 111656Z", taf.Raw);
        Assert.Equal(Utc(11, 16, 56), taf.IssuedUtc);
        Assert.Equal(DateTimeKind.Utc, taf.IssuedUtc.Kind);
        Assert.Equal(Utc(11, 18), taf.FromUtc);
        Assert.Equal(Utc(13, 0), taf.ToUtc);
        Assert.Equal(4, taf.Periods.Count);
    }

    [Fact]
    public void The_base_period_has_the_whole_conditions_and_six_plus_miles_is_ten_kilometres()
    {
        var p = One(Egll).Periods[0];
        Assert.Equal(new FsaTafPeriod(Utc(11, 18), Utc(12, 10), null, FsaTafPeriodKind.Base, null, 350, 2, null, 9999, "", null, false), p);
    }

    [Fact]
    public void A_probability_on_its_own_carries_only_what_changes_and_miles_become_round_metres()
    {
        var p = One(Egll).Periods[1];
        Assert.Equal(new FsaTafPeriod(Utc(11, 18), Utc(12, 0), null, FsaTafPeriodKind.Probable, 30, null, null, null, 8000, "", null, false), p);
    }

    [Fact]
    public void A_becoming_period_keeps_the_end_of_its_change()
    {
        var p = One(Egll).Periods[2];
        Assert.Equal(FsaTafPeriodKind.Becoming, p.Kind);
        Assert.Equal(Utc(12, 10), p.FromUtc);
        Assert.Equal(Utc(12, 13), p.BecomesUtc);
        Assert.Equal(Utc(12, 12), p.ToUtc);
        Assert.Equal(1400, p.CeilingFt);
        Assert.Equal("BKN", p.CeilingCover);
    }

    [Fact]
    public void Prob40_tempo_arrives_as_a_temporary_period_with_a_probability()
    {
        var p = One(Egll).Periods[3];
        Assert.Equal(new FsaTafPeriod(Utc(12, 15), Utc(12, 20), null, FsaTafPeriodKind.Temporary, 40, null, null, null, 3000, "RA DZ", 400, false, "BKN"), p);
    }

    [Fact]
    public void Variable_wind_obscured_sky_thunderstorm_cloud_and_wind_shear_are_read()
    {
        var taf = One("""
            [{"icaoId":"cyyt","rawTAF":"TAF CYYT","issueTime":"2026-12-11T17:40:00.000Z","validTimeFrom":1797012000,"validTimeTo":1797098400,"fcsts":[
            {"timeFrom":1797012000,"timeTo":1797019200,"timeBec":null,"fcstChange":null,"probability":null,"wdir":"VRB","wspd":15,"wgst":25,"wshearHgt":null,"visib":0.25,"vertVis":200,"wxString":"+SN BLSN","clouds":[{"cover":"OVX","base":null,"type":null}]},
            {"timeFrom":1797019200,"timeTo":1797098400,"timeBec":null,"fcstChange":"FM","probability":null,"wdir":340,"wspd":9,"wgst":null,"wshearHgt":1500,"wshearDir":120,"wshearSpd":30,"visib":"","vertVis":null,"wxString":"NSW","clouds":[{"cover":"FEW","base":300,"type":null},{"cover":"OVC","base":4000,"type":null},{"cover":"BKN","base":2000,"type":"CB"}]}
            ]}]
            """);
        Assert.Equal("CYYT", taf.Icao);
        Assert.Equal(new FsaTafPeriod(Utc(11, 18), Utc(11, 20), null, FsaTafPeriodKind.Base, null, -1, 15, 25, 400, "+SN BLSN", 200, false, "VV"), taf.Periods[0]);
        Assert.Equal(new FsaTafPeriod(Utc(11, 20), Utc(12, 18), null, FsaTafPeriodKind.From, null, 340, 9, null, null, "", 2000, true, "BKN", 1500), taf.Periods[1]);
    }

    [Fact]
    public void An_item_without_periods_is_not_a_taf()
    {
        using var doc = JsonDocument.Parse("""[{"icaoId":"EGLL","fcsts":[]},{"name":"x"}]""");
        Assert.Null(FsaTaf.Parse(doc.RootElement[0]));
        Assert.Null(FsaTaf.Parse(doc.RootElement[1]));
    }

    [Fact]
    public void The_service_answer_is_one_taf_per_airport_and_an_empty_body_is_none()
    {
        var found = PublicMetar.ParseTafsDecoded(Egll);
        Assert.Equal(new[] { "EGLL" }, found.Keys);
        Assert.Equal(4, found["egll"].Periods.Count);
        Assert.Empty(PublicMetar.ParseTafsDecoded(""));
        Assert.Empty(PublicMetar.ParseTafsDecoded("  \n"));
    }

    [Fact]
    public void A_model_forecast_becomes_a_one_hour_taf_of_one_period()
    {
        var taf = FsaTaf.FromForecast(" bikf ", new DateTime(2026, 12, 12, 14, 0, 0), 240, 18, 30, thunder: true, snow: true, freezingRain: false, visibilityMetres: 4000);
        Assert.Equal("BIKF", taf.Icao);
        Assert.Equal("", taf.Raw);
        Assert.Equal(Utc(12, 14), taf.FromUtc);
        Assert.Equal(Utc(12, 15), taf.ToUtc);
        Assert.Equal(DateTimeKind.Utc, taf.FromUtc.Kind);
        Assert.Equal(new FsaTafPeriod(Utc(12, 14), Utc(12, 15), null, FsaTafPeriodKind.Base, null, 240, 18, 30, 4000, "TS SN", null, false), Assert.Single(taf.Periods));
    }

    [Fact]
    public void A_model_gust_no_stronger_than_the_wind_is_no_gust_and_freezing_rain_is_coded()
    {
        var p = FsaTaf.FromForecast("BIKF", Utc(12, 14), 240, 18, 18, false, false, true, null).Periods[0];
        Assert.Null(p.GustKts);
        Assert.Equal("FZRA", p.Weather);
        Assert.Null(p.VisibilityMetres);
    }
}
