using System.Text.Json;
using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaAcarsPackageTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 14, 0, 0, DateTimeKind.Utc);

    private static FsaNotam N(string text, string subject = "", string status = "", string q = "", string icao = "EKCH",
        DateTime? from = null, DateTime? until = null, bool obstacle = false, string id = "") =>
        new(icao, id.Length > 0 ? id : Guid.NewGuid().ToString("N"), q, subject, status, text, from, until, false, "", obstacle);

    // ---------------- NOTAMs ----------------

    [Fact]
    public void A_notam_that_opens_with_a_reference_still_says_what_it_is_about()
    {
        // Madrid, 13 December 2026: these three came out as a date and nothing else
        Assert.Equal("Phase 2 completed new lit intermediate holding position on taxiway EA5",
            FsaNotams.Words("REF SUP AIRAC 115/26: PHASE 2 COMPLETED\nNEW LIT INTERMEDIATE HOLDING POSITION ON TWY EA5"));
        string lvp = FsaNotams.Words("REF AD 2-LEMD 22.5 LOW VISIBILITY PROCEDURES(LVP)\nITEM 22.5.2 GROUND MOVEMENT:\nWITH LOW VISIBILITY CONDITIONS OPERATIONS ON RAMP 24\n(PRKG 700 TO 722) AND TAXIING ON TWY EF, EH, Q3, GATE 15\nAND GATE 16 ARE NOT ALLOWED");
        Assert.StartsWith("Ground movement: with low visibility conditions operations on", lvp);
        Assert.EndsWith("gate 16 are not allowed", lvp);
        Assert.StartsWith("While low visibility procedures", FsaNotams.Words("REF AD 2-LEMD 20.15 PROCEDURE FOR TCAS TESTING\nWHILE LVP IN FORCE MANOEUVRING AREA, TCAS TEST FOR ACFT\nON GROUND ARE PROHIBITED"));
        // an approach chart is named, not cut as a page number
        Assert.Equal("Approach chart 14, ILS W runway 32L not available. See NOTAM E5597/26", FsaNotams.Words("REF AD 2 LEMD IAC 14 ILS W RWY 32L NOT AVBL.\nSEE NOTAM E5597/26"));
        Assert.StartsWith("Approach chart 10, VOR runway 18R. Not available", FsaNotams.Words("REF AD2- LEMD IAC 10- VOR RWY 18R. NOT AVBL\nSEE NOTAM E3261/26"));
        Assert.StartsWith("Approach chart 1, RNP Z runway 01 (LPV only) with effect from", FsaNotams.Words("-REF AD2- GCFV IAC/1 - RNP Z RWY 01 (LPV ONLY)\nWEF 26 NOV 26 (AIRAC 11/26): PROCEDURE NOT AVBL."));
        Assert.StartsWith("Runway 21L threshold", FsaNotams.Words("RWY21L THR IDENT LGT SYSTEM U/S"));
        // all reference: kept, never blank
        Assert.NotEqual("", FsaNotams.Words("REF AIP SUP 44/26"));
        var blank = new FsaNotam("LEMD", "A1/26", "QFAXX", "Aerodrome", "Other", "...", null, new DateTime(2027, 1, 21, 0, 0, 0, DateTimeKind.Utc), false, "", false);
        Assert.Equal("Aerodrome, with no details given. Until 21 January 00:00 UTC.", FsaNotams.Line(blank, null, new DateTime(2026, 12, 13, 18, 0, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void Notam_text_is_written_out_in_words()
    {
        Assert.Equal("Taxiway H1 closed.", FsaNotams.Words("TWY H1 CLSD."));
        Assert.Equal("Runway 04R takeoff not permitted when runway visual range is below 550 metres.", FsaNotams.Words("RWY 04R TKOF NOT PERMITTED WHEN RVR IS BLW 550M."));
        Assert.Equal("Runway 04L/22R closed. Sunday to Friday 22:00 to 05:00.", FsaNotams.Words("RWY 04L/22R CLSD. SUN-FRI 2200-0500."));
        Assert.Equal("Lane 2 available during low visibility procedures.", FsaNotams.Words("LANE 2 AVBL DURING LVP. REF AIP AD 2 CHAPTER 20 ITEM 5.6 (DEICING OF AIRCRAFT)."));
        Assert.Equal("Available with 30 minutes notice.", FsaNotams.Words("AVBL WITH 30 MIN NOTICE."));
        Assert.Contains("ILS CAT II/III", FsaNotams.Words("RWY 22L ILS CAT II/III OPS NOT AVBL"));
        Assert.Equal("Taxiway A closed", FsaNotams.Words("TWY A CLSD"));
        Assert.Equal("Runway 22R closed, use taxiway B", FsaNotams.Words("RWY 22R CLSD, USE TWY B"));
    }

    [Fact]
    public void A_snowtam_is_read_runway_by_runway_in_words()
    {
        Assert.Equal("Runway conditions (SNOWTAM), observed 10 December 11:45 UTC. Runways 01 and 10: wet along their whole length, braking good (condition code 5).",
            FsaNotams.Snowtam("SWBI1194 BIKF 12101145 (SNOWTAM 1194 BIKF 12101145 01 5/5/5 100/100/100 NR/NR/NR WET/WET/WET 12101145 10 5/5/5 100/100/100 NR/NR/NR WET/WET/WET )"));
        Assert.Equal("Runway conditions (SNOWTAM), observed 10 December 14:36 UTC. Runway 09: wet along its whole length, braking good (condition code 5). Runway 09 chemically treated.",
            FsaNotams.Snowtam("SWEG0255 EGNX 12101436 (SNOWTAM 0255 EGNX 12101436 09 5/5/5 100/100/100 NR/NR/NR WET/WET/WET RWY 09 CHEMICALLY TREATED.)"));
        Assert.Equal("Runway conditions (SNOWTAM), observed 3 January 06:20 UTC. Runway 22L: first third slush over 50 percent, 4 millimetres deep, braking medium (condition code 3); "
            + "middle third wet, braking good (condition code 5); last third dry, condition code 6.",
            FsaNotams.Snowtam("SNOWTAM 0012 EKCH 01030620 22L 3/5/6 50/100/NR 04/NR/NR SLUSH/WET/DRY"));
        Assert.Null(FsaNotams.Snowtam("TWY H1 CLSD"));
        Assert.Null(FsaNotams.Snowtam("SNOWTAM 0012 EKCH 01030620 SOMETHING ELSE"));
    }

    [Fact]
    public void Navaid_names_and_reasons_read_as_english()
    {
        Assert.Equal("Locator EMW (East Midlands) 393 kHz unserviceable.", FsaNotams.Words("LOCATOR EMW/EAST MIDLANDS 393KHZ U/S."));
        Assert.Equal("Taxiway K2 between taxiway C and taxiway M closed because of work in progress.", FsaNotams.Words("TWY K2 BTN TWY C AND TWY M CLSD DUE WIP."));
        Assert.Equal("Frequencies changed because of 8.33 kHz", FsaNotams.Words("FREQUENCIES CHANGED DUE TO 8.33KHZ"));
    }

    [Fact]
    public void What_does_not_matter_to_an_airliner_is_left_out()
    {
        Assert.Equal(0, FsaNotams.Rank(N("TEMP OBST CRANE ERECTED", "Obstacle", "Erected", "QOBCE", obstacle: true)));
        Assert.Equal(0, FsaNotams.Rank(N("FREQUENCIES CHANGED DUE TO 8.33KHZ", "Air/ground facility", "Other", "QCAXX")));
        Assert.Equal(0, FsaNotams.Rank(N("TRIGGER NOTAM - AIP SUP 47/26", "Aerodrome", "Other", "QFATT")));
        Assert.Equal(0, FsaNotams.Rank(N("OCA(H) VALUES RAISED", "Obstacle clearance altitude and height", "Changed", "QPOCH")));
        Assert.Equal(0, FsaNotams.Rank(N("VISUAL MANOEUVRING MINIMA CAT A AND B ACFT INCREASED", "Aerodrome operating minima", "Changed", "QPMCH")));
        Assert.Equal(0, FsaNotams.Rank(N("LAMBAY TRANSIT ROUTE NOT AVBL", "VFR approach procedure", "Not available", "QPKAU")));
    }

    [Fact]
    public void Runway_and_ils_outages_matter_most_and_taxiways_next()
    {
        Assert.Equal(1, FsaNotams.Rank(N("RWY 04L/22R CLSD", "Runway", "Closed", "QMRLC")));
        Assert.Equal(1, FsaNotams.Rank(N("ILS RWY 22L U/S", "Instrument landing system", "Unserviceable", "QICAS")));
        Assert.Equal(2, FsaNotams.Rank(N("TWY H1 CLSD", "Taxiway", "Closed", "QMXLC")));
        Assert.Equal(3, FsaNotams.Rank(N("TWY V LGT CHANGED", "Taxiway", "Changed", "QMXCH")));
    }

    [Fact]
    public void A_departure_has_no_use_for_arrival_procedures_and_an_arrival_none_for_departure_ones()
    {
        var star = N("STAR RWY 10L/R ALTITUDE CONSTRAINTS AMENDED", "Standard instrument arrival", "Changed", "QPACH");
        var sid = N("SID RWY 28L INCREASED CLIMB GRADIENT", "Standard instrument departure", "Changed", "QPDCH");
        Assert.Equal(0, FsaNotams.Rank(star, NotamUse.Departure));
        Assert.True(FsaNotams.Rank(star, NotamUse.Arrival) > 0);
        Assert.Equal(0, FsaNotams.Rank(sid, NotamUse.Arrival));
        Assert.True(FsaNotams.Rank(sid, NotamUse.Departure) > 0);
    }

    [Fact]
    public void The_planned_runway_is_found_at_either_end_but_not_inside_another_number()
    {
        Assert.True(FsaNotams.NamesRunway(N("RWY 04L/22R CLSD"), "22R"));
        Assert.True(FsaNotams.NamesRunway(N("RWY 04L CLSD"), "22R"));          // the reciprocal is the same strip
        Assert.False(FsaNotams.NamesRunway(N("RWY 22L CLSD"), "22R"));
        Assert.False(FsaNotams.NamesRunway(N("TWY B22 CLSD"), "22"));
        Assert.True(FsaNotams.NamesRunway(N("ILS RWY 26R U/S"), "26R"));
    }

    [Fact]
    public void Only_notams_in_force_during_the_flight_count()
    {
        Assert.True(FsaNotams.InForce(N("x", from: Now.AddDays(-1), until: Now.AddDays(1)), Now, Now.AddHours(3)));
        Assert.False(FsaNotams.InForce(N("x", from: Now.AddDays(-3), until: Now.AddDays(-1)), Now, Now.AddHours(3)));
        Assert.False(FsaNotams.InForce(N("x", from: Now.AddDays(1)), Now, Now.AddHours(3)));
        Assert.True(FsaNotams.InForce(N("x"), Now, Now.AddHours(3)));
    }

    [Fact]
    public void The_lines_put_the_planned_runway_first_and_say_what_was_left_out()
    {
        var all = new List<FsaNotam>
        {
            N("TWY H1 CLSD.", "Taxiway", "Closed", "QMXLC", until: new DateTime(2026, 12, 3, 4, 30, 0, DateTimeKind.Utc)),
            N("RWY 04L/22R CLSD.", "Runway", "Closed", "QMRLC"),
            N("RWY 12/30 CLSD.", "Runway", "Closed", "QMRLC"),
            N("CRANE ERECTED", "Obstacle", "Erected", "QOBCE", obstacle: true),
            N("TWY Z CLSD.", "Taxiway", "Closed", "QMXLC", icao: "EGLL"),
        };
        var l = FsaNotams.Lines(all, "EKCH", "Copenhagen", "22R", Now, Now.AddHours(2));
        Assert.Equal("Copenhagen (arrival): 3 notices that matter, most important first. Those about your planned runway 22R come first.", l[0]);
        Assert.StartsWith("Planned runway 22R: Runway 04L/22R closed.", l[1]);
        Assert.StartsWith("Runway 12/30 closed.", l[2]);
        Assert.Equal("Taxiway H1 closed. Until 3 December 04:30 UTC.", l[3]);
        Assert.Equal("Left out: 1 about obstacles, minima tables, frequencies, chart corrections and the like. All are in your SimBrief briefing.", l[4]);
    }

    [Fact]
    public void A_runway_from_atc_is_called_the_runway_in_use_not_the_planned_one()
    {
        var all = new List<FsaNotam>
        {
            N("RWY 09L/27R CLSD.", "Runway", "Closed", "QMRLC", icao: "EGLL"),
            N("RWY 09R/27L CLSD.", "Runway", "Closed", "QMRLC", icao: "EGLL"),
        };
        var l = FsaNotams.Lines(all, "EGLL", "Heathrow", "27L", Now, Now.AddHours(2), NotamUse.Arrival, runwayFromAtc: true);
        Assert.Equal("Heathrow (arrival): 2 notices that matter, most important first. Those about the runway in use, 27L, come first.", l[0]);
        Assert.StartsWith("Runway in use 27L: Runway 09R/27L closed.", l[1]);
        Assert.StartsWith("Runway 09L/27R closed.", l[2]);
        var m = FsaAcars.Notams("arr-notam", "Arrival NOTAMs", all, new[] { ("EGLL", "Heathrow", (string?)"27L", NotamUse.Arrival) }, Now, Now.AddHours(2), Now, "EGLL");
        Assert.Contains(m!.Lines, x => x.Contains("the runway in use, 27L"));
    }

    [Fact]
    public void An_alternate_gets_only_the_few_that_matter_most()
    {
        var all = Enumerable.Range(1, 8).Select(i => N($"TWY A{i} CLSD.", "Taxiway", "Closed", "QMXLC"))
            .Append(N("TWY V LGT CHANGED", "Taxiway", "Changed", "QMXCH")).ToList();
        var l = FsaNotams.Lines(all, "EKCH", "Copenhagen", null, Now, Now.AddHours(2), NotamUse.Alternate);
        Assert.Equal(1 + FsaNotams.MaxShownAlternate + 1, l.Count);
        Assert.StartsWith("Copenhagen (alternate): 4 notices", l[0]);
        Assert.StartsWith("Left out: 4 of less importance, and 1 about", l[^1]);
    }

    [Fact]
    public void An_airport_with_only_unimportant_notams_says_so_in_one_line()
    {
        var l = FsaNotams.Lines(new[] { N("CRANE", "Obstacle", "Erected", "QOBCE", obstacle: true) }, "EKCH", "Copenhagen", null, Now, Now.AddHours(1), NotamUse.Departure);
        Assert.Equal(new[] { "Copenhagen (departure): nothing that affects an airliner. 1 other notice left out." }, l);
        Assert.Empty(FsaNotams.Lines(Array.Empty<FsaNotam>(), "EKCH", "Copenhagen", null, Now, Now.AddHours(1)));
    }

    // ---------------- the plan ----------------

    private const string Ofp = """
    {
      "fetch": { "status": "Success" }, "params": { "units": "kgs" },
      "general": { "route": "ROTE3J ROTEV DCT GOTNA", "initial_altitude": "37000", "stepclimb_string": "EIDW/0370/GOTNA/0390", "cruise_profile": "CI 50",
                   "route_distance": "731", "avg_wind_comp": "M033" },
      "times": { "est_time_enroute": "6386" },
      "origin": { "icao_code": "EIDW", "plan_rwy": "28R",
        "notam": [ { "notam_id": "A1/26", "notam_qcode": "QMXLC", "notam_qcode_subject": "Taxiway", "notam_qcode_status": "Closed",
                     "notam_text": "TWY H1 CLSD.", "date_effective": "2026-11-16T22:00:00Z", "date_expire": "2026-12-03T04:30:00Z",
                     "date_expire_is_estimated": false, "notam_schedule": "", "notam_is_obstacle": false } ] },
      "destination": { "icao_code": "EKCH", "plan_rwy": "22R", "notam": [] },
      "alternate": [ { "icao_code": "EDDP", "distance": "362" }, { "icao_code": "ESMS", "distance": "40" } ],
      "fuel": { "taxi": "700", "enroute_burn": "11985", "contingency": "1689", "alternate_burn": "7085", "reserve": "2923", "extra": "0",
                "plan_takeoff": "23682", "plan_ramp": "24382", "plan_landing": "11697" },
      "navlog": [ { "ident": "TOC", "distance": "34" }, { "ident": "GOTNA", "distance": "500" }, { "ident": "TOD", "distance": "74" }, { "ident": "EKCH", "distance": "123" } ]
    }
    """;

    [Fact]
    public void The_plan_gives_the_top_of_descent_the_alternates_the_notams_and_the_summary()
    {
        var plan = SimBriefPlans.Parse(Ofp).plan!;
        Assert.Equal(123, plan.TodToGoNm);
        Assert.Equal(new[] { "EDDP", "ESMS" }, plan.Alternates);
        var n = Assert.Single(plan.Notams);
        Assert.Equal(("EIDW", "Taxiway", "Closed"), (n.Icao, n.Subject, n.Status));
        Assert.Equal(new DateTime(2026, 12, 3, 4, 30, 0, DateTimeKind.Utc), n.UntilUtc);
        var s = plan.Summary!;
        Assert.Equal(("28R", "22R", 37000, -33), (s.DepRunway, s.ArrRunway, s.CruiseFt, s.AvgWindKts));
        Assert.Equal(24382, s.BlockKg);
        Assert.Equal(("EDDP", 362), s.Alternates[0]);
    }

    [Fact]
    public void One_alternate_written_as_an_object_is_read_too()
    {
        var plan = SimBriefPlans.Parse(Ofp.Replace("""[ { "icao_code": "EDDP", "distance": "362" }, { "icao_code": "ESMS", "distance": "40" } ]""", """{ "icao_code": "EDDP", "distance": "362" }""")).plan!;
        Assert.Equal(new[] { "EDDP" }, plan.Alternates);
    }

    [Fact]
    public void A_plan_without_a_top_of_descent_has_none()
    {
        var plan = SimBriefPlans.Parse(Ofp.Replace("\"TOD\"", "\"WPT\"")).plan!;
        Assert.Null(plan.TodToGoNm);
    }

    [Fact]
    public void The_flight_plan_message_reads_route_levels_alternates_and_fuel()
    {
        var plan = SimBriefPlans.Parse(Ofp).plan!;
        var m = FsaAcars.FlightPlan(plan.Summary, "EIDW", "EKCH", i => i, Now)!;
        Assert.Equal("flightplan", m.Kind);
        Assert.Contains("Planned runways: departure 28R, arrival 22R.", m.Lines);
        Assert.Contains("Route: ROTE3J ROTEV DCT GOTNA", m.Lines);
        Assert.Contains("Cruise: flight level 370, then flight level 390, cost index 50.", m.Lines);
        Assert.Contains("Average wind: headwind 33 knots.", m.Lines);
        Assert.Contains("Alternate: EDDP, 362 nautical miles; ESMS, 40 nautical miles.", m.Lines);
        Assert.Contains(m.Lines, l => l.StartsWith("Block (fuel at the gate): "));
        Assert.Null(FsaAcars.FlightPlan(null, "EIDW", "EKCH", i => i, Now));
    }

    // ---------------- ATIS and weather ----------------

    [Fact]
    public void Vatsim_atis_is_read_from_the_feed_and_worded()
    {
        using var doc = JsonDocument.Parse("""
        { "atis": [
          { "callsign": "EKCH_ATIS", "frequency": "122.755", "atis_code": "f", "text_atis": ["EKCH ATIS INFO F", "RWY 22L FOR ARR, RWY 22R FOR DEP"] },
          { "callsign": "EGLL_D_ATIS", "frequency": "121.935", "atis_code": "B", "text_atis": ["HEATHROW DEPARTURE INFO B"] },
          { "callsign": "EKCH_OBS", "frequency": "199.998", "atis_code": null, "text_atis": ["NOT AN ATIS"] },
          { "callsign": "EDDF_ATIS", "frequency": "118.025", "atis_code": "C", "text_atis": null }
        ] }
        """);
        var list = VatsimAtis.Parse(doc.RootElement);
        Assert.Equal(new[] { "EKCH_ATIS", "EGLL_D_ATIS" }, list.Select(a => a.Callsign));
        Assert.Equal("departure", list[1].Kind);
        var lines = FsaAcars.AtisLines(list.Take(1).Select(a => a.ToAtis()).ToList());
        Assert.Equal("VATSIM ATIS, information Foxtrot, 122.755:", lines[0]);
        Assert.Equal("EKCH ATIS information F runway 22L for arrival, runway 22R for departure", lines[1]);
    }

    [Fact]
    public void A_weather_update_leads_with_what_changed()
    {
        var m = FsaAcars.Weather("arr-wx-update", "Arrival weather update", "Copenhagen", "EKCH 011450Z 20013KT 9999 FEW030 06/04 Q1024", null, Now,
            lead: "The weather at Copenhagen has improved: visibility 10 kilometres or more.")!;
        Assert.Equal("Arrival weather update for Copenhagen.", m.Lines[0]);
        Assert.Equal("The weather at Copenhagen has improved: visibility 10 kilometres or more.", m.Lines[1]);
    }

    [Fact]
    public void The_atis_alone_is_enough_for_a_weather_message()
    {
        var atis = new List<FsaAtis> { new VatsimAtisInfo("EKCH_ATIS", "F", "122.755", "RWY 22L FOR ARR").ToAtis() };
        var m = FsaAcars.Weather("wx-req", "Weather for EKCH", "Copenhagen", null, null, Now, atis)!;
        Assert.Equal("VATSIM ATIS, information Foxtrot, 122.755:", m.Lines[1]);
    }

    [Fact]
    public void Alternate_weather_has_a_block_for_each_and_says_when_there_is_none()
    {
        var m = FsaAcars.AlternateWeather(new List<(string, string?, string?, int)>
        {
            ("Leipzig", "EDDP 011350Z 11007KT CAVOK M01/M03 Q1026", null, 362),
            ("Nowhere", null, null, 0),
        }, Now)!;
        Assert.Equal("Leipzig, 362 nautical miles from the destination:", m.Lines[0]);
        Assert.Contains("Nowhere: no weather report available.", m.Lines);
        Assert.Null(FsaAcars.AlternateWeather(new List<(string, string?, string?, int)>(), Now));
    }

    [Fact]
    public void The_notams_message_joins_the_airports_and_is_null_with_none()
    {
        var all = new List<FsaNotam> { N("RWY 04L/22R CLSD.", "Runway", "Closed", "QMRLC"), N("TWY C CLSD.", "Taxiway", "Closed", "QMXLC", icao: "EDDP") };
        var m = FsaAcars.Notams("arr-notam", "Arrival NOTAMs", all,
            new[] { ("EKCH", "Copenhagen", (string?)"22R", NotamUse.Arrival), ("EDDP", "Leipzig", (string?)null, NotamUse.Alternate) }, Now, Now.AddHours(2), Now)!;
        Assert.StartsWith("Copenhagen (arrival):", m.Lines[0]);
        Assert.Contains(m.Lines, l => l.StartsWith("Leipzig (alternate):"));
        Assert.Null(FsaAcars.Notams("x", "x", all, new[] { ("KJFK", "Kennedy", (string?)null, NotamUse.Arrival) }, Now, Now, Now));
    }

    [Fact]
    public void The_chime_ships_beside_the_program_and_is_quiet()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Sounds", "acars.wav");
        Assert.True(File.Exists(path), "Sounds\\acars.wav is not copied beside the program");
        var bytes = File.ReadAllBytes(path);
        int peak = 0;
        for (int i = 44; i + 1 < bytes.Length; i += 2) peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(bytes, i)));
        Assert.InRange(peak, 1000, 32767 / 4);   // heard, but at most a quarter of full scale (about -12 dB)
    }
}
