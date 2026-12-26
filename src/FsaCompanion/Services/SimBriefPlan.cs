using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>
/// The pilot's latest SimBrief plan, the fields booking and adding a route need. Times are UTC, as HHMM like the
/// FS Airlines schedule (-1 when the plan has none). Cargo is in kilograms whatever the plan's units.
/// </summary>
public sealed record SimBriefPlan(
    string Airline, string FlightNumber, string Origin, string Destination, string Route,
    string AircraftIcao, string AircraftName, string Registration,
    int DepTimeUtc, int ArrTimeUtc, int BlockMinutes, int Passengers, double CargoKg,
    int DistanceNm, int CruiseAltitudeFt, DateTime? GeneratedUtc)
{
    /// <summary>"BVI2DW": the airline code and the flight number together, or empty.</summary>
    public string Callsign => (Airline + FlightNumber).Trim();

    /// <summary>The fuel the plan has on board at the gate (SimBrief's plan_ramp), kilograms; 0 when not given.</summary>
    public double RampFuelKg { get; init; }

    /// <summary>SimBrief's takeoff and landing report (its "tlr"), or null when the plan has none.</summary>
    public FsaTlr? Tlr { get; init; }

    /// <summary>SimBrief trimmed the cargo to keep the aircraft within its maximum zero fuel weight.</summary>
    public bool LimitedByMzfw { get; init; }
    /// <summary>The plan's estimated zero fuel weight, kg: what the aircraft is loaded to. 0 when not given.</summary>
    public double EstZfwKg { get; init; }

    /// <summary>The plan's airframe: its empty weight and maximum zero fuel weight (kg), and the weight it counts per
    /// passenger with one bag (kg); 0 when the plan does not give them. For the package load's MZFW check.</summary>
    public double OewKg { get; init; }
    public double MzfwKg { get; init; }
    public double PaxKg { get; init; }

    /// <summary>The plan's estimated landing weight and its airframe's maximum landing weight (kg); 0 when not given.</summary>
    public double EstLandingKg { get; init; }
    public double MaxLandingKg { get; init; }

    /// <summary>The route distance still to fly at the planned top of descent, nautical miles; null without one.</summary>
    public double? TodToGoNm { get; init; }

    /// <summary>The plan's alternates, ICAO codes, first one first.</summary>
    public List<string> Alternates { get; init; } = new();

    /// <summary>The NOTAMs SimBrief gathered for the departure, destination and alternates (not the FIRs').</summary>
    public List<FsaNotam> Notams { get; init; } = new();

    /// <summary>The flight plan's summary for the ACARS flight plan message, or null.</summary>
    public FsaOfpSummary? Summary { get; init; }

    /// <summary>The navlog's waypoints in order: position, planned altitude and time from take-off, and the planned
    /// and minimum fuel on board there (kg). Empty without a navlog.</summary>
    public List<FsaNavFix> Navlog { get; init; } = new();

    /// <summary>The plan's airframe as SimBrief knows it: a pilot's saved airframe ("347385_1734345584724") or the
    /// base type ("A35K"); empty when not given. A dispatch link must name a saved airframe this way for SimBrief to
    /// keep the link's passengers and freight (measured 2026-12-07: "type=A35K" left both on Auto, even with the
    /// pilot's own A35K airframe selected; "type=347385_1734345584724" filled them in).</summary>
    public string AirframeId { get; init; } = "";

    /// <summary>The plan's airframe's seats (aircraft.max_passengers); 0 is a freighter, -1 not given.</summary>
    public int AirframePassengers { get; init; } = -1;

    /// <summary>The plan was made in pounds (SimBrief's units setting).</summary>
    public bool PlansInPounds { get; init; }

    /// <summary>The passengers' bags in the plan, kilograms (SimBrief counts them in its cargo; FS Airlines does not).</summary>
    public double BaggageKg { get; init; }

    /// <summary>The plan's true airspeed at its first cruise level (knots), and what SimBrief says the flight becomes at
    /// other levels and cost indexes (its "impacts"); 0 and empty when not given. For <see cref="FsaLevelAdvice"/>.</summary>
    public int CruiseTasKts { get; init; }
    public List<FsaImpact> Impacts { get; init; } = new();

    /// <summary>The plan's estimated off-block, take-off, landing and on-block times (see <see cref="FsaPlanTimes"/>), or null.</summary>
    public FsaPlanTimes? Times { get; init; }

    /// <summary>SimBrief's own answer this plan was read from, so <see cref="SimBriefKeptPlan"/> can keep it whole;
    /// empty for a plan not read from SimBrief.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string SourceJson { get; init; } = "";
}

/// <summary>One navlog waypoint: position, planned altitude (feet), minutes from take-off, planned and minimum fuel (kg).</summary>
public sealed record FsaNavFix(string Ident, double Lat, double Lon, int AltitudeFt, string Stage, int ElapsedMinutes, double FuelPlanKg, double FuelMinKg)
{
    /// <summary>The forecast wind the plan used here (true, blowing from; knots), the planned true track, ground speed
    /// (knots) and fuel flow (kg an hour); 0 when the plan does not give them.</summary>
    public int WindDir { get; init; }
    public int WindKts { get; init; }
    public int TrackTrue { get; init; }
    public int GroundSpeedKts { get; init; }
    public double FuelFlowKgH { get; init; }
    /// <summary>The airway the plan reaches this waypoint by ("NATA" for North Atlantic track A, "DCT") and the flight
    /// information region it is in ("EGGX"); empty when not given.</summary>
    public string Via { get; init; } = "";
    public string Fir { get; init; } = "";
    /// <summary>The regions the route enters on the way TO this waypoint from the one before, in order, each with where
    /// it does. A leg can cross a whole region with no waypoint in it.</summary>
    public IReadOnlyList<FsaFirEntry> FirsEntered { get; init; } = Array.Empty<FsaFirEntry>();
    /// <summary>The planned Mach number here (0.81), 0 when not given.</summary>
    public double Mach { get; init; }
    /// <summary>The forecast wind here at every height the plan gives, lowest first; empty when it gives none.</summary>
    public IReadOnlyList<FsaLevelWind> Winds { get; init; } = Array.Empty<FsaLevelWind>();
    /// <summary>Part of the departure or arrival procedure, not the route between them.</summary>
    public bool Procedure { get; init; }
}

/// <summary>A flight information region the route enters, and where.</summary>
public sealed record FsaFirEntry(string Fir, double Lat, double Lon);

/// <summary>One NOTAM from the plan: the airport, its Q-code with SimBrief's words for the subject and status, the
/// text, when it is in force (null when not given) and its daily times, if any.</summary>
public sealed record FsaNotam(string Icao, string Id, string QCode, string Subject, string Status, string Text,
    DateTime? FromUtc, DateTime? UntilUtc, bool UntilEstimated, string Schedule, bool Obstacle);

/// <summary>The flight plan's summary: route, levels, distance, time, runways, alternates and the fuel breakdown (kg).</summary>
public sealed record FsaOfpSummary(string Route, int CruiseFt, string StepClimbs, string CostIndex, int DistanceNm, int EnrouteMinutes,
    int AvgWindKts, string DepRunway, string ArrRunway, List<(string Icao, int DistanceNm)> Alternates,
    double TaxiKg, double TripKg, double ContingencyKg, double AlternateKg, double ReserveKg, double ExtraKg,
    double TakeoffKg, double LandingKg, double BlockKg);

/// <summary>The conditions a takeoff or landing report was worked out for (SimBrief's tlr "conditions").</summary>
public sealed record FsaTlrConditions(string Icao, string PlannedRunway, double WeightKg, int? WindDirection, int? WindKts,
    int? TemperatureC, string Altimeter, string Surface, string Flaps);

/// <summary>One runway's takeoff figures (feet and knots, as SimBrief gives them).</summary>
public sealed record FsaTakeoffRunway(string Id, int LengthFt, string Flaps, string Thrust, int? AssumedTempC, int V1, int Vr, int V2,
    int ContinueFt, int RejectFt, int HeadwindKts, int CrosswindKts, int? TrueCourse, string Ils);

/// <summary>One runway's landing figures: the distance available and the wind on it.</summary>
public sealed record FsaLandingRunway(string Id, int LdaFt, int HeadwindKts, int CrosswindKts, int? TrueCourse, string Ils);

/// <summary>SimBrief's takeoff and landing report: every runway at both ends, and the planned landing's distances.</summary>
public sealed record FsaTlr(FsaTlrConditions TakeoffConditions, List<FsaTakeoffRunway> Takeoff, FsaTlrConditions LandingConditions,
    List<FsaLandingRunway> Landing, string LandingFlaps, int Vref, string Braking, bool ReverserCredit,
    int DryDistanceFt, int DryFactoredFt, int WetDistanceFt, int WetFactoredFt);

/// <summary>
/// Reads the latest plan of a SimBrief user (the public xml.fetcher.php, json=v2, which needs only the username;
/// measured 2026-11-28). Pure parsing in <see cref="Parse"/>; one anonymous request in <see cref="FetchAsync"/>.
/// </summary>
public static class SimBriefPlans
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("FSACompanion");
        return c;
    }

    public static async Task<(SimBriefPlan? plan, string? error)> FetchAsync(string username, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(username))
            return (null, "Enter your SimBrief username in Settings, on the FS Airlines tab");
        try
        {
            string url = "https://www.simbrief.com/api/xml.fetcher.php?json=v2&username=" + Uri.EscapeDataString(username.Trim());
            using var r = await Http.GetAsync(url, ct).ConfigureAwait(false);
            string body = await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var result = Parse(body);
            if (result.plan is not { } read) return result;
            SimBriefMyAirframes.Remember(read);
            return (read with { SourceJson = body }, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Log.Warn("simbrief", $"fetch: {ex.Message}");
            return (null, "SimBrief could not be reached");
        }
    }

    /// <summary>The plan in a json=v2 answer, or SimBrief's own reason ("Error: Unknown UserID") when there is none.</summary>
    public static (SimBriefPlan? plan, string? error) Parse(string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException) { return (null, "SimBrief sent something that is not a flight plan"); }
        using (doc)
        {
            var root = doc.RootElement;
            string status = Str(Obj(root, "fetch"), "status");
            if (!status.Equals("Success", StringComparison.OrdinalIgnoreCase))
            {
                string reason = status.Length > 0 ? status : "No plan found";
                if (reason.Contains("Unknown UserID", StringComparison.OrdinalIgnoreCase) || reason.Contains("username", StringComparison.OrdinalIgnoreCase))
                    reason = "SimBrief does not know that username, or it has no plans yet";
                return (null, reason);
            }
            var general = Obj(root, "general");
            var times = Obj(root, "times");
            var weights = Obj(root, "weights");
            var aircraft = Obj(root, "aircraft");
            var p = Obj(root, "params");
            bool lbs = Str(p, "units").StartsWith("lb", StringComparison.OrdinalIgnoreCase);
            // SimBrief's "cargo" is the bags AND the freight (measured 2026-12-01: 5,770 lb = 142 bags of 35 lb + 800 lb
            // freight_added); FS Airlines' cargo is freight only, its baggage a separate line, so the plan's cargo here is
            // the freight: freight_added, else cargo less the bags
            double bags = Num(weights, "bag_count") * Num(weights, "bag_weight");
            double cargo = Has(weights, "freight_added") ? Num(weights, "freight_added") : Math.Max(0, Num(weights, "cargo") - bags);
            DateTime? outUtc = Time(times, "sched_out"), inUtc = Time(times, "sched_in");
            int block = outUtc is { } o && inUtc is { } i && i > o ? (int)Math.Round((i - o).TotalMinutes) : Duration(Str(times, "sched_block"));
            var plan = new SimBriefPlan(
                Str(general, "icao_airline").ToUpperInvariant(), Str(general, "flight_number").ToUpperInvariant(),
                Str(Obj(root, "origin"), "icao_code").ToUpperInvariant(), Str(Obj(root, "destination"), "icao_code").ToUpperInvariant(),
                Str(general, "route"),
                Str(aircraft, "icaocode").ToUpperInvariant(), Str(aircraft, "name"), Str(aircraft, "reg"),
                Hhmm(outUtc), Hhmm(inUtc), block,
                (int)Num(weights, "pax_count"), Math.Round(lbs ? cargo * 0.45359237 : cargo),
                (int)Num(general, "route_distance"), (int)Num(general, "initial_altitude"),
                Time(p, "time_generated"));
            if (plan.Origin.Length == 0 || plan.Destination.Length == 0) return (null, "The SimBrief plan has no departure or destination");
            // SimBrief trims the cargo when the load would pass the aircraft's maximum zero fuel weight (its remark
            // "PAYLOAD/CARGO LIMITED BY MZFW"): the plan's ZFW then sits on the maximum
            double estZfw = Num(weights, "est_zfw"), maxZfw = Num(weights, "max_zfw");
            bool atMzfw = maxZfw > 0 && estZfw >= maxZfw - (lbs ? 100 : 50);
            double ramp = Num(Obj(root, "fuel"), "plan_ramp");
            var tlr = ParseTlr(Obj(root, "tlr"), lbs);
            var alternates = Airports(root, "alternate");
            double Kg(double v) => Math.Round(lbs ? v * 0.45359237 : v);
            double paxEach = Num(weights, "pax_weight") + Num(weights, "bag_weight");
            return (plan with { AirframeId = Str(aircraft, "internal_id"), AirframePassengers = int.TryParse(Str(aircraft, "max_passengers"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int seats) ? seats : -1, PlansInPounds = lbs, Times = PlanTimes(times), BaggageKg = Math.Round(lbs ? bags * 0.45359237 : bags), LimitedByMzfw = atMzfw,
                                OewKg = Kg(Num(weights, "oew")), MzfwKg = Kg(maxZfw), EstZfwKg = Kg(estZfw), PaxKg = Kg(paxEach),
                                EstLandingKg = Kg(Num(weights, "est_ldw")), MaxLandingKg = Kg(Num(weights, "max_ldw")),
                                RampFuelKg = Math.Round(lbs ? ramp * 0.45359237 : ramp), Tlr = tlr,
                                TodToGoNm = TodToGo(root), Alternates = alternates.Select(a => Str(a, "icao_code").ToUpperInvariant()).Where(a => a.Length == 4).ToList(),
                                Notams = ParseNotams(root, alternates), Summary = ParseSummary(root, general, times, lbs, alternates),
                                CruiseTasKts = (int)Num(general, "cruise_tas"), Impacts = ParseImpacts(root, lbs),
                                Navlog = ParseNavlog(root, lbs) }, null);
        }
    }

    private static JsonElement Obj(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : default;

    private static string Str(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return "";
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString()?.Trim() ?? "",
            JsonValueKind.Number => v.GetRawText(),
            _ => "",   // SimBrief writes an empty field as {} in JSON
        };
    }

    private static bool Has(JsonElement e, string name) => Str(e, name).Length > 0;

    private static double Num(JsonElement e, string name) =>
        double.TryParse(Str(e, name), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : 0;

    /// <summary>A SimBrief time: Unix seconds (the XML-era form) or ISO 8601 ("2026-11-23T20:25:00Z", json=v2).</summary>
    internal static DateTime? Time(JsonElement e, string name)
    {
        string s = Str(e, name);
        if (s.Length == 0) return null;
        if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long unix) && unix > 100000)
            return DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime;
        return DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t.UtcDateTime : null;
    }

    /// <summary>The airport block or blocks under a name: SimBrief writes one alternate as an object, several as a list.</summary>
    private static List<JsonElement> Airports(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(name, out var v)) return new();
        if (v.ValueKind == JsonValueKind.Object) return new() { v };
        return v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).ToList() : new();
    }

    /// <summary>The navlog's waypoints (see <see cref="Navlog"/>); a waypoint without a position is skipped.</summary>
    internal static List<FsaNavFix> ParseNavlog(JsonElement root, bool lbs)
    {
        var list = new List<FsaNavFix>();
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("navlog", out var nav)) return list;
        var fixes = nav.ValueKind == JsonValueKind.Array ? nav : nav.ValueKind == JsonValueKind.Object && nav.TryGetProperty("fix", out var f) ? f : default;
        if (fixes.ValueKind != JsonValueKind.Array) return list;
        double k = lbs ? 0.45359237 : 1;
        foreach (var fix in fixes.EnumerateArray())
        {
            double lat = Num(fix, "pos_lat"), lon = Num(fix, "pos_long");
            if (lat == 0 && lon == 0) continue;
            list.Add(new FsaNavFix(Str(fix, "ident").ToUpperInvariant(), lat, lon, (int)Num(fix, "altitude_feet"), Str(fix, "stage").ToUpperInvariant(),
                Duration(Str(fix, "time_total")), Math.Round(Num(fix, "fuel_plan_onboard") * k), Math.Round(Num(fix, "fuel_min_onboard") * k))
            {
                WindDir = (int)Num(fix, "wind_dir"), WindKts = (int)Num(fix, "wind_spd"), TrackTrue = (int)Num(fix, "track_true"),
                GroundSpeedKts = (int)Num(fix, "groundspeed"), FuelFlowKgH = Math.Round(Num(fix, "fuel_flow") * k),
                Via = Str(fix, "via_airway").ToUpperInvariant(), Fir = Str(fix, "fir").ToUpperInvariant(), Mach = Num(fix, "mach"),
                Winds = LevelWinds(fix), Procedure = Str(fix, "is_sid_star") == "1", FirsEntered = Entered(fix),
            });
        }
        return list;
    }

    /// <summary>A waypoint's "fir_crossing": {} for none, "fir" one region or a list of them.</summary>
    private static IReadOnlyList<FsaFirEntry> Entered(JsonElement fix)
    {
        if (!fix.TryGetProperty("fir_crossing", out var c) || c.ValueKind != JsonValueKind.Object || !c.TryGetProperty("fir", out var f)) return Array.Empty<FsaFirEntry>();
        var all = f.ValueKind == JsonValueKind.Array ? f.EnumerateArray().ToList() : new List<JsonElement> { f };
        return all.Where(x => x.ValueKind == JsonValueKind.Object && Str(x, "fir_icao").Length > 0)
            .Select(x => new FsaFirEntry(Str(x, "fir_icao").ToUpperInvariant(), Num(x, "pos_lat_entry"), Num(x, "pos_long_entry"))).ToList();
    }

    private static List<FsaLevelWind> LevelWinds(JsonElement fix)
    {
        if (!fix.TryGetProperty("wind_data", out var w)) return new();
        if (w.ValueKind == JsonValueKind.Object && w.TryGetProperty("level", out var inner)) w = inner;   // the XML-era shape
        if (w.ValueKind != JsonValueKind.Array) return new();
        return w.EnumerateArray().Where(l => Has(l, "altitude") && Has(l, "wind_spd"))
            .Select(l => new FsaLevelWind((int)Num(l, "altitude"), (int)Num(l, "wind_dir"), (int)Num(l, "wind_spd")))
            .GroupBy(l => l.AltitudeFt).Select(g => g.First()).OrderBy(l => l.AltitudeFt).ToList();
    }

    /// <summary>SimBrief's "impacts"; one it could not work out (a level too high) is an empty list and is left out.</summary>
    internal static List<FsaImpact> ParseImpacts(JsonElement root, bool lbs)
    {
        var list = new List<FsaImpact>();
        var all = Obj(root, "impacts");
        if (all.ValueKind != JsonValueKind.Object) return list;
        foreach (var i in all.EnumerateObject())
        {
            string time = Str(i.Value, "time_difference");
            var m = System.Text.RegularExpressions.Regex.Match(time, @"^([+-]?)(\d+):(\d\d):(\d\d)$");
            if (!m.Success) continue;
            double minutes = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) * 60 + int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture)
                + int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) / 60.0;
            // the level is given as a flight level ("290")
            list.Add(new FsaImpact(i.Name, (int)Num(i.Value, "initial_fl") * 100, (int)Num(i.Value, "initial_tas"), Str(i.Value, "cost_index"),
                m.Groups[1].Value == "-" ? -minutes : minutes, Num(i.Value, "burn_difference") * (lbs ? 0.45359237 : 1)));
        }
        return list;
    }

    /// <summary>The navlog's route distance after its TOD fix; null without one.</summary>
    internal static double? TodToGo(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("navlog", out var nav)) return null;
        var fixes = nav.ValueKind == JsonValueKind.Array ? nav : nav.ValueKind == JsonValueKind.Object && nav.TryGetProperty("fix", out var f) ? f : default;
        if (fixes.ValueKind != JsonValueKind.Array) return null;
        double total = 0, atTod = -1;
        foreach (var fix in fixes.EnumerateArray())
        {
            total += Num(fix, "distance");
            if (atTod < 0 && Str(fix, "ident").Equals("TOD", StringComparison.OrdinalIgnoreCase)) atTod = total;
        }
        return atTod < 0 ? null : Math.Max(0, total - atTod);
    }

    private static bool True(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.String && string.Equals(v.GetString(), "true", StringComparison.OrdinalIgnoreCase));

    /// <summary>The NOTAMs in the departure, destination and alternate blocks (SimBrief's own subject and status
    /// words); when the plan has none there, the airports' records in the flat list, with no dates.</summary>
    internal static List<FsaNotam> ParseNotams(JsonElement root, List<JsonElement> alternates)
    {
        var list = new List<FsaNotam>();
        var blocks = Airports(root, "origin").Concat(Airports(root, "destination")).Concat(alternates).ToList();
        foreach (var block in blocks)
        {
            string icao = Str(block, "icao_code").ToUpperInvariant();
            if (!block.TryGetProperty("notam", out var ns) || ns.ValueKind != JsonValueKind.Array) continue;
            foreach (var n in ns.EnumerateArray())
            {
                if (n.ValueKind != JsonValueKind.Object) continue;
                string text = Str(n, "notam_text");
                if (text.Length == 0) continue;
                list.Add(new FsaNotam(icao, Str(n, "notam_id"), Str(n, "notam_qcode").ToUpperInvariant(), Str(n, "notam_qcode_subject"), Str(n, "notam_qcode_status"),
                    text, Time(n, "date_effective"), Time(n, "date_expire"), True(n, "date_expire_is_estimated"), Str(n, "notam_schedule"), True(n, "notam_is_obstacle")));
            }
        }
        if (list.Count > 0) return list;
        var wanted = blocks.Select(a => Str(a, "icao_code").ToUpperInvariant()).ToHashSet();
        if (root.TryGetProperty("notams", out var flat) && flat.ValueKind == JsonValueKind.Array)
            foreach (var n in flat.EnumerateArray())
            {
                string icao = Str(n, "icao_id").ToUpperInvariant();
                if (!wanted.Contains(icao) || Str(n, "notam_report") is not { Length: > 0 } report) continue;
                list.Add(new FsaNotam(icao, Str(n, "notam_id"), Str(n, "notam_qcode").ToUpperInvariant(), "", "", report, null, null, false, "", false));
            }
        return list;
    }

    private static FsaOfpSummary? ParseSummary(JsonElement root, JsonElement general, JsonElement times, bool lbs, List<JsonElement> alternates)
    {
        var fuel = Obj(root, "fuel");
        double Kg(string n) => Math.Round(lbs ? Num(fuel, n) * 0.45359237 : Num(fuel, n));
        if (Str(general, "route").Length == 0 && Num(fuel, "plan_ramp") <= 0) return null;
        int wind = 0;
        string w = Str(general, "avg_wind_comp");
        if (w.Length > 0) int.TryParse(w.Replace("M", "-").Replace("P", ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out wind);
        return new FsaOfpSummary(Str(general, "route"), (int)Num(general, "initial_altitude"), Str(general, "stepclimb_string"), Str(general, "cruise_profile"),
            (int)Num(general, "route_distance"), Duration(Str(times, "est_time_enroute")), wind,
            Str(Obj(root, "origin"), "plan_rwy").ToUpperInvariant(), Str(Obj(root, "destination"), "plan_rwy").ToUpperInvariant(),
            alternates.Select(a => (Str(a, "icao_code").ToUpperInvariant(), (int)Num(a, "distance"))).Where(a => a.Item1.Length == 4).ToList(),
            Kg("taxi"), Kg("enroute_burn"), Kg("contingency"), Kg("alternate_burn"), Kg("reserve"), Kg("extra"), Kg("plan_takeoff"), Kg("plan_landing"), Kg("plan_ramp"));
    }

    /// <summary>SimBrief's takeoff and landing report: the conditions it used, the planned runways, and every runway's
    /// figures (feet, knots, degrees as given; weights to kilograms). Null without one.</summary>
    internal static FsaTlr? ParseTlr(JsonElement tlr, bool lbs)
    {
        if (tlr.ValueKind != JsonValueKind.Object) return null;
        double Kg(double v) => Math.Round(lbs ? v * 0.45359237 : v);
        int I(JsonElement e, string n) => (int)Math.Round(Num(e, n));
        int? N(JsonElement e, string n) => Str(e, n) is { Length: > 0 } s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? (int)Math.Round(d) : null;
        FsaTlrConditions Cond(JsonElement c) => new(Str(c, "airport_icao").ToUpperInvariant(), Str(c, "planned_runway").ToUpperInvariant(), Kg(Num(c, "planned_weight")),
            N(c, "wind_direction"), N(c, "wind_speed"), N(c, "temperature"), Str(c, "altimeter"), Str(c, "surface_condition"), Str(c, "flap_setting"));
        List<JsonElement> Runways(JsonElement e) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty("runway", out var r) && r.ValueKind == JsonValueKind.Array ? r.EnumerateArray().ToList() : new();
        var to = Obj(tlr, "takeoff");
        var ld = Obj(tlr, "landing");
        var takeoff = Runways(to).Select(r => new FsaTakeoffRunway(Str(r, "identifier").ToUpperInvariant(), I(r, "length_tora") > 0 ? I(r, "length_tora") : I(r, "length"),
            Str(r, "flap_setting"), Str(r, "thrust_setting"), N(r, "flex_temperature"), I(r, "speeds_v1"), I(r, "speeds_vr"), I(r, "speeds_v2"),
            I(r, "distance_continue"), I(r, "distance_reject"), I(r, "headwind_component"), I(r, "crosswind_component"), N(r, "true_course"), Str(r, "ils_frequency"))).Where(r => r.Id.Length > 0).ToList();
        var landing = Runways(ld).Select(r => new FsaLandingRunway(Str(r, "identifier").ToUpperInvariant(), I(r, "length_lda") > 0 ? I(r, "length_lda") : I(r, "length"),
            I(r, "headwind_component"), I(r, "crosswind_component"), N(r, "true_course"), Str(r, "ils_frequency"))).Where(r => r.Id.Length > 0).ToList();
        var dry = Obj(ld, "distance_dry");
        var wet = Obj(ld, "distance_wet");
        if (takeoff.Count == 0 && landing.Count == 0) return null;
        return new FsaTlr(Cond(Obj(to, "conditions")), takeoff, Cond(Obj(ld, "conditions")), landing,
            Str(dry, "flap_setting"), I(dry, "speeds_vref"), Str(dry, "brake_setting"), Str(dry, "reverser_credit").Equals("YES", StringComparison.OrdinalIgnoreCase),
            I(dry, "actual_distance"), I(dry, "factored_distance"), I(wet, "actual_distance"), I(wet, "factored_distance"));
    }

    /// <summary>
    /// The estimated times (est_out/off/on/in), each falling back to its scheduled twin, and the take-off and on-block
    /// times to off-block plus taxi out and landing plus taxi in. Null without an off-block and a landing or on-block.
    /// </summary>
    internal static FsaPlanTimes? PlanTimes(JsonElement times)
    {
        DateTime? T(string name) => Time(times, "est_" + name) ?? Time(times, "sched_" + name);
        var o = T("out");
        if (o is not { } outUtc) return null;
        var off = T("off") ?? outUtc.AddMinutes(Duration(Str(times, "taxi_out")));
        var on = T("on");
        var inn = T("in");
        if (on == null && inn == null) return null;
        on ??= inn!.Value.AddMinutes(-Duration(Str(times, "taxi_in")));
        inn ??= on.Value.AddMinutes(Duration(Str(times, "taxi_in")));
        if (!(outUtc <= off && off < on && on <= inn)) return null;
        return new FsaPlanTimes(outUtc, off, on.Value, inn.Value);
    }

    private static int Hhmm(DateTime? t) => t is { } v ? v.Hour * 100 + v.Minute : -1;

    /// <summary>"02:40:00" or "02:40" → 160.</summary>
    private static int Duration(string s)
    {
        // json=v2 gives seconds ("6386"); the older form hours and minutes ("01:46:26")
        if (!s.Contains(':') && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double secs)) return (int)Math.Round(secs / 60);
        var parts = s.Split(':');
        return parts.Length >= 2 && int.TryParse(parts[0], out int h) && int.TryParse(parts[1], out int m) ? h * 60 + m : 0;
    }
}
