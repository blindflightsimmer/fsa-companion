using System.Globalization;
using System.Text.RegularExpressions;

namespace FsaCompanion.Services;

/// <summary>
/// Pure: an airport's NOTAMs cut down to the ones that matter to an airline pilot on this flight, in plain words. A
/// plan carries hundreds, most of them the FIRs' and most of the airports' own about cranes, frequency paperwork,
/// chart corrections, VFR routes and military procedures. Kept: anything about the runways (closures, limits,
/// lighting), the ILS and other navaids, the aerodrome itself, taxiways, aprons and stands, the instrument
/// procedures, de-icing; those naming the planned runway first. Only those in force during the flight. Abbreviations
/// are written out ("TWY H1 CLSD" becomes "Taxiway H1 closed").
/// </summary>
public static class FsaNotams
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    /// <summary>At most this many for the departure or the destination; an alternate gets only its most important few.</summary>
    public const int MaxShown = 8, MaxShownAlternate = 4;

    /// <summary>How much a NOTAM matters for this use of the airport: 1 most, 3 least, 0 left out.</summary>
    public static int Rank(FsaNotam n, NotamUse use = NotamUse.Arrival)
    {
        string subject = n.Subject.ToLowerInvariant();
        string text = n.Text.ToUpperInvariant();
        string q = n.QCode.Length >= 3 ? n.QCode.Substring(1, 2) : "";   // QMRLC: MR = runway
        if (n.Obstacle || subject.StartsWith("obstacle", StringComparison.Ordinal) || q is "OB" or "OL") return 0;
        if (text.Contains("TRIGGER NOTAM") || text.Contains("DOD PROCEDURAL") || text.Contains("CHECKLIST")) return 0;
        // communications (C), air traffic services (S), airspace (A), restrictions (R) and warnings (W): not this flight's
        if (subject.Contains("air/ground facility") || subject.Contains("vfr") || q == "PK" || q.Length == 2 && "ACSRW".Contains(q[0])) return 0;
        // minima tables and light aircraft's procedures: an airliner flies to the chart, and is category C or D
        if (subject.Contains("operating minima") || subject.Contains("obstacle clearance") || q is "PM" or "PO" or "PF") return 0;
        if (Regex.IsMatch(text, @"\bCAT(EGORY)?\s*A\s*(,|/|AND)\s*B\b") && !Regex.IsMatch(text, @"\bCAT(EGORY)?\s*[A-B]?\s*.{0,12}\b[CD]\b")) return 0;
        if (Regex.IsMatch(text, @"\b(VFR|HELICOPTER|HELI|GLIDER|PARACHUT\w*|DRONE|UAS|BIRDS?|MICROLIGHT|BALLOON)\b")) return 0;
        // a departure has no use for arrival routes or approach changes, an arrival none for departure routes
        bool sid = subject.Contains("standard instrument departure") || q == "PD";
        bool star = subject.Contains("standard instrument arrival") || subject.Contains("approach procedure") || q is "PA" or "PI" or "PU";
        if (use == NotamUse.Departure && star || use != NotamUse.Departure && sid) return 0;
        bool closedOrDown = Regex.IsMatch(n.Status.ToLowerInvariant(), "closed|unserviceable|not available|withdrawn|limited|out of service|suspended")
                            || Regex.IsMatch(text, @"\b(CLSD|U/S|UNSERVICEABLE|NOT AVBL|NOT AVAILABLE|UNAVAILABLE|WITHDRAWN|OUT OF SERVICE|SUSPENDED)\b");
        bool runway = subject.Contains("runway") || q is "MR" or "MA" or "MT" or "MD" or "MS" || q.StartsWith('L');
        bool ils = subject.Contains("instrument landing") || subject.Contains("localizer") || subject.Contains("glide path") || subject.Contains("ils") || q.StartsWith('I');
        bool navaid = subject.Contains("vor") || subject.Contains("distance measuring") || subject.Contains("ndb") || subject.Contains("gnss") || q.StartsWith('N') || q.StartsWith('G');
        bool aerodrome = subject is "aerodrome" || q is "FA";
        bool ground = subject.Contains("taxiway") || subject.Contains("apron") || subject.Contains("stand") || subject.Contains("de-icing") || subject.Contains("deicing") || q is "MX" or "MN" or "MP" or "FZ";
        bool procedure = sid || star || subject.Contains("procedure") || q.StartsWith('P');
        if (use == NotamUse.Departure && ils) return closedOrDown ? 3 : 0;   // the ILS matters on departure only for a return
        if ((runway || ils || aerodrome) && closedOrDown) return 1;
        if (runway || ils || aerodrome || navaid && closedOrDown || ground && closedOrDown || procedure && closedOrDown) return 2;
        if (ground || procedure) return 3;
        return subject.Length == 0 && n.QCode.Length == 0 ? 3 : 0;
    }

    /// <summary>In force at some time between the two moments (no dates: assumed in force).</summary>
    public static bool InForce(FsaNotam n, DateTime fromUtc, DateTime toUtc) =>
        (n.FromUtc == null || n.FromUtc <= toUtc) && (n.UntilUtc == null || n.UntilUtc >= fromUtc);

    /// <summary>Whether the NOTAM names this runway, either end (22R also matches "04L/22R").</summary>
    public static bool NamesRunway(FsaNotam n, string? runway)
    {
        if (string.IsNullOrWhiteSpace(runway)) return false;
        string rwy = runway.Trim().ToUpperInvariant();
        string recip = Reciprocal(rwy);
        string text = n.Text.ToUpperInvariant();
        return Regex.IsMatch(text, $@"\b(RWY|RUNWAY|ILS|LOC|THR)S?\s+({Regex.Escape(rwy)}|{Regex.Escape(recip)})(?![0-9A-Z])")
               || Regex.IsMatch(text, $@"\b(RWY|RUNWAY)S?\s+\d{{2}}[LCR]?/({Regex.Escape(rwy)}|{Regex.Escape(recip)})(?![0-9A-Z])");
    }

    /// <summary>The ACARS message's lines for one airport: a heading, the NOTAMs that matter (most important and the
    /// planned runway's first, at most <see cref="MaxShown"/>), and what was left out. Empty when it has none at all.
    /// <paramref name="runwayFromAtc"/>: the runway given is the one ATC has in use (from the ATIS), not the plan's,
    /// and is worded so.</summary>
    public static List<string> Lines(IEnumerable<FsaNotam> all, string icao, string airportName, string? plannedRunway, DateTime fromUtc, DateTime toUtc,
        NotamUse use = NotamUse.Arrival, bool runwayFromAtc = false)
    {
        var mine = all.Where(n => n.Icao.Equals(icao, StringComparison.OrdinalIgnoreCase) && InForce(n, fromUtc, toUtc))
            .GroupBy(n => n.Id.Length > 0 ? n.Id : n.Text).Select(g => g.First()).ToList();
        if (mine.Count == 0) return new();
        var kept = mine.Select(n => (n, rank: Rank(n, use), rwy: NamesRunway(n, plannedRunway)))
            .Where(x => x.rank > 0 && (use != NotamUse.Alternate || x.rank <= 2))
            .OrderBy(x => x.rwy && x.rank <= 2 ? 0 : x.rank).ThenByDescending(x => x.rwy).ThenByDescending(x => x.n.FromUtc ?? DateTime.MinValue).ToList();
        string role = use switch { NotamUse.Departure => "departure", NotamUse.Alternate => "alternate", _ => "arrival" };
        var l = new List<string>();
        if (kept.Count == 0)
        {
            l.Add($"{airportName} ({role}): nothing that affects an airliner. {mine.Count} other {(mine.Count == 1 ? "notice" : "notices")} left out.");
            return l;
        }
        var shown = kept.Take(use == NotamUse.Alternate ? MaxShownAlternate : MaxShown).ToList();
        string planned = shown.Any(x => x.rwy) && !string.IsNullOrWhiteSpace(plannedRunway) ? (runwayFromAtc ? $" Those about the runway in use, {plannedRunway}, come first." : $" Those about your planned runway {plannedRunway} come first.") : "";
        l.Add($"{airportName} ({role}): {shown.Count} {(shown.Count == 1 ? "notice" : "notices")} that matter, most important first.{planned}");
        foreach (var (n, _, rwy) in shown) l.Add(Line(n, rwy ? plannedRunway : null, fromUtc, runwayFromAtc));
        int lessImportant = kept.Count - shown.Count, dropped = mine.Count - kept.Count;
        if (lessImportant + dropped > 0)
        {
            var parts = new List<string>();
            if (lessImportant > 0) parts.Add($"{lessImportant} of less importance");
            if (dropped > 0) parts.Add($"{dropped} about obstacles, minima tables, frequencies, chart corrections and the like");
            l.Add($"Left out: {string.Join(", and ", parts)}. All are in your SimBrief briefing.");
        }
        return l;
    }

    /// <summary>One NOTAM in words: "Planned runway 22R: Runway 04L/22R closed. Until 3 December 04:30 UTC."</summary>
    public static string Line(FsaNotam n, string? plannedRunway, DateTime nowUtc, bool runwayFromAtc = false)
    {
        string words = Words(n.Text, n.Icao);
        if (words.Length > 320)
        {
            int cut = words.LastIndexOf(' ', 300);
            words = words[..(cut > 0 ? cut : 300)].TrimEnd(',', ';', ':', '.') + "… (the rest is in your SimBrief briefing)";
        }
        string lead = plannedRunway != null ? $"{(runwayFromAtc ? "Runway in use" : "Planned runway")} {plannedRunway}: " : "";
        string when = n.UntilUtc is { } u ? $"Until {u.Day} {u.ToString("MMMM HH:mm", Inv)} UTC{(n.UntilEstimated ? ", estimated" : "")}." : n.FromUtc != null ? "Until further notice." : "";
        if (n.FromUtc is { } f && f > nowUtc) when = $"From {f.Day} {f.ToString("MMMM HH:mm", Inv)} UTC. " + when;
        string sched = n.Schedule.Length > 0 && !words.Contains(Words(n.Schedule, n.Icao), StringComparison.OrdinalIgnoreCase) ? $" Times: {Words(n.Schedule, n.Icao)}." : "";
        return $"{lead}{words}{(words.EndsWith('.') || words.EndsWith('…') || words.EndsWith(')') ? "" : ".")} {when}{sched}".Trim();
    }

    private static readonly Dictionary<string, string> Abbrev = new(StringComparer.Ordinal)
    {
        ["RWY"] = "runway", ["RWYS"] = "runways", ["TWY"] = "taxiway", ["TWYS"] = "taxiways", ["CLSD"] = "closed", ["AVBL"] = "available",
        ["U/S"] = "unserviceable", ["BTN"] = "between", ["TKOF"] = "takeoff", ["LDG"] = "landing", ["APCH"] = "approach", ["ARR"] = "arrival",
        ["DEP"] = "departure", ["ACFT"] = "aircraft", ["OPS"] = "operations", ["WIP"] = "work in progress", ["BLW"] = "below", ["ABV"] = "above",
        ["ALT"] = "altitude", ["HGT"] = "height", ["ELEV"] = "elevation", ["PSN"] = "position", ["FLW"] = "follows", ["FLWG"] = "following",
        ["FM"] = "from", ["TIL"] = "until", ["UFN"] = "until further notice", ["H24"] = "24 hours a day", ["WEF"] = "with effect from",
        ["PERM"] = "permanent", ["TEMP"] = "temporary", ["EST"] = "estimated", ["LTD"] = "limited", ["MAX"] = "maximum", ["MIN"] = "minimum",
        ["REF"] = "see", ["PROC"] = "procedure", ["PROCS"] = "procedures", ["CHG"] = "changed", ["NML"] = "normal", ["OBST"] = "obstacle",
        ["LGT"] = "lights", ["LGTS"] = "lights", ["RCL"] = "runway centre line", ["RCLL"] = "runway centre line lights", ["THR"] = "threshold",
        ["DTHR"] = "displaced threshold", ["SFC"] = "surface", ["CTN"] = "caution", ["INFO"] = "information", ["FREQ"] = "frequency",
        ["SER"] = "service", ["AUTH"] = "authorised", ["PPR"] = "prior permission required", ["RTE"] = "route", ["NM"] = "nautical miles",
        ["FT"] = "feet", ["DEG"] = "degrees", ["AD"] = "aerodrome", ["ARPT"] = "airport", ["INOP"] = "inoperative", ["SVC"] = "service",
        ["RQRD"] = "required", ["REQ"] = "request", ["WI"] = "within", ["DUE"] = "due", ["BRG"] = "bearing", ["DIST"] = "distance",
        ["INT"] = "intersection", ["HEL"] = "helicopter", ["MAINT"] = "maintenance", ["ACT"] = "active", ["OPR"] = "operating", ["OPN"] = "open",
        ["AFTN"] = "afternoon", ["SKED"] = "schedule", ["EXC"] = "except", ["WKDAYS"] = "weekdays", ["HR"] = "hours", ["HRS"] = "hours",
        ["MON"] = "Monday", ["TUE"] = "Tuesday", ["WED"] = "Wednesday", ["THU"] = "Thursday", ["FRI"] = "Friday", ["SAT"] = "Saturday", ["SUN"] = "Sunday",
        ["AMSL"] = "above sea level", ["AGL"] = "above the ground", ["LAT"] = "latitude", ["LONG"] = "longitude", ["APRX"] = "approximately",
        ["COORD"] = "coordinates", ["CTL"] = "control", ["TWR"] = "tower", ["GND"] = "ground", ["APP"] = "approach control", ["ACC"] = "area control",
        ["RVR"] = "runway visual range", ["LVP"] = "low visibility procedures", ["GP"] = "glide path", ["LOC"] = "localiser",
        ["GLIDEPATH"] = "glide path", ["PAX"] = "passengers", ["ARP"] = "aerodrome reference point", ["AVGAS"] = "aviation gasoline",
        ["DEICING"] = "de-icing", ["SNOWTAM"] = "SNOWTAM", ["FRNG"] = "firing", ["MOV"] = "moving", ["CONST"] = "construction",
        ["AVLB"] = "available", ["UNAVBL"] = "not available", ["RMK"] = "remark", ["NIL"] = "none", ["NR"] = "number", ["ACFTS"] = "aircraft",
        ["POSS"] = "possible", ["PRKG"] = "parking", ["STD"] = "standard", ["CAT"] = "CAT", ["SLP"] = "speed limiting point",
        ["ARVG"] = "arriving", ["DPTG"] = "departing", ["ADVS"] = "advise", ["CTC"] = "contact", ["VCNTY"] = "vicinity",
        ["TRL"] = "transition level", ["TA"] = "transition altitude", ["DP"] = "dew point", ["VIS"] = "visibility", ["KM"] = "kilometres",
        ["BKN"] = "broken", ["SCT"] = "scattered", ["OVC"] = "overcast", ["ARVL"] = "arrival", ["DEPG"] = "departing", ["EXP"] = "expect",
        ["WX"] = "weather", ["FLT"] = "flight", ["FLTS"] = "flights", ["EXTD"] = "extended", ["SECT"] = "sector", ["MSL"] = "above mean sea level",
        ["ASPH"] = "asphalt", ["CONC"] = "concrete", ["ATN"] = "attention", ["OBSTACLE"] = "obstacle", ["TFC"] = "traffic", ["ACTIVE"] = "active",
    };

    // kept as written: names a pilot knows as letters, and everything with a digit (designators, frequencies, levels)
    private static readonly HashSet<string> Keep = new(StringComparer.Ordinal)
    {
        "ILS", "VOR", "DME", "NDB", "RNAV", "RNP", "LPV", "LNAV", "VNAV", "STAR", "SID", "AIP", "ATIS", "ICAO", "CAVOK", "QNH", "VATSIM",
        "PAPI", "VASIS", "ALS", "TORA", "TODA", "ASDA", "LDA", "GNSS", "GPS", "ATC", "IFR", "OCA", "OCH", "DA", "MDA", "DH", "UTC", "AFIS",
        "CPDLC", "ACARS", "NOTAM", "SNOWTAM", "ICAO", "EGNOS", "SBAS", "GBAS", "ADS-B", "SSR", "TACAN", "MLS", "RESA", "PCN", "ACN", "MTOW",
        "SUP", "AIRAC", "AMDT", "LOC", "RFFS", "ATS", "FIS", "CTR", "TMA", "FIR", "UIR", "FL", "IAP", "IAF", "FAF", "MAPT", "METAR", "TAF", "QFE",
    };

    /// <summary>NOTAM text in plain words: abbreviations written out, ordinary words in lower case, designators kept,
    /// "SUN-FRI 2200-0500" as "Sunday to Friday 22:00 to 05:00", each sentence starting with a capital.</summary>
    public static string Words(string text, string? icao = null)
    {
        string t = Regex.Replace(text.Replace('\n', ' ').Replace('\r', ' '), @"\s+", " ").Trim();
        // references to the AIP and its pages: of no use read out
        t = Regex.Replace(t, @"\s*\bREF(ERENCE)?\b:?.*?(?=\.(\s|$)|$)", "");
        t = Regex.Replace(t, @"\s*\bSEE AIP\b.*?(?=\.(\s|$)|$)", "");
        t = Regex.Replace(t, @"\b(\d+)\s*MINS?\b", "$1 minutes");
        // weather words an ATIS uses: a wind group, and TEMP before a number is the temperature, not "temporary"
        t = Regex.Replace(t, @"\b(\d{3}|VRB)(\d{2,3})(?:G(\d{2,3}))?KT\b", m =>
            $"wind {(m.Groups[1].Value == "VRB" ? "variable" : m.Groups[1].Value)} at {int.Parse(m.Groups[2].Value, Inv)} knots" + (m.Groups[3].Success ? $" gusting {int.Parse(m.Groups[3].Value, Inv)}" : ""));
        t = Regex.Replace(t, @"\bTEMP(?:ERATURE)?\s+(M|-)?(\d{1,2})\b", m => $"temperature {(m.Groups[1].Success ? "minus " : "")}{int.Parse(m.Groups[2].Value, Inv)}");
        t = Regex.Replace(t, @"\bDP\s+(M|-)?(\d{1,2})\b", m => $"dew point {(m.Groups[1].Success ? "minus " : "")}{int.Parse(m.Groups[2].Value, Inv)}");
        t = Regex.Replace(t, @"\.(\s*\.)+", ".").Trim();
        // units glued to numbers
        t = Regex.Replace(t, @"\b(\d+(?:\.\d+)?)(NM|FT|M|KT|KTS|MHZ|KHZ|DEG|KG|T)\b", m => m.Groups[1].Value + " " + (m.Groups[2].Value switch
        {
            "NM" => "nautical miles", "FT" => "feet", "M" => "metres", "KT" or "KTS" => "knots", "MHZ" => "MHz", "KHZ" => "kHz", "DEG" => "degrees", "KG" => "kilograms", _ => "tonnes",
        }));
        // day ranges and time ranges
        t = Regex.Replace(t, @"\b(MON|TUE|WED|THU|FRI|SAT|SUN)-(MON|TUE|WED|THU|FRI|SAT|SUN)\b", m => $"{Abbrev[m.Groups[1].Value]} to {Abbrev[m.Groups[2].Value]}");
        t = Regex.Replace(t, @"\b([01]\d|2[0-4])([0-5]\d)-([01]\d|2[0-4])([0-5]\d)\b", "$1:$2 to $3:$4");
        var tokens = Regex.Split(t, @"(\s+|[,;:()](?=\s|$)|\.(?=\s|$))");
        var sb = new System.Text.StringBuilder();
        foreach (string raw in tokens)
        {
            if (raw.Length == 0) continue;
            if (Regex.IsMatch(raw, @"^\s+$|^[,;:().]$")) { sb.Append(raw); continue; }
            string up = raw.ToUpperInvariant();
            if (Abbrev.TryGetValue(up, out var w)) sb.Append(w);
            else if (Keep.Contains(up) || up == icao || Regex.IsMatch(up, @"^(I|II|III)(/(I|II|III|IIIA|IIIB))*$")) sb.Append(up);
            else if (Regex.IsMatch(raw, @"\d")) sb.Append(raw);
            else if (Regex.IsMatch(raw, @"^[A-Z]{1,3}$")) sb.Append(Common.Contains(up) ? up.ToLowerInvariant() : raw);   // taxiway A, a name in letters
            else if (Regex.IsMatch(raw, @"^[A-Z][A-Z'/-]+$")) sb.Append(raw.ToLowerInvariant());
            else sb.Append(raw);
        }
        string s = Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
        // "taxiway a" never: a single letter after taxiway, apron or stand stays a capital
        s = Regex.Replace(s, @"\b(taxiways?|aprons?|stands?|gates?|lanes?)\s+([a-z])\b", m => $"{m.Groups[1].Value} {m.Groups[2].Value.ToUpperInvariant()}");
        s = Regex.Replace(s, @"\binformation (alfa|alpha|bravo|charlie|delta|echo|foxtrot|golf|hotel|india|juliett?|kilo|lima|mike|november|oscar|papa|quebec|romeo|sierra|tango|uniform|victor|whiskey|x-ray|yankee|zulu)\b",
            m => "information " + char.ToUpperInvariant(m.Groups[1].Value[0]) + m.Groups[1].Value[1..]);
        s = Regex.Replace(s, @"(^|[.!?]\s+)([a-z])", m => m.Groups[1].Value + m.Groups[2].Value.ToUpperInvariant());
        return s;
    }

    private static readonly HashSet<string> Common = new(StringComparer.Ordinal)
    {
        "A", "AN", "THE", "AND", "OR", "OF", "TO", "IN", "ON", "AT", "BY", "FOR", "NOT", "ALL", "ARE", "IS", "BE", "BUT", "IF", "AS", "NO", "ITS",
        "MAY", "CAN", "USE", "SEE", "NEW", "OLD", "ONE", "TWO", "OUT", "OFF", "PER", "VIA", "SET", "LOW", "HIGH", "UP", "ANY", "HAS", "HAD", "WAS",
        "DO", "IT", "NOW", "WAY", "NON", "WHO", "FEW", "OWN", "TOO", "YET", "ALSO", "BOTH", "OPEN", "YOU", "WE", "OUR", "GET", "AIR", "WIND",
    };

    private static string Reciprocal(string rwy)
    {
        var m = Regex.Match(rwy, @"^(\d{1,2})([LCR]?)$");
        if (!m.Success) return rwy;
        int n = int.Parse(m.Groups[1].Value, Inv);
        int r = (n + 18 - 1) % 36 + 1;
        string side = m.Groups[2].Value switch { "L" => "R", "R" => "L", var x => x };
        return r.ToString("00", Inv) + side;
    }
}

/// <summary>How the flight uses the airport: what a NOTAM about it matters for.</summary>
public enum NotamUse { Departure, Arrival, Alternate }
