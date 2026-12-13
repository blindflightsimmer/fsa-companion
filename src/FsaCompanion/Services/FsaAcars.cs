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
    /// <summary>Deleted by the pilot: no longer listed, but kept, because what was already sent is judged from the log
    /// (a deleted load sheet must not be sent again).</summary>
    public bool Hidden { get; set; }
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
    /// <summary>How late the flight was running when the delay question was asked, minutes (for the report comment).</summary>
    public int? DelayLateMinutes { get; set; }
    /// <summary>The cruise detector's state (<see cref="FsaCruiseDetector.State"/>), so a restart mid-flight carries on.</summary>
    public bool CruiseReached { get; set; }
    public bool CruiseDescending { get; set; }
    public double CruiseFt { get; set; }
    public double CruiseMaxFt { get; set; }
    /// <summary>The destination's report the arrival weather (or its last update) was made from.</summary>
    public string? ArrivalMetar { get; set; }
    /// <summary>The ATIS last sent for each end of the flight and airport (<see cref="AtisKey"/>): its letter, or its text.</summary>
    public Dictionary<string, string> AtisSent { get; set; } = new();
    /// <summary>The network each of those came from ("VATSIM", "SayIntentions"): a switch makes the next one a first ATIS.</summary>
    public Dictionary<string, string> AtisNetwork { get; set; } = new();
    /// <summary>The key of <see cref="AtisSent"/> and <see cref="AtisNetwork"/>: the end of the flight and the airport
    /// ("arrival:LFPG"), so a diversion's new airport is never compared with the old one's letter.</summary>
    public static string AtisKey(string role, string icao) => $"{role}:{icao.Trim().ToUpperInvariant()}";
    /// <summary>The arrival package has gone out (even when the destination had no weather to send).</summary>
    public bool ArrivalSent { get; set; }
    /// <summary>Fuel on board at off blocks, take-off, landing and on blocks, kilograms (for the arrival report).</summary>
    public double? FuelOutKg { get; set; }
    public double? FuelOffKg { get; set; }
    public double? FuelOnKg { get; set; }
    /// <summary>The SIGMETs already sent as en-route weather warnings.</summary>
    public List<string> SigmetKeys { get; set; } = new();

    /// <summary>The flight's flight data exceedances (<see cref="FsaFlightDataWatch"/>), worst values, for the report
    /// comment; kept with the log so a restart mid-flight does not lose them.</summary>
    public List<FsaFlightDataEvent> FlightData { get; set; } = new();
    /// <summary>What was warned about, as <see cref="FsaSigmets.Warned"/> gives it: a reissue of one still in force is
    /// not a new warning.</summary>
    public List<string> SigmetWarned { get; set; } = new();
    /// <summary>The turbulence and icing warnings told again shortly before reaching them, by key and by
    /// <see cref="FsaSigmets.Warned"/>.</summary>
    public List<string> SigmetReminded { get; set; } = new();
    /// <summary>The waypoints of the stretches already told to be bumpy from the plan's winds.</summary>
    public List<string> BumpsSaid { get; set; } = new();
    /// <summary>What dispatch last recommended to a late flight (<see cref="FsaTimeSaver.Key"/>, "none" for no change)
    /// and when.</summary>
    public string? LateAdvice { get; set; }
    public DateTime? LateAdviceUtc { get; set; }
    /// <summary>The landing runway the pilot was last given (the plan's, or a runway change's) and the airport it is at;
    /// a runway change is sent when the ATIS no longer names it.</summary>
    public string? ArrivalRunwayTold { get; set; }
    public string? ArrivalRunwayAirport { get; set; }
    public bool ArrivalRunwayFromPlan { get; set; }
    /// <summary>The oceanic reminders already sent ("plan", "rcl", "entry", "exit").</summary>
    public List<string> OceanicSent { get; set; } = new();
    /// <summary>The oceanic waypoint the next position report is for (index into the leg's points).</summary>
    public int OceanicNextPoint { get; set; }
    /// <summary>The plan's step climbs already dealt with (a message sent, or passed with nothing to say).</summary>
    public List<string> StepClimbsDone { get; set; } = new();
    /// <summary>Minutes spent in holding patterns so far this flight.</summary>
    public int HoldMinutes { get; set; }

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

    /// <summary>A take-off or landing in progress, when announcements wait: on the runway above 40 knots, climbing
    /// out below 2,500 feet above the ground, or in the last 1,500 feet of the approach.</summary>
    public static bool TakeoffOrLanding(bool onGround, double groundSpeedKts, double aglFt, double verticalSpeedFpm) =>
        onGround ? groundSpeedKts > 40 : aglFt < 1500 || aglFt < 2500 && verticalSpeedFpm > 300;

    /// <summary>Presses of the ACARS hotkey this close together step back through the messages.</summary>
    public const int ReadStepSeconds = 30;

    /// <summary>
    /// Pure: what the ACARS hotkey reads. The oldest unread message first (so a pilot catching up hears them in the
    /// order they came); of several that came together (a package: one moment), the one highest in the list, which is
    /// the one that matters most (the load sheet before the NOTAMs, the landing data before the alternates' weather).
    /// It ends with how many more are new; with none unread, the newest, or the one older than
    /// <paramref name="afterId"/> when stepping back. Returns the message read (null when none) and the words.
    /// </summary>
    public static (FsaAcarsMessage? message, string said) ReadNext(IReadOnlyList<FsaAcarsMessage> newestFirst, string? afterId, bool noFlight)
    {
        if (newestFirst.Count == 0) return (null, noFlight ? "No ACARS messages: they come once a flight starts." : "No ACARS messages yet.");
        var unread = newestFirst.Where(m => !m.Read).ToList();
        FsaAcarsMessage pick;
        string tail = "";
        if (unread.Count > 0)
        {
            var oldest = unread.Min(m => m.Utc);
            pick = unread.First(m => m.Utc == oldest);
            int more = unread.Count - 1;
            tail = more == 0 ? "" : more == 1 ? " 1 more new message." : $" {more} more new messages.";
        }
        else
        {
            int at = afterId == null ? -1 : newestFirst.ToList().FindIndex(m => m.Id == afterId);
            if (afterId != null && at == newestFirst.Count - 1) return (null, "No older ACARS messages.");
            pick = newestFirst[at + 1];
        }
        string body = string.Join(" ", pick.Lines.Select(l => l.TrimEnd()).Select(l => l.Length > 0 && !".!?:".Contains(l[^1]) ? l + "." : l));
        return (pick, $"{pick.Title}, {pick.Utc.ToString("HH:mm", CultureInfo.InvariantCulture)} UTC. {body}{tail}".TrimEnd());
    }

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
        l.Add($"Runway available: {Feet(planned.LengthFt)}.");
        if (planned.ContinueFt > 0) l.Add($"Needed after an engine failure at V1: about {Feet(planned.ContinueFt)} to continue, {Feet(planned.RejectFt)} to stop.");
        l.Add(Components(planned.HeadwindKts, planned.CrosswindKts, "Wind on the runway as planned", windDir: c.WindDirection, course: planned.TrueCourse));
        if (wind is { } w && planned.TrueCourse is int crs) l.Add(ComponentsNow(w, crs));
        if (planned.Ils.Length > 0) l.Add($"ILS {planned.Ils} for a return.");
        if (c.WeightKg > 0) l.Add($"Takeoff weight used: {FsaWeight.Text(c.WeightKg)}.");
        l.Add(ConditionsLine(c));
        var others = Likeliest(tlr.Takeoff.Where(r => r != planned), wind, r => r.TrueCourse, r => r.HeadwindKts, r => r.LengthFt).ToList();
        if (others.Count > 0)
        {
            l.Add("If using another runway, the likeliest first:");
            foreach (var r in others)
                l.Add($"Runway {r.Id}: flaps {r.Flaps}, {Thrust(r.Thrust, r.AssumedTempC)}, V1 {r.V1}, VR {r.Vr}, V2 {r.V2}; {Feet(r.LengthFt)} available; "
                      + (wind is { } w2 && r.TrueCourse is int c2 ? ComponentsNow(w2, c2, shortForm: true)
                          : Components(r.HeadwindKts, r.CrosswindKts, "planned wind", shortForm: true, windDir: c.WindDirection, course: r.TrueCourse)) + ".");
        }
        return Message("takeoff", "Takeoff data", l, utc);
    }

    /// <summary>The landing data: the planned runway with its landing distances, the runway into the wind now, then
    /// every other runway in one line each.</summary>
    public static FsaAcarsMessage? LandingData(FsaTlr? tlr, string? metar, Func<string, string> airport, DateTime utc, string? atisRunway = null,
        string? aircraftIcao = null)
    {
        if (tlr == null || tlr.Landing.Count == 0) return null;
        var c = tlr.LandingConditions;
        var wind = WindOf(metar);
        // the runway a runway change already gave comes first, the plan's then among the others
        var atis = atisRunway is { Length: > 0 } ar ? tlr.Landing.FirstOrDefault(r => FsaAtcRunways.Clean(r.Id) == FsaAtcRunways.Clean(ar)) : null;
        var planned = atis ?? tlr.Landing.FirstOrDefault(r => r.Id == c.PlannedRunway) ?? tlr.Landing[0];
        var l = new List<string> { $"Landing data for {airport(c.Icao)}, worked out by SimBrief." };
        string flaps = tlr.LandingFlaps.Length > 0 ? tlr.LandingFlaps : c.Flaps;
        string tag = planned.Id == c.PlannedRunway ? " (planned)" : atis != null ? " (the runway the ATIS gives)" : "";
        l.Add($"Runway {planned.Id}{tag}: flaps {flaps}" + (tlr.Vref > 0 ? $", Vref {tlr.Vref} knots." : "."));
        l.Add($"Runway available for landing: {Feet(planned.LdaFt)}.");
        if (tlr.DryDistanceFt > 0)
        {
            // the autobrake setting pilots actually use first: SimBrief's own figures are for maximum manual braking
            bool wet = c.Surface.Length > 0 && !c.Surface.Contains("dry", StringComparison.OrdinalIgnoreCase);
            if (AutobrakeLine(aircraftIcao, tlr.Vref, planned.HeadwindKts, tlr.DryDistanceFt, tlr.WetDistanceFt, planned.LdaFt, wet) is { } ab) l.Add(ab);
            var with = new List<string>();
            if (tlr.Braking.Length > 0) with.Add($"{Braking(tlr.Braking)} braking");
            if (tlr.ReverserCredit) with.Add("reverse thrust");
            string how = with.Count > 0 ? "with " + string.Join(" and ", with) : "";
            l.Add($"Landing distance {how}: about {Feet(tlr.DryDistanceFt)} on a dry runway, {Feet(tlr.WetDistanceFt)} wet.".Replace("distance :", "distance:"));
            if (tlr.DryFactoredFt > 0) l.Add($"With the required safety margin: {Feet(tlr.DryFactoredFt)} dry, {Feet(tlr.WetFactoredFt)} wet.");
        }
        l.Add(Components(planned.HeadwindKts, planned.CrosswindKts, "Wind on the runway as planned", windDir: c.WindDirection, course: planned.TrueCourse));
        if (wind is { } w && planned.TrueCourse is int crs) l.Add(ComponentsNow(w, crs));
        if (planned.Ils.Length > 0) l.Add($"ILS {planned.Ils}.");
        if (c.WeightKg > 0) l.Add($"Landing weight used: {FsaWeight.Text(c.WeightKg)}.");
        // another runway only when it is clearly more into the wind (3 knots), never a parallel with the same wind
        if (wind is { } wn && wn.speed > 0 && tlr.Landing.Where(r => r.TrueCourse != null).MaxBy(r => Head(wn, r.TrueCourse!.Value)) is { } best && best.Id != planned.Id
            && (planned.TrueCourse is not int pc || Head(wn, best.TrueCourse!.Value) - Head(wn, pc) >= 3))
            l.Add($"Most into the wind now: runway {best.Id} ({ComponentsNow(wn, best.TrueCourse!.Value, shortForm: true)}).");
        l.Add(ConditionsLine(c));
        var others = Likeliest(tlr.Landing.Where(r => r != planned), wind, r => r.TrueCourse, r => r.HeadwindKts, r => r.LdaFt).ToList();
        if (others.Count > 0)
        {
            l.Add("If using another runway, the likeliest first:");
            foreach (var r in others)
                l.Add($"Runway {r.Id}: {Feet(r.LdaFt)} available" + (r.Ils.Length > 0 ? $", ILS {r.Ils}" : "") + "; "
                      + (wind is { } w2 && r.TrueCourse is int c2 ? ComponentsNow(w2, c2, shortForm: true)
                          : Components(r.HeadwindKts, r.CrosswindKts, "planned wind", shortForm: true, windDir: c.WindDirection, course: r.TrueCourse)) + ".");
        }
        return Message("landing-data", "Landing data", l, utc);
    }

    /// <summary>
    /// A runway change: the ATIS no longer names the landing runway the pilot was given (the plan's, or the last
    /// change's). The figures are for the runway ATC now gives (the one most into the wind when it gives several):
    /// SimBrief's landing figures for it when the plan has them, otherwise the navigation database's runway, with the
    /// wind on it now. A runway shorter than the landing distance with its safety margin is said first.
    /// </summary>
    public static FsaAcarsMessage? RunwayChange(string airportName, string source, string from, bool fromPlan, IReadOnlyList<string> named,
        string chosen, FsaTlr? tlr, NavData.Runway? db, string? metar, DateTime utc)
    {
        if (named.Count == 0 || chosen.Length == 0) return null;
        string list = named.Count == 1 ? $"runway {named[0]}" : $"runways {FsaCompetition.Names(named.ToList())}";
        var l = new List<string>
        {
            $"Runway change at {airportName}: the {source} now gives {list} for arrivals, not runway {from}, {(fromPlan ? "the one in your plan" : "the one last advised")}.",
        };
        if (named.Count > 1) l.Add($"Figures for runway {chosen}, the most into the wind of them.");
        var wind = WindOf(metar);
        var t = tlr?.Landing.FirstOrDefault(r => FsaAtcRunways.Clean(r.Id) == FsaAtcRunways.Clean(chosen));
        int? lda = null, course = null;
        string ils = "";
        if (t != null)
        {
            lda = t.LdaFt > 0 ? t.LdaFt : null;
            course = t.TrueCourse;
            ils = t.Ils;
        }
        else if (db != null)
        {
            double avail = db.Length - Math.Max(0, db.ThresholdOffset);
            lda = avail > 0 ? (int)Math.Round(avail) : null;
            course = (int)Math.Round(db.Heading);
            ils = db.ILSFreq > 0 ? db.ILSFreq.ToString("0.00", Inv) : "";
        }
        l.Add($"Runway {chosen}: " + (lda is int a ? $"{Feet(a)} available for landing" + (t == null ? " (navigation database)" : "") : "length not known") + (ils.Length > 0 ? $", ILS {ils}." : "."));
        if (tlr != null)
        {
            string flaps = tlr.LandingFlaps.Length > 0 ? tlr.LandingFlaps : tlr.LandingConditions.Flaps;
            if (flaps.Length > 0 || tlr.Vref > 0)
                l.Add((flaps.Length > 0 ? $"Flaps {flaps}" : "") + (tlr.Vref > 0 ? (flaps.Length > 0 ? ", " : "") + $"Vref {tlr.Vref} knots" : "") + ", as planned.");
            if (tlr.DryDistanceFt > 0)
                l.Add($"Landing distance needed: about {Feet(tlr.DryDistanceFt)} dry, {Feet(tlr.WetDistanceFt)} wet" +
                      (tlr.DryFactoredFt > 0 ? $"; with the required margin {Feet(tlr.DryFactoredFt)} dry, {Feet(tlr.WetFactoredFt)} wet." : "."));
            if (lda is int len && tlr.DryFactoredFt > 0 && len < tlr.DryFactoredFt)
                l.Insert(1, $"Caution: runway {chosen} is shorter than the landing distance with its margin even on a dry runway. Check your landing performance or ask for another runway.");
            else if (lda is int len2 && tlr.WetFactoredFt > 0 && len2 < tlr.WetFactoredFt)
                l.Insert(1, $"Caution: runway {chosen} is shorter than the wet landing distance with its margin. Check your landing performance if the runway is wet.");
        }
        if (wind is { } w && course is int c) l.Add(ComponentsNow(w, c));
        l.Add($"Brief and set up the approach for runway {chosen}.");
        return Message("runway-change", "Runway change", l, utc);
    }

    /// <summary>A weather report: the latest METAR and the TAF in words, then both as issued.</summary>
    public static FsaAcarsMessage? Weather(string kind, string title, string airportName, string? metar, string? taf, DateTime utc,
        IReadOnlyList<FsaAtis>? atis = null, string? lead = null)
    {
        var m = FsaMetarWords.Metar(metar);
        var t = FsaMetarWords.Taf(taf);
        var a = AtisLines(atis);
        if (m.Count == 0 && t.Count == 0 && a.Count == 0) return null;
        var l = new List<string> { $"{title} for {airportName}." };
        if (!string.IsNullOrWhiteSpace(lead)) l.Add(lead);
        l.AddRange(a);
        if (m.Count > 0) { l.Add(MetarTime(metar) is { } at ? $"Latest report, {at}:" : "Latest report:"); l.AddRange(m); }
        if (t.Count > 0) { l.Add("Forecast:"); l.AddRange(t); }
        if (!string.IsNullOrWhiteSpace(metar)) l.Add("As issued: " + Regex.Replace(metar.Trim(), @"\s+", " "));
        if (!string.IsNullOrWhiteSpace(taf)) l.Add("Forecast as issued: " + Regex.Replace(taf.Trim(), @"\s+", " "));
        return Message(kind, title, l, utc);
    }

    /// <summary>
    /// The VATSIM traffic heading for the destination: aircraft airborne with it filed as their destination, within
    /// 300 nautical miles, nearest first (at most 6 named), and how busy that makes it. Busy is 8 or more within 100
    /// miles (expect holding or vectors), steady 4 to 7. Null when nobody is inbound.
    /// </summary>
    public static FsaAcarsMessage? ArrivalTraffic(IEnumerable<VatsimPilot> pilots, string dest, string airportName, double destLat, double destLon,
        string? ownCallsign, DateTime utc)
    {
        var inbound = pilots
            .Where(p => p.Arrival.Equals(dest, StringComparison.OrdinalIgnoreCase) && p.GroundSpeedKts >= 60
                        && !string.Equals(p.Callsign, ownCallsign, StringComparison.OrdinalIgnoreCase))
            .Select(p => (p, nm: FsaFuelCheck.Nm(p.Latitude, p.Longitude, destLat, destLon)))
            .Where(x => x.nm <= 300).OrderBy(x => x.nm).ToList();
        if (inbound.Count == 0) return null;
        int close = inbound.Count(x => x.nm <= 100);
        string busy = close >= 8 ? "Busy: expect holding or long vectors."
            : close >= 4 ? "Steady traffic: expect some vectoring."
            : "Light traffic.";
        var l = new List<string>
        {
            $"VATSIM traffic heading for {airportName}: {inbound.Count} aircraft within 300 nautical miles, {close} within 100.",
            busy,
        };
        foreach (var (p, nm) in inbound.Take(6))
            l.Add($"{p.Callsign}{(p.AircraftType.Length > 0 ? $", {p.AircraftType}" : "")}: {Math.Round(nm)} nautical miles out, {(p.AltitudeFt >= 18000 ? $"flight level {p.AltitudeFt / 100}" : $"{p.AltitudeFt.ToString("N0", Inv)} feet")}.");
        if (inbound.Count > 6) l.Add($"And {inbound.Count - 6} more further out.");
        return Message("arr-traffic", "Arrival traffic", l, utc);
    }

    /// <summary>The fuel lines of the arrival report: the trip fuel against the plan, the landing fuel against the
    /// plan, and the fuel used gate to gate. Lines it cannot make (no plan, a fuel figure missing) are left out.
    /// Every figure is rounded in the unit it is SAID in, and a difference is the two figures said subtracted:
    /// worked out in kilograms and converted, "12,809 pounds, plan 13,014 pounds: 220 pounds less" did not add up.</summary>
    public static List<string> FuelReport(double? outKg, double? offKg, double? onKg, double? inKg, FsaOfpSummary? plan)
        => FuelReport(outKg, offKg, onKg, inKg, plan, FsaWeight.Pounds);

    /// <summary><see cref="FuelReport(double?, double?, double?, double?, FsaOfpSummary?)"/> in a given unit.</summary>
    public static List<string> FuelReport(double? outKg, double? offKg, double? onKg, double? inKg, FsaOfpSummary? plan, bool lb)
    {
        var l = new List<string>();
        if (offKg is double off && onKg is double on && off > on)
        {
            double trip = off - on;
            l.Add(plan is { TripKg: > 0 } p
                ? $"Trip fuel, take-off to landing: {Against(trip, 10, p.TripKg, lb)}."
                : $"Trip fuel, take-off to landing: {Said(Shown(trip, 10, lb), lb)}.");
        }
        if (onKg is double landed && plan is { LandingKg: > 0 } pl)
            l.Add($"Landing fuel: {Against(landed, 10, pl.LandingKg, lb)}.");
        if (outKg is double o && inKg is double i && o > i)
            l.Add($"Fuel used gate to gate: {Said(Shown(o - i, 10, lb), lb)}.");
        return l;
    }

    /// <summary>A weight in the pilot's unit, rounded to <paramref name="step"/> of that unit.</summary>
    private static double Shown(double kg, double step, bool lb)
    {
        double v = lb ? kg * FsaWeight.PoundsPerKg : kg;
        return step > 1 ? Math.Round(v / step) * step : Math.Round(v);
    }

    private static string Said(double shown, bool lb) => shown.ToString("N0", Inv) + (lb ? " pounds" : " kg");

    /// <summary>"12,810 pounds, plan 13,014 pounds: 204 pounds less than planned" (or "on plan" within 1 %, at least
    /// 50 kg): the actual rounded to <paramref name="step"/>, the plan as planned, the difference from those two.</summary>
    private static string Against(double actualKg, double step, double plannedKg, bool lb)
    {
        double a = Shown(actualKg, step, lb), p = Shown(plannedKg, 1, lb);
        string head = $"{Said(a, lb)}, plan {Said(p, lb)}";
        if (Math.Abs(actualKg - plannedKg) < Math.Max(50, plannedKg * 0.01) || a == p) return head + ": on plan";
        return $"{head}: {Said(Math.Abs(a - p), lb)} {(a > p ? "more" : "less")} than planned";
    }

    /// <summary>
    /// The fuel lines of the airborne report, where the flight stands against the plan as it leaves the ground: the
    /// take-off fuel against the plan's, the taxi fuel used against the plan's, and the landing fuel that take-off
    /// fuel gives if the trip burns as planned. Lines it cannot make (no plan for this flight, a figure missing) are
    /// left out, so without a plan the report keeps only its fuel on board line.
    /// </summary>
    public static List<string> AirborneFuel(double? outKg, double? offKg, FsaOfpSummary? plan)
    {
        bool lb = FsaWeight.Pounds;
        var l = new List<string>();
        if (offKg is not double off || plan == null) return l;
        if (plan.TakeoffKg > 0)
            l.Add($"Take-off fuel: {Against(off, 10, plan.TakeoffKg, lb)}.");
        if (outKg is double o && o > off && plan.TaxiKg > 0)
            l.Add($"Taxi fuel used: {Against(o - off, 10, plan.TaxiKg, lb)}.");
        if (plan.TripKg > 0 && plan.LandingKg > 0 && off > plan.TripKg)
            l.Add($"Landing fuel if the trip burns as planned: about {Said(Shown(off - plan.TripKg, 100, lb), lb)}, plan {Said(Shown(plan.LandingKg, 1, lb), lb)}.");
        return l;
    }

    /// <summary>The ATIS lines: "VATSIM ATIS, information Foxtrot, 122.130:" and the text with its abbreviations
    /// written out. Empty with none.</summary>
    public static List<string> AtisLines(IReadOnlyList<FsaAtis>? atis)
    {
        var l = new List<string>();
        foreach (var a in atis ?? Array.Empty<FsaAtis>())
        {
            string kind = a.Kind.Length > 0 && a.Network == "VATSIM" ? $" {a.Kind}" : "";
            string letter = a.Letter.Length > 0 ? $", information {Phonetic(a.Letter)}" : "";
            string freq = a.Frequency.Length > 0 && a.Frequency != "199.998" ? $", {a.Frequency}" : "";
            l.Add($"{a.Network}{kind} ATIS{letter}{freq}:");
            l.Add(FsaNotams.Words(a.Text, a.Icao.Length == 4 ? a.Icao : null));
        }
        return l;
    }

    /// <summary>An ATIS as its own message: "Arrival ATIS, information Foxtrot" (or "updated" when a new letter
    /// replaces one already sent), the text in words, then as broadcast when that reads differently.</summary>
    public static FsaAcarsMessage Atis(string kind, string role, string airportName, FsaAtis atis, bool updated, DateTime utc)
    {
        string letter = atis.Letter.Length > 0 ? $", information {Phonetic(atis.Letter)}" : "";
        string title = $"{role} ATIS{(updated ? " updated" : "")}{letter}";
        var l = new List<string> { $"{atis.Network} ATIS for {airportName}{letter}{(atis.Frequency.Length > 0 && atis.Frequency != "199.998" ? $", on {atis.Frequency}" : "")}." };
        string words = FsaNotams.Words(atis.Text, atis.Icao.Length == 4 ? atis.Icao : null);
        l.Add(words);
        // the text as broadcast only when it says something the words did not: SayIntentions' ATIS is plain English
        // already, and reading the same text twice doubled the message ("updated" is in the title, not said again)
        if (atis.Network != FsaAtcNetwork.SayIntentions && !SameWords(words, atis.Text)) l.Add("As broadcast: " + atis.Text);
        return Message(kind, title, l, utc);
    }

    /// <summary>Two texts that read the same: equal apart from case, spacing and punctuation.</summary>
    internal static bool SameWords(string a, string b)
    {
        static string Norm(string t) => Regex.Replace(t.ToUpperInvariant(), @"[^A-Z0-9]+", " ").Trim();
        return Norm(a) == Norm(b);
    }

    private static readonly string[] Nato =
    {
        "Alfa", "Bravo", "Charlie", "Delta", "Echo", "Foxtrot", "Golf", "Hotel", "India", "Juliett", "Kilo", "Lima", "Mike",
        "November", "Oscar", "Papa", "Quebec", "Romeo", "Sierra", "Tango", "Uniform", "Victor", "Whiskey", "X-ray", "Yankee", "Zulu",
    };

    /// <summary>"F" as "Foxtrot".</summary>
    public static string Phonetic(string letter) =>
        letter.Length == 1 && char.IsAsciiLetter(letter[0]) ? Nato[char.ToUpperInvariant(letter[0]) - 'A'] : letter;

    /// <summary>"ECHO" or "E" as "E": the letter a spoken or written ATIS identifier stands for.</summary>
    public static string LetterOf(string word)
    {
        string w = word.Trim().ToUpperInvariant();
        if (w.Length == 1 && char.IsAsciiLetter(w[0])) return w;
        var hit = Nato.FirstOrDefault(n => n.Equals(w, StringComparison.OrdinalIgnoreCase) || n.Replace("-", "").Equals(w.Replace("-", ""), StringComparison.OrdinalIgnoreCase)
                                           || w == "ALPHA" && n == "Alfa" || w == "JULIET" && n == "Juliett");
        return hit != null ? hit[..1].ToUpperInvariant() : "";
    }

    /// <summary>The weather at the alternates, one block each, worded like the arrival weather.</summary>
    public static FsaAcarsMessage? AlternateWeather(IReadOnlyList<(string name, string? metar, string? taf, int distanceNm)> alternates, DateTime utc)
    {
        var l = new List<string>();
        foreach (var (name, metar, taf, dist) in alternates)
        {
            var m = FsaMetarWords.Metar(metar);
            var t = FsaMetarWords.Taf(taf);
            if (m.Count == 0 && t.Count == 0) { l.Add($"{name}: no weather report available."); continue; }
            l.Add(dist > 0 ? $"{name}, {dist} nautical miles from the destination:" : $"{name}:");
            if (m.Count > 0) { l.Add(MetarTime(metar) is { } at ? $"Latest report, {at}:" : "Latest report:"); l.AddRange(m); }
            if (t.Count > 0) { l.Add("Forecast:"); l.AddRange(t); }
            if (!string.IsNullOrWhiteSpace(metar)) l.Add("As issued: " + Regex.Replace(metar.Trim(), @"\s+", " "));
        }
        return l.Count == 0 ? null : Message("altn-wx", "Alternate weather", l, utc);
    }

    /// <summary>The NOTAMs that matter for the airports given, one section each (see <see cref="FsaNotams"/>).</summary>
    public static FsaAcarsMessage? Notams(string kind, string title, IReadOnlyList<FsaNotam> all,
        IReadOnlyList<(string icao, string name, string? runway, NotamUse use)> airports, DateTime fromUtc, DateTime toUtc, DateTime utc,
        string? atcRunwayAt = null)
    {
        var l = new List<string>();
        bool anyMatters = false;
        // atcRunwayAt: the airport whose runway here is the one ATC has in use, not the plan's
        foreach (var (icao, name, runway, use) in airports)
        {
            var section = FsaNotams.Lines(all, icao, name, runway, fromUtc, toUtc, use, atcRunwayAt != null && icao.Equals(atcRunwayAt, StringComparison.OrdinalIgnoreCase));
            anyMatters |= section.Count > 1;   // a single line is "nothing that affects an airliner"
            l.AddRange(section);
        }
        // nothing that matters anywhere: no message at all, rather than one announced only to say so
        return !anyMatters ? null : Message(kind, title, l, utc);
    }

    /// <summary>The flight plan's summary: route, cruise level, distance, time, runways, alternates and the fuel.</summary>
    public static FsaAcarsMessage? FlightPlan(FsaOfpSummary? p, string dep, string arr, Func<string, string> airport, DateTime utc)
    {
        if (p == null) return null;
        var l = new List<string> { $"Flight plan from {airport(dep)} to {airport(arr)}, from SimBrief." };
        if (p.DepRunway.Length > 0 || p.ArrRunway.Length > 0)
            l.Add($"Planned runways: departure {(p.DepRunway.Length > 0 ? p.DepRunway : "not set")}, arrival {(p.ArrRunway.Length > 0 ? p.ArrRunway : "not set")}.");
        if (p.Route.Length > 0) l.Add($"Route: {p.Route}");
        if (p.CruiseFt > 0)
        {
            string steps = Regex.Matches(p.StepClimbs, @"/(\d{4})").Select(x => int.Parse(x.Groups[1].Value, Inv) * 100).Distinct().Where(f => f != p.CruiseFt).Select(Level).ToList() is { Count: > 0 } st
                ? $", then {string.Join(", then ", st)}" : "";
            l.Add($"Cruise: {Level(p.CruiseFt)}{steps}{(p.CostIndex.Length > 0 ? $", {p.CostIndex.Replace("CI", "cost index").Trim()}" : "")}.");
        }
        if (p.DistanceNm > 0) l.Add($"Distance: {p.DistanceNm.ToString("N0", Inv)} nautical miles" + (p.EnrouteMinutes > 0 ? $", flight time {FsaOnTime.Span(p.EnrouteMinutes)}" : "") + ".");
        if (p.AvgWindKts != 0) l.Add($"Average wind: {(p.AvgWindKts > 0 ? "tailwind" : "headwind")} {Math.Abs(p.AvgWindKts)} knots.");
        if (p.Alternates.Count > 0)
            l.Add("Alternate: " + string.Join("; ", p.Alternates.Select(a => airport(a.Icao) + (a.DistanceNm > 0 ? $", {a.DistanceNm} nautical miles" : ""))) + ".");
        if (p.BlockKg > 0)
        {
            l.Add("Fuel:");
            void F(string label, double kg) { if (kg > 0) l.Add($"{label}: {FsaWeight.Text(kg)}"); }
            F("Taxi", p.TaxiKg);
            F("Trip", p.TripKg);
            F("Contingency", p.ContingencyKg);
            F("Alternate", p.AlternateKg);
            F("Final reserve", p.ReserveKg);
            F("Extra", p.ExtraKg);
            F("Block (fuel at the gate)", p.BlockKg);
            F("Planned takeoff fuel", p.TakeoffKg);
            F("Planned landing fuel", p.LandingKg);
        }
        return Message("flightplan", "Flight plan", l, utc);
    }

    private static string Level(int ft) => ft >= 10000 ? $"flight level {ft / 100}" : $"{ft.ToString("N0", Inv)} feet";

    // ---------------- the flight ----------------

    public static FsaAcarsMessage Report(string kind, string title, IEnumerable<string> lines, DateTime utc) => Message(kind, title, lines, utc);

    /// <summary>The company's question when the flight is running late: the reasons to answer with.</summary>
    /// <param name="intoComment">The report is not filed yet, so the answer still reaches its comment.</param>
    public static FsaAcarsMessage DelayRequest(int lateMinutes, DateTime utc, bool intoComment = true)
    {
        var m = Message("delay-request", "Delay reason requested",
            new[] { $"The company sees this flight running about {FsaOnTime.Span(lateMinutes)} late.",
                    "Please give the main reason, from the choices under this message. " + (intoComment
                        ? "It is written into your FS Airlines report comment and shown in the debrief."
                        : "It is shown in the debrief and kept in your on-time record.") }, utc);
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

    /// <summary>"Suggested autobrake: 2. Estimated landing distance about 6,900 feet, leaving about 1,700 feet of the
    /// runway." (<see cref="FsaAutobrake"/>), or null for a type or plan it cannot estimate.</summary>
    internal static string? AutobrakeLine(string? aircraftIcao, int vrefKts, int headwindKts, int dryFt, int wetFt, int ldaFt, bool wet)
    {
        if (FsaAutobrake.Suggest(aircraftIcao, vrefKts, headwindKts, dryFt, wetFt, ldaFt, wet) is not { } s) return null;
        string surface = wet ? " on a wet runway" : "";
        string line = $"Suggested autobrake: {s.Setting} (estimated from SimBrief's figures). Landing distance about {Feet(s.DistanceFt)}{surface}, " +
                      $"leaving about {Feet(s.LeftFt)} of the runway.";
        return s.Fits ? line : line + " That is less than the usual 15 percent margin: be ready to brake manually.";
    }

    private static string Braking(string code) => code.ToUpperInvariant() switch
    {
        "MAX MAN" => "maximum manual",
        "MAX AUTO" or "MAX" => "maximum autobrake",
        var s when s.StartsWith("AUTOBRAKE", StringComparison.Ordinal) || s.StartsWith("AB", StringComparison.Ordinal) => code.ToLowerInvariant(),
        _ => code.ToLowerInvariant(),
    };

    internal static string Feet(int ft) => FsaDistance.Text(ft);

    private static string Components(int head, int cross, string label, bool shortForm = false, int? windDir = null, int? course = null)
    {
        string h = head >= 0 ? $"headwind {head}" : $"tailwind {-head}";
        // the side comes from the wind SimBrief used against the runway's course (its crosswind figure has no sign)
        string side = "";
        if (cross != 0 && windDir is int wd && course is int crs)
        {
            double s = Math.Sin((wd - crs) * Math.PI / 180);
            if (Math.Abs(s) > 0.01) side = s > 0 ? " from the right" : " from the left";
        }
        if (shortForm) return $"{label}: {h}, " + (cross == 0 ? "no crosswind" : $"crosswind {Math.Abs(cross)}{side}") + " knots";
        return $"{label}: {h} knots, " + (cross == 0 ? "no crosswind." : $"crosswind {Math.Abs(cross)} knots{side}.");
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

    /// <summary>
    /// The other runways, the likeliest first: most into the wind now (the latest report; SimBrief's planned wind
    /// when there is none or a runway's course is unknown), then the longest. A tailwind runway ends up last, which is
    /// where ATC is least likely to send you.
    /// </summary>
    internal static IEnumerable<T> Likeliest<T>(IEnumerable<T> runways, (int dir, int speed, int? gust)? wind,
        Func<T, int?> course, Func<T, int> plannedHeadwind, Func<T, int> length) =>
        runways.OrderByDescending(r => wind is { } w && course(r) is int c ? Head(w, c) : plannedHeadwind(r))
            .ThenByDescending(length);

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
