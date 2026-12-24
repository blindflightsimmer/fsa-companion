using System.Globalization;
using System.Text.RegularExpressions;

namespace FsaCompanion.Services;

/// <summary>The oceanic part of a SimBrief plan: the first oceanic control area entered, the entry and exit points,
/// the reporting points between them (entry and exit included), the North Atlantic track letter (null on a random
/// route), and the planned level and Mach at entry.</summary>
public sealed record FsaOceanicLeg(string Unit, string Fir, FsaNavFix Entry, FsaNavFix Exit, List<FsaNavFix> Points, string? Track,
    int LevelFt, double Mach, bool NeedsRcl)
{
    /// <summary>Every oceanic unit on the leg, in order: Shanwick, then Reykjavik.</summary>
    public IReadOnlyList<string> UnitsInOrder { get; init; } = Array.Empty<string>();
    /// <summary>The unit each of <see cref="Points"/> is reported to.</summary>
    public IReadOnlyList<string> PointUnits { get; init; } = Array.Empty<string>();
    public string UnitAt(int point) => point >= 0 && point < PointUnits.Count ? PointUnits[point] : Unit;
}

/// <summary>
/// Pure: the oceanic crossing, as VATSIM's oceanic units (Gander and Shanwick) run it since 4 December 2024. There is
/// no oceanic clearance any more: a pilot sends a request for the oceanic profile (an "RCL") in natTrak
/// (nattrak.vatsim.net) 30 to 90 minutes before the entry point, receives "RCL received, continue to monitor natTrak
/// until entering the OCA", and on entering calls the oceanic controller for a SELCAL check. Position reports are made
/// at each reporting point (or every 10 degrees of longitude) unless the aircraft has datalink position reporting
/// (ADS-C). SayIntentions runs its own oceanic controller, so with it the pilot follows what it asks; flying offline,
/// these are reminders only. Sources: VATSIM's announcement of 7 December 2024 (blog.vatsim.net/?p=404) and the
/// Gander Oceanic knowledge base (natTrak, position reports, SLOP, contingencies), read 3 December 2026.
/// </summary>
public static class FsaOceanic
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The oceanic control areas: flight information region code → the unit's radio name.</summary>
    public static readonly IReadOnlyDictionary<string, string> Units = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["EGGX"] = "Shanwick", ["CZQX"] = "Gander", ["CZQO"] = "Gander", ["BIRD"] = "Reykjavik", ["BGGL"] = "Sondrestrom",
        ["LPPO"] = "Santa Maria", ["KZWY"] = "New York", ["ENOB"] = "Bodo",
    };

    /// <summary>Where natTrak takes the request: Gander and Shanwick.</summary>
    private static readonly HashSet<string> RclUnits = new(StringComparer.OrdinalIgnoreCase) { "EGGX", "CZQX", "CZQO" };

    public const int RclEarliestMinutes = 90, RclLatestMinutes = 30, RclRefusedMinutes = 15, RclRemindMinutes = 75;
    public const int EntryRemindMinutes = 10, ExitRemindMinutes = 5;

    /// <summary>The plan's oceanic leg, or null when the route crosses no oceanic control area. Reykjavik and
    /// Sondrestrom only count with another oceanic area on the route (both are domestic airspace too: a flight to
    /// Iceland or Greenland is not an ocean crossing).</summary>
    public static FsaOceanicLeg? Find(IReadOnlyList<FsaNavFix> navlog, string route = "")
    {
        bool Oceanic(FsaNavFix f) => Units.ContainsKey(f.Fir);
        int first = -1, last = -1;
        for (int i = 0; i < navlog.Count; i++)
            if (Oceanic(navlog[i])) { if (first < 0) first = i; last = i; }
        if (first < 0) return null;
        var firs = navlog.Skip(first).Take(last - first + 1).Select(f => f.Fir).Where(Units.ContainsKey).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (firs.All(f => f is "BIRD" or "BGGL") && firs.Count > 0 && !navlog.Skip(first).Take(last - first + 1).Any(IsCoordinate)) return null;
        // the boundary point: a named waypoint just before the first coordinate inside, or the first fix itself when named
        int entry = IsCoordinate(navlog[first]) && first > 0 ? first - 1 : first;
        int exit = IsCoordinate(navlog[last]) && last + 1 < navlog.Count ? last + 1 : last;
        if (exit <= entry) return null;
        var points = navlog.Skip(entry).Take(exit - entry + 1).Where(f => f.Ident is not ("TOC" or "TOD")).ToList();
        var viaTrack = navlog.Skip(entry).Take(exit - entry + 1).Select(f => Regex.Match(f.Via, @"^NAT([A-Z])$")).FirstOrDefault(m => m.Success);
        var routeTrack = Regex.Match(route.ToUpperInvariant(), @"\bNAT([A-Z])\b");
        string? track = viaTrack?.Groups[1].Value ?? (routeTrack.Success ? routeTrack.Groups[1].Value : null);
        var at = navlog[first];
        // the area entered first: the leg out to the first oceanic waypoint can cross a whole one before that waypoint's own
        // (GOMUP to 62 north 20 west: Shanwick to 61 north, then Reykjavik; SimBrief puts GOMUP itself in Scottish airspace)
        string fir = (entry < first ? at.FirsEntered.Select(x => x.Fir).FirstOrDefault(Units.ContainsKey) : null) ?? firs[0];
        var order = new List<string> { UnitOf(fir, navlog[entry].Lat) };
        void Meet(string f, double lat)
        {
            if (Units.ContainsKey(f) && UnitOf(f, lat) is var u && !order[^1].Equals(u, StringComparison.Ordinal)) order.Add(u);
        }
        var pointUnits = new List<string>();
        for (int i = entry; i <= exit; i++)
        {
            if (i > entry)
            {
                foreach (var x in navlog[i].FirsEntered) Meet(x.Fir, x.Lat);
                Meet(navlog[i].Fir, navlog[i].Lat);
            }
            // a waypoint on the boundary is reported to the unit being entered
            if (i > entry && i + 1 < navlog.Count)
                foreach (var x in navlog[i + 1].FirsEntered.Where(x => FsaFuelCheck.Nm(x.Lat, x.Lon, navlog[i].Lat, navlog[i].Lon) < 5)) Meet(x.Fir, x.Lat);
            if (navlog[i].Ident is not ("TOC" or "TOD")) pointUnits.Add(order[^1]);
        }
        return new FsaOceanicLeg(order[0], fir.ToUpperInvariant(), navlog[entry], navlog[exit], points, track, at.AltitudeFt,
            at.Mach > 0 ? at.Mach : navlog[entry].Mach, RclUnits.Contains(fir)) { UnitsInOrder = order, PointUnits = pointUnits };
    }

    /// <summary>The unit that works a region at oceanic levels. Over Greenland (BGGL) Sondrestrom has only the lower
    /// airspace: Reykjavik has the upper north of 63 and a half north, Gander the upper south of it.</summary>
    private static string UnitOf(string fir, double lat) =>
        fir.Equals("BGGL", StringComparison.OrdinalIgnoreCase) ? (lat >= 63.5 ? "Reykjavik" : "Gander") : Units[fir];

    /// <summary>A waypoint given as coordinates (5420N, 54N020W, N54W020…) rather than by name.</summary>
    public static bool IsCoordinate(FsaNavFix f) => Regex.IsMatch(f.Ident, @"\d{2}") && Regex.IsMatch(f.Ident, @"[NS]") && !Regex.IsMatch(f.Ident, @"^[A-Z]{3,5}$");

    /// <summary>A waypoint as spoken: its name, or for coordinates "54 north 20 west" (with minutes when not whole).</summary>
    public static string Name(FsaNavFix f)
    {
        if (!IsCoordinate(f)) return f.Ident;
        static string Part(double v, string pos, string neg)
        {
            double a = Math.Abs(v);
            int d = (int)Math.Floor(a + 1e-6);
            int m = (int)Math.Round((a - d) * 60);
            if (m == 60) { d++; m = 0; }
            return (m == 0 ? d.ToString(Inv) : $"{d} {m:00}") + " " + (v >= 0 ? pos : neg);
        }
        return Part(f.Lat, "north", "south") + " " + Part(f.Lon, "east", "west");
    }

    private static string Clock(DateTime utc) => utc.ToString("HH:mm", Inv) + " UTC";
    private static string Mach(double m) => m > 0 ? "Mach " + m.ToString("0.00", Inv).TrimStart('0') : "";
    private static string MachCode(double m) => m > 0 ? ((int)Math.Round(m * 100)).ToString("000", Inv) : "";
    private static string Fl(int ft) => ft > 0 ? $"flight level {Math.Round(ft / 100.0):0}" : "";

    private static string Route(FsaOceanicLeg leg) =>
        leg.Track != null ? $"North Atlantic track {FsaAcars.Phonetic(leg.Track)}" : "a random route";

    /// <summary>The oceanic plan, with the departure package: the crossing, and what to do on the pilot's network.</summary>
    public static List<string> PlanLines(FsaOceanicLeg leg, string? network, DateTime? entryUtc, string callsign, DateTime todayUtc)
    {
        var l = new List<string>
        {
            $"This flight crosses the ocean: {(leg.UnitsInOrder.Count > 1 ? string.Join(", then ", leg.UnitsInOrder) : leg.Unit)} oceanic, by {Route(leg)}.",
            $"Oceanic entry at {Name(leg.Entry)}" + (entryUtc is { } e ? $", planned {Clock(e)}" : "") + $"; exit at {Name(leg.Exit)}.",
            "Oceanic waypoints: " + string.Join(", ", leg.Points.Select(Name)) + ".",
        };
        if (leg.LevelFt > 0 || leg.Mach > 0) l.Add("Planned at entry: " + string.Join(", ", new[] { Fl(leg.LevelFt), Mach(leg.Mach) }.Where(x => x.Length > 0)) + ".");
        l.AddRange(NetworkLines(leg, network, callsign, todayUtc));
        // only the promise that is kept: the request reminder comes for a unit that takes one, on a network that has one
        // (the entry and exit reminders simply arrive; saying now that they will tells the pilot nothing)
        if (leg.NeedsRcl && (network == FsaAtcNetwork.Vatsim || network == FsaAtcNetwork.SayIntentions))
            l.Add("You will be reminded when it is time to send the request.");
        return l;
    }

    private static List<string> NetworkLines(FsaOceanicLeg leg, string? network, string callsign, DateTime todayUtc)
    {
        var l = new List<string>();
        if (network == FsaAtcNetwork.Vatsim && leg.NeedsRcl)
        {
            l.Add("On VATSIM there is no oceanic clearance. Instead, send an oceanic request (RCL) in natTrak, at nattrak.vatsim.net, while connected, 30 to 90 minutes before the entry point.");
            l.Add($"natTrak asks for: your requested flight level and the highest you can accept, Mach {MachCode(leg.Mach)}, " +
                  (leg.Track != null ? $"track {leg.Track}" : "your random route, the waypoints above") +
                  $", the entry point {leg.Entry.Ident} and your time there, and the TMI (shown with the current tracks; usually the day of the year, {todayUtc.DayOfYear} today).");
            l.Add("The reply is \"RCL received, continue to monitor natTrak until entering the OCA\". It is not a clearance to change level, speed or route.");
        }
        else if (network == FsaAtcNetwork.SayIntentions)
            l.Add("With SayIntentions, follow its oceanic controller: it will ask for your entry point, time, level and Mach, as above.");
        else if (network == FsaAtcNetwork.Vatsim)
            l.Add($"On VATSIM, keep the filed route through {leg.Unit}; call the oceanic controller if one is online.");
        return l;
    }

    /// <summary>The reminder to send the oceanic request, about <see cref="RclRemindMinutes"/> before entry.</summary>
    public static List<string> RclLines(FsaOceanicLeg leg, string? network, int minutesToEntry, DateTime entryUtc, string callsign, DateTime todayUtc)
    {
        var l = new List<string> { $"Oceanic entry at {Name(leg.Entry)} in about {minutesToEntry} minutes, at {Clock(entryUtc)}." };
        if (network == FsaAtcNetwork.Vatsim)
        {
            if (minutesToEntry <= RclRefusedMinutes)
                l.Add("It is too late for natTrak, which refuses a request under 15 minutes before entry: call the oceanic controller by voice if one is online.");
            else
            {
                l.Add(minutesToEntry < RclLatestMinutes
                    ? "Send your oceanic request (RCL) in natTrak now: it should have gone 30 minutes before entry, and natTrak refuses it under 15."
                    : "Time to send your oceanic request (RCL) in natTrak, at nattrak.vatsim.net.");
                l.Add($"Callsign {callsign}, entry {leg.Entry.Ident} at {entryUtc.ToString("HHmm", Inv)}, {Fl(leg.LevelFt)}, Mach {MachCode(leg.Mach)}, " +
                      (leg.Track != null ? $"track {leg.Track}" : "random route " + string.Join(" ", leg.Points.Select(p => p.Ident))) +
                      $", TMI usually {todayUtc.DayOfYear}.");
            }
        }
        else if (network == FsaAtcNetwork.SayIntentions)
            l.Add("Request your oceanic clearance from SayIntentions now if it has not given you one.");
        return l;
    }

    /// <summary>The reminder just before entry: first contact, the squawk, position reports, the offset, the Mach.</summary>
    public static List<string> EntryLines(FsaOceanicLeg leg, string? network)
    {
        var l = new List<string> { $"Entering {leg.Unit} oceanic at {Name(leg.Entry)} in about {EntryRemindMinutes} minutes." };
        if (leg.UnitsInOrder.Count > 1) l.Add($"Later on the crossing you pass to {string.Join(", then ", leg.UnitsInOrder.Skip(1))}: change when your controller tells you.");
        if (network == FsaAtcNetwork.Vatsim)
        {
            l.Add($"On entry, call {leg.Unit} Radio, or the oceanic controller online, for a SELCAL check and your next frequency. Datalink log-on codes: CZQX for Gander, EGGX for Shanwick, NATX for the combined position.");
            l.Add("Keep your squawk for 10 minutes after entry, then squawk 2000.");
            l.Add("Report your position at each waypoint, or every 10 degrees of longitude, unless you report by datalink (ADS-C). FSA Companion sends each report ready to read as you pass the waypoint.");
        }
        else if (network == FsaAtcNetwork.SayIntentions)
            l.Add("Report your position at each oceanic waypoint as SayIntentions asks. FSA Companion sends each report ready to read as you pass the waypoint.");
        string mach = Mach(leg.Mach);
        l.Add($"Keep {(mach.Length > 0 ? mach : "your Mach")} and your level: a change needs a clearance.");
        l.Add("You may fly 1 or 2 miles right of the track centreline (the strategic lateral offset), never left, once past the entry point and until the exit.");
        l.Add("If you must leave your level or route without a clearance: turn at least 30 degrees off track and fly 5 miles offset, squawk 7700, and broadcast on 121.5.");
        return l;
    }

    /// <summary>A position report ready to read, as passing a reporting point: where, when, level, the next point and
    /// time, the one after.</summary>
    public static List<string> PositionReport(string unit, string callsign, FsaNavFix at, DateTime atUtc, double altitudeFt,
        FsaNavFix? next, DateTime? nextUtc, FsaNavFix? after)
    {
        string fl = Fl((int)(Math.Round(altitudeFt / 1000) * 1000));
        string text = $"{unit} Radio, {callsign}, position {Name(at)} at {atUtc.ToString("HHmm", Inv)}, {fl}"
                      + (next != null ? $", estimating {Name(next)} at {(nextUtc is { } n ? n.ToString("HHmm", Inv) : "time not known")}" : "")
                      + (after != null ? $", next {Name(after)}" : "") + ".";
        var l = new List<string> { $"Position report for {Name(at)}, passed at {Clock(atUtc)}:", text };
        if (next == null) l.Add("This was the last oceanic waypoint before the exit.");
        return l;
    }

    /// <summary>The reminder just before the exit point.</summary>
    public static List<string> ExitLines(FsaOceanicLeg leg, string? network)
    {
        var l = new List<string>
        {
            $"Leaving oceanic airspace at {Name(leg.Exit)} in about {ExitRemindMinutes} minutes.",
            "If you flew an offset, be back on the route centreline by the exit point.",
        };
        if (network == FsaAtcNetwork.Vatsim) l.Add("Contact the domestic controller as instructed; if you were given a fixed Mach, ask for normal speed.");
        else if (network == FsaAtcNetwork.SayIntentions) l.Add("SayIntentions will hand you to the domestic controller.");
        return l;
    }
}

/// <summary>Pure: whether the aircraft is past a waypoint of the oceanic leg: beyond the line through it square to the
/// route (the route onward from it, or into it for the last), and within 200 miles of it.</summary>
public static class FsaOceanicPass
{
    public static bool IsPast(IReadOnlyList<FsaNavFix> pts, int i, double lat, double lon)
    {
        var p = pts[i];
        if (FsaFuelCheck.Nm(lat, lon, p.Lat, p.Lon) > 200 && !(i + 1 < pts.Count && FsaFuelCheck.Nm(lat, lon, pts[i + 1].Lat, pts[i + 1].Lon) < FsaFuelCheck.Nm(p.Lat, p.Lon, pts[i + 1].Lat, pts[i + 1].Lon)))
            return false;
        // the route's direction at the point, on a flat projection about it
        var (ax, ay) = i + 1 < pts.Count ? Vec(p, pts[i + 1].Lat, pts[i + 1].Lon) : i > 0 ? Neg(Vec(p, pts[i - 1].Lat, pts[i - 1].Lon)) : (0, 0);
        var (bx, by) = Vec(p, lat, lon);
        return ax * bx + ay * by > 0;
    }

    private static (double x, double y) Vec(FsaNavFix from, double lat, double lon)
    {
        double dLon = ((lon - from.Lon + 540) % 360) - 180;
        return (dLon * Math.Cos(from.Lat * Math.PI / 180), lat - from.Lat);
    }

    private static (double, double) Neg((double x, double y) v) => (-v.x, -v.y);
}
