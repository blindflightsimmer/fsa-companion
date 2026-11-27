namespace FsaCompanion.Services;

/// <summary>One second of sim data, as the penalty guard needs it.</summary>
public readonly record struct FsaSample(
    DateTime Utc,
    bool OnGround,
    double GroundSpeedKts,
    double IasKts,
    double AltitudeFt,
    double AglFt,
    bool ParkingBrakeSet,
    double SimRate,
    double Lat,
    double Lon,
    double FuelKg,
    bool Heavy);

/// <summary>
/// Warns BEFORE the FSAirlines client penalises. Pure: feed it samples, it returns what to say.
/// The rules are the client's (developer post forum t=9618, and the penalty identifiers inside
/// FSAirlines.exe v2.6.2), each warned with a margin, once per episode:
/// <list type="bullet">
/// <item>"overspeed taxi": above 25 kt on the ground for more than a minute. Warned after 15 s and again
/// after 45 s. A take-off or landing roll (45 kt or more) is not taxiing and resets it.</item>
/// <item>"overspeed under FL100": above 250 kt indicated below 10,000 ft; a heavy jet (maximum weight
/// 136 t or more, the ICAO line) may fly 300 kt for its first 30 minutes after take-off.</item>
/// <item>"low altitude": below 500 ft above ground more than 5 nm from both airports. Needs the airports.</item>
/// <item>"parking brakes not enabled" / "still rolling when ending flight": a reminder once stopped after landing.</item>
/// <item>simulation rate above the route's limit ("exceeded too many times" aborts the flight).</item>
/// <item>"refueling during flight": fuel going UP after the flight has started.</item>
/// </list>
/// Silent until <see cref="FlightActive"/> — outside an FSAirlines flight nothing here applies.
/// </summary>
public sealed class FsaPenaltyGuard
{
    public const double TaxiLimitKts = 25, RollKts = 45, SpeedLimitKts = 250, HeavySpeedLimitKts = 300;
    public const double LowAltitudeAglFt = 500, LowAltitudeRadiusNm = 5;
    public static readonly TimeSpan HeavyAllowance = TimeSpan.FromMinutes(30);

    public bool FlightActive { get; private set; }
    public (double lat, double lon)? Departure { get; set; }
    public (double lat, double lon)? Arrival { get; set; }
    /// <summary>The route's maximum simulation rate, when known.</summary>
    public double? MaxSimRate { get; set; }

    private DateTime? _taxiFastSince;
    private int _taxiStage;
    private DateTime? _overspeedSince;
    private DateTime _overspeedLastWarned = DateTime.MinValue;
    private bool _lowWarned;
    private DateTime? _takeoffUtc;
    private bool _landed;
    private DateTime? _stoppedSince;
    private bool _brakeWarned;
    private bool _simRateWarned;
    private double? _minFuelKg;
    private bool _fuelWarned;
    private bool? _lastOnGround;

    public void StartFlight()
    {
        FlightActive = true;
        _taxiFastSince = null; _taxiStage = 0; _overspeedSince = null; _overspeedLastWarned = DateTime.MinValue;
        _lowWarned = false; _takeoffUtc = null; _landed = false; _stoppedSince = null; _brakeWarned = false;
        _simRateWarned = false; _minFuelKg = null; _fuelWarned = false; _lastOnGround = null;
    }

    public void EndFlight() => FlightActive = false;

    public IReadOnlyList<string> Process(FsaSample s)
    {
        var said = new List<string>();
        if (!FlightActive) return said;

        if (_lastOnGround == true && !s.OnGround) _takeoffUtc ??= s.Utc;
        if (_lastOnGround == false && s.OnGround && _takeoffUtc != null) _landed = true;
        _lastOnGround = s.OnGround;

        Taxi(s, said);
        Overspeed(s, said);
        LowAltitude(s, said);
        ParkingBrake(s, said);
        SimRate(s, said);
        Fuel(s, said);
        return said;
    }

    private void Taxi(FsaSample s, List<string> said)
    {
        if (!s.OnGround || s.GroundSpeedKts >= RollKts || s.GroundSpeedKts <= TaxiLimitKts)
        {
            _taxiFastSince = null; _taxiStage = 0;
            return;
        }
        _taxiFastSince ??= s.Utc;
        double secs = (s.Utc - _taxiFastSince.Value).TotalSeconds;
        if (_taxiStage == 0 && secs >= 15)
        {
            _taxiStage = 1;
            said.Add(FormattableString.Invariant($"Taxi speed {s.GroundSpeedKts:0} knots. FS Airlines penalises more than a minute above 25."));
        }
        else if (_taxiStage == 1 && secs >= 45)
        {
            _taxiStage = 2;
            said.Add("Slow below 25 knots now, or FS Airlines will penalise the taxi speed.");
        }
    }

    private void Overspeed(FsaSample s, List<string> said)
    {
        double limit = s.Heavy && _takeoffUtc != null && s.Utc - _takeoffUtc.Value < HeavyAllowance ? HeavySpeedLimitKts : SpeedLimitKts;
        bool over = !s.OnGround && s.AltitudeFt < 10000 && s.IasKts > limit;
        if (!over)
        {
            if (s.IasKts < limit - 5 || s.AltitudeFt >= 10000 || s.OnGround) _overspeedSince = null;
            return;
        }
        _overspeedSince ??= s.Utc;
        if ((s.Utc - _overspeedSince.Value).TotalSeconds < 3) return;
        if ((s.Utc - _overspeedLastWarned).TotalSeconds < 30) return;
        _overspeedLastWarned = s.Utc;
        said.Add(FormattableString.Invariant($"Speed {s.IasKts:0}. FS Airlines limit is {limit:0} knots below 10,000 feet."));
    }

    private void LowAltitude(FsaSample s, List<string> said)
    {
        if (Departure is not { } dep || Arrival is not { } arr || s.OnGround) return;
        double dDep = DistanceNm(s.Lat, s.Lon, dep.lat, dep.lon), dArr = DistanceNm(s.Lat, s.Lon, arr.lat, arr.lon);
        bool far = dDep > LowAltitudeRadiusNm && dArr > LowAltitudeRadiusNm;
        if (far && s.AglFt < LowAltitudeAglFt && !_lowWarned)
        {
            _lowWarned = true;
            said.Add(FormattableString.Invariant($"Low altitude, {s.AglFt:0} feet above ground. FS Airlines penalises below 500 feet away from the airports."));
        }
        else if (s.AglFt > 700 || !far) _lowWarned = false;
    }

    private void ParkingBrake(FsaSample s, List<string> said)
    {
        if (!_landed || !s.OnGround || s.GroundSpeedKts > 1 || s.ParkingBrakeSet)
        {
            _stoppedSince = null;
            return;
        }
        _stoppedSince ??= s.Utc;
        if (!_brakeWarned && (s.Utc - _stoppedSince.Value).TotalSeconds >= 20)
        {
            _brakeWarned = true;
            said.Add("Set the parking brake before ending the FS Airlines flight.");
        }
    }

    private void SimRate(FsaSample s, List<string> said)
    {
        if (MaxSimRate is not { } max || max <= 0) return;
        if (s.SimRate > max + 0.01)
        {
            if (_simRateWarned) return;
            _simRateWarned = true;
            said.Add(FormattableString.Invariant($"Sim rate {s.SimRate:0.##} times. This FS Airlines route allows {max:0.##} times; going over too often aborts the flight."));
        }
        else _simRateWarned = false;
    }

    /// <summary>The client loaded fuel itself ("Set fuel tanks to"): start the refuel watch afresh.</summary>
    public void ResetFuelBaseline() => _minFuelKg = null;

    private void Fuel(FsaSample s, List<string> said)
    {
        // refuelling is the client's IN-FLIGHT penalty: fuel loaded at the stand after Fly! (Fuel Up!, GSX) is not one,
        // so the watch only runs airborne, from the first airborne sample
        if (s.FuelKg <= 0 || s.OnGround) { if (s.OnGround) _minFuelKg = null; return; }
        _minFuelKg = _minFuelKg is double m ? Math.Min(m, s.FuelKg) : s.FuelKg;
        if (!_fuelWarned && s.FuelKg - _minFuelKg.Value > 100)
        {
            _fuelWarned = true;
            said.Add(FormattableString.Invariant($"Fuel went up by {s.FuelKg - _minFuelKg.Value:0} kilograms during the FS Airlines flight. The client treats that as refuelling in flight."));
        }
    }

    internal static double DistanceNm(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 3440.065;
        double p1 = lat1 * Math.PI / 180, p2 = lat2 * Math.PI / 180;
        double dp = p2 - p1, dl = (lon2 - lon1) * Math.PI / 180;
        double a = Math.Sin(dp / 2) * Math.Sin(dp / 2) + Math.Cos(p1) * Math.Cos(p2) * Math.Sin(dl / 2) * Math.Sin(dl / 2);
        return 2 * R * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }
}
