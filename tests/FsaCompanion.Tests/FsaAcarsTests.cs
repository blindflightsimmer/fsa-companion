using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaAcarsTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 14, 0, 0, DateTimeKind.Utc);

    // the shape of a real plan's takeoff and landing report (2026-12-01, EIDW-EKCH, a 737, pounds), cut to three runways
    private const string Ofp = """
    {
      "fetch": { "status": "Success" }, "params": { "units": "lbs" },
      "origin": { "icao_code": "EIDW" }, "destination": { "icao_code": "EKCH" },
      "tlr": {
        "takeoff": {
          "conditions": { "airport_icao": "EIDW", "planned_runway": "28R", "planned_weight": "193060", "wind_direction": "212",
                          "wind_speed": "9", "temperature": "9", "altimeter": "29.94", "surface_condition": "dry" },
          "runway": [
            { "identifier": "10L", "length": "10200", "length_tora": "10200", "true_course": "100", "headwind_component": "-4",
              "crosswind_component": "8", "flap_setting": "5", "thrust_setting": "D-TO2", "flex_temperature": "50",
              "speeds_v1": "143", "speeds_vr": "144", "speeds_v2": "145", "distance_continue": "9000", "distance_reject": "8800", "ils_frequency": "108.90" },
            { "identifier": "28R", "length": "10200", "length_tora": "10200", "true_course": "280", "headwind_component": "4",
              "crosswind_component": "8", "flap_setting": "5", "thrust_setting": "D-TO2", "flex_temperature": "52",
              "speeds_v1": "148", "speeds_vr": "149", "speeds_v2": "150", "distance_continue": "9107", "distance_reject": "8881", "ils_frequency": "110.15" }
          ]
        },
        "landing": {
          "conditions": { "airport_icao": "EKCH", "planned_runway": "22R", "planned_weight": "181077", "flap_setting": "30",
                          "wind_direction": "135", "wind_speed": "18", "temperature": "2", "altimeter": "30.27", "surface_condition": "dry" },
          "distance_dry": { "flap_setting": "30", "brake_setting": "MAX MAN", "reverser_credit": "YES", "speeds_vref": "126",
                            "actual_distance": "2467", "factored_distance": "3401" },
          "distance_wet": { "actual_distance": "3200", "factored_distance": "4245" },
          "runway": [
            { "identifier": "04L", "length": "9846", "length_lda": "9846", "true_course": "44", "headwind_component": "-3",
              "crosswind_component": "18", "ils_frequency": "110.50" },
            { "identifier": "22R", "length": "9846", "length_lda": "9846", "true_course": "224", "headwind_component": "3",
              "crosswind_component": "18", "ils_frequency": "110.90" },
            { "identifier": "12", "length": "7759", "length_lda": "7759", "true_course": "123", "headwind_component": "18",
              "crosswind_component": "1", "ils_frequency": "109.90" }
          ]
        }
      }
    }
    """;

    private static FsaTlr Tlr() => SimBriefPlans.Parse(Ofp).plan!.Tlr!;

    [Fact]
    public void The_takeoff_and_landing_report_is_read_with_weights_in_kilograms()
    {
        var t = Tlr();
        Assert.Equal("28R", t.TakeoffConditions.PlannedRunway);
        Assert.Equal(87571, t.TakeoffConditions.WeightKg);      // 193,060 lb
        Assert.Equal(2, t.Takeoff.Count);
        var r = t.Takeoff.Single(x => x.Id == "28R");
        Assert.Equal((148, 149, 150, 52), (r.V1, r.Vr, r.V2, r.AssumedTempC!.Value));
        Assert.Equal(126, t.Vref);
        Assert.True(t.ReverserCredit);
        Assert.Equal((2467, 3401, 3200, 4245), (t.DryDistanceFt, t.DryFactoredFt, t.WetDistanceFt, t.WetFactoredFt));
        Assert.Equal(9846, t.Landing.Single(x => x.Id == "22R").LdaFt);
    }

    [Fact]
    public void A_plan_without_a_takeoff_and_landing_report_has_none()
    {
        var plan = SimBriefPlans.Parse("""{ "fetch": { "status": "Success" }, "origin": { "icao_code": "EIDW" }, "destination": { "icao_code": "EKCH" } }""").plan!;
        Assert.Null(plan.Tlr);
        Assert.Null(FsaAcars.TakeoffData(plan.Tlr, null, i => i, Now));
        Assert.Null(FsaAcars.LandingData(plan.Tlr, null, i => i, Now));
    }

    [Fact]
    public void Takeoff_data_puts_the_planned_runway_first_in_plain_english_then_the_others()
    {
        var m = FsaAcars.TakeoffData(Tlr(), "EIDW 011330Z 22012G24KT 9999 FEW018 09/06 Q1014", i => i == "EIDW" ? "Dublin" : i, Now)!;
        Assert.Equal("takeoff", m.Kind);
        Assert.Equal("Takeoff data for Dublin, worked out by SimBrief.", m.Lines[0]);
        Assert.StartsWith("Runway 28R (planned): flaps 5, derate 2 with an assumed temperature of 52 degrees (D-TO2)", m.Lines[1]);
        Assert.Equal("V1 148, VR 149, V2 150 knots.", m.Lines[2]);
        Assert.Contains("Runway available: 10,200 feet (3,109 metres).", m.Lines);   // its own line, the engine-failure distances on the next
        Assert.Contains(m.Lines, l => l.StartsWith("Needed after an engine failure at V1: about "));
        // the wind now, from the latest report, worked against the runway: 220 at 12 on 280 is a headwind with a left crosswind
        Assert.Contains("Wind now (latest report, 220 at 12, gusting 24 knots): headwind 6 knots, crosswind 10 from the left.", m.Lines);
        int other = m.Lines.IndexOf("If using another runway, the likeliest first:");
        Assert.True(other > 2);
        Assert.StartsWith("Runway 10L: flaps 5, derate 2 with an assumed temperature of 50 degrees (D-TO2), V1 143, VR 144, V2 145", m.Lines[other + 1]);
        Assert.Contains("now tailwind 6", m.Lines[other + 1]);
    }

    [Fact]
    public void Other_runways_come_most_into_the_wind_first_then_the_longest()
    {
        var runways = new[] { (id: "10L", course: (int?)100, planned: -5, len: 10200), (id: "28L", course: (int?)280, planned: 5, len: 8652),
            (id: "34", course: (int?)340, planned: 2, len: 6798), (id: "16", course: (int?)160, planned: -2, len: 6798) };
        // 270 at 15: 28L straight into it, 34 partly, 16 and 10L downwind
        var now = FsaAcars.Likeliest(runways, (270, 15, null), r => r.course, r => r.planned, r => r.len).Select(r => r.id);
        Assert.Equal(new[] { "28L", "34", "16", "10L" }, now);
        // no report: SimBrief's planned headwind decides
        var planned = FsaAcars.Likeliest(runways, null, r => r.course, r => r.planned, r => r.len).Select(r => r.id);
        Assert.Equal(new[] { "28L", "34", "16", "10L" }, planned);
    }

    [Fact]
    public void The_planned_crosswind_says_its_side()
    {
        // SimBrief planned for 135 at 18 on runway 22R (true course about 223): a crosswind from the left
        var m = FsaAcars.LandingData(Tlr(), null, i => i, Now)!;
        Assert.Contains(m.Lines, l => l.StartsWith("Wind on the runway as planned: ") && (l.EndsWith("from the left.") || l.EndsWith("from the right.") || l.EndsWith("no crosswind.")));
    }

    [Fact]
    public void Distances_follow_the_setting()
    {
        Assert.Equal("10,200 feet (3,109 metres)", FsaDistance.Text(10200, "both"));
        Assert.Equal("10,200 feet", FsaDistance.Text(10200, "feet"));
        Assert.Equal("3,109 metres", FsaDistance.Text(10200, "metres"));
        Assert.Equal("unknown", FsaDistance.Text(0));
    }

    [Fact]
    public void Landing_data_gives_the_distances_and_points_to_a_runway_more_into_the_wind()
    {
        // 130 at 20: runway 12 (123) is almost straight into it, the planned 22R is a crosswind
        var m = FsaAcars.LandingData(Tlr(), "EKCH 011350Z 13020KT 9999 OVC110 06/04 Q1024", i => i, Now)!;
        Assert.Equal("Runway 22R (planned): flaps 30, Vref 126 knots.", m.Lines[1]);
        Assert.Contains("Landing distance with maximum manual braking and reverse thrust: about 2,467 feet (752 metres) on a dry runway, 3,200 feet (975 metres) wet.", m.Lines);
        Assert.Contains("With the required safety margin: 3,401 feet (1,037 metres) dry, 4,245 feet (1,294 metres) wet.", m.Lines);
        Assert.Contains(m.Lines, l => l.StartsWith("Most into the wind now: runway 12 "));
    }

    [Fact]
    public void Landing_data_names_no_other_runway_when_the_planned_one_is_as_good()
    {
        var m = FsaAcars.LandingData(Tlr(), "EKCH 011350Z 22015KT 9999 06/04 Q1024", i => i, Now)!;
        Assert.DoesNotContain(m.Lines, l => l.StartsWith("Most into the wind now"));
    }

    [Theory]
    [InlineData("D-TO2", 52, "derate 2 with an assumed temperature of 52 degrees (D-TO2)")]
    [InlineData("TO", null, "full takeoff thrust (TO)")]
    [InlineData("TO-1", null, "derate 1 (TO-1)")]
    [InlineData("D-TO", 45, "reduced thrust with an assumed temperature of 45 degrees (D-TO)")]
    [InlineData("FLEX", 60, "flexible thrust, flex temperature 60 degrees (FLEX)")]
    [InlineData("TOGA", null, "takeoff and go-around thrust (TOGA)")]
    public void Thrust_settings_are_said_as_a_pilot_says_them(string code, int? temp, string words) =>
        Assert.Equal(words, FsaAcars.Thrust(code, temp));

    [Fact]
    public void A_metar_is_read_one_fact_per_line()
    {
        var l = FsaMetarWords.Metar("METAR EGLL 011350Z 24015G28KT 200V280 3000 R27L/1200U -RA BR FEW008 BKN012CB 07/06 Q0998 TEMPO 1500 +RA");
        Assert.Equal(new[]
        {
            "Wind 240 at 15 knots gusting 28",
            "Wind varying between 200 and 280",
            "Visibility 3,000 metres",
            "Runway 27L visual range 1,200 metres",
            "Light rain, mist",
            "Cloud: few at 800 feet, broken at 1,200 feet (thunderstorm cloud)",
            "Temperature 7, dew point 6",
            "Pressure 998 hectopascals (29.47 inches)",
            "Temporarily within two hours: visibility 1,500 metres; heavy rain.",
        }, l);
    }

    [Fact]
    public void A_us_metar_reads_miles_and_inches()
    {
        var l = FsaMetarWords.Metar("KJFK 011351Z 00000KT 1/2SM FG VV002 M01/M01 A3012 RMK AO2");
        Assert.Contains("Wind calm", l);
        Assert.Contains("Visibility 0.5 statute miles", l);
        Assert.Contains("Fog", l);
        Assert.Contains("Cloud: sky obscured, vertical visibility at 200 feet", l);
        Assert.Contains("Temperature minus 1, dew point minus 1", l);
        Assert.Contains("Pressure 30.12 inches (1020 hectopascals)", l);
    }

    [Fact]
    public void Cavok_and_nosig_are_said_in_full()
    {
        var l = FsaMetarWords.Metar("LEMD 011400Z 03008KT CAVOK 14/02 Q1027 NOSIG");
        Assert.Contains(l, x => x.StartsWith("Visibility 10 kilometres or more, no cloud below 5,000 feet"));
        Assert.Equal("No significant change expected in the next two hours.", l[^1]);
    }

    [Fact]
    public void A_taf_is_read_as_its_periods()
    {
        var l = FsaMetarWords.Taf("TAF EKCH 011127Z 0112/0212 20015KT 9999 SCT006 TEMPO 0205/0209 BKN012 BECMG 0209/0211 BKN006 PROB30 TEMPO 0211/0212 BKN004 FM021200 27010KT CAVOK");
        Assert.Equal("Forecast from the 1st at 12:00 UTC to the 2nd at 12:00 UTC: wind 200 at 15 knots; visibility 10 kilometres or more; cloud: scattered at 600 feet.", l[0]);
        Assert.Equal("From the 2nd at 05:00 UTC to the 2nd at 09:00 UTC, temporarily: cloud: broken at 1,200 feet.", l[1]);
        Assert.Equal("From the 2nd at 09:00 UTC to the 2nd at 11:00 UTC, becoming: cloud: broken at 600 feet.", l[2]);
        Assert.Equal("From the 2nd at 11:00 UTC to the 2nd at 12:00 UTC, 30 percent chance, temporarily: cloud: broken at 400 feet.", l[3]);
        Assert.StartsWith("From the 2nd at 12:00 UTC: wind 270 at 10 knots", l[4]);
    }

    [Fact]
    public void Nothing_readable_gives_no_lines()
    {
        Assert.Empty(FsaMetarWords.Metar(null));
        Assert.Empty(FsaMetarWords.Taf("   "));
        Assert.Null(FsaAcars.Weather("arr-wx", "Arrival weather", "Nowhere", null, null, Now));
    }

    [Fact]
    public void The_weather_message_reads_the_words_then_the_report_as_issued()
    {
        var m = FsaAcars.Weather("arr-wx", "Arrival weather", "Copenhagen", "METAR EKCH 011350Z 20013KT 9999 OVC110 06/04 Q1024 NOSIG", "TAF EKCH 011127Z 0112/0212 20015KT 9999 SCT006", Now)!;
        Assert.Equal("Arrival weather for Copenhagen.", m.Lines[0]);
        Assert.Equal("Latest report, 13:50 UTC:", m.Lines[1]);
        Assert.Contains("Forecast:", m.Lines);
        Assert.StartsWith("As issued: METAR EKCH", m.Lines[^2]);
        Assert.StartsWith("Forecast as issued: TAF EKCH", m.Lines[^1]);
    }

    [Fact]
    public void The_service_taf_answer_is_joined_into_one_report()
    {
        string text = "TAF EKCH 011127Z 0112/0212 20015KT 9999 SCT006\n      TEMPO 0205/0209 BKN012\n      BECMG 0209/0211 BKN006\n";
        Assert.Equal("TAF EKCH 011127Z 0112/0212 20015KT 9999 SCT006 TEMPO 0205/0209 BKN012 BECMG 0209/0211 BKN006", PublicMetar.ParseTaf(text, "EKCH"));
        Assert.Null(PublicMetar.ParseTaf("", "EKCH"));
        Assert.Null(PublicMetar.ParseTaf("TAF EGLL 011127Z 0112/0212 20015KT", "EKCH"));
    }

    [Fact]
    public void A_message_kind_comes_once_unless_it_may_repeat_and_the_newest_is_first()
    {
        var log = FsaAcarsLog.For("BVI100", "EIDW", "EKCH");
        Assert.True(log.Add(FsaAcars.Report("out", "Off blocks report", new[] { "a" }, Now)));
        Assert.False(log.Add(FsaAcars.Report("out", "Off blocks report", new[] { "b" }, Now)));
        Assert.True(log.Add(FsaAcars.Report("schedule-update", "Schedule update", new[] { "c" }, Now), once: false));
        Assert.True(log.Add(FsaAcars.Report("schedule-update", "Schedule update", new[] { "d" }, Now), once: false));
        Assert.Equal(new[] { "d", "c", "a" }, log.Messages.Select(m => m.Lines[0]));
        Assert.True(log.IsFor("bvi100", "eidw", "EKCH"));
        Assert.False(log.IsFor("BVI100", "EIDW", "EGLL"));
    }

    [Fact]
    public void Blank_lines_are_left_out_of_a_message()
    {
        var m = FsaAcars.Report("x", "X", new[] { "one", "", "  ", "two" }, Now);
        Assert.Equal(new[] { "one", "two" }, m.Lines);
    }

    [Fact]
    public void The_delay_question_offers_every_reason_and_says_how_late()
    {
        var m = FsaAcars.DelayRequest(23, Now);
        Assert.Equal(FsaAcars.DelayReasons, m.ReplyOptions);
        Assert.Null(m.Reply);
        Assert.Contains("23 minutes", m.Lines[0]);
        Assert.Equal("Other", FsaAcars.DelayReasons[^1]);
    }

    [Fact]
    public void The_career_names_the_delay_reason_given_most_once_given_twice()
    {
        var e = new List<FsaOnTimeEntry>
        {
            new(Now, "A1", "EIDW", "EKCH", 30) { Reason = "Weather" },
            new(Now.AddDays(-1), "A2", "EKCH", "EIDW", 20) { Reason = "Weather" },
            new(Now.AddDays(-2), "A3", "EIDW", "EGLL", 25) { Reason = "Pilot running late" },
        };
        Assert.Contains("Most common delay reason you gave: Weather (2 times)", FsaOnTimeRecord.CareerLines(e));
        Assert.DoesNotContain(FsaOnTimeRecord.CareerLines(e.Skip(1).ToList()), l => l.StartsWith("Most common delay reason"));
    }

    [Fact]
    public void An_old_record_without_reasons_still_reads()
    {
        string path = Path.Combine(Path.GetTempPath(), $"ontime-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """[{"DateUtc":"2026-11-30T10:00:00Z","Flight":"A1","Dep":"EIDW","Arr":"EKCH","LateMinutes":4}]""");
        try
        {
            var r = FsaOnTimeRecord.Load(path);
            Assert.Single(r);
            Assert.Null(r[0].Reason);
        }
        finally { File.Delete(path); }
    }
}
