namespace FsaCompanion.Services;

/// <summary>A guessed cruise: true airspeed (knots), Mach number (0 for a piston or turboprop), level (feet) and the
/// minutes to allow for climb and descent on top of the distance at cruise speed. No taxi time.</summary>
public sealed record FsaCruise(int TasKts, double Mach, int CruiseFt, int ClimbDescentMinutes);

/// <summary>
/// Pure: a cruise speed and level to work winds out with before there is a SimBrief plan. Typical cruise Mach and
/// true airspeed by ICAO type (an unknown type is taken as a narrow-body jet); pistons and turboprops use
/// <see cref="FsaAircraftRange.SlowCruiseKts"/>. The level goes by the distance and then by the semicircular rule:
/// true track 000 to 179 an odd thousand, 180 to 359 an even one.
/// </summary>
public static class FsaCruiseGuess
{
    public const double DefaultMach = 0.78;
    public const int DefaultTasKts = 450;
    /// <summary>Minutes allowed for a jet's climb and descent on top of the distance at cruise speed.</summary>
    public const int JetClimbDescentMinutes = 12;
    public const int TurbopropClimbDescentMinutes = 8, PistonClimbDescentMinutes = 5;
    /// <summary>A wide-body flying further than this cruises lower, heavy with fuel (nautical miles).</summary>
    public const double LongHaulNm = 2000;

    private static readonly Dictionary<string, (double mach, int tas)> Jets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["A318"] = (0.78, 450), ["A319"] = (0.78, 450), ["A320"] = (0.78, 450), ["A321"] = (0.78, 450),
        ["A19N"] = (0.78, 450), ["A20N"] = (0.78, 450), ["A21N"] = (0.78, 450),
        ["B736"] = (0.79, 453), ["B737"] = (0.79, 453), ["B738"] = (0.79, 453), ["B739"] = (0.79, 453),
        ["B37M"] = (0.79, 453), ["B38M"] = (0.79, 453), ["B39M"] = (0.79, 453),
        ["B752"] = (0.80, 460), ["B753"] = (0.80, 460), ["B762"] = (0.80, 460), ["B763"] = (0.80, 460), ["B764"] = (0.80, 460),
        ["A306"] = (0.80, 460), ["A310"] = (0.80, 460),
        ["A332"] = (0.82, 470), ["A333"] = (0.82, 470), ["A338"] = (0.82, 470), ["A339"] = (0.82, 470),
        ["A342"] = (0.82, 470), ["A343"] = (0.82, 470), ["A345"] = (0.82, 470), ["A346"] = (0.82, 470),
        ["B772"] = (0.84, 485), ["B77L"] = (0.84, 485), ["B77W"] = (0.84, 485),
        ["B788"] = (0.85, 488), ["B789"] = (0.85, 488), ["B78X"] = (0.85, 488),
        ["A359"] = (0.85, 488), ["A35K"] = (0.85, 488),
        ["B744"] = (0.85, 490), ["B748"] = (0.85, 490), ["B74F"] = (0.85, 490), ["A388"] = (0.85, 490),
        ["MD11"] = (0.83, 478),
        ["BCS1"] = (0.78, 450), ["BCS3"] = (0.78, 450),
        ["E170"] = (0.78, 447), ["E175"] = (0.78, 447), ["E190"] = (0.78, 447), ["E195"] = (0.78, 447),
        ["CRJ7"] = (0.78, 447), ["CRJ9"] = (0.78, 447), ["CRJX"] = (0.78, 447),
    };

    private static readonly HashSet<string> WideBodies = new(StringComparer.OrdinalIgnoreCase)
    {
        "A332", "A333", "A338", "A339", "A342", "A343", "A345", "A346", "A359", "A35K", "A388",
        "B772", "B77L", "B77W", "B788", "B789", "B78X", "B744", "B748", "B74F", "MD11", "B762", "B763", "B764", "A306", "A310",
    };

    /// <summary>The guess for a type (null or unknown: a narrow-body jet) over a distance on a true track.</summary>
    public static FsaCruise For(string? aircraftIcao, double distanceNm, double trackTrueDeg)
    {
        string icao = (aircraftIcao ?? "").Trim();
        if (icao.Length > 0 && FsaAircraftRange.SlowCruiseKts(icao) is { } slow)
        {
            bool turboprop = slow >= 250;
            int level = turboprop ? (distanceNm < 150 ? 15000 : 23000) : 7000;
            return new FsaCruise(slow, 0, Semicircular(level, trackTrueDeg), turboprop ? TurbopropClimbDescentMinutes : PistonClimbDescentMinutes);
        }
        var (mach, tas) = Jets.TryGetValue(icao, out var j) ? j : (DefaultMach, DefaultTasKts);
        int odd = distanceNm < 150 ? 21000
            : distanceNm < 300 ? 27000
            : distanceNm < 600 ? 35000
            : WideBodies.Contains(icao) && distanceNm > LongHaulNm ? 35000
            : 37000;
        return new FsaCruise(tas, mach, Semicircular(odd, trackTrueDeg), JetClimbDescentMinutes);
    }

    /// <summary>The level for the track by the semicircular rule: an odd thousand is kept for a true track of 000 to
    /// 179 and becomes the even thousand above it for 180 to 359.</summary>
    public static int Semicircular(int oddThousandFt, double trackTrueDeg)
    {
        double t = ((trackTrueDeg % 360) + 360) % 360;
        return t < 180 ? oddThousandFt : oddThousandFt + 1000;
    }

    /// <summary>Minutes in the air: the distance at the true airspeed less the average headwind (positive a headwind,
    /// negative a tailwind; never under 50 knots over the ground), plus the climb and descent allowance. No taxi.</summary>
    public static int BlockMinutes(double distanceNm, double tasKts, double averageHeadwindKts, int climbDescentMinutes = JetClimbDescentMinutes) =>
        distanceNm <= 0 || tasKts <= 0 ? 0 : (int)Math.Round(distanceNm / Math.Max(50, tasKts - averageHeadwindKts) * 60 + climbDescentMinutes);
}
