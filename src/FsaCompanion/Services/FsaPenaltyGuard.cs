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
    double FuelKg);

/// <summary>
/// Warns BEFORE the FSAirlines client penalises. Pure: feed it samples, it returns what to say.
/// The rules are the client's (developer post forum t=9618, and the penalty identifiers inside
/// FSAirlines.exe v2.6.2), each warned with a margin, once per episode:
/// <list type="bullet">
/// <item>"overspeed taxi": above 25 kt on the ground for more than a minute. Warned after 15 s and again
/// after 45 s. A take-off or landing roll (45 kt or more) is not taxiing and resets it.</item>
/// <item>"overspeed under FL100": the client times every second above 260 kt below 10,000 ft (250 plus its own
/// 10 kt tolerance) and penalises at 60 s; its timer starts again from zero once the speed is back at 260.
/// Measured from its own "[FlightState] airspeed N timer T" lines over five flights: every run's last sample was
/// 261-263 kt, and the one penalty fired at timer 60,054. There is no heavy-jet allowance (an earlier version
/// invented one and stayed silent for heavies up to 300 kt). Warned like the taxi speed, at 15 s and 45 s, and not
/// at all once the pilot has pressed the client's High Speed Approved.</item>
/// <item>"low altitude": below 500 ft above ground more than 5 nm from both airports. Needs the airports.</item>
/// <item>"parking brakes not enabled" / "still rolling when ending flight": a reminder once stopped for a minute after landing, again at the next such stop after taxiing on.</item>
/// <item>simulation rate above the route's limit ("exceeded too many times" aborts the flight).</item>
/// <item>"refueling during flight": fuel going UP after the flight has started.</item>
/// </list>
/// Silent until <see cref="FlightActive"/> — outside an FSAirlines flight nothing here applies.
/// </summary>
public sealed class FsaPenaltyGuard
{
    public const double TaxiLimitKts = 25, RollKts = 45;
    /// <summary>The client's overspeed threshold below 10,000 ft: 250 kt plus its 10 kt tolerance.</summary>
    public const double SpeedLimitKts = 260;
    public const double LowAltitudeAglFt = 500, LowAltitudeRadiusNm = 5;

    public bool FlightActive { get; private set; }
    public (double lat, double lon)? Departure { get; set; }
    public (double lat, double lon)? Arrival { get; set; }
    /// <summary>The route's maximum simulation rate, when known.</summary>
    public double? MaxSimRate { get; set; }

    private DateTime? _taxiFastSince;
    private int _taxiStage;
    private DateTime? _overspeedSince;
    private int _overspeedStage;
    private bool _highSpeedApproved;
    private bool _lowWarned;
    private DateTime? _takeoffUtc;
    private bool _landed;
    private DateTime? _stoppedSince;
    private bool _brakeWarned;

    /// <summary>The refuel warning has been said this flight (the client's own refuel line is then not said again).</summary>
    public bool FuelWarned => _fuelWarned;
    private bool _simRateWarned;
    private double? _minFuelKg;
    private bool _fuelWarned;
    private bool? _lastOnGround;

    public void StartFlight()
    {
        FlightActive = true;
        _taxiFastSince = null; _taxiStage = 0; _overspeedSince = null; _overspeedStage = 0; _highSpeedApproved = false;
        _lowWarned = false; _takeoffUtc = null; _landed = false; _stoppedSince = null; _brakeWarned = false;
        _simRateWarned = false; _minFuelKg = null; _fuelWarned = false; _lastOnGround = null;
        // the last flight's airports and sim rate limit go: the service sets this flight's once its booking is read,
        // and until then no "low altitude" is judged against the wrong airports
        Departure = null; Arrival = null; MaxSimRate = null;
    }

    public void EndFlight() => FlightActive = false;

    /// <summary>The simulator is paused: the speed and taxi timers start again from zero when it runs on.</summary>
    public void Hold() { _taxiFastSince = null; _taxiStage = 0; _overspeedSince = null; _overspeedStage = 0; }

    /// <summary>The flight was already under way when the guard started (the app restarted, or Continue Flight):
    /// <paramref name="landed"/> when its touchdown is already on record, so the parking brake reminder still comes.</summary>
    public void Resume(bool landed) { if (landed) _landed = true; }

    /// <summary>The pilot pressed the client's High Speed Approved (ATC cleared them above 250 kt below 10,000 ft):
    /// no more speed warnings this flight.</summary>
    public void ApproveHighSpeed() { _highSpeedApproved = true; _overspeedSince = null; _overspeedStage = 0; }

    public IReadOnlyList<string> Process(FsaSample s)
    {
        var said = new List<string>();
        if (!FlightActive) return said;

        // airborne on the very first sample (the guard started mid-flight): that flight has taken off
        if ((_lastOnGround == true || _lastOnGround == null) && !s.OnGround) _takeoffUtc ??= s.Utc;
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
        if (_highSpeedApproved || s.OnGround || s.AltitudeFt >= 10000 || s.IasKts <= SpeedLimitKts)
        {
            _overspeedSince = null; _overspeedStage = 0;   // the client's timer starts again from zero too
            return;
        }
        _overspeedSince ??= s.Utc;
        double secs = (s.Utc - _overspeedSince.Value).TotalSeconds;
        if (_overspeedStage == 0 && secs >= 15)
        {
            _overspeedStage = 1;
            said.Add(FormattableString.Invariant($"Speed {s.IasKts:0} knots. FS Airlines penalises a minute above 260 below 10,000 feet."));
        }
        else if (_overspeedStage == 1 && secs >= 45)
        {
            _overspeedStage = 2;
            said.Add("Slow below 260 knots now, or FS Airlines will penalise the speed.");
        }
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

    /// <summary>Stopped this long after landing without the parking brake: reminded. Long enough that an ordinary
    /// hold short on the taxi in is usually over first; once per stop, again after taxiing on (above
    /// <see cref="BrakeRearmKts"/>), so it is heard at the stand, not only at the first stop after landing.</summary>
    public const int BrakeReminderSeconds = 60;
    public const double BrakeRearmKts = 5;

    private void ParkingBrake(FsaSample s, List<string> said)
    {
        // taxiing again (a hold short is over): the next long stop may be the stand, where the reminder belongs
        if (s.GroundSpeedKts > BrakeRearmKts) _brakeWarned = false;
        if (!_landed || !s.OnGround || s.GroundSpeedKts > 1 || s.ParkingBrakeSet)
        {
            _stoppedSince = null;
            return;
        }
        _stoppedSince ??= s.Utc;
        if (!_brakeWarned && (s.Utc - _stoppedSince.Value).TotalSeconds >= BrakeReminderSeconds)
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
            said.Add($"Fuel went up by {FsaWeight.Text(Math.Round(s.FuelKg - _minFuelKg.Value))} during the FS Airlines flight. The client treats that as refuelling in flight.");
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
