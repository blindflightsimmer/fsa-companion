using FsaCompanion.NavData;

namespace FsaCompanion.Services;

/// <summary>A VATSIM pilot from the live data feed: where they are and how fast they move.</summary>
public sealed record VatsimPilot(string Callsign, double Latitude, double Longitude, int AltitudeFt, int GroundSpeedKts,
    string AircraftType = "")
{
    /// <summary>The filed destination, from the flight plan; empty without one.</summary>
    public string Arrival { get; init; } = "";
}

/// <summary>A stand from VATSIM UK's stand system (UKCP): its real identifier, position, the largest aircraft it
/// takes and whether it is free. Status is "available", "occupied", "assigned", "unavailable" (blocked by a
/// neighbour) or "closed"; <see cref="Callsign"/> is whoever it is occupied by or assigned to.</summary>
public sealed record UkStand(string Identifier, double Latitude, double Longitude, char? CodeLetter, double? MaxWingspanM,
    string? Type, string Status, string? Callsign)
{
    /// <summary>The status given to a stand UKCP sent without one: not free.</summary>
    public const string UnknownStatus = "unknown";

    public bool Free => Status.Equals("available", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Why a stand is not free.</summary>
public sealed record StandBlock(string Reason, string? Callsign);

/// <summary>The stand chosen, and what it was checked against.</summary>
public sealed record StandPick(NavStand Stand, string? UkIdentifier);

/// <summary>
/// Picks a parking stand the aircraft fits and nobody is using. Pure: the stands come from the navigation
/// database, the traffic from VATSIM, so all of it is tested without a network or a sim.
/// <para>
/// FITS: the navdata radius holds half the span, with BA's 2 % tolerance (<c>ParkingSpot.FitToleranceFraction</c>:
/// navdata radii are round metre buckets that land just under the ICAO code they stand for). Where VATSIM UK knows
/// the stand, its aerodrome reference code and stated maximum span must take the aircraft too.
/// </para>
/// <para>
/// TAKEN — and every rule leans towards "taken", because suggesting a stand another pilot is sitting on is the one
/// mistake this must never make: a VATSIM pilot stopped (or pushing) on the ground near the airport blocks the stand
/// nearest them within its radius, EVERY stand whose centre is within <see cref="OccupiedMinMetres"/> (25 m) or three
/// quarters of that stand's radius of them — another simulator or another scenery can put a parked aircraft 10-20 m
/// from where ours draws the stand, and a navdata stand is often drawn three times (70, 70L, 70R) on one piece of
/// concrete — and every stand their wings would overhang (their type from the flight plan). VATSIM UK's own status,
/// where it covers the airport, blocks every stand it does not call available (occupied, assigned to someone else,
/// blocked by a neighbour, closed). The pilot's own aircraft is excluded only by its callsign, found by position
/// (<see cref="OwnCallsign"/>, 25 m on the ground), never by "anything near me".
/// </para>
/// <para>
/// CHOICE: for passengers a gate with a jetway, then any gate, then a ramp, then a cargo ramp; for cargo the
/// reverse at the ends; for a small aircraft (under 20 m) GA ramps first. Within one kind, stands reserved for
/// named airlines come after open ones, then the TIGHTEST fit (an A320 is not put on a heavy stand), and among
/// equally good stands a fixed shuffle seeded by the flight, so the pick is stable for one flight but two pilots
/// do not all get the first gate in the list.
/// </para>
/// </summary>
public static class StandPicker
{
    public const double FitToleranceFraction = 0.02;

    /// <summary>A VATSIM aircraft slower than this on the ground is parked (or pushing, which still holds the stand).</summary>
    public const int ParkedMaxGroundSpeedKts = 5;

    /// <summary>How far from the airport reference point traffic is considered.</summary>
    public const double AirportRadiusNm = 5;

    /// <summary>A parked VATSIM aircraft blocks every stand whose centre is at least this close.</summary>
    public const double OccupiedMinMetres = 25;

    /// <summary>On the ground, the VATSIM pilot this close to the sim's own aircraft is us (same simulator, same position).</summary>
    public const double OwnAircraftGroundMetres = 25;

    /// <summary>Half the wingspan assumed for a parked VATSIM aircraft whose type is not known (no flight plan, or a
    /// type not in <see cref="AircraftSizes"/>): a 65 m wide-body, so its neighbours are never offered on a guess.</summary>
    public const double UnknownTypeHalfSpanM = 32.5;

    /// <summary>Spans below this prefer GA ramps over gates.</summary>
    public const double SmallAircraftSpanM = 20;

    public static bool Fits(NavStand s, double? spanM) =>
        spanM is not double span || s.RadiusFt * 0.3048 * (1.0 + FitToleranceFraction) >= span / 2.0;

    /// <summary>Which stands are taken, and by whom. <paramref name="ownCallsign"/> is the pilot's VATSIM callsign
    /// when known: excluded, and a VATSIM UK stand assigned to it is the pilot's own, not someone else's.</summary>
    public static Dictionary<NavStand, StandBlock> Blocked(IReadOnlyList<NavStand> stands, Airport airport,
        IEnumerable<VatsimPilot>? pilots, IEnumerable<UkStand>? ukStands, string? ownCallsign)
    {
        var blocked = new Dictionary<NavStand, StandBlock>();
        foreach (var p in pilots ?? Enumerable.Empty<VatsimPilot>())
        {
            if (p.GroundSpeedKts > ParkedMaxGroundSpeedKts) continue;
            // a slow aircraft well above the field is holding or flying, not parked (generous: some clients send odd altitudes)
            if (p.AltitudeFt > airport.Altitude + 1000) continue;
            if (Metres(p.Latitude, p.Longitude, airport.Latitude, airport.Longitude) > AirportRadiusNm * 1852) continue;
            if (ownCallsign != null && p.Callsign.Equals(ownCallsign, StringComparison.OrdinalIgnoreCase)) continue;
            // the stand they are on first: an aircraft of unknown type is sized from it
            NavStand? nearest = null;
            double nearestM = double.MaxValue;
            foreach (var s in stands)
            {
                if (!s.HasPosition) continue;
                double m = Metres(p.Latitude, p.Longitude, s.Latitude, s.Longitude);
                if (m <= s.RadiusM && m < nearestM) { nearest = s; nearestM = m; }
            }
            // no flight plan, or a type not in the table: never "no wings at all" (that let the stand next to a
            // parked heavy be offered). Assume a wide aircraft, or one as wide as the stand it is on when that is wider.
            double theirHalfSpan = AircraftSizes.WingspanM(p.AircraftType) is double span
                ? span / 2.0
                : Math.Max(UnknownTypeHalfSpanM, nearest?.RadiusM ?? 0);
            foreach (var s in stands)
            {
                if (!s.HasPosition) continue;
                double m = Metres(p.Latitude, p.Longitude, s.Latitude, s.Longitude);
                // on it (allowing for another sim's or scenery's offset), or their wings overhang it
                if (m <= Math.Max(OccupiedMinMetres, s.RadiusM * 0.75) || m < s.RadiusM + theirHalfSpan - 3)
                    blocked.TryAdd(s, new StandBlock("occupied", p.Callsign));
            }
            if (nearest != null) blocked.TryAdd(nearest, new StandBlock("occupied", p.Callsign));
        }
        foreach (var u in ukStands ?? Enumerable.Empty<UkStand>())
        {
            if (u.Free) continue;
            if (ownCallsign != null && string.Equals(u.Callsign, ownCallsign, StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var s in stands)
                if (s.HasPosition && Metres(u.Latitude, u.Longitude, s.Latitude, s.Longitude) <= Math.Max(10, s.RadiusM * 0.75))
                    blocked.TryAdd(s, new StandBlock(u.Status.ToLowerInvariant(), u.Callsign));
        }
        return blocked;
    }

    /// <summary>The VATSIM UK stand at the same place as a navdata stand (within 15 m), or null.</summary>
    public static UkStand? UkStandAt(NavStand s, IEnumerable<UkStand>? ukStands) =>
        !s.HasPosition ? null : ukStands?.Select(u => (u, m: Metres(u.Latitude, u.Longitude, s.Latitude, s.Longitude)))
            .Where(x => x.m <= 15).OrderBy(x => x.m).Select(x => x.u).FirstOrDefault();

    /// <summary>The best free stand, or null when none fits. <paramref name="keep"/> is the stand already given to
    /// the pilot: while it still fits and is free it stays the answer, so a recheck never moves a pilot for nothing.</summary>
    public static StandPick? Pick(IReadOnlyList<NavStand> stands, double? spanM, bool cargo, string seed,
        IReadOnlyDictionary<NavStand, StandBlock> blocked, IReadOnlyList<UkStand>? ukStands, NavStand? keep = null)
    {
        bool Usable(NavStand s)
        {
            // IsParkable also refuses a stand with no position in the database: it cannot be checked against traffic
            if (!s.IsParkable || !Fits(s, spanM) || blocked.ContainsKey(s)) return false;
            if (UkStandAt(s, ukStands) is { } u && spanM is double span)
            {
                if (u.CodeLetter is char code && AircraftSizes.CodeLetter(span) > code) return false;
                if (u.MaxWingspanM is double max && max * (1.0 + FitToleranceFraction) < span) return false;
                if (span > 30 && u.Type != null && u.Type.Contains("BUSINESS", StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }

        if (keep != null && stands.Contains(keep) && Usable(keep)) return new StandPick(keep, UkStandAt(keep, ukStands)?.Identifier);
        double half = (spanM ?? 0) / 2.0;
        var best = stands.Where(Usable)
            .OrderBy(s => KindRank(s, spanM, cargo))
            .ThenBy(s => string.IsNullOrWhiteSpace(s.AirlineCodes) ? 0 : 1)
            .ThenBy(s => spanM == null ? 0 : Math.Floor((s.RadiusM - half) / 3.0))   // tightest fit, in 3 m steps
            .ThenBy(s => StableHash(seed + "|" + s.Identity))
            .FirstOrDefault();
        return best == null ? null : new StandPick(best, UkStandAt(best, ukStands)?.Identifier);
    }

    private static int KindRank(NavStand s, double? spanM, bool cargo)
    {
        if (spanM is double span && span < SmallAircraftSpanM)
            return s.IsGaRamp ? 0 : s.IsGate ? 1 : 2;
        if (cargo)
            return s.IsCargo ? 0 : s.IsGate && !s.HasJetway ? 1 : s.IsGaRamp ? 2 : 3;
        return s.IsGate && s.HasJetway ? 0 : s.IsGate ? 1 : s.IsGaRamp ? 2 : 3;
    }

    /// <summary>The stand the aircraft is standing on: within that stand's radius (plus 5 m), nearest first.</summary>
    public static NavStand? StandAt(IReadOnlyList<NavStand> stands, double lat, double lon) =>
        stands.Where(s => s.IsParkable)
            .Select(s => (s, m: Metres(lat, lon, s.Latitude, s.Longitude)))
            .Where(x => x.m <= x.s.RadiusM + 5).OrderBy(x => x.m).Select(x => x.s).FirstOrDefault();

    /// <summary>
    /// The pilot's own VATSIM connection, told by position (the FS Airlines flight number need not be the VATSIM
    /// callsign): the one pilot within 1 nm of the sim's aircraft, at a similar altitude when airborne. Two or more
    /// candidates (a busy apron) is not an answer, so nothing is excluded or assigned on a guess.
    /// <para>
    /// The VATSIM feed is 15-45 seconds old when it is read, so a moving aircraft's own position in it lags by about
    /// <see cref="FeedLagSeconds"/> of its ground speed: 1-5 nm at cruise, a few hundred metres taxiing. With
    /// <paramref name="groundSpeedKts"/> and <paramref name="destination"/> given, when nobody is within the close
    /// radius, the one pilot within that lag distance whose filed destination is <paramref name="destination"/> is
    /// taken instead (the filed destination is what stops a stranger on a busy apron being taken for us).
    /// </para>
    /// </summary>
    public static string? OwnCallsign(IEnumerable<VatsimPilot>? pilots, double lat, double lon, double altitudeFt, bool onGround,
        double airborneMetres = 1852, double groundSpeedKts = 0, string? destination = null) =>
        OwnCallsign(pilots, lat, lon, altitudeFt, onGround, out _, airborneMetres, groundSpeedKts, destination);

    /// <summary>
    /// As above; <paramref name="byLag"/> is true when the answer came from the feed-lag rule and not from position.
    /// That answer is a good guess, not a certainty, so it must never free a stand: the caller does not exclude that
    /// callsign from <see cref="Blocked"/> and does not take its VATSIM UK assignment for the pilot's own.
    /// <para>
    /// The lag rule only ever takes an aircraft that is MOVING, at roughly our own speed: we are moving (that is why
    /// there is a lag), so a stranger parked on a stand nearby with the same destination filed is never us.
    /// </para>
    /// </summary>
    public static string? OwnCallsign(IEnumerable<VatsimPilot>? pilots, double lat, double lon, double altitudeFt, bool onGround,
        out bool byLag, double airborneMetres = 1852, double groundSpeedKts = 0, string? destination = null)
    {
        byLag = false;
        var all = (pilots ?? Enumerable.Empty<VatsimPilot>()).ToList();
        bool AltOk(VatsimPilot p) => onGround || Math.Abs(p.AltitudeFt - altitudeFt) <= 1000;
        double close = onGround ? OwnAircraftGroundMetres : airborneMetres;
        var near = all.Where(p => Metres(p.Latitude, p.Longitude, lat, lon) <= close && AltOk(p)).Take(2).ToList();
        if (near.Count == 1) return near[0].Callsign;
        if (near.Count > 1 || string.IsNullOrEmpty(destination)) return null;
        double lag = LagMetres(groundSpeedKts);
        if (lag <= close) return null;
        var filed = all.Where(p => p.Arrival.Equals(destination, StringComparison.OrdinalIgnoreCase)
                                   && SpeedLikeOurs(p.GroundSpeedKts, groundSpeedKts)
                                   && Metres(p.Latitude, p.Longitude, lat, lon) <= lag && AltOk(p)).Take(2).ToList();
        if (filed.Count != 1) return null;
        byLag = true;
        return filed[0].Callsign;
    }

    /// <summary>Whether a feed ground speed can be ours a minute ago: above the parked limit (a parked aircraft is
    /// never taken for a moving one), and within 30 knots or half of our own speed, whichever is more.</summary>
    internal static bool SpeedLikeOurs(int theirKts, double ourKts) =>
        theirKts > ParkedMaxGroundSpeedKts && Math.Abs(theirKts - ourKts) <= Math.Max(30, ourKts * 0.5);

    /// <summary>How old, in seconds, the VATSIM position can be when it is compared (cache plus feed refresh).</summary>
    public const double FeedLagSeconds = 60;

    /// <summary>How far an aircraft moving at <paramref name="groundSpeedKts"/> covers in <see cref="FeedLagSeconds"/>.</summary>
    public static double LagMetres(double groundSpeedKts) => Math.Max(0, groundSpeedKts) * 1852.0 / 3600.0 * FeedLagSeconds;

    public static double Metres(double lat1, double lon1, double lat2, double lon2)
    {
        double r = Math.PI / 180;
        double dLat = (lat2 - lat1) * r, dLon = (lon2 - lon1) * r;
        double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(lat1 * r) * Math.Cos(lat2 * r) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 6371000 * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }

    /// <summary>FNV-1a: the same everywhere and on every run (string.GetHashCode is randomised per process).</summary>
    internal static uint StableHash(string s)
    {
        uint h = 2166136261;
        foreach (char c in s) { h ^= c; h *= 16777619; }
        return h;
    }
}
