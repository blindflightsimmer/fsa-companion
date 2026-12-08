using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FsaCompanion.Services;

/// <summary>An aircraft the live feed sees near an airport.</summary>
public sealed record LiveAircraft(string Callsign, string Type, string Registration, bool OnGround, double AltitudeFt, double GroundSpeedKt, double ClimbFpm, double SeenSeconds);

/// <summary>A real airline flight leaving an airport now: on the ground there (at the stand or taxiing) or just
/// airborne and climbing, whose route (from the callsign) starts at that airport. Or, with an arriving phase
/// (<see cref="Arriving"/>), one arriving there now: landing, taxiing in or just on the stand, whose route ends there.</summary>
public sealed record LiveDeparture(string Callsign, string Type, string Registration, string Airline, string Dep, string Arr, LivePhase Phase)
{
    public bool Arriving => Phase >= LivePhase.Landing;
}

/// <summary>Leaving phases first, then the arriving ones (each group in the order its list is sorted).</summary>
public enum LivePhase { Taxiing, AtStand, JustDeparted, Landing, TaxiingIn, Arrived }

/// <summary>A callsign's route from the route database: its two airports and the airline's name.</summary>
public sealed record LiveRoute(string Origin, string Destination, string Airline);

/// <summary>
/// Pure: Find a flight's "leaving now" lines (2026-12-08). Reads the two free community feeds' answers — adsb.lol's
/// aircraft near a point (ADS-B, live) and adsbdb's route for a callsign — and keeps the real airline flights leaving
/// the airport now. An aircraft on the ground there that is ARRIVING (its route ends here) is not a departure, and
/// neither is one in the air that is not climbing. The route database can be wrong (a reused flight number, a
/// diversion), which is why these are kept apart from the real-world routes file's counts.
/// </summary>
public static class FsaLiveDepartures
{
    /// <summary>Aircraft heard longer ago than this are not "now".</summary>
    public const double MaxSeenSeconds = 60;
    /// <summary>Below this on the ground the aircraft is standing; at or above, taxiing.</summary>
    public const double TaxiMinKt = 1;
    /// <summary>Airborne only counts as just departed below this height, climbing at least <see cref="MinClimbFpm"/>.</summary>
    public const double JustDepartedMaxFt = 10000, MinClimbFpm = 300;
    /// <summary>Airborne only counts as landing below this height, and not climbing.</summary>
    public const double LandingMaxFt = 6000;

    private static readonly Regex AirlineCallsign = new(@"^[A-Z]{3}\d[A-Z0-9]*$", RegexOptions.CultureInvariant);

    /// <summary>A callsign that looks like an airline flight (three letters then a digit): the ones worth a route lookup.</summary>
    public static bool IsAirlineCallsign(string callsign) => AirlineCallsign.IsMatch(callsign.Trim().ToUpperInvariant());

    /// <summary>The aircraft in adsb.lol's answer ({"ac":[...]}); an answer that cannot be read gives none.</summary>
    public static List<LiveAircraft> ParseAircraft(string json)
    {
        var list = new List<LiveAircraft>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("ac", out var ac) || ac.ValueKind != JsonValueKind.Array) return list;
            foreach (var a in ac.EnumerateArray())
            {
                string cs = Str(a, "flight").Trim().ToUpperInvariant();
                if (cs.Length == 0) continue;
                bool ground = false;
                double alt = double.NaN;
                if (a.TryGetProperty("alt_baro", out var ab))
                {
                    if (ab.ValueKind == JsonValueKind.String) ground = string.Equals(ab.GetString(), "ground", StringComparison.OrdinalIgnoreCase);
                    else if (ab.ValueKind == JsonValueKind.Number) alt = ab.GetDouble();
                }
                if (!ground && double.IsNaN(alt)) continue;   // no height at all: neither on the ground nor climbing out
                list.Add(new LiveAircraft(cs, Str(a, "t").Trim().ToUpperInvariant(), Str(a, "r").Trim().ToUpperInvariant(), ground,
                    ground ? 0 : alt, Num(a, "gs"), Num(a, "baro_rate"), a.TryGetProperty("seen", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetDouble() : 0));
            }
        }
        catch (JsonException) { }
        return list;
    }

    /// <summary>adsbdb's route for a callsign ({"response":{"flightroute":{...}}}); null for "unknown callsign" or an
    /// answer that cannot be read.</summary>
    public static LiveRoute? ParseRoute(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("response", out var r) || r.ValueKind != JsonValueKind.Object) return null;
            if (!r.TryGetProperty("flightroute", out var f) || f.ValueKind != JsonValueKind.Object) return null;
            string o = f.TryGetProperty("origin", out var oe) && oe.ValueKind == JsonValueKind.Object ? Str(oe, "icao_code") : "";
            string d = f.TryGetProperty("destination", out var de) && de.ValueKind == JsonValueKind.Object ? Str(de, "icao_code") : "";
            string airline = f.TryGetProperty("airline", out var al) && al.ValueKind == JsonValueKind.Object ? Str(al, "name") : "";
            if (o.Length != 4 || d.Length != 4) return null;
            return new LiveRoute(o.ToUpperInvariant(), d.ToUpperInvariant(), airline.Trim());
        }
        catch (JsonException) { return null; }
    }

    /// <summary>The aircraft that could be leaving now, before their routes are known: airline callsigns heard within
    /// <see cref="MaxSeenSeconds"/>, on the ground or climbing out; each callsign once.</summary>
    public static List<LiveAircraft> Candidates(IEnumerable<LiveAircraft> aircraft) =>
        aircraft.Where(a => IsAirlineCallsign(a.Callsign) && a.SeenSeconds <= MaxSeenSeconds
                            && (a.OnGround || (a.AltitudeFt < JustDepartedMaxFt && a.ClimbFpm >= MinClimbFpm)))
            .GroupBy(a => a.Callsign).Select(g => g.OrderBy(a => a.SeenSeconds).First()).ToList();

    /// <summary>The aircraft that could be arriving now, before their routes are known: airline callsigns heard within
    /// <see cref="MaxSeenSeconds"/>, on the ground or low and not climbing; each callsign once.</summary>
    public static List<LiveAircraft> ArrivalCandidates(IEnumerable<LiveAircraft> aircraft) =>
        aircraft.Where(a => IsAirlineCallsign(a.Callsign) && a.SeenSeconds <= MaxSeenSeconds
                            && (a.OnGround || (a.AltitudeFt < LandingMaxFt && a.ClimbFpm < MinClimbFpm)))
            .GroupBy(a => a.Callsign).Select(g => g.OrderBy(a => a.SeenSeconds).First()).ToList();

    /// <summary>The flights arriving at <paramref name="airport"/> now: the candidates whose route ends there (and does
    /// not start there), landing first, then taxiing in, then just on the stand.</summary>
    public static List<LiveDeparture> Arrivals(IEnumerable<LiveAircraft> candidates, Func<string, LiveRoute?> routeOf, string airport)
    {
        string here = airport.Trim().ToUpperInvariant();
        var list = new List<LiveDeparture>();
        foreach (var a in candidates)
        {
            if (routeOf(a.Callsign) is not { } r || r.Destination != here || r.Origin == here) continue;
            var phase = !a.OnGround ? LivePhase.Landing : a.GroundSpeedKt >= TaxiMinKt ? LivePhase.TaxiingIn : LivePhase.Arrived;
            list.Add(new LiveDeparture(a.Callsign, a.Type, a.Registration, r.Airline, r.Origin, r.Destination, phase));
        }
        return list.OrderBy(d => d.Phase).ThenBy(d => d.Callsign, StringComparer.Ordinal).ToList();
    }

    /// <summary>The flights leaving <paramref name="airport"/> now: the candidates whose route starts there (and does
    /// not end there), taxiing first, then at the stand, then just departed.</summary>
    public static List<LiveDeparture> Departures(IEnumerable<LiveAircraft> candidates, Func<string, LiveRoute?> routeOf, string airport)
    {
        string here = airport.Trim().ToUpperInvariant();
        var list = new List<LiveDeparture>();
        foreach (var a in candidates)
        {
            if (routeOf(a.Callsign) is not { } r || r.Origin != here || r.Destination == here) continue;
            var phase = !a.OnGround ? LivePhase.JustDeparted : a.GroundSpeedKt >= TaxiMinKt ? LivePhase.Taxiing : LivePhase.AtStand;
            list.Add(new LiveDeparture(a.Callsign, a.Type, a.Registration, r.Airline, r.Origin, r.Destination, phase));
        }
        return list.OrderBy(d => d.Phase).ThenBy(d => d.Callsign, StringComparer.Ordinal).ToList();
    }

    public static string PhaseWords(LivePhase p) => p switch
    {
        LivePhase.Taxiing => "taxiing",
        LivePhase.AtStand => "at the stand",
        LivePhase.JustDeparted => "just departed",
        LivePhase.Landing => "landing",
        LivePhase.TaxiingIn => "taxiing in",
        _ => "just arrived at the stand",
    };

    /// <summary>"AAL109, American Airlines, Boeing 777-200, taxiing" — the airline and type only when known.</summary>
    public static string Describe(LiveDeparture d, Func<string, string> typeName) =>
        d.Callsign + (d.Airline.Length > 0 ? ", " + d.Airline : "") + (d.Type.Length > 0 ? ", " + typeName(d.Type) : "") + ", " + PhaseWords(d.Phase);

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static double Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;

    /// <summary>adsb.lol's point query, with invariant number formatting.</summary>
    public static string PointUrl(double lat, double lon, int radiusNm) =>
        string.Create(CultureInfo.InvariantCulture, $"https://api.adsb.lol/v2/point/{lat:0.####}/{lon:0.####}/{radiusNm}");
}
