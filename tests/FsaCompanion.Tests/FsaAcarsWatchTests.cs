using System.Text.Json;
using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>The fuel checks, the ATIS from both networks, the en-route SIGMETs and the take-off and landing hold,
/// against the shapes of real data captured on 1 December 2026.</summary>
public class FsaAcarsWatchTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 14, 0, 0, DateTimeKind.Utc);

    // ---------------- fuel ----------------

    // EIDW-EKCH, kg: a straight-ish route east, fuel falling from 10,500 to 5,300
    private static readonly List<FsaNavFix> Navlog = new()
    {
        new("DE28R", 53.42, -6.27, 0, "CLB", 0, 10500, 9700),
        new("TOC", 54.77, -4.66, 37000, "CLB", 17, 9900, 9100),
        new("MID", 55.50, 3.00, 37000, "CRZ", 50, 7300, 6500),
        new("TOD", 55.92, 9.73, 37000, "CRZ", 78, 6100, 5300),
        new("EKCH", 55.62, 12.66, 0, "DSC", 100, 5300, 4500),
    };

    private static FsaFuelCheck Fuel() => new(Navlog, 55.62, 12.66, 5306, 3214, 1326);

    [Fact]
    public void The_plan_figure_is_found_for_where_the_aircraft_is()
    {
        var f = Fuel();
        Assert.True(f.Usable);
        double atMid = FsaFuelCheck.Nm(55.50, 3.00, 55.62, 12.66);
        Assert.Equal(7300, f.PlannedAt(atMid).planKg, 0);
        // halfway between two waypoints, halfway between their figures
        double atTod = FsaFuelCheck.Nm(55.92, 9.73, 55.62, 12.66);
        Assert.Equal(6700, f.PlannedAt((atMid + atTod) / 2).planKg, 0);
        Assert.Equal(10500, f.PlannedAt(5000).planKg);   // beyond the start: the first figure
    }

    [Fact]
    public void A_check_says_above_or_below_plan_and_the_expected_landing_fuel()
    {
        double atMid = FsaFuelCheck.Nm(55.50, 3.00, 55.62, 12.66);
        var (lines, warning) = Fuel().Check("halfway", 7750, atMid);
        Assert.Null(warning);
        Assert.StartsWith("Fuel check halfway, ", lines[0]);
        Assert.Equal("Fuel on board 7,750 kg, plan 7,300 kg: 450 kg above plan.", lines[1]);
        Assert.Equal("Expected landing fuel about 5,760 kg (planned 5,306 kg).", lines[2]);
        Assert.Equal("The plan's minimum here is 6,500 kg.", lines[3]);
        Assert.Contains("on plan.", Fuel().Check("halfway", 7350, atMid).lines[1]);
    }

    [Fact]
    public void Below_the_plans_minimum_is_a_warning_to_speak()
    {
        double atTod = FsaFuelCheck.Nm(55.92, 9.73, 55.62, 12.66);
        var (lines, warning) = Fuel().Check("at the top of descent", 5100, atTod);
        Assert.Equal("Fuel warning: 5,100 kg on board, below the plan's minimum of 5,300 kg for this point.", warning);
        Assert.Equal(warning, lines[0]);
    }

    [Fact]
    public void A_landing_fuel_under_the_alternate_and_reserve_is_a_warning_too()
    {
        // the minimums here are lower than the alternate plus reserve allows: the second rule catches it
        var low = Navlog.Select(f => f with { FuelMinKg = 0 }).ToList();
        var check = new FsaFuelCheck(low, 55.62, 12.66, 5306, 3214, 1326);
        double atTod = FsaFuelCheck.Nm(55.92, 9.73, 55.62, 12.66);
        var (_, warning) = check.Check("at the top of descent", 4500, atTod);
        Assert.StartsWith("Fuel warning: expected landing fuel about 3,710 kg, less than the alternate fuel and final reserve, 4,540 kg.", warning);
    }

    [Fact]
    public void A_plan_without_fuel_figures_is_not_checked()
    {
        var none = Navlog.Select(f => f with { FuelPlanKg = 0 }).ToList();
        Assert.False(new FsaFuelCheck(none, 55.62, 12.66, 5306, 3214, 1326).Usable);
    }

    // ---------------- ATIS ----------------

    [Fact]
    public void The_vatsim_atis_feed_is_an_array_of_stations()
    {
        using var doc = JsonDocument.Parse("""
        [ { "callsign": "EDLW_ATIS", "frequency": "125.130", "atis_code": "G",
            "text_atis": ["ATIS EDLW G METAR 011450 EXPECT VECTORS FOR ILS APCH RWY 24", "17008KT CAVOK T05 DP01 QNH1025"] },
          { "callsign": "KIND_ATIS", "frequency": "134.250", "atis_code": "J", "text_atis": ["INDIANAPOLIS INFORMATION J"] } ]
        """);
        var list = VatsimAtis.Parse(doc.RootElement);
        Assert.Equal(2, list.Count);
        var m = FsaAcars.Atis("arr-atis", "Arrival", "Dortmund", list[0].ToAtis(), updated: true, Now);
        Assert.Equal("Arrival ATIS updated, information Golf", m.Title);
        Assert.Equal("VATSIM ATIS for Dortmund, information Golf, on 125.130.", m.Lines[0]);
        Assert.Contains("wind 170 at 8 knots", m.Lines[2]);
        Assert.Contains("expect vectors for ILS approach runway 24", m.Lines[2]);
        Assert.StartsWith("As broadcast: ATIS EDLW G", m.Lines[^1]);
    }

    private const string SiFlight = """
    { "flight_details": {
        "Email": "never read", "api_key": "never read",
        "departure_wx": { "airport": "EIDW", "atis": "DUBLIN ARPT, INFO YANKEE. 1900Z. EXPECT ILS APCH. ARVG RWY 28L. DPTG RWY 28R. RWYS 16 AND 34 CLSD. WIND 210 AT 12. VIS 10 KM. FEW AT 1600, SCT AT 3200, BKN AT 3800. TEMP 10, DP 6. QNH 1014. TRL 60. ADVS ON INITIAL CTC YOU HAVE INFO YANKEE." },
        "arrival_wx": { "airport": "EKCH", "atis": "COPENHAGEN KASTRUP ARPT, INFO ECHO. 1920Z. TEMP 2, DP -1. QNH 1026. TEMPORARY TOWER CAPABILITY IS LIMITED." } } }
    """;

    [Fact]
    public void Sayintentions_atis_is_read_for_each_end_with_its_letter()
    {
        using var doc = JsonDocument.Parse(SiFlight);
        var dep = SayIntentionsAtis.Parse(doc.RootElement, "EIDW")!;
        Assert.Equal(("SayIntentions", "departure", "Y"), (dep.Network, dep.Kind, dep.Letter));
        var arr = SayIntentionsAtis.Parse(doc.RootElement, "ekch")!;
        Assert.Equal(("arrival", "E"), (arr.Kind, arr.Letter));
        Assert.Null(SayIntentionsAtis.Parse(doc.RootElement, "EGLL"));
        var m = FsaAcars.Atis("dep-atis", "Departure", "Dublin", dep, updated: false, Now);
        Assert.Equal("Departure ATIS, information Yankee", m.Title);
        Assert.Equal("SayIntentions ATIS for Dublin, information Yankee.", m.Lines[0]);
        Assert.Equal("Dublin airport, information Yankee. 1900Z. Expect ILS approach. Arriving runway 28L. Departing runway 28R. Runways 16 and 34 closed. "
            + "Wind 210 at 12. Visibility 10 kilometres. Few at 1600, scattered at 3200, broken at 3800. Temperature 10, dew point 6. QNH 1014. "
            + "Transition level 60. Advise on initial contact you have information Yankee.", m.Lines[1]);
    }

    [Fact]
    public void Temp_before_a_number_is_the_temperature_and_otherwise_temporary()
    {
        using var doc = JsonDocument.Parse(SiFlight);
        string words = FsaNotams.Words(SayIntentionsAtis.Parse(doc.RootElement, "EKCH")!.Text, "EKCH");
        Assert.Contains("Temperature 2, dew point minus 1.", words);
        Assert.Contains("Temporary tower capability is limited.", words);
        Assert.Equal("Temporary obstacle.", FsaNotams.Words("TEMP OBST."));
    }

    [Theory]
    [InlineData("ECHO", "E")]
    [InlineData("e", "E")]
    [InlineData("Alpha", "A")]
    [InlineData("JULIET", "J")]
    [InlineData("XRAY", "X")]
    [InlineData("nothing", "")]
    public void The_letter_of_a_spoken_atis_identifier(string word, string letter) => Assert.Equal(letter, FsaAcars.LetterOf(word));

    [Fact]
    public void The_identity_is_the_letter_or_the_text_without_one()
    {
        Assert.Equal("G", new FsaAtis("VATSIM", "EDLW", "G", "", "x", "").Identity);
        Assert.Equal("some text", new FsaAtis("VATSIM", "EDLW", "", "", "some text", "").Identity);
    }

    // ---------------- SIGMETs ----------------

    // a real SIGMET of 1 December 2026: volcanic ash from Semeru, the surface to FL150
    private const string VolcanicAsh = """
    [ { "icaoId": "WAAA", "firId": "WAAF", "firName": "WAAF UJUNG PANDANG", "seriesId": "22", "hazard": "VA", "qualifier": "ERUPTION MT SEMERU",
        "base": 0, "top": 15000, "geom": "AREA", "validTimeFrom": 1796120400, "validTimeTo": 1796142000,
        "coords": [ {"lat": -8.083, "lon": 112.967}, {"lat": -8.15, "lon": 112.95}, {"lat": -8.233, "lon": 112.283}, {"lat": -8.05, "lon": 112.15},
                    {"lat": -7.85, "lon": 112.3}, {"lat": -8.083, "lon": 112.967} ],
        "rawSigmet": "WAAF SIGMET 22 VALID 011020/011620 WAAA- WAAF UJUNG PANDANG FIR VA ERUPTION MT SEMERU SFC/FL150" } ]
    """;

    private static List<FsaSigmet> Ash()
    {
        using var doc = JsonDocument.Parse(VolcanicAsh);
        return FsaSigmets.ParseInternational(doc.RootElement);
    }

    private static List<FsaRoutePoint> RouteAcross(int altitudeFt) =>
        FsaSigmets.Route(new List<FsaNavFix>
        {
            new("WEST", -8.05, 111.5, altitudeFt, "CRZ", 0, 0, 0),
            new("EAST", -8.05, 113.5, altitudeFt, "CRZ", 30, 0, 0),
        }, -8.05, 114.0);

    private static readonly DateTime InForce = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);   // valid 10:20 to 16:20

    [Fact]
    public void A_sigmet_is_read_with_its_band_times_and_area()
    {
        var s = Assert.Single(Ash());
        Assert.Equal(("VA", 0, 15000, true), (s.Hazard, s.BaseFt, s.TopFt, s.Area));
        Assert.Equal(new DateTime(2026, 12, 1, 10, 20, 0, DateTimeKind.Utc), s.FromUtc);
        Assert.Equal(new DateTime(2026, 12, 1, 16, 20, 0, DateTimeKind.Utc), s.UntilUtc);
    }

    [Fact]
    public void A_route_through_the_area_in_the_band_while_in_force_is_affected()
    {
        var route = RouteAcross(10000);
        var hit = Assert.Single(FsaSigmets.Affecting(Ash(), route, route[0].ToGoNm, _ => InForce));
        var lines = FsaSigmets.Lines(new[] { hit });
        Assert.Equal("Volcanic ash, from the surface to 15,000 feet, over the Ujung Pandang region (WAAF), valid until 16:20 UTC.", lines[0]);
        Assert.StartsWith("Your route goes through it near WEST at 10,000 feet, around 12:00 UTC.", lines[1]);
        Assert.StartsWith("As issued: WAAF SIGMET 22", lines[2]);
    }

    [Fact]
    public void Above_the_band_before_it_starts_after_it_ends_or_behind_the_aircraft_is_not()
    {
        var high = RouteAcross(37000);
        Assert.Empty(FsaSigmets.Affecting(Ash(), high, high[0].ToGoNm, _ => InForce));
        var route = RouteAcross(10000);
        Assert.Empty(FsaSigmets.Affecting(Ash(), route, route[0].ToGoNm, _ => InForce.AddHours(6)));   // over by then
        Assert.Empty(FsaSigmets.Affecting(Ash(), route, route[0].ToGoNm, _ => InForce.AddHours(-3)));  // not yet
        Assert.NotEmpty(FsaSigmets.Affecting(Ash(), route, route[0].ToGoNm, _ => new DateTime(2026, 12, 1, 9, 55, 0, DateTimeKind.Utc)));   // starting within half an hour
        Assert.Empty(FsaSigmets.Affecting(Ash(), route, 20, _ => InForce));   // the aircraft is past it: 20 miles to go
    }

    [Fact]
    public void A_route_beside_the_area_is_not_affected()
    {
        var beside = FsaSigmets.Route(new List<FsaNavFix>
        {
            new("W", -9.5, 111.5, 10000, "CRZ", 0, 0, 0), new("E", -9.5, 113.5, 10000, "CRZ", 30, 0, 0),
        }, -9.5, 114.0);
        Assert.Empty(FsaSigmets.Affecting(Ash(), beside, beside[0].ToGoNm, _ => InForce));
    }

    [Fact]
    public void A_us_sigmet_reads_its_band_from_the_low_and_high_altitudes()
    {
        using var doc = JsonDocument.Parse("""
        [ { "seriesId": "WHISKEY 3", "airSigmetType": "SIGMET", "hazard": "TURB", "altitudeHi1": null, "altitudeHi2": 35000,
            "altitudeLow1": 23000, "altitudeLow2": null, "validTimeFrom": 1796134680, "validTimeTo": 1796149080,
            "coords": [ {"lon": -113.6, "lat": 45.0}, {"lon": -114.3, "lat": 36.1}, {"lon": -121.0, "lat": 31.4} ] },
          { "seriesId": "X", "airSigmetType": "AIRMET", "hazard": "IFR", "coords": [ {"lon": 0, "lat": 0} ] } ]
        """);
        var s = Assert.Single(FsaSigmets.ParseUs(doc.RootElement));
        Assert.Equal(("TURB", 23000, 35000, "the United States"), (s.Hazard, s.BaseFt, s.TopFt, s.Region));
        Assert.Equal("severe turbulence", FsaSigmets.HazardWords(s.Hazard, ""));
    }

    [Theory]
    [InlineData("TS", "EMBD", "embedded thunderstorms")]
    [InlineData("TS", "SQL", "a squall line of thunderstorms")]
    [InlineData("TS", "OBSC GR", "obscured thunderstorms with hail")]
    [InlineData("ICE", "", "severe icing")]
    [InlineData("MTW", "", "severe mountain waves")]
    public void Hazards_are_said_in_words(string hazard, string qualifier, string words) =>
        Assert.Equal(words, FsaSigmets.HazardWords(hazard, qualifier));

    [Fact]
    public void Inside_works_across_the_date_line()
    {
        var poly = new List<(double, double)> { (10, 179), (10, -179), (-10, -179), (-10, 179) };
        Assert.True(FsaSigmets.Inside(poly, 0, 179.9));
        Assert.True(FsaSigmets.Inside(poly, 0, -179.9));
        Assert.False(FsaSigmets.Inside(poly, 0, 170));
    }

    // ---------------- the hold ----------------

    [Theory]
    [InlineData(true, 120, 0, 0, true)]      // the take-off or landing roll
    [InlineData(true, 15, 0, 0, false)]      // taxiing
    [InlineData(false, 160, 800, 1500, true)] // climbing out
    [InlineData(false, 200, 2200, 2000, true)]
    [InlineData(false, 250, 3000, 2000, false)] // above the climb-out
    [InlineData(false, 210, 2000, 0, false)] // vectored level at 2,000 feet: not yet the landing
    [InlineData(false, 140, 1200, -700, true)] // the last of the approach
    public void Take_off_and_landing_are_when_announcements_wait(bool ground, double gs, double agl, double vs, bool critical) =>
        Assert.Equal(critical, FsaAcars.TakeoffOrLanding(ground, gs, agl, vs));

    // the Ulaanbaatar FIR, roughly: 87 E to 120 E, 41 N to 52 N
    private static readonly List<(double lat, double lon)> Mongolia = new() { (52, 87), (52, 120), (41, 120), (41, 87) };

    [Theory]
    [InlineData(45.47, -73.74)]   // Montreal (CYUL)
    [InlineData(43.5, -80)]       // the exact opposite longitude of the area's middle
    [InlineData(41.98, -87.90)]   // Chicago (KORD)
    public void An_area_on_the_far_side_of_the_world_does_not_contain_the_route(double lat, double lon) =>
        Assert.False(FsaSigmets.Inside(Mongolia, lat, lon));   // Andreas, CYUL-KORD, 2026-12-03: told of Mongolian turbulence

    [Fact]
    public void Areas_still_contain_their_own_points_including_across_the_date_line()
    {
        Assert.True(FsaSigmets.Inside(Mongolia, 47.9, 106.9));   // Ulaanbaatar
        var pacific = new List<(double lat, double lon)> { (40, 170), (40, -170), (30, -170), (30, 170) };
        Assert.True(FsaSigmets.Inside(pacific, 35, 179.5));
        Assert.True(FsaSigmets.Inside(pacific, 35, -175));
        Assert.False(FsaSigmets.Inside(pacific, 35, 0));
        Assert.False(FsaSigmets.Inside(pacific, 35, 160));
    }
}
