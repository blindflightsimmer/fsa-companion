using System.Globalization;
using System.Text.Json;

namespace FsaCompanion.Services;

/// <summary>How busy an airport's arrivals are, by arrivals an hour: quiet to 7, moderate to 17, busy to 29, very
/// busy to 41, saturated from 42. Unknown when the landing is too far ahead to count.</summary>
public enum VatsimTrafficLevel { Unknown, Quiet, Moderate, Busy, VeryBusy, Saturated }

/// <summary>
/// The arrivals expected at an airport around a landing time. <see cref="AtLanding"/> is the arrivals in the hour
/// around the landing (so also arrivals an hour); null with <see cref="Level"/> Unknown when the landing is too far
/// ahead. <see cref="NextHour"/> and <see cref="NowLevel"/> are the hour from now, always given.
/// <see cref="Words"/> is the line about the landing time, <see cref="NowWords"/> the line about right now.
/// </summary>
public sealed record VatsimArrivalOutlook(VatsimTrafficLevel Level, int? AtLanding, int NextHour, VatsimTrafficLevel NowLevel, string Words, string NowWords);

/// <summary>
/// Pure: how busy an airport will be when a flight lands, from VATSIM's live feed. Every pilot filed to the airport
/// is given a landing time: airborne, from the distance to go and the ground speed; still on the ground at the other
/// end, from the distance and the filed speed; prefiled and due off soon, from the filed times, counted as half an
/// aircraft (half of them never fly). Good for about two and a half hours ahead: beyond that most of the traffic that
/// will be there has not filed yet, so nothing is claimed.
/// </summary>
public static class VatsimArrivalForecast
{
    /// <summary>Beyond this far ahead the landing-time traffic is not counted.</summary>
    public static readonly TimeSpan Horizon = TimeSpan.FromMinutes(150);
    public const string TooFarAhead = "Your landing is too far ahead to count the traffic yet; this is checked again in flight.";
    private const int OnGroundKts = 50;
    private const double AtAirportNm = 5;

    /// <summary>The feed's own time ("general.update_timestamp"); null when it carries none.</summary>
    public static DateTime? FeedTime(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty("general", out var g) && g.ValueKind == JsonValueKind.Object
        && Str(g, "update_timestamp") is { } s && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) ? t : null;

    /// <summary>
    /// The landing time worked out for each aircraft filed to the airport, with its weight (1 connected, a half
    /// prefiled). Left out: one already on the ground there (under 50 knots within 5 nautical miles), one with no
    /// position, and <paramref name="ownCallsign"/>.
    /// On the ground elsewhere: now + 15 minutes + distance at the filed speed (250 to 500 knots, 440 when none is
    /// filed) + 10 minutes. Airborne: the distance (7 percent more beyond 300 nautical miles, for the route) at the
    /// ground speed, never taken as under 250 knots (180 inside 40 nautical miles), + 8 minutes (3 inside 40).
    /// Prefiled: the filed departure time (today or tomorrow) + 15 minutes + the filed flight time, only when the
    /// departure is from 30 minutes ago to 180 ahead, the plan was filed or changed under 2 hours ago, and the flight
    /// time is over nothing and at most 20 hours.
    /// </summary>
    public static List<(DateTime etaUtc, double weight)> Etas(JsonElement root, string icao, (double lat, double lon) airport, DateTime nowUtc, string? ownCallsign = null)
    {
        var etas = new List<(DateTime, double)>();
        foreach (var p in Items(root, "pilots"))
        {
            if (!Plan(p, out var fp) || !Same(Str(fp, "arrival"), icao)) continue;
            if (ownCallsign != null && Same(Str(p, "callsign"), ownCallsign)) continue;
            if (Num(p, "latitude") is not { } lat || Num(p, "longitude") is not { } lon) continue;
            double nm = FsaFuelCheck.Nm(lat, lon, airport.lat, airport.lon);
            double gs = Num(p, "groundspeed") ?? 0;
            double minutes;
            if (gs < OnGroundKts)
            {
                if (nm <= AtAirportNm) continue;   // landed
                double tas = Num(fp, "cruise_tas") is { } filed && filed > 0 ? Math.Clamp(filed, 250, 500) : 440;
                minutes = 15 + nm / tas * 60 + 10;
            }
            else
            {
                bool close = nm <= 40;
                minutes = nm * (nm > 300 ? 1.07 : 1) / Math.Max(gs, close ? 180 : 250) * 60 + (close ? 3 : 8);
            }
            etas.Add((nowUtc.AddMinutes(minutes), 1));
        }
        foreach (var p in Items(root, "prefiles"))
        {
            if (!Plan(p, out var fp) || !Same(Str(fp, "arrival"), icao)) continue;
            if (ownCallsign != null && Same(Str(p, "callsign"), ownCallsign)) continue;
            if (PrefileDeparture(p, fp, nowUtc, -30, 180) is not { } off) continue;
            if (Hhmm(Str(fp, "enroute_time")) is not { } enroute || enroute <= TimeSpan.Zero || enroute > TimeSpan.FromHours(20)) continue;
            etas.Add((off.AddMinutes(15) + enroute, 0.5));
        }
        return etas;
    }

    /// <summary>
    /// The outlook for landing at <paramref name="landingUtc"/>. Null when the airport's position is not known.
    /// "Now" is the feed's own time unless <paramref name="nowUtc"/> is given. A landing time already past counts
    /// as now.
    /// </summary>
    public static VatsimArrivalOutlook? Forecast(JsonElement root, string icao, DateTime landingUtc, Func<string, (double lat, double lon)?> airportAt,
        DateTime? nowUtc = null, string? ownCallsign = null)
    {
        icao = icao.Trim().ToUpperInvariant();
        if (airportAt(icao) is not { } airport) return null;
        DateTime now = nowUtc ?? FeedTime(root) ?? DateTime.UtcNow;
        var etas = Etas(root, icao, airport, now, ownCallsign);
        int nextHour = Whole(etas.Where(e => e.etaUtc >= now && e.etaUtc <= now.AddMinutes(60)).Sum(e => e.weight));
        var nowLevel = LevelOf(nextHour);
        string nowWords = nowLevel == VatsimTrafficLevel.Quiet
            ? $"Right now it is quiet: {Arrivals(nextHour)} due in the next hour."
            : $"Right now about {nextHour} arrivals an hour: {LevelWords(nowLevel)}.";
        if (landingUtc - now > Horizon) return new VatsimArrivalOutlook(VatsimTrafficLevel.Unknown, null, nextHour, nowLevel, TooFarAhead, nowWords);
        DateTime t = landingUtc < now ? now : landingUtc;
        int around = Whole(etas.Where(e => e.etaUtc >= t.AddMinutes(-30) && e.etaUtc <= t.AddMinutes(30)).Sum(e => e.weight));
        var level = LevelOf(around);
        string words = level == VatsimTrafficLevel.Quiet
            ? $"Quiet: {Arrivals(around)} due around your landing time."
            : $"About {around} arrivals an hour around your landing time: {LevelWords(level)}.";
        return new VatsimArrivalOutlook(level, around, nextHour, nowLevel, words, nowWords);
    }

    /// <summary>The level for a number of arrivals an hour.</summary>
    public static VatsimTrafficLevel LevelOf(int arrivalsAnHour) => arrivalsAnHour switch
    {
        < 8 => VatsimTrafficLevel.Quiet, < 18 => VatsimTrafficLevel.Moderate, < 30 => VatsimTrafficLevel.Busy,
        < 42 => VatsimTrafficLevel.VeryBusy, _ => VatsimTrafficLevel.Saturated,
    };

    /// <summary>"quiet", "moderate", "busy", "very busy", "saturated"; "not known" for Unknown.</summary>
    public static string LevelWords(VatsimTrafficLevel level) => level switch
    {
        VatsimTrafficLevel.Quiet => "quiet", VatsimTrafficLevel.Moderate => "moderate", VatsimTrafficLevel.Busy => "busy",
        VatsimTrafficLevel.VeryBusy => "very busy", VatsimTrafficLevel.Saturated => "saturated", _ => "not known",
    };

    /// <summary>
    /// The aircraft waiting to leave an airport: pilots within 5 nautical miles of it under 50 knots with a plan from
    /// it, and at half weight the prefiled plans from it due off within the next 45 minutes (filed or changed under 2
    /// hours ago). Null when the airport's position is not known.
    /// </summary>
    public static int? DepartureQueue(JsonElement root, string icao, Func<string, (double lat, double lon)?> airportAt, DateTime? nowUtc = null, string? ownCallsign = null)
    {
        icao = icao.Trim().ToUpperInvariant();
        if (airportAt(icao) is not { } airport) return null;
        DateTime now = nowUtc ?? FeedTime(root) ?? DateTime.UtcNow;
        double count = 0;
        foreach (var p in Items(root, "pilots"))
        {
            if (!Plan(p, out var fp) || !Same(Str(fp, "departure"), icao)) continue;
            if (ownCallsign != null && Same(Str(p, "callsign"), ownCallsign)) continue;
            if ((Num(p, "groundspeed") ?? 0) >= OnGroundKts || Num(p, "latitude") is not { } lat || Num(p, "longitude") is not { } lon) continue;
            if (FsaFuelCheck.Nm(lat, lon, airport.lat, airport.lon) <= AtAirportNm) count++;
        }
        foreach (var p in Items(root, "prefiles"))
        {
            if (!Plan(p, out var fp) || !Same(Str(fp, "departure"), icao)) continue;
            if (ownCallsign != null && Same(Str(p, "callsign"), ownCallsign)) continue;
            if (PrefileDeparture(p, fp, now, 0, 45) != null) count += 0.5;
        }
        return Whole(count);
    }

    /// <summary>"12 aircraft on the ground waiting to depart."</summary>
    public static string QueueWords(int waiting) =>
        waiting <= 0 ? "No aircraft on the ground waiting to depart." : $"{waiting} aircraft on the ground waiting to depart.";

    private static string Arrivals(int n) => n == 0 ? "no arrivals" : n == 1 ? "1 arrival" : $"{n} arrivals";

    private static int Whole(double weighted) => (int)Math.Round(weighted, MidpointRounding.AwayFromZero);

    /// <summary>A prefiled plan's departure time, when the plan is fresh (under 2 hours) and the time, taken on the
    /// day that puts it nearest now, is within the minutes given; else null.</summary>
    private static DateTime? PrefileDeparture(JsonElement prefile, JsonElement plan, DateTime nowUtc, int fromMinutes, int toMinutes)
    {
        if (Str(prefile, "last_updated") is not { } s
            || !DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var updated)
            || nowUtc - updated >= TimeSpan.FromHours(2)) return null;
        if (Hhmm(Str(plan, "deptime")) is not { } time || time >= TimeSpan.FromHours(24)) return null;
        foreach (int day in new[] { 0, 1, -1 })
        {
            DateTime off = nowUtc.Date.AddDays(day) + time;
            double ahead = (off - nowUtc).TotalMinutes;
            if (ahead >= fromMinutes && ahead <= toMinutes) return off;
        }
        return null;
    }

    /// <summary>"0130" is an hour and a half; null when it is not four digits with minutes under 60.</summary>
    internal static TimeSpan? Hhmm(string? s)
    {
        s = s?.Trim();
        if (s is not { Length: 4 } || !s.All(char.IsAsciiDigit)) return null;
        int h = int.Parse(s[..2], CultureInfo.InvariantCulture), m = int.Parse(s[2..], CultureInfo.InvariantCulture);
        return m < 60 ? new TimeSpan(h, m, 0) : null;
    }

    private static IEnumerable<JsonElement> Items(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array
            ? a.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object) : Enumerable.Empty<JsonElement>();

    private static bool Plan(JsonElement e, out JsonElement plan) => e.TryGetProperty("flight_plan", out plan) && plan.ValueKind == JsonValueKind.Object;

    private static bool Same(string? a, string b) => a != null && a.Trim().Equals(b, StringComparison.OrdinalIgnoreCase);

    private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>A number, written as one or as text (the feed writes the filed speed as "450").</summary>
    private static double? Num(JsonElement e, string name) =>
        !e.TryGetProperty(name, out var v) ? null
        : v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) ? d
        : v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double t) ? t : null;
}
