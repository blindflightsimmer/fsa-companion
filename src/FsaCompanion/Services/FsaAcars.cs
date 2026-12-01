using System.Globalization;
using System.Text.RegularExpressions;

namespace FsaCompanion.Services;

/// <summary>One ACARS message: what it is, when it came, its text one fact per line, and (for a company question) the
/// answers it offers and the one given.</summary>
public sealed class FsaAcarsMessage
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime Utc { get; set; }
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public List<string> Lines { get; set; } = new();
    public bool Read { get; set; }
    public List<string>? ReplyOptions { get; set; }
    public string? Reply { get; set; }
}

/// <summary>A flight's ACARS messages, newest first, kept for the whole flight (ontime-style: acars.json).</summary>
public sealed class FsaAcarsLog
{
    public string Flight { get; set; } = "";
    public string Dep { get; set; } = "";
    public string Arr { get; set; } = "";
    public List<FsaAcarsMessage> Messages { get; set; } = new();
    public bool DelayAsked { get; set; }
    public string? DelayReason { get; set; }

    public static FsaAcarsLog For(string flight, string dep, string arr) => new() { Flight = flight, Dep = dep, Arr = arr };

    public bool IsFor(string flight, string dep, string arr) =>
        string.Equals(Flight, flight, StringComparison.OrdinalIgnoreCase) && string.Equals(Dep, dep, StringComparison.OrdinalIgnoreCase)
        && string.Equals(Arr, arr, StringComparison.OrdinalIgnoreCase);

    /// <summary>Adds the message at the top; one of a kind that may come only once replaces nothing and is refused
    /// when already there (a restart, a repeated event). True when added.</summary>
    public bool Add(FsaAcarsMessage m, bool once = true)
    {
        if (once && Messages.Any(x => x.Kind == m.Kind)) return false;
        Messages.Insert(0, m);
        return true;
    }
}

/// <summary>
/// Pure: the ACARS messages FSA Companion sends a pilot, modelled on an airline's: the final load sheet, the takeoff
/// data and the departure weather at the start of the flight; the OOOI reports (off blocks, airborne, landed, on
/// blocks) as each happens; a schedule report on reaching cruise, with a request for the delay reason when the flight
/// is running 15 minutes or more late (once); the arrival weather and the landing data about 200 miles out; the
/// arrival stand when it is allocated. Everything in plain English, one fact per line, with the raw report last.
/// </summary>
public static class FsaAcars
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The delay reasons a pilot can give, after the standard airline delay groups (IATA delay codes) in
    /// words; the last ones are a simulator pilot's own.</summary>
    public static readonly string[] DelayReasons =
    {
        "Air traffic control (ATC) restriction or slot",
        "Weather",
        "Late inbound aircraft or previous flight",
        "Technical problem with the aircraft",
        "Passengers, baggage or boarding",
        "Fuelling or ground handling",
        "Ground congestion or taxi delay",
        "Simulator or software problem",
        "Pilot running late",
        "Other",
    };

    public static FsaAcarsMessage Message(string kind, string title, IEnumerable<string> lines, DateTime utc) =>
        new() { Kind = kind, Title = title, Lines = lines.Where(l => !string.IsNullOrWhiteSpace(l)).ToList(), Utc = utc };

    // ---------------- before departure ----------------

    /// <summary>The final load sheet: FS Airlines' own figures (the ones the client checks the aircraft against) and the
    /// SimBrief plan's fuel and takeoff weight.</summary>
    public static FsaAcarsMessage LoadSheet(FsaBriefing? b, SimBriefPlan? plan, FsaBookedFlight booked, string aircraftWords, Func<string, string> airport, DateTime utc)
    {
        var l = new List<string> { $"Flight {booked.Number}, {airport(booked.Dep)} to {airport(booked.Arr)}." };
        if (aircraftWords.Length > 0) l.Add($"Aircraft: {aircraftWords}.");
        string? pax = FsaReadyCheck.BriefingField(b, "Passengers");
        l.Add(booked.PaxBusiness + booked.PaxFirst > 0
            ? $"Passengers: {booked.Passengers} ({booked.PaxEconomy} economy, {booked.PaxBusiness} business, {booked.PaxFirst} first)."
            : $"Passengers: {booked.Passengers}.");
        void Kg(string label, string field) { if (FsaReadyCheck.BriefingKg(b, field) is double v) l.Add($"{label}: {FsaWeight.Text(v)}."); }
        Kg("Passenger weight", "Passengers Wt");
        Kg("Baggage", "Baggage");
        Kg("Cargo", "Cargo");
        Kg("Packages", "Packages");
        if (FsaReadyCheck.BriefingField(b, "Cabin Crew") is { } crew) l.Add($"Cabin crew: {crew.Replace(" / ", ", ")}.");
        Kg("Empty weight (DOW)", "DOW");
        if (FsaReadyCheck.BriefingKg(b, "ZFW") is double zfw) l.Add($"Zero fuel weight: {FsaWeight.Text(zfw)}. Load the aircraft to this.");
        else l.Add($"Cargo and packages: {FsaWeight.Text(booked.CargoKg)} (the booking page could not be read for the full load sheet).");
        bool planFits = plan != null && Same(plan.Origin, booked.Dep) && Same(plan.Destination, booked.Arr);
        if (planFits && plan!.RampFuelKg > 0) l.Add($"Fuel on board (SimBrief plan): {FsaWeight.Text(plan.RampFuelKg)}.");
        if (FsaReadyCheck.BriefingKg(b, "Estimated fuel") is double est) l.Add($"FS Airlines' fuel estimate: {FsaWeight.Text(est)}.");
        if (planFits && plan!.Tlr is { } tlr && tlr.TakeoffConditions.WeightKg > 0) l.Add($"Planned takeoff weight (SimBrief): {FsaWeight.Text(tlr.TakeoffConditions.WeightKg)}.");
        return Message("loadsheet", "Final load sheet", l, utc);
    }

    /// <summary>The takeoff data: the planned runway in full, then every other runway in one line each.</summary>
    public static FsaAcarsMessage? TakeoffData(FsaTlr? tlr, string? metar, Func<string, string> airport, DateTime utc)
    {
        if (tlr == null || tlr.Takeoff.Count == 0) return null;
        var c = tlr.TakeoffConditions;
        var wind = WindOf(metar);
        var planned = tlr.Takeoff.FirstOrDefault(r => r.Id == c.PlannedRunway) ?? tlr.Takeoff[0];
        var l = new List<string> { $"Takeoff data for {airport(c.Icao)}, worked out by SimBrief." };
        l.Add($"Runway {planned.Id}{(planned.Id == c.PlannedRunway ? " (planned)" : "")}: flaps {planned.Flaps}, {Thrust(planned.Thrust, planned.AssumedTempC)}.");
        l.Add($"V1 {planned.V1}, VR {planned.Vr}, V2 {planned.V2} knots.");
        l.Add($"Runway available: {Feet(planned.LengthFt)}." + (planned.ContinueFt > 0 ? $" Needed after an engine failure at V1: about {Feet(planned.ContinueFt)} to continue, {Feet(planned.RejectFt)} to stop." : ""));
        l.Add(Components(planned.HeadwindKts, planned.CrosswindKts, "Wind on the runway as planned"));
        if (wind is { } w && planned.TrueCourse is int crs) l.Add(ComponentsNow(w, crs));
        if (planned.Ils.Length > 0) l.Add($"ILS {planned.Ils} for a return.");
        if (c.WeightKg > 0) l.Add($"Takeoff weight used: {FsaWeight.Text(c.WeightKg)}.");
        l.Add(ConditionsLine(c));
        var others = tlr.Takeoff.Where(r => r != planned).ToList();
        if (others.Count > 0)
        {
            l.Add("If using another runway:");
            foreach (var r in others)
                l.Add($"Runway {r.Id}: flaps {r.Flaps}, {Thrust(r.Thrust, r.AssumedTempC)}, V1 {r.V1}, VR {r.Vr}, V2 {r.V2}; {Feet(r.LengthFt)} available; "
                      + (wind is { } w2 && r.TrueCourse is int c2 ? ComponentsNow(w2, c2, shortForm: true) : Components(r.HeadwindKts, r.CrosswindKts, "planned wind", shortForm: true)) + ".");
        }
        return Message("takeoff", "Takeoff data", l, utc);
    }

    /// <summary>The landing data: the planned runway with its landing distances, the runway into the wind now, then
    /// every other runway in one line each.</summary>
    public static FsaAcarsMessage? LandingData(FsaTlr? tlr, string? metar, Func<string, string> airport, DateTime utc)
    {
        if (tlr == null || tlr.Landing.Count == 0) return null;
        var c = tlr.LandingConditions;
        var wind = WindOf(metar);
        var planned = tlr.Landing.FirstOrDefault(r => r.Id == c.PlannedRunway) ?? tlr.Landing[0];
        var l = new List<string> { $"Landing data for {airport(c.Icao)}, worked out by SimBrief." };
        string flaps = tlr.LandingFlaps.Length > 0 ? tlr.LandingFlaps : c.Flaps;
        l.Add($"Runway {planned.Id}{(planned.Id == c.PlannedRunway ? " (planned)" : "")}: flaps {flaps}" + (tlr.Vref > 0 ? $", Vref {tlr.Vref} knots." : "."));
        l.Add($"Runway available for landing: {Feet(planned.LdaFt)}.");
        if (tlr.DryDistanceFt > 0)
        {
            string how = (tlr.Braking.Length > 0 ? $"with {Braking(tlr.Braking)} braking" : "") + (tlr.ReverserCredit ? " and reverse thrust" : "");
            l.Add($"Landing distance {how}: about {Feet(tlr.DryDistanceFt)} on a dry runway, {Feet(tlr.WetDistanceFt)} wet.".Replace("distance :", "distance:"));
            if (tlr.DryFactoredFt > 0) l.Add($"With the required safety margin: {Feet(tlr.DryFactoredFt)} dry, {Feet(tlr.WetFactoredFt)} wet.");
        }
        l.Add(Components(planned.HeadwindKts, planned.CrosswindKts, "Wind on the runway as planned"));
        if (wind is { } w && planned.TrueCourse is int crs) l.Add(ComponentsNow(w, crs));
        if (planned.Ils.Length > 0) l.Add($"ILS {planned.Ils}.");
        if (c.WeightKg > 0) l.Add($"Landing weight used: {FsaWeight.Text(c.WeightKg)}.");
        // another runway only when it is clearly more into the wind (3 knots), never a parallel with the same wind
        if (wind is { } wn && wn.speed > 0 && tlr.Landing.Where(r => r.TrueCourse != null).MaxBy(r => Head(wn, r.TrueCourse!.Value)) is { } best && best.Id != planned.Id
            && (planned.TrueCourse is not int pc || Head(wn, best.TrueCourse!.Value) - Head(wn, pc) >= 3))
            l.Add($"Most into the wind now: runway {best.Id} ({ComponentsNow(wn, best.TrueCourse!.Value, shortForm: true)}).");
        l.Add(ConditionsLine(c));
        var others = tlr.Landing.Where(r => r != planned).ToList();
        if (others.Count > 0)
        {
            l.Add("If using another runway:");
            foreach (var r in others)
                l.Add($"Runway {r.Id}: {Feet(r.LdaFt)} available" + (r.Ils.Length > 0 ? $", ILS {r.Ils}" : "") + "; "
                      + (wind is { } w2 && r.TrueCourse is int c2 ? ComponentsNow(w2, c2, shortForm: true) : Components(r.HeadwindKts, r.CrosswindKts, "planned wind", shortForm: true)) + ".");
        }
        return Message("landing-data", "Landing data", l, utc);
    }

    /// <summary>A weather report: the latest METAR and the TAF in words, then both as issued.</summary>
    public static FsaAcarsMessage? Weather(string kind, string title, string airportName, string? metar, string? taf, DateTime utc)
    {
        var m = FsaMetarWords.Metar(metar);
        var t = FsaMetarWords.Taf(taf);
        if (m.Count == 0 && t.Count == 0) return null;
        var l = new List<string> { $"{title} for {airportName}." };
        if (m.Count > 0) { l.Add(MetarTime(metar) is { } at ? $"Latest report, {at}:" : "Latest report:"); l.AddRange(m); }
        if (t.Count > 0) { l.Add("Forecast:"); l.AddRange(t); }
        if (!string.IsNullOrWhiteSpace(metar)) l.Add("As issued: " + Regex.Replace(metar.Trim(), @"\s+", " "));
        if (!string.IsNullOrWhiteSpace(taf)) l.Add("Forecast as issued: " + Regex.Replace(taf.Trim(), @"\s+", " "));
        return Message(kind, title, l, utc);
    }

    // ---------------- the flight ----------------

    public static FsaAcarsMessage Report(string kind, string title, IEnumerable<string> lines, DateTime utc) => Message(kind, title, lines, utc);

    /// <summary>The company's question when the flight is running late: the reasons to answer with.</summary>
    public static FsaAcarsMessage DelayRequest(int lateMinutes, DateTime utc)
    {
        var m = Message("delay-request", "Delay reason requested",
            new[] { $"The company sees this flight running about {FsaOnTime.Span(lateMinutes)} late.",
                    "Please give the main reason, from the choices under this message. It is kept with the flight and shown in the debrief." }, utc);
        m.ReplyOptions = DelayReasons.ToList();
        return m;
    }

    // ---------------- words ----------------

    /// <summary>"derate 2 with an assumed temperature of 52 degrees (D-TO2)": a thrust setting as a pilot says it.</summary>
    public static string Thrust(string code, int? assumedC)
    {
        string c = code.Trim().ToUpperInvariant().Replace(" ", "");
        string assumed = assumedC is int a ? $" with an assumed temperature of {a} degrees" : " with an assumed temperature";
        var m = Regex.Match(c, @"^(D-?)?TO-?(\d)?$");
        if (m.Success)
        {
            bool d = m.Groups[1].Success && m.Groups[1].Value.Length > 0;
            string derate = m.Groups[2].Success ? $"derate {m.Groups[2].Value}" : "full takeoff thrust";
            return (d ? (m.Groups[2].Success ? derate + assumed : "reduced thrust" + assumed) : derate) + $" ({code.Trim()})";
        }
        if (c is "FLEX" or "FLX") return $"flexible thrust{(assumedC is int f ? $", flex temperature {f} degrees" : "")} ({code.Trim()})";
        if (c is "TOGA") return "takeoff and go-around thrust (TOGA)";
        return c.Length == 0 ? "thrust as computed" : $"thrust {code.Trim()}" + (assumedC is int t ? $", assumed temperature {t} degrees" : "");
    }

    private static string Braking(string code) => code.ToUpperInvariant() switch
    {
        "MAX MAN" => "maximum manual",
        "MAX AUTO" or "MAX" => "maximum autobrake",
        var s when s.StartsWith("AUTOBRAKE", StringComparison.Ordinal) || s.StartsWith("AB", StringComparison.Ordinal) => code.ToLowerInvariant(),
        _ => code.ToLowerInvariant(),
    };

    internal static string Feet(int ft) => ft <= 0 ? "unknown" : $"{ft.ToString("N0", Inv)} feet ({Math.Round(ft * 0.3048).ToString("N0", Inv)} metres)";

    private static string Components(int head, int cross, string label, bool shortForm = false)
    {
        string h = head >= 0 ? $"headwind {head}" : $"tailwind {-head}";
        string x = $"crosswind {Math.Abs(cross)}";
        return shortForm ? $"{label}: {h}, {x} knots" : $"{label}: {h} knots, {x} knots.";
    }

    private static string ComponentsNow((int dir, int speed, int? gust) w, int trueCourse, bool shortForm = false)
    {
        if (w.speed == 0) return shortForm ? "wind calm now" : "Wind now (latest report): calm.";
        double diff = (w.dir - trueCourse) * Math.PI / 180;
        int head = (int)Math.Round(w.speed * Math.Cos(diff));
        int cross = (int)Math.Round(w.speed * Math.Sin(diff));
        string h = head >= 0 ? $"headwind {head}" : $"tailwind {-head}";
        string x = cross == 0 ? "no crosswind" : $"crosswind {Math.Abs(cross)} from the {(cross > 0 ? "right" : "left")}";
        string g = w.gust is int gu ? $", gusting {gu}" : "";
        return shortForm ? $"now {h}, {x}" : $"Wind now (latest report, {w.dir:000} at {w.speed}{g} knots): {h} knots, {x}.";
    }

    private static double Head((int dir, int speed, int? gust) w, int course) => w.speed * Math.Cos((w.dir - course) * Math.PI / 180);

    /// <summary>The METAR's wind: direction (true), speed and gust in knots; null when variable, missing or unreadable.</summary>
    internal static (int dir, int speed, int? gust)? WindOf(string? metar)
    {
        if (string.IsNullOrWhiteSpace(metar)) return null;
        var m = Regex.Match(metar.ToUpperInvariant(), @"\b(\d{3})(\d{2,3})(?:G(\d{2,3}))?(KT|MPS)\b");
        if (!m.Success) return null;
        double k = m.Groups[4].Value == "MPS" ? 1.94384 : 1;
        return (int.Parse(m.Groups[1].Value, Inv), (int)Math.Round(int.Parse(m.Groups[2].Value, Inv) * k),
                m.Groups[3].Success ? (int)Math.Round(int.Parse(m.Groups[3].Value, Inv) * k) : null);
    }

    private static string ConditionsLine(FsaTlrConditions c)
    {
        var parts = new List<string>();
        if (c.WindDirection is int d && c.WindKts is int s) parts.Add(s == 0 ? "wind calm" : $"wind {d:000} at {s} knots");
        if (c.TemperatureC is int t) parts.Add($"{t} degrees");
        if (c.Altimeter.Length > 0) parts.Add($"altimeter {c.Altimeter}");
        if (c.Surface.Length > 0) parts.Add($"runway {c.Surface.ToLowerInvariant()}");
        return parts.Count > 0 ? $"SimBrief worked these out for {string.Join(", ", parts)}." : "";
    }

    private static string? MetarTime(string? metar)
    {
        var m = Regex.Match(metar ?? "", @"\b(\d{2})(\d{2})(\d{2})Z\b");
        return m.Success ? $"{m.Groups[2].Value}:{m.Groups[3].Value} UTC" : null;
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
