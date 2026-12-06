using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>One step climb of the plan worth telling the pilot about.</summary>
/// <param name="Key">What it is remembered by, so it is sent once ("GOTNA/380").</param>
/// <param name="Ident">The waypoint the climb starts at.</param>
/// <param name="ToFt">The level climbed to, feet.</param>
/// <param name="ToGoNm">The waypoint's distance from the destination.</param>
/// <param name="HeldMinutes">How long the plan stays at the new level; 0 when the plan gives no times.</param>
public sealed record FsaStepClimbPoint(string Key, string Ident, double Lat, double Lon, int ToFt, double ToGoNm, int HeldMinutes);

/// <summary>
/// Pure: the step climbs of a SimBrief plan that are worth an ACARS message, and when one is due.
/// <para>
/// SimBrief's levels are not all real step climbs: across some boundaries it plans a descent and a climb back
/// (flight level 360, down to 230, up to 360 again). So a climb counts only when it takes the flight HIGHER than it
/// has been at any point of the cruise so far, by 1,000 to 6,000 feet, and the plan then stays up there for a while
/// (20 minutes, or 120 miles when the plan gives no times). A climb back to a level already flown, a short hop, and
/// every descent are left alone.
/// </para>
/// </summary>
public static class FsaStepClimb
{
    public const int MinStepFt = 1000, MaxStepFt = 6000, MinHeldMinutes = 20;
    public const double MinHeldNm = 120;
    /// <summary>The message comes this far before the waypoint, and is given up when the waypoint is this far behind.</summary>
    public const double LeadNm = 40, MissedNm = 60;
    /// <summary>A level change under this is not one (the plan's altitudes at two waypoints of one level).</summary>
    private const int SameLevelFt = 400;

    /// <summary>The step climbs worth a message, in the order they come.</summary>
    public static List<FsaStepClimbPoint> Find(IReadOnlyList<FsaNavFix> navlog, double destLat, double destLon)
    {
        var found = new List<FsaStepClimbPoint>();
        int first = -1, last = -1;
        for (int i = 0; i < navlog.Count; i++)
            if (navlog[i].Stage == "CRZ" && navlog[i].AltitudeFt > 0) { if (first < 0) first = i; last = i; }
        if (first < 0 || last <= first) return found;
        int highest = navlog[first].AltitudeFt;
        for (int i = first + 1; i <= last; i++)
        {
            int before = navlog[i - 1].AltitudeFt, here = navlog[i].AltitudeFt;
            if (here <= 0 || before <= 0) continue;
            if (here <= before + SameLevelFt) { highest = Math.Max(highest, here); continue; }
            // the climb may run over more than one waypoint: its top is where the plan stops going up
            int top = i;
            while (top < last && navlog[top + 1].AltitudeFt > navlog[top].AltitudeFt + SameLevelFt) top++;
            int to = navlog[top].AltitudeFt;
            int rise = to - highest;
            var start = navlog[i - 1];
            if (rise >= MinStepFt && rise <= MaxStepFt && Held(navlog, top, to, out int minutes))
                found.Add(new FsaStepClimbPoint($"{start.Ident}/{to / 100}", start.Ident, start.Lat, start.Lon, to,
                    FsaFuelCheck.Nm(start.Lat, start.Lon, destLat, destLon), minutes));
            highest = Math.Max(highest, to);
            i = top;
        }
        return found;
    }

    /// <summary>Whether the plan stays at the level long enough after reaching it at <paramref name="top"/>.</summary>
    private static bool Held(IReadOnlyList<FsaNavFix> navlog, int top, int level, out int minutes)
    {
        minutes = 0;
        double nm = 0;
        int end = top;
        for (int k = top + 1; k < navlog.Count; k++)
        {
            // the waypoint the plan is lower at: it left the level somewhere on the way there, so that leg does not count
            if (navlog[k].AltitudeFt < level - SameLevelFt) break;
            nm += FsaFuelCheck.Nm(navlog[k - 1].Lat, navlog[k - 1].Lon, navlog[k].Lat, navlog[k].Lon);
            end = k;
        }
        int elapsed = navlog[end].ElapsedMinutes - navlog[top].ElapsedMinutes;
        bool timed = navlog[top].ElapsedMinutes > 0 && navlog[end].ElapsedMinutes > 0;
        if (timed) { minutes = Math.Max(0, elapsed); return elapsed >= MinHeldMinutes; }
        return nm >= MinHeldNm;
    }

    /// <summary>What to do about the next step climb not yet dealt with.</summary>
    /// <param name="Point">The step climb; null when none is due.</param>
    /// <param name="Send">Send the message. False: only remember it as dealt with (already at the level, or long past it).</param>
    public sealed record Decision(FsaStepClimbPoint? Point, bool Send);

    /// <summary>
    /// The step climb due now. One is due from <see cref="LeadNm"/> before its waypoint. The aircraft's place on the
    /// route is its distance from the destination, as the fuel checks use, so it still works off the planned route.
    /// </summary>
    /// <param name="toGoNm">The aircraft's distance from the destination.</param>
    /// <param name="pressureAltitudeFt">The aircraft's pressure altitude.</param>
    public static Decision Due(IReadOnlyList<FsaStepClimbPoint> points, ICollection<string> dealtWith, double toGoNm, double pressureAltitudeFt)
    {
        foreach (var p in points)
        {
            if (dealtWith.Contains(p.Key)) continue;
            if (toGoNm > p.ToGoNm + LeadNm) return new Decision(null, false);   // not there yet, and the later ones are further on
            // already at the new level or above it, or the waypoint is well behind (a restart, a shortcut): nothing to say
            bool there = pressureAltitudeFt >= p.ToFt - 500;
            bool past = toGoNm < p.ToGoNm - MissedNm;
            return new Decision(p, !there && !past);
        }
        return new Decision(null, false);
    }

    public static string Level(int ft) => ft >= 10000 ? $"flight level {ft / 100}" : $"{ft.ToString("N0", CultureInfo.InvariantCulture)} feet";

    /// <summary>The message.</summary>
    /// <param name="aheadNm">How far ahead the waypoint is; about 0 when it is here, negative when it is behind.</param>
    /// <param name="withAtc">The pilot flies with ATC (VATSIM or SayIntentions).</param>
    public static List<string> Lines(FsaStepClimbPoint p, double aheadNm, double pressureAltitudeFt, bool withAtc)
    {
        bool behind = aheadNm <= -5, here = !behind && aheadNm < 5;
        string where = behind ? $"at {p.Ident}, about {Math.Round(-aheadNm / 5) * 5:0} nautical miles behind you"
            : here ? $"at {p.Ident}, where you are now"
            : $"at {p.Ident}, about {Math.Round(aheadNm / 5) * 5:0} nautical miles ahead";
        int nowFt = (int)(Math.Round(pressureAltitudeFt / 500) * 500);
        var l = new List<string>
        {
            behind ? $"Step climb due: your plan climbed to {Level(p.ToFt)} {where}." : $"Step climb ahead: your plan climbs to {Level(p.ToFt)} {where}.",
            $"You are at {Level(nowFt)}.",
        };
        if (p.HeldMinutes > 0) l.Add($"The plan stays at {Level(p.ToFt)} for about {Duration(p.HeldMinutes)}.");
        l.Add(withAtc ? $"Ask ATC for {Level(p.ToFt)} first, and climb when cleared."
                      : behind || here ? $"Climb to {Level(p.ToFt)} now."
                      : $"Climb to {Level(p.ToFt)} when you reach {p.Ident}.");
        l.Add("If the aircraft is too heavy to climb yet, stay level: the plan is a guide.");
        return l;
    }

    private static string Duration(int minutes) =>
        minutes < 60 ? $"{minutes} minutes" : minutes % 60 == 0 ? $"{minutes / 60} hour{(minutes / 60 == 1 ? "" : "s")}"
            : $"{minutes / 60} hour{(minutes / 60 == 1 ? "" : "s")} {minutes % 60} minutes";
}
