using System.Drawing;
using System.Text.Json;
using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

public class FsAirlinesLogParserTests
{
    [Theory]
    [InlineData("2026-11-23 - 20:40:24 Debug: [CReport] Upload Tracker Data! (Cruise)", "Cruise")]
    [InlineData("2026-11-23 - 20:40:24 Debug: [CReport] Upload Tracker Data! (Take Off)", "Take-off")]
    [InlineData("2026-11-23 - 20:40:24 Debug: [CReport] Upload Tracker Data! (On Block)", "On blocks")]
    public void Phases_are_read_from_tracker_uploads(string line, string phase)
    {
        var e = FsaLogParser.Parse(line);
        Assert.Equal(FsaLogEventKind.Phase, e.Kind);
        Assert.Equal(phase, e.Text);
    }

    [Fact]
    public void Touchdown_is_the_average_of_the_samples_like_the_report()
    {
        // logged "Touchdown VS: -549 -501 -441", the report then says "VS = -497"
        var e = FsaLogParser.Parse("2026-11-23 - 23:12:20 Debug: [CUserInterface] Touchdown VS: -549 -501 -441");
        Assert.Equal(FsaLogEventKind.Touchdown, e.Kind);
        Assert.Equal(-497, e.Value);
    }

    [Theory]
    [InlineData("Debug: [CUserInterface] Flight started! (Tracker: 1)", FsaLogEventKind.FlightStarted)]
    [InlineData("Debug: [CReport] Report uploaded successfully.", FsaLogEventKind.ReportUploaded)]
    [InlineData("Error: Unable to upload Report! No Connection to Database!", FsaLogEventKind.ReportUploadFailed)]
    [InlineData("Debug: [CFlightSimulatorInterfaceUsingSdk] Disconnected from FS!", FsaLogEventKind.SimConnectionLost)]
    [InlineData("Warn: Bad internet connection! Position uploads deactivated!", FsaLogEventKind.ServerProblem)]
    [InlineData("Debug: [CCheatDetector] checkPositionChange lat 53.1 lon -6.0 alt 23091.0", FsaLogEventKind.None)]
    [InlineData("", FsaLogEventKind.None)]
    public void Kinds(string line, FsaLogEventKind kind) =>
        Assert.Equal(kind, FsaLogParser.Parse("2026-11-23 - 20:00:00 " + line).Kind);

    [Fact]
    public void Penalties_are_named_for_a_pilot()
    {
        var e = FsaLogParser.Parse("2026-11-23 - 20:00:00 Debug: Penalty - overspeed taxi");
        Assert.Equal(FsaLogEventKind.Penalty, e.Kind);
        Assert.Equal("Taxi speed above 25 knots", e.Text);
        Assert.Equal("Low altitude", FsaLogParser.PenaltyName("low altitiude"));
        Assert.Equal("Hard landing", FsaLogParser.PenaltyName("Hard landing"));
    }

    [Fact]
    public void A_sim_rate_abort_says_why()
    {
        var e = FsaLogParser.Parse("2026-11-23 - 20:00:00 Warn: The maximum allowed simrate has been exceeded too many times, flight aborted!");
        Assert.Equal(FsaLogEventKind.FlightAborted, e.Kind);
        Assert.Contains("sim rate", e.Text);
    }
}

public class FsAirlinesPenaltyGuardTests
{
    private static readonly DateTime T0 = new(2026, 11, 27, 12, 0, 0, DateTimeKind.Utc);

    private static FsaSample Ground(int s, double gs, bool brake = false, double fuel = 5000) =>
        new(T0.AddSeconds(s), true, gs, gs, 100, 0, brake, 1, 53.4, -6.2, fuel);

    private static FsaSample Air(int s, double ias, double alt, double agl = 3000, double lat = 53.4, double lon = -6.2, double rate = 1, double fuel = 5000) =>
        new(T0.AddSeconds(s), false, ias, ias, alt, agl, false, rate, lat, lon, fuel);

    [Fact]
    public void Silent_outside_an_FS_Airlines_flight()
    {
        var g = new FsaPenaltyGuard();
        for (int i = 0; i < 90; i++) Assert.Empty(g.Process(Ground(i, 30)));
    }

    [Fact]
    public void Taxi_overspeed_warns_at_15_s_then_45_s_once_each()
    {
        var g = new FsaPenaltyGuard();
        g.StartFlight();
        var said = Enumerable.Range(0, 70).SelectMany(i => g.Process(Ground(i, 28))).ToList();
        Assert.Equal(2, said.Count);
        Assert.Contains("28 knots", said[0]);
        Assert.Contains("Slow below 25", said[1]);
    }

    [Fact]
    public void A_take_off_roll_is_not_taxiing()
    {
        var g = new FsaPenaltyGuard();
        g.StartFlight();
        var said = new List<string>();
        for (int i = 0; i < 10; i++) said.AddRange(g.Process(Ground(i, 30)));
        for (int i = 10; i < 60; i++) said.AddRange(g.Process(Ground(i, 60 + i)));
        Assert.Empty(said);
    }

    [Fact]
    public void Overspeed_is_the_clients_rule_a_minute_above_260_warned_at_15_and_45_seconds()
    {
        static FsaPenaltyGuard Flying() { var g = new FsaPenaltyGuard(); g.StartFlight(); g.Process(Ground(0, 10)); return g; }

        // 255-260 kt is inside the client's tolerance: never a word, however long
        var g = Flying();
        Assert.Empty(Enumerable.Range(1, 120).SelectMany(i => g.Process(Air(i, i % 2 == 0 ? 255 : 260, 8000))));

        // a minute at 280: one warning at 15 s, one at 45 s, nothing else
        g = Flying();
        var said = Enumerable.Range(1, 90).Select(i => (i, lines: g.Process(Air(i, 280, 8000)))).Where(x => x.lines.Count > 0).ToList();
        Assert.Equal(new[] { 16, 46 }, said.Select(x => x.i));
        Assert.Contains("260", said[0].lines[0]);

        // the client's timer restarts below 261, so does ours: 10 s over, a dip, 10 s over -> silent
        g = Flying();
        var dip = Enumerable.Range(1, 10).Select(i => Air(i, 280, 8000)).Append(Air(11, 258, 8000)).Concat(Enumerable.Range(12, 10).Select(i => Air(i, 280, 8000)));
        Assert.Empty(dip.SelectMany(g.Process));

        // above 10,000 feet and after High Speed Approved: silent
        Assert.Empty(Enumerable.Range(1, 90).SelectMany(i => Flying().Process(Air(i, 300, 12000))));
        g = Flying();
        g.ApproveHighSpeed();
        Assert.Empty(Enumerable.Range(1, 90).SelectMany(i => g.Process(Air(i, 300, 8000))));
    }

    [Fact]
    public void A_high_speed_approval_press_is_read_from_the_client_log() =>
        Assert.Equal(FsaLogEventKind.HighSpeedApproved,
            FsaLogParser.Parse("2026-11-28 - 22:44:12 Debug: [CUserInterface] Button clicked: High Speed Approved (ID=28)").Kind);

    [Fact]
    public void Low_altitude_only_away_from_both_airports()
    {
        var g = new FsaPenaltyGuard();
        g.StartFlight();   // forgets the last flight's airports; this flight's are set once its booking is read
        g.Departure = (53.42, -6.27); g.Arrival = (51.15, -0.19);
        Assert.Empty(g.Process(Air(1, 180, 900, agl: 300, lat: 53.43, lon: -6.25)));   // near departure
        var said = g.Process(Air(2, 180, 900, agl: 300, lat: 52.5, lon: -3.5));
        Assert.Single(said);
        Assert.Contains("Low altitude", said[0]);
        Assert.Empty(g.Process(Air(3, 180, 900, agl: 300, lat: 52.5, lon: -3.5)));     // once per episode
    }

    [Fact]
    public void Parking_brake_reminder_after_landing()
    {
        var g = new FsaPenaltyGuard();
        g.StartFlight();
        g.Process(Ground(0, 10));
        g.Process(Air(1, 150, 3000));
        var said = new List<string>();
        for (int i = 2; i < 30; i++) said.AddRange(g.Process(Ground(i, 0)));
        Assert.Empty(said);   // a hold short on the taxi in: not yet
        for (int i = 30; i < 80; i++) said.AddRange(g.Process(Ground(i, 0)));
        Assert.Single(said);
        Assert.Contains("parking brake", said[0]);
    }

    [Fact]
    public void Parking_brake_reminder_again_after_taxiing_on()
    {
        var g = new FsaPenaltyGuard();
        g.StartFlight();
        g.Process(Ground(0, 10));
        g.Process(Air(1, 150, 3000));
        var said = new List<string>();
        for (int i = 2; i < 70; i++) said.AddRange(g.Process(Ground(i, 0)));      // a long hold short: reminded
        for (int i = 70; i < 100; i++) said.AddRange(g.Process(Ground(i, 12)));   // taxiing on
        for (int i = 100; i < 170; i++) said.AddRange(g.Process(Ground(i, 0)));   // at the stand: reminded again
        Assert.Equal(2, said.Count);
        for (int i = 170; i < 240; i++) said.AddRange(g.Process(Ground(i, 0)));   // still stopped: not repeated
        Assert.Equal(2, said.Count);
    }

    [Fact]
    public void A_new_flight_forgets_the_last_flights_airports_and_a_pause_restarts_the_speed_timer()
    {
        var g = new FsaPenaltyGuard { Departure = (53.42, -6.27), Arrival = (51.15, -0.19), MaxSimRate = 4 };
        g.StartFlight();
        Assert.Null(g.Departure); Assert.Null(g.Arrival); Assert.Null(g.MaxSimRate);
        // 20 seconds above the limit, then the simulator is paused: no warning carries over the pause
        g.Process(Air(0, 280, 8000));
        Assert.Single(g.Process(Air(20, 280, 8000)));
        g.Hold();
        Assert.Empty(g.Process(Air(300, 280, 8000)));   // the timer starts again here, not 5 minutes ago
        Assert.Single(g.Process(Air(316, 280, 8000)));
    }

    [Fact]
    public void Started_in_the_air_the_landing_still_brings_the_parking_brake_reminder()
    {
        var g = new FsaPenaltyGuard();
        g.StartFlight();
        g.Process(Air(0, 250, 12000));   // the first sample is airborne: the flight has taken off
        g.Process(Ground(10, 0));
        var said = g.Process(Ground(10 + FsaPenaltyGuard.BrakeReminderSeconds + 1, 0));
        Assert.Contains(said, x => x.Contains("parking brake", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Sim_rate_above_the_route_limit()
    {
        var g = new FsaPenaltyGuard();
        g.StartFlight();
        g.MaxSimRate = 1;
        var said = g.Process(Air(1, 280, 35000, rate: 4));
        Assert.Single(said);
        Assert.Empty(g.Process(Air(2, 280, 35000, rate: 4)));
    }

    [Fact]
    public void Fuel_loaded_at_the_stand_after_Fly_is_not_a_refuel()
    {
        var g = new FsaPenaltyGuard();
        g.StartFlight();
        Assert.Empty(g.Process(Ground(1, 0, fuel: 2000)));
        Assert.Empty(g.Process(Ground(2, 0, fuel: 9000)));                 // Fuel Up! or GSX at the gate
        Assert.Empty(g.Process(Air(3, 160, 2000, fuel: 8990)));            // airborne: the watch starts here
        Assert.Single(g.Process(Air(4, 160, 2000, fuel: 9500)));           // a real in-flight rise
    }

    [Theory]
    [InlineData("INVALID TOKEN", true)]
    [InlineData("NO TOKEN", true)]
    [InlineData("LOGIN", true)]
    [InlineData("FLIGHT BOOKED", false)]
    [InlineData("NOT FOUND", false)]
    public void Token_refusals_are_recognised(string status, bool refused) =>
        Assert.Equal(refused, FsAirlinesService.IsTokenRefused(status));

    [Fact]
    public void Fuel_going_up_in_flight()
    {
        var g = new FsaPenaltyGuard();
        g.StartFlight();
        Assert.Empty(g.Process(Air(1, 280, 35000, fuel: 8000)));
        Assert.Empty(g.Process(Air(2, 280, 35000, fuel: 7990)));
        Assert.Single(g.Process(Air(3, 280, 35000, fuel: 8500)));
    }
}

public class FsAirlinesPageBuilderTests
{
    private static FsaWord W(string t, int x, int y, bool red = false) => new(t, x, y, Math.Max(6, t.Length * 6), 12, red);

    private static FsaControl Btn(int id, string text, int x, int y) =>
        new(id, FsaControlKind.Button, text, new Rectangle(x, y, 65, 18), true, false, false, Array.Empty<string>(), -1);

    [Fact]
    public void Confirm_page_offload_buttons_are_named_from_their_row()
    {
        var words = new[]
        {
            W("Confirm", 200, 89), W("Flight", 250, 89),
            W("Passengers:", 200, 128), W("161", 275, 128), W("x", 300, 128), W("102", 310, 128), W("kg", 333, 128), W("16422", 385, 128), W("kg", 425, 128),
            W("Cargo:", 200, 148), W("3238", 390, 148), W("kg", 425, 148),
            W("Max", 200, 348), W("Take", 225, 348), W("Off", 255, 348), W("Weight:", 275, 348), W("79000", 385, 348), W("kg", 425, 348),
            W("(Over", 455, 348, true), W("40912", 490, 348, true), W("kg", 525, 348, true), W("MTOW)", 542, 348, true),
        };
        var page = FsaPageBuilder.Build(words, new[] { Btn(24, "Change", 445, 126), Btn(25, "Change", 445, 146), Btn(17, "Back", 25, 286) });
        Assert.Equal("Confirm Flight", page.Title);
        Assert.Equal("Offload passengers to fit maximum take-off weight", page.Controls[0].Name);
        Assert.NotNull(page.Controls[0].Confirm);
        Assert.Equal("Offload cargo to fit maximum take-off weight", page.Controls[1].Name);
        Assert.Equal("Back", page.Controls[2].Name);
        Assert.Contains(page.Lines, l => l.Text.Contains("(in red)") && l.Text.StartsWith("Max Take Off Weight"));
    }

    [Fact]
    public void A_pilot_panel_label_with_no_value_is_read_again_and_filled_in()
    {
        // positions as read live 2026-12-03, when Windows OCR dropped the budget's value
        var words = new List<FsaWord>
        {
            new("Location:", 26, 172, 49, 8, false), new("EKCH", 82, 172, 33, 9, false),
            new("Budget:", 26, 192, 41, 10, false),
        };
        var line = Assert.Single(FsaPageBuilder.MissingPilotValues(words));
        Assert.True(line.Contains(30, 197) && line.Contains(160, 197) && !line.Contains(100, 177));
        // the second read has the label again: only the value is added
        var again = new[] { new FsaWord("Budget:", 26, 193, 41, 10, false), new FsaWord("1,678,017", 82, 192, 50, 9, false), new FsaWord("vS", 136, 192, 12, 9, false) };
        words.AddRange(FsaPageBuilder.PilotValueWords(again, line));
        Assert.Equal(new[] { "Location: EKCH", "Budget: 1,678,017 v$" }, FsaPageBuilder.Build(words, Array.Empty<FsaControl>()).Pilot);
        Assert.Empty(FsaPageBuilder.MissingPilotValues(words));
    }

    [Fact]
    public void Flying_page_reads_column_by_column()
    {
        var words = new[]
        {
            W("Flight", 215, 177), W("State:", 250, 177), W("Boarding", 290, 177), W("Speed", 365, 177), W("(IAS):", 400, 177), W("7", 440, 177), W("knots", 450, 177),
            W("Destination", 215, 195), W(":", 280, 195), W("EGKK", 290, 195), W("Speed", 365, 195), W("(GS):", 400, 195), W("0", 440, 195), W("knots", 450, 195),
            W("Penalties/Events:", 215, 288),
        };
        var page = FsaPageBuilder.Build(words, Array.Empty<FsaControl>());
        Assert.Equal(new[] { "Flight State: Boarding", "Destination: EGKK", "Speed (IAS): 7 knots", "Speed (GS): 0 knots", "Penalties/Events:" },
            page.Lines.Select(l => l.Text).ToArray());
        Assert.Empty(page.PenaltyLines);
    }

    [Fact]
    public void Options_checkboxes_get_their_real_names()
    {
        var cb = new FsaControl(207, FsaControlKind.CheckBox, "PenaltiesOff", new Rectangle(500, 280, 12, 12), true, false, false, Array.Empty<string>(), -1);
        Assert.Equal("Disable minor penalties", FsaPageBuilder.Present(cb, "", true).Name);
    }
}

public class FsAirlinesApiParseTests
{
    [Fact]
    public void Route_fields_and_block_time()
    {
        using var doc = JsonDocument.Parse("""{"id": 17755815, "number": "BVI0001", "dep": "KATL", "dep_country": "United States", "arr": "KSFO", "arr_country": "United States", "deptime": 1900, "arrtime": 7, "simrate": 16, "days": "1234567", "price": 286, "state": 0, "flighttype": 0, "acdb_list": "-1", "ac_id": 0}""");
        var r = FsaApiClient.ParseRoute(doc.RootElement);
        Assert.Equal("BVI0001", r.Number);
        Assert.Equal(16, r.SimRate);
        Assert.Equal(5 * 60 + 7, r.DurationMinutes);
    }

    [Fact]
    public void Aircraft_fields()
    {
        using var doc = JsonDocument.Parse("""{"id": 158156, "acdb_id": 847, "icao": "A20N", "value": 101716820, "location": "LEBL", "registration": "D-AEDM", "state": 97.79, "ac_name": "Goose Zürich", "status": 0, "fleet_id": 75675, "fuel": 2804, "last_maintenance": 1735038881}""");
        var a = FsaApiClient.ParseAircraft(doc.RootElement);
        Assert.Equal(("A20N", "D-AEDM", "LEBL", "Goose Zürich"), (a.Icao, a.Registration, a.Location, a.Name));
        Assert.NotNull(a.LastMaintenance);
    }

    [Fact]
    public void Rating_reasons_split_on_any_separator() =>
        Assert.Equal(new[] { "Hard landing", "Taxi speed" }, FsaApiClient.SplitReasons("Hard landing<br>Taxi speed").ToArray());
}

/// <summary>Manual: FSA_OCR_DIR = a folder of client captures (PNG) → prints each page as BA reads it.</summary>
public class FsAirlinesOcrProbe(ITestOutputHelper output)
{
    [Fact]
    public async Task Read_captures()
    {
        string? dir = Environment.GetEnvironmentVariable("FSA_OCR_DIR");
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
        using var ocr = new FsaOcr();
        foreach (var png in Directory.GetFiles(dir, "*.png").OrderBy(f => f))
        {
            using var bmp = new Bitmap(png);
            var words = await ocr.ReadAsync(bmp, FsaPageBuilder.OcrRegions);
            output.WriteLine($"==== {Path.GetFileName(png)}");
            if (words == null) { output.WriteLine("(no OCR)"); continue; }
            foreach (var line in FsaPageBuilder.MissingPilotValues(words))
                if (await ocr.ReadEnlargedAsync(bmp, line, a => FsaPageBuilder.PilotValueWords(a, line).Count > 0) is { } again)
                    words.AddRange(FsaPageBuilder.PilotValueWords(again, line));
            var page = FsaPageBuilder.Build(words, Array.Empty<FsaControl>());
            output.WriteLine($"Title: {page.Title}");
            foreach (var p in page.Pilot) output.WriteLine($"  pilot | {p}");
            foreach (var l in page.Lines) output.WriteLine($"  line  | {l.Text}   [label {l.Label}]");
        }
    }
}

public class FsAirlinesBriefingParserTests
{
    // the crew centre's Book Flight markup (2026-11-27), names replaced
    private const string Page = """
<div class='mainContent'><h3>Briefing Document</h3><div class='preflight'>
<br><table class='table_filled'><tr><th>PIC</th><td>Test Pilot</td><th>Date</th><td>Nov 27, 12:52</td></tr>
<tr><th>Rating</th><td>Captain</td><th>Document</th><td>FN1</td></tr></table>
<br><h4>Flight</h4><table class='table_filled'><tr><th>Origin</th><td>EIDW</td><th>Departs</th><td>11:49</td></tr>
<tr><th>Flightnr.</th><td>CHARTER</td><th>Aircraft</th><td>A20N / G-ADSV</td></tr></table>
<br><h4>Route</h4><table class='table_filled'><tr><th>Distance NM</th><td>262</td></tr>
<tr><th>Route</th><td></td></tr><tr><th>Estimated fuel</th><td>2,317 kg</td></tr></table>
<br><h4>Destination</h4><table class='table_filled'><tr><td colspan=4><b>Gatwick (EGKK)</b></td></tr>
<tr><th>Country</th><td>United Kingdom</td><th>Altitude</th><td>196.00 ft</td></tr></table>
<br><h4>  </h4><table class='table_filled'><tr><td>Approach</td><td>118.95 MHz</td><td>CLEARANCE</td><td>121.95 MHz</td></tr></table>
<br><h4>    </h4><table class='table_filled'><tr><th>Runway</th><th>Length</th><th>Surface</th><th>ILS ID</th><th>ILS Freq</th><th>ILS Hdg</th></tr>
<tr><td>08R</td><td>10882 ft</td><td>Asphalt</td><td>IGG</td><td>110.900 MHz</td><td>79</td></tr>
<tr><td>26R</td><td>8402 ft</td><td>Asphalt</td><td></td><td></td><td></td></tr></table>
</div><p><a href='http://www.simbrief.com/system/dispatch.php?airline=BVI&fltnum=0&orig=EIDW&dest=EGKK&cpt=TEST PILOT' target='_blank'>x</a></p></div>
<div class='linkarea'>
""";

    [Fact]
    public void Briefing_sections_read_one_fact_per_line()
    {
        var b = FsaBriefingParser.Parse(Page)!;
        Assert.Equal(new[] { "Document", "Flight", "Route", "Destination", "Frequencies", "Runways" }, b.Sections.Select(s => s.Heading).ToArray());
        Assert.Contains("Estimated fuel: 2,317 kg", b.Sections[2].Lines);
        Assert.Contains("Route: none", b.Sections[2].Lines);
        Assert.Contains("Gatwick (EGKK)", b.Sections[3].Lines);
        Assert.Contains("Clearance 121.95 MHz", b.Sections[4].Lines);
        Assert.Equal("Runway 08R, Length 10882 ft, Surface Asphalt, ILS ID IGG, ILS Freq 110.900 MHz, ILS Hdg 79", b.Sections[5].Lines[0]);
        Assert.Equal("Runway 26R, Length 8402 ft, Surface Asphalt", b.Sections[5].Lines[1]);
        Assert.StartsWith("http://www.simbrief.com/system/dispatch.php?", b.SimBriefUrl);
        Assert.DoesNotContain(" ", b.SimBriefUrl!);
    }

    [Fact]
    public void No_flight_no_briefing() => Assert.Null(FsaBriefingParser.Parse("<h2>Book Flight</h2><form></form>"));
}

/// <summary>Manual: FSA_HTML_DIR = a folder with actypes.html / acinfo.html saved from the crew centre.</summary>
public class FsAirlinesTypePagesProbe(ITestOutputHelper output)
{
    [Fact]
    public void Read_type_pages()
    {
        string? dir = Environment.GetEnvironmentVariable("FSA_HTML_DIR");
        if (string.IsNullOrEmpty(dir) || !File.Exists(Path.Combine(dir, "actypes.html"))) return;
        var types = FsaTypeParser.ParseList(File.ReadAllText(Path.Combine(dir, "actypes.html")));
        output.WriteLine($"types: {types.Count}");
        foreach (int id in new[] { 968, 9, 117, 134, 261, 337, 544, 847, 23, 35, 377, 418, 1088 })
            output.WriteLine($"  {id}: {types.FirstOrDefault(t => t.Id == id)}");
        foreach (var l in FsaTypeParser.ParseSpecs(File.ReadAllText(Path.Combine(dir, "acinfo.html")))) output.WriteLine("  spec | " + l);
    }
}

public class FsAirlinesTypeParserTests
{
    [Fact]
    public void Type_database_rows_with_unclosed_cells()
    {
        const string html = """
<table class="table_filled"><tr><th>Manufacturer<th>Type<th>PAX<th>Price</tr>
<tr><td class="td1">Airbus<td class="td1">A350-900ULR<td class="td1">440<td class="td1">317.400.000v$<td class="td1" width="1"><a title="aircraft info" href="index.php?status=aircraft_info_n&id=968&status2=logged&va=1&p=2"><i></i></a><td class="td1" width="1"></tr><tr><td class="td2">Boeing<td class="td2">747-400F<td class="td2">0<td class="td2">1v$<td class="td2"><a href="index.php?status=aircraft_info_n&id=261&status2=logged"></a></tr></table>
""";
        var types = FsaTypeParser.ParseList(html);
        Assert.Equal(2, types.Count);
        Assert.Equal(new FsaAircraftType(968, "Airbus", "A350-900ULR", 440), types[0]);
        Assert.Equal("747-400F", types[1].Type);
    }

    [Theory]
    [InlineData("Range max fuel", "9.700 nm", "9,700 nm")]
    [InlineData("Normal/Econ Cruise Altitude", "36.000 ft", "36,000 ft")]
    [InlineData("Year aircraft introduced", "2.018", "2018")]
    [InlineData("Max Take Off Weight", "280000 kg", "280000 kg")]
    public void Website_thousands_separators(string label, string value, string expected) =>
        Assert.Equal(expected, FsaTypeParser.Figures(label, value));
}

public class FsAirlinesCharterParserTests
{
    [Fact]
    public void Step1_lists_the_aircraft_offered()
    {
        const string html = """
<table><tr><th>Departure Aerodrome</th><td>EIDW - Dublin Intl / Dublin</td></tr></table>
<form method="post"><table class="table_filled_sm"><tr><th><th>Type<th>Reg<th>Status<th>Operator<th>Fuel on board</tr>
<tr><td><input type='radio' name='ac' value='160702'></input></td>
          <td>A20N</td>
          <td><a title="detailed info" href="index.php?status=aircraft_info&id=160702">G-ADSV</td>
          <td>98.1%</td>
          <td>European domestics </td>
          <td>1693 kg</td></tr><tr><td><input type='radio' name='ac' value='225075'></input></td><td>A320</td><td>N0332YS</td><td>98.2%</td><td>European domestics</td><td>2636 kg</td></tr>
</table><input type="submit" name="aircraft" value="Continue"></form>
""";
        var (dep, list, _) = FsaCharterParser.ParseStep1(html);
        Assert.Equal("EIDW - Dublin Intl / Dublin", dep);
        Assert.Equal(2, list.Count);
        Assert.Equal(new FsaCharterAircraft(160702, "A20N", "G-ADSV", "98.1%", "European domestics", "1693 kg"), list[0]);
    }

    [Fact]
    public void Step2_answer_flight_booked_page_means_booked()
    {
        // the live answer (2026-11-27): a short page, then the link area
        var r = FsaCharterParser.Outcome("<div id=\"MainText\"><h2>Book Charter Flight</h2><p>Flight booked</p><a href='index.php?status=book_flight'>continue</a></div><div class='linkarea'>x</div>", "u");
        Assert.True(r.Booked);
        Assert.DoesNotContain("<", FsaCharterParser.MainText("<div id=\"MainText\"><p>Flight booked</p><div class='linkarea'>x</div>"));
    }

    [Fact]
    public void Step2_answer_briefing_means_booked() =>
        Assert.True(FsaCharterParser.Outcome("<div id=\"MainText\"><div class='preflight'>x</div></div>", "u").Booked);

    [Fact]
    public void Step2_answer_with_another_form_is_a_confirmation_never_auto_submitted()
    {
        var r = FsaCharterParser.Outcome("<div id=\"MainText\"><h2>Book Charter Flight</h2><p>Ticket price 120 v$. Confirm?</p><form method='post'><input type='hidden' name='ac' value='1'><input type='hidden' name='arr' value='EGKK' type='hidden'><input type='submit' name='confirm' value='Book now'></form></div>", "u");
        Assert.False(r.Booked);
        Assert.NotNull(r.Confirm);
        Assert.Equal("Book now", r.Confirm!.SubmitLabel);
        Assert.Equal("1", r.Confirm.Fields["ac"]);
        Assert.Contains("Ticket price", r.Confirm.Text);
    }

    [Fact]
    public void A_refusal_naming_a_booked_flight_is_not_a_booking()
    {
        Assert.False(FsaCharterParser.Outcome("<div id=\"MainText\"><p>You already have a flight booked. Cancel it first.</p></div>", "u").Booked);
        // step 2 shown again with double quotes: refused, not a confirmation to press Yes on
        var again = FsaCharterParser.Outcome("<div id=\"MainText\"><p>Destination not allowed</p><form method=\"post\"><input type=\"text\" name=\"arr\" value=\"XXXX\"><input type=\"submit\" name=\"go\" value=\"Next\"></form></div>", "u");
        Assert.False(again.Booked);
        Assert.Null(again.Confirm);
    }

    [Fact]
    public void Step2_answer_without_a_form_is_the_pages_message()
    {
        var r = FsaCharterParser.Outcome("<div id=\"MainText\"><p>Airport XXXX not found</p></div>", "u");
        Assert.False(r.Booked);
        Assert.Null(r.Confirm);
        Assert.Contains("not found", r.Message);
    }
}

/// <summary>Manual, LIVE: FSA_BOOK_CHARTER="aircraftId,ICAO" books a real charter with the saved BA sign-in, through BA's
/// own FsaWebsite code. Only run on purpose.</summary>
public class FsAirlinesCharterLiveProbe(ITestOutputHelper output)
{
    [Fact]
    public async Task Book_a_charter()
    {
        string? spec = Environment.GetEnvironmentVariable("FSA_BOOK_CHARTER");
        if (string.IsNullOrEmpty(spec)) return;
        var parts = spec.Split(',');
        var settings = System.Text.Json.JsonDocument.Parse(File.ReadAllText(FsaCompanion.Infrastructure.AppPaths.SettingsFile)).RootElement;
        string user = settings.GetProperty("FsAirlinesUsername").GetString()!;
        string pw = FsaSecret.Unprotect(settings.GetProperty("FsAirlinesPasswordProtected").GetString()!);
        var web = new FsaWebsite();
        Func<Task<bool>> signIn = () => web.SignInAsync(user, pw);
        var (dep, list, err) = await web.GetCharterAircraftAsync(47011, LiveProbe.PilotId, signIn);
        output.WriteLine($"step 1: {dep}, {list?.Count} aircraft, error {err}");
        var r = await web.BookCharterAsync(47011, LiveProbe.PilotId, int.Parse(parts[0]), parts[1], null, null, signIn);
        output.WriteLine($"step 2: booked={r.Booked} confirm={(r.Confirm != null)} message={r.Message}");
        if (r.Confirm is { } c)
        {
            output.WriteLine($"confirm form: submit '{c.SubmitLabel}', fields {string.Join(", ", c.Fields.Select(kv => kv.Key + "=" + kv.Value))}");
            if (Environment.GetEnvironmentVariable("FSA_CONFIRM") == "1")
            {
                var r2 = await web.ConfirmCharterAsync(c);
                output.WriteLine($"after confirm: booked={r2.Booked} confirm={(r2.Confirm != null)} message={r2.Message}");
            }
        }
        var (b, berr) = await web.GetBriefingAsync(47011, LiveProbe.PilotId, signIn);
        output.WriteLine(b == null ? $"briefing: none ({berr})" : "briefing: " + string.Join(" | ", b.Sections.SelectMany(s => s.Lines).Take(8)));
    }
}

public class FsAirlinesPackagesTests
{
    // the Packages page markup (2026-11-27), trimmed
    private const string Page = """
<select name='action' id='action' onchange='javascript:updatePackages()'><option value='0'>Select action</option>
<option value='a_160702'>Load Airbus A320neo G-ADSV Available:3,238 kg (Max: 200 kg)</option>
<option value='a_153853'>Load Boeing 777-200ERF N772JW Available:103,736 kg (Max: 2,000 kg)</option></select>
<select name='size_max'><option value='0'>0 kg</option><option value='200' selected>200 kg</option></select>
<h3>Airbus A320neo G-ADSV</h3><table class=table_filled_sm><tr><th>#<th>Destination<th>Distance<th>Size<th>Priority<th>Payment<th>Release Value<th>Date<th>Pilot</tr><tr><td><input type=checkbox id='p_9' name='packages[]' value='999' onchange='javascript:updatePackages()'> 1<td>London/EGKK<td><td>200 kg<td>Priority<td>637v$<td>0v$<td >Nov 27, 13:37<td>Test Pilot</tr></table>
<h3>Available Packages</h3><table class=table_filled_sm><tr><th>#<th>Destination<th>Size<th>Priority<th>Payment<th>Date</tr>
<tr><td><input type=checkbox id='p_1' name='packages[]' value='1357532020' onchange='javascript:updatePackages()'> 1<td>London/EGKK<td>200 kg<td>Priority<td>637v$<td>Nov 17, 00:33</tr><tr><td><input type=checkbox id='p_2' name='packages[]' value='1362604377' onchange='x()'> 2<td>London/EGKK<td>2,000 kg<td>&nbsp;<td>1.609v$<td>Nov 24, 00:33</tr></table>
""";

    [Fact]
    public void Page_aircraft_and_packages()
    {
        var p = FsaPackageParser.Parse(Page);
        Assert.Equal(2, p.Aircraft.Count);
        Assert.Equal(new FsaPackageAircraft("a_160702", 160702, "Airbus A320neo G-ADSV", 3238, 200), p.Aircraft[0]);
        Assert.Equal(103736, p.Aircraft[1].AvailableKg);
        Assert.Equal(2, p.Packages.Count);
        Assert.Equal(new FsaPackage(1357532020, "London/EGKK", 200, true, 637, "Nov 17, 00:33"), p.Packages[0]);
        Assert.Equal(1609, p.Packages[1].Payment);
        Assert.False(p.Packages[1].Priority);
        Assert.Equal("200", FsaPackageParser.SearchDefaults(Page)["size_max"]);
    }

    [Fact]
    public void Loaded_packages_are_read_by_their_own_headers_and_kept_apart()
    {
        var p = FsaPackageParser.Parse(Page);
        var l = Assert.Single(p.LoadedPackages);
        Assert.Equal("Airbus A320neo G-ADSV", l.Aircraft);
        Assert.Equal(new FsaPackage(999, "London/EGKK", 200, true, 637, "Nov 27, 13:37"), l.Package);   // the Distance column skipped
        Assert.Equal(0, l.ReleaseValue);
        Assert.Equal("Test Pilot", l.Pilot);
        Assert.DoesNotContain(p.Packages, x => x.Id == 999);
    }

    [Fact]
    public void Picker_priority_then_pay_within_weight_and_size()
    {
        var pk = new[]
        {
            new FsaPackage(1, "X", 200, false, 900, ""), new FsaPackage(2, "X", 200, true, 300, ""),
            new FsaPackage(3, "X", 2000, true, 5000, ""), new FsaPackage(4, "X", 200, false, 100, ""),
        };
        var chosen = FsaPackagePicker.Pick(pk, availableKg: 450, maxPackageKg: 200);
        Assert.Equal(new long[] { 2, 1 }, chosen.Select(p => p.Id).ToArray());   // the 2,000 kg one never fits a 200 kg max
    }
}

public class FsAirlinesReadyCheckTests
{
    private static FsaReadyInputs Ok() => new("A20N", "Airbus A320neo (A20N)", "A20N", 0.4, "EIDW", 3000, 2317, 64000, 64300, 67000, 79000);

    [Fact]
    public void Silent_when_everything_matches() => Assert.Empty(FsaReadyCheck.Evaluate(Ok()));

    [Fact]
    public void Each_mismatch_is_one_sentence()
    {
        var w = FsaReadyCheck.Evaluate(Ok() with { SimIcao = "A321", DistanceFromDepartureNm = 245, SimFuelKg = 1693, SimZfwKg = 127000, SimTotalKg = 119912 });
        Assert.Equal(5, w.Count);
        Assert.Contains("A321", w[0]);
        Assert.Contains("245 nautical miles", w[1]);
        Assert.Contains("2,317 kg", w[2]);
        Assert.Contains("62,700 kg heavier", w[3]);
        Assert.Contains("aborts an overweight flight", w[4]);
    }

    [Fact]
    public void A_zfw_gap_that_is_the_aircrafts_own_empty_weight_says_so()
    {
        // FS Airlines: DOW 44,300 + load 20,000 = 64,300. The simulator aircraft weighs 48,300 empty, loaded with the same 20,000.
        var w = FsaReadyCheck.Evaluate(Ok() with { SimZfwKg = 68300, SimTotalKg = 71300, SimEmptyKg = 48300, ExpectedDowKg = 44300 });
        Assert.Single(w);
        Assert.Contains("4,000 kg heavier", w[0]);
        Assert.Contains("The aircraft itself weighs 48,300 kg empty in the simulator; FS Airlines counts 44,300 kg.", w[0]);
        Assert.Contains("So your load matches the booking, and the 4,000 kg is the aircraft. To show FS Airlines' figure, load a payload of 16,000 kg.", w[0]);
    }

    [Fact]
    public void A_zfw_gap_from_the_load_keeps_the_old_advice_or_says_the_payload_to_load()
    {
        var sameAircraft = FsaReadyCheck.Evaluate(Ok() with { SimZfwKg = 69000, SimTotalKg = 72000, SimEmptyKg = 44300, ExpectedDowKg = 44300 });
        Assert.EndsWith("Adjust the payload.", sameAircraft[0]);
        var both = FsaReadyCheck.Evaluate(Ok() with { SimZfwKg = 74300, SimTotalKg = 77300, SimEmptyKg = 46300, ExpectedDowKg = 44300 });
        Assert.EndsWith("To show FS Airlines' figure, load a payload of 18,000 kg (now 28,000 kg).", both[0]);
    }

    // the crew centre's booking page as it was for BVI0090 (2026-12-01), the pilot's name removed
    private const string BookingPage = """
<div class='preflight'>
<br><h4>Flight</h4><table class='table_filled'><tr><th>Origin</th><td>EGLL</td><th>Departs</th><td>13:30</td></tr>
<tr><th>Destination</th><td>GCRR</td><th>Arrives</th><td>50:20</td></tr>
<tr><th>Flightnr.</th><td>BVI0090</td><th>Aircraft</th><td>B738 / N0245PG</td></tr></table>
<br><h4>Aircraft</h4><table class='table_filled'><tr><th>Type</th><td>Boeing 737-800</td><th>Registration</th><td>N0245PG</td></tr>
<tr><th>Passengers Wt</th><td>11,704 kg / 44.896v$</td><th>Passengers</th><td>152 (128/20/4)</td></tr>
<tr><th>Baggage</th><td>3,800 kg</td><th>ZFW</th><td>62,732 kg</td></tr>
<tr><th>Cargo</th><td>75 kg / 204v$</td><th>DOW</th><td>41,413 kg</td></tr>
<tr><th>Packages</th><td>5,400 kg / 18.950v$</td><th>Cabin Crew</th><td>4 / 340 kg</td></tr></table>
</div><div class='linkarea'>
""";

    private static FsaBookedFlight Bvi0090(int pax = 152, double cargo = 5475, string reg = "N0245PG") =>
        new("BVI0090", "EGLL", "GCRR", pax, 128, 20, 4, cargo, 166017, null,
            new FsaAircraft(166017, "B738", reg, "", "EGLL", 100, 0, 0, 0, null));

    [Fact]
    public void The_booking_page_confirms_the_booking_held_so_f5_needs_no_api_call()
    {
        var page = FsaBriefingParser.Parse(BookingPage);
        Assert.Equal(62732, FsaReadyCheck.BriefingKg(page, "ZFW"));
        Assert.Equal(41413, FsaReadyCheck.BriefingKg(page, "DOW"));
        Assert.True(FsaReadyCheck.BriefingShowsBooking(page, Bvi0090()));
        Assert.False(FsaReadyCheck.BriefingShowsBooking(page, Bvi0090(pax: 150)));
        Assert.False(FsaReadyCheck.BriefingShowsBooking(page, Bvi0090(cargo: 75)));        // packages loaded since: ask the API
        Assert.False(FsaReadyCheck.BriefingShowsBooking(page, Bvi0090(reg: "N738PM")));
        Assert.False(FsaReadyCheck.BriefingShowsBooking(null, Bvi0090()));
    }

    [Theory]
    [InlineData("62,732 kg", 62732)]
    [InlineData("138,300 lbs", 62731.5)]
    [InlineData("138,300 lb / 1.234v$", 62731.5)]
    [InlineData("138,300 pounds", 62731.5)]
    [InlineData("75 kg / 204v$", 75)]
    public void Website_weights_read_in_either_unit(string text, double kg) => Assert.Equal(kg, FsaWeight.ParseKg(text)!.Value, 0);

    [Fact]
    public void A_weight_with_no_known_unit_is_not_taken_for_kilograms() => Assert.Null(FsaWeight.ParseKg("62,732"));

    [Fact]
    public void A_booking_page_in_pounds_works_like_one_in_kilograms()
    {
        var page = FsaBriefingParser.Parse(BookingPage.Replace("62,732 kg", "138,300 lbs").Replace("41,413 kg", "91,301 lbs")
            .Replace("75 kg", "165 lbs").Replace("5,400 kg", "11,905 lbs"));
        Assert.Equal(62732, FsaReadyCheck.BriefingKg(page, "ZFW")!.Value, 0);
        Assert.True(FsaReadyCheck.BriefingShowsBooking(page, Bvi0090()));   // 165 + 11,905 lb = 5,474.8 kg
    }

    [Fact]
    public void The_brief_says_what_to_load_the_fuel_the_times_and_the_stand()
    {
        var page = FsaBriefingParser.Parse(BookingPage.Replace("<tr><th>Baggage</th>", "<tr><th>Estimated fuel</th><td>9,860 kg</td></tr><tr><th>Baggage</th>"));
        var plan = SimBriefPlans.Parse("""
        { "fetch": { "status": "Success" }, "params": { "units": "kgs" },
          "origin": { "icao_code": "EGLL" }, "destination": { "icao_code": "GCRR" },
          "fuel": { "plan_ramp": "13400" },
          "times": { "est_out": "2026-12-01T11:45:00Z", "est_off": "2026-12-01T12:05:00Z", "est_on": "2026-12-01T15:44:00Z", "est_in": "2026-12-01T15:52:00Z" } }
        """).plan!;
        var lines = FsaPreflightBrief.Lines(page, plan, Bvi0090(), new DateTime(2026, 12, 1, 11, 30, 0, DateTimeKind.Utc));
        Assert.Equal(new[]
        {
            "Load sheet: 152 passengers, 3,800 kg of bags, 5,475 kg of cargo and packages. Load the aircraft to a zero fuel weight of 62,732 kg.",
            "Fuel: your SimBrief plan carries 13,400 kg; FS Airlines estimates 9,860 kg.",
            "Planned off blocks 11:45 UTC, in 15 minutes; on blocks 15:52 UTC (your SimBrief plan).",
        }, lines);
        // a plan for other airports gives neither fuel nor times; no briefing, no load sheet
        Assert.Empty(FsaPreflightBrief.Lines(null, plan with { Origin = "EIDW" }, Bvi0090(), DateTime.UtcNow));
    }

    [Fact]
    public void Small_zfw_differences_are_fine() =>
        Assert.Empty(FsaReadyCheck.Evaluate(Ok() with { SimZfwKg = 65500 }));   // 1,200 kg off: inside the tolerance

    [Fact]
    public void Briefing_figures()
    {
        var b = new FsaBriefing(new[] { new FsaBriefingSection("Route", new[] { "Estimated fuel: 2,317 kg" }), new FsaBriefingSection("Aircraft", new[] { "ZFW: 64,300 kg" }) }, null);
        Assert.Equal(2317, FsaReadyCheck.BriefingKg(b, "Estimated fuel"));
        Assert.Equal(64300, FsaReadyCheck.BriefingKg(b, "ZFW"));
        Assert.Null(FsaReadyCheck.BriefingKg(b, "Baggage"));
    }
}

/// <summary>Manual, LIVE, read-only: FSA_PACKAGES_TO=ICAO lists the real packages there through BA's code.</summary>
public class FsAirlinesPackagesLiveProbe(ITestOutputHelper output)
{
    [Fact]
    public async Task List_packages()
    {
        string? to = Environment.GetEnvironmentVariable("FSA_PACKAGES_TO");
        if (string.IsNullOrEmpty(to)) return;
        var settings = System.Text.Json.JsonDocument.Parse(File.ReadAllText(FsaCompanion.Infrastructure.AppPaths.SettingsFile)).RootElement;
        string user = settings.GetProperty("FsAirlinesUsername").GetString()!;
        string pw = FsaSecret.Unprotect(settings.GetProperty("FsAirlinesPasswordProtected").GetString()!);
        var web = new FsaWebsite();
        var (page, err) = await web.GetPackagesAsync(47011, LiveProbe.PilotId, to, 100000, () => web.SignInAsync(user, pw));
        output.WriteLine($"error {err}; aircraft {page?.Aircraft.Count}; packages {page?.Packages.Count}");
        foreach (var a in page?.Aircraft ?? Array.Empty<FsaPackageAircraft>()) output.WriteLine($"  ac {a}");
        foreach (var p in (page?.Packages ?? Array.Empty<FsaPackage>()).Take(5)) output.WriteLine($"  pkg {p}");
        if (page?.Aircraft.FirstOrDefault(a => a.AircraftId == 160702) is { } g)
        {
            var pick = FsaPackagePicker.Pick(page.Packages.Where(p => p.Destination.EndsWith(to)), g.AvailableKg, g.MaxPackageKg);
            output.WriteLine($"would load onto G-ADSV: {pick.Count} packages, {pick.Sum(p => p.SizeKg)} kg, {pick.Sum(p => p.Payment)} v$");
        }
    }
}

/// <summary>Manual, LIVE: FSA_LOAD_PACKAGES="aircraftId,ICAO,count" loads that many of the best packages through the app's
/// code, then saves the Packages page (to FSA_SAVE_DIR) so its unload control can be read. Only run on purpose.</summary>
public class FsAirlinesLoadLiveProbe(ITestOutputHelper output)
{
    [Fact]
    public async Task Load_packages()
    {
        string? spec = Environment.GetEnvironmentVariable("FSA_LOAD_PACKAGES");
        if (string.IsNullOrEmpty(spec)) return;
        var parts = spec.Split(',');
        int acId = int.Parse(parts[0]); string to = parts[1]; int count = int.Parse(parts[2]);
        var settings = System.Text.Json.JsonDocument.Parse(File.ReadAllText(FsaCompanion.Infrastructure.AppPaths.SettingsFile)).RootElement;
        string user = settings.GetProperty("FsAirlinesUsername").GetString()!;
        string pw = FsaSecret.Unprotect(settings.GetProperty("FsAirlinesPasswordProtected").GetString()!);
        var web = new FsaWebsite();
        Func<Task<bool>> signIn = () => web.SignInAsync(user, pw);
        var (page, err) = await web.GetPackagesAsync(47011, LiveProbe.PilotId, to, 100000, signIn);
        var ac = page!.Aircraft.First(a => a.AircraftId == acId);
        var pick = FsaPackagePicker.Pick(page.Packages.Where(p => p.Destination.EndsWith(to)), ac.AvailableKg, ac.MaxPackageKg).Take(count).ToList();
        output.WriteLine($"loading {pick.Count}: {string.Join(", ", pick.Select(p => p.Id))}");
        var (ok, msg) = await web.LoadPackagesAsync(47011, LiveProbe.PilotId, ac.Action, pick.Select(p => p.Id), signIn);
        output.WriteLine($"load ok={ok} message={msg}");
        string? dir = Environment.GetEnvironmentVariable("FSA_SAVE_DIR");
        if (dir != null)
        {
            var (after, _) = await web.GetPackagesAsync(47011, LiveProbe.PilotId, null, 0, signIn);
            output.WriteLine($"after: aircraft {after?.Aircraft.Count}, packages listed {after?.Packages.Count}");
        }
    }
}

/// <summary>Manual, LIVE: FSA_UNLOAD_AND_CANCEL="registration" releases the pilot's packages on that aircraft and cancels
/// the booking, through BA's code. Only run on purpose.</summary>
public class FsAirlinesUnloadCancelLiveProbe(ITestOutputHelper output)
{
    [Fact]
    public async Task Unload_and_cancel()
    {
        string? reg = Environment.GetEnvironmentVariable("FSA_UNLOAD_AND_CANCEL");
        if (string.IsNullOrEmpty(reg)) return;
        var settings = System.Text.Json.JsonDocument.Parse(File.ReadAllText(FsaCompanion.Infrastructure.AppPaths.SettingsFile)).RootElement;
        string user = settings.GetProperty("FsAirlinesUsername").GetString()!;
        string pw = FsaSecret.Unprotect(settings.GetProperty("FsAirlinesPasswordProtected").GetString()!);
        var web = new FsaWebsite();
        Func<Task<bool>> signIn = () => web.SignInAsync(user, pw);
        var api = new FsaApiClient(() => (FsaDefaults.VaId, FsaDefaults.ApiKey));
        var login = await api.LoginAsync(user, pw);
        string me = $"{login.Data!.Name} {login.Data.Surname}";
        var (page, _) = await web.GetPackagesAsync(47011, login.Data.PilotId, null, 0, signIn);
        var mine = page!.LoadedPackages.Where(l => l.Aircraft.EndsWith(reg) && l.Pilot == me).ToList();
        output.WriteLine($"loaded by me on {reg}: {mine.Count} ({string.Join(", ", mine.Select(m => $"{m.Package.Id} release {m.ReleaseValue}"))})");
        var (ok, msg) = await web.ReleasePackagesAsync(47011, login.Data.PilotId, mine.Select(m => m.Package.Id), signIn);
        output.WriteLine($"release ok={ok}");
        var acId = page.Aircraft.First(a => a.Label.EndsWith(reg)).AircraftId;
        var onBoard = await api.GetAircraftPackagesAsync(acId);
        output.WriteLine($"on board after release: {onBoard.Data?.Count}");
        var cancel = await api.CancelFlightAsync(login.Data);
        output.WriteLine($"cancel: {cancel.Status} loss {cancel.Data} {cancel.Error}");
        var active = await api.GetActiveFlightsAsync();
        var booked = await api.GetBookedFlightsAsync();
        output.WriteLine($"still booked/active for me: {booked.Data?.Count(b => b.userId == login.Data.PilotId)} / {active.Data?.Count(a => a.userId == login.Data.PilotId)}");
    }
}

public class FsAirlinesRunwayPickerTests
{
    private static FsaCompanion.NavData.Runway R(string id, double hdg, double len, bool ils = false) =>
        new() { RunwayID = id, Heading = hdg, Length = len, ILSFreq = ils ? 110.9 : 0, ILSHasGlideslope = ils };

    private static readonly FsaCompanion.NavData.Runway[] Gatwick =
        { R("08L", 79, 8402), R("08R", 79, 10882, true), R("26L", 259, 10882, true), R("26R", 259, 8402) };

    [Fact]
    public void Headwind_wins_ties_go_to_the_ILS_then_length()
    {
        var p = FsaRunwayPicker.Pick(Gatwick, FsaRunwayPicker.WindFromMetar("EGKK 271250Z 25012KT 9999 FEW030 08/04 Q1012"))!.Value;
        Assert.Equal("26L", p.runway.RunwayID);
        Assert.Contains("12 knots of headwind", p.reason);
    }

    [Fact]
    public void Calm_or_unknown_takes_the_ILS_runway()
    {
        Assert.True(FsaRunwayPicker.Pick(Gatwick, FsaRunwayPicker.WindFromMetar("EGKK 00000KT"))!.Value.runway.ILSHasGlideslope);
        Assert.Contains("no wind report", FsaRunwayPicker.Pick(Gatwick, null)!.Value.reason);
        Assert.Equal((-1, 4), FsaRunwayPicker.WindFromMetar("EGKK VRB04KT"));
        Assert.Equal((90, 19), FsaRunwayPicker.WindFromMetar("UUEE 09010MPS"));
    }
}

/// <summary>The manual live probes' pilot: set FSA_PILOT_ID (the number in your crew-centre address) before running one.</summary>
internal static class LiveProbe
{
    public static int PilotId => int.TryParse(Environment.GetEnvironmentVariable("FSA_PILOT_ID"), out int id) ? id : 0;
}
