using System.Globalization;

namespace FsaCompanion.Services;

public enum FsaHoldEvent { None, Entered, Left }

/// <summary>
/// Pure: whether the aircraft is flying a holding pattern, from its position and track alone.
/// <para>
/// A hold is a closed lap: the aircraft comes back to within <see cref="CloseNm"/> of where it was
/// <see cref="MinLapSeconds"/> to <see cref="MaxLapSeconds"/> ago, having turned at least <see cref="MinTurnDeg"/>
/// degrees one way in between, without ever going far from that spot (three minutes of flight at its speed). That
/// is true of a racetrack and of repeated orbits, and of nothing else an airliner does: vectors, a course reversal
/// (about 180 degrees), S-turns (which cancel) and a go-around circuit out to a long final (too wide) all fail it.
/// And the lap must STAY closed for <see cref="ConfirmSeconds"/> (the aircraft goes on flying over its own track),
/// and the aircraft must have turned <see cref="MinHoldTurnDeg"/> degrees one way in the last 13 minutes, which a
/// single orbit for spacing never does. So a hold is seen early in its second lap, never sooner.
/// </para>
/// <para>
/// It is over when the aircraft is <see cref="LeftNm"/> from where it was found with no lap closing, or when no lap
/// has closed for <see cref="StaleSeconds"/>. The clock is whatever the caller gives (the simulator's own seconds, so
/// a pause is no time at all and a faster sim rate is still right); samples where the aircraft has not moved are
/// ignored, and a jump in time or track starts afresh.
/// </para>
/// </summary>
public sealed class FsaHoldDetector
{
    public const double MinLapSeconds = 150, MaxLapSeconds = 540, CloseNm = 1.5, ConfirmSeconds = 60, ClosingGapSeconds = 20, MinHoldTurnDeg = 500, KeptSeconds = 810, MinTurnDeg = 300, LeftNm = 12, StaleSeconds = 360;
    private const double SampleSeconds = 2, GapSeconds = 30, JumpDeg = 100;

    private readonly record struct Sample(double At, double Lat, double Lon, double Turn, double FuelKg);
    private readonly List<Sample> _samples = new();
    private double _turn, _lastTrack = double.NaN, _lastClosed, _started, _closingSince = double.NaN, _closingSeen;
    private (double lat, double lon) _anchor;
    private double _now;

    /// <summary>How long since the aircraft was last flying over its own track (a lap closed), in the clock's
    /// seconds. In a hold this stays near zero; once the aircraft has flown away it grows, well before the hold is
    /// called over (<see cref="LeftNm"/>). Infinite when not holding.</summary>
    public double SecondsOffTrack => Holding ? Math.Max(0, _now - _lastClosed) : double.PositiveInfinity;

    public bool Holding { get; private set; }
    /// <summary>Laps closed in the hold in progress.</summary>
    public double HeldSeconds => Holding ? Math.Max(0, _lastClosed - _started) : 0;
    /// <summary>How long the hold that just ended lasted (set when <see cref="FsaHoldEvent.Left"/> is returned).</summary>
    public double LastHoldSeconds { get; private set; }

    public void Reset()
    {
        _samples.Clear();
        _turn = 0;
        _lastTrack = double.NaN;
        _closingSince = double.NaN;
        Holding = false;
    }

    /// <summary>One sample.</summary>
    /// <param name="seconds">The clock (see the class).</param>
    /// <param name="eligible">Airborne, well clear of the ground, and not on a departure or an approach: when false
    /// nothing is looked for, and a hold in progress ends.</param>
    public FsaHoldEvent Step(double seconds, double lat, double lon, double trackDeg, double groundSpeedKts, double fuelKg, bool eligible)
    {
        if (!eligible) return End(seconds);
        _now = seconds;
        if (_samples.Count > 0)
        {
            var prev = _samples[^1];
            double dt = seconds - prev.At;
            if (dt < 0 || dt > GapSeconds) { var e = End(seconds); return e; }
            if (dt < SampleSeconds) return FsaHoldEvent.None;
            // not moved (a pause, or frames repeated): no sample, and no time
            if (prev.Lat == lat && prev.Lon == lon) return FsaHoldEvent.None;
            double d = Delta(_lastTrack, trackDeg);
            if (Math.Abs(d) > JumpDeg) { var e = End(seconds); return e; }
            _turn += d;
        }
        _lastTrack = trackDeg;
        var now = new Sample(seconds, lat, lon, _turn, fuelKg);
        _samples.Add(now);
        _samples.RemoveAll(s => seconds - s.At > KeptSeconds);

        bool closed = LapClosed(now, groundSpeedKts, out double lapSeconds);
        if (!Holding)
        {
            // one closed lap is not yet a hold: a single orbit for spacing closes too, for a few seconds. In a hold
            // the aircraft keeps flying over its own track, so the lap must stay closed for a minute
            if (closed) { if (double.IsNaN(_closingSince)) _closingSince = seconds; _closingSeen = seconds; }
            else if (!double.IsNaN(_closingSince) && seconds - _closingSeen > ClosingGapSeconds) _closingSince = double.NaN;
            // and one lap is one turn through 360 degrees: a hold is well into its second (500 degrees one way)
            if (!closed || seconds - _closingSince < ConfirmSeconds || Math.Abs(now.Turn - _samples[0].Turn) < MinHoldTurnDeg) return FsaHoldEvent.None;
            _closingSince = double.NaN;
            Holding = true;
            // it began where the turning began: the latest moment the aircraft had still 500 degrees to turn
            _started = _samples[0].At;
            for (int i = _samples.Count - 1; i >= 0; i--)
                if (Math.Abs(now.Turn - _samples[i].Turn) >= MinHoldTurnDeg) { _started = _samples[i].At; break; }
            _lastClosed = seconds;
            _anchor = (lat, lon);
            return FsaHoldEvent.Entered;
        }
        if (closed) { _lastClosed = seconds; return FsaHoldEvent.None; }
        double away = FsaFuelCheck.Nm(lat, lon, _anchor.lat, _anchor.lon);
        if (away > LeftNm && seconds - _lastClosed > 45 || seconds - _lastClosed > StaleSeconds)
        {
            LastHoldSeconds = Math.Max(0, _lastClosed - _started);
            Holding = false;
            return FsaHoldEvent.Left;
        }
        return FsaHoldEvent.None;
    }

    private FsaHoldEvent End(double seconds)
    {
        bool was = Holding;
        if (was) LastHoldSeconds = Math.Max(0, _lastClosed - _started);
        Reset();
        return was ? FsaHoldEvent.Left : FsaHoldEvent.None;
    }

    private bool LapClosed(Sample now, double groundSpeedKts, out double lapSeconds)
    {
        lapSeconds = 0;
        // a hold never takes the aircraft further from any point of its lap than about three minutes of flight
        double widest = Math.Clamp(groundSpeedKts, 120, 520) / 60.0 * 3.0;
        double far = 0;
        for (int i = _samples.Count - 2; i >= 0; i--)
        {
            var s = _samples[i];
            double age = now.At - s.At;
            if (age > MaxLapSeconds) break;
            double nm = FsaFuelCheck.Nm(now.Lat, now.Lon, s.Lat, s.Lon);
            far = Math.Max(far, nm);
            if (far > widest) return false;
            if (age >= MinLapSeconds && nm <= CloseNm && Math.Abs(now.Turn - s.Turn) >= MinTurnDeg)
            {
                lapSeconds = age;
                return true;
            }
        }
        return false;
    }

    /// <summary>The fuel burnt an hour over the samples kept (the last 2 to 13 minutes); null when they cover less than
    /// two minutes, or the fuel did not go down (a refuel, a frozen gauge).</summary>
    public double? BurnKgPerHour()
    {
        if (_samples.Count < 2) return null;
        Sample from = _samples[0], now = _samples[^1];
        double seconds = now.At - from.At;
        if (seconds < 120 || from.FuelKg <= 0 || now.FuelKg <= 0) return null;
        double burn = (from.FuelKg - now.FuelKg) / (seconds / 3600);
        return burn > 0 ? burn : null;
    }

    private static double Delta(double from, double to)
    {
        if (double.IsNaN(from)) return 0;
        double d = (to - from) % 360;
        if (d > 180) d -= 360;
        if (d < -180) d += 360;
        return d;
    }
}

/// <summary>The fuel sums for a hold (kilograms).</summary>
/// <param name="ToDestinationKg">To fly from here to the destination and land.</param>
/// <param name="MinimumKg">The least fuel to leave the hold with: destination, alternate and final reserve.</param>
/// <param name="SpareKg">What can be burnt in the hold before that; 0 or less when there is none.</param>
/// <param name="FlowKgH">The burn the minutes are worked out at; null when not known.</param>
/// <param name="Minutes">How long the spare fuel lasts; null when the burn is not known or there is none to spare.</param>
public sealed record FsaHoldFuel(double FuelOnBoardKg, double ToDestinationKg, double AlternateKg, double ReserveKg,
    double MinimumKg, double SpareKg, double? FlowKgH, int? Minutes);

/// <summary>
/// Pure: how long a pilot can hold. The least fuel to leave the hold with is the fuel to reach the destination and
/// land from here, plus the plan's alternate fuel, plus its final reserve; what is on board above that can be burnt
/// in the hold. Every doubt is settled on the careful side: the fuel to the destination is the larger of the plan's
/// figure for this distance and a plain estimate at the present burn (the plan assumes an idle descent from cruise,
/// which a hold low down near the airport is not), the minimum is rounded up, the spare fuel and the minutes down.
/// </summary>
public static class FsaHoldFuelSums
{
    /// <summary>Minutes added to the flight to the destination for the approach itself.</summary>
    public const double ApproachMinutes = 6;
    /// <summary>A measured burn outside this share of the plan's is not believed (the plan's is used).</summary>
    public const double FlowLow = 0.3, FlowHigh = 2.5;

    /// <summary>The burn to work with: the measured one when it is believable against the plan's, else the plan's,
    /// else the measured one when there is no plan figure; null when neither is known.</summary>
    public static double? Flow(double? measuredKgH, double planKgH)
    {
        if (planKgH > 0)
            return measuredKgH is double m && m >= planKgH * FlowLow && m <= planKgH * FlowHigh ? m : planKgH;
        return measuredKgH is > 0 ? measuredKgH : null;
    }

    /// <summary>The sums; null when the plan's figures do not allow them (no final reserve, no fuel plan).</summary>
    /// <param name="planToDestinationKg">The plan's burn from this distance to landing (its fuel here less its landing fuel).</param>
    public static FsaHoldFuel? Work(double fuelOnBoardKg, double planToDestinationKg, double toGoNm, double groundSpeedKts,
        double alternateKg, double reserveKg, double? flowKgH)
    {
        if (fuelOnBoardKg <= 0 || reserveKg <= 0 || alternateKg < 0 || planToDestinationKg < 0 || toGoNm < 0) return null;
        double toDest = planToDestinationKg;
        if (flowKgH is double flow && flow > 0)
        {
            double hours = toGoNm / Math.Clamp(groundSpeedKts, 180, 520) + ApproachMinutes / 60;
            toDest = Math.Max(toDest, hours * flow);
        }
        else if (planToDestinationKg <= 0) return null;   // nothing to say how much the flight in takes
        double minimum = Math.Ceiling((toDest + alternateKg + reserveKg) / 10) * 10;
        double spare = Math.Floor((fuelOnBoardKg - minimum) / 10) * 10;
        int? minutes = spare > 0 && flowKgH is double f2 && f2 > 0 ? (int)Math.Floor(spare / f2 * 60) : null;
        return new FsaHoldFuel(fuelOnBoardKg, Math.Ceiling(toDest / 10) * 10, alternateKg, reserveKg, minimum, spare, flowKgH, minutes);
    }

    /// <summary>Whether the pilot must hear it now rather than as a message: nothing to spare, or under 10 minutes.</summary>
    public static bool Urgent(FsaHoldFuel f) => f.SpareKg <= 0 || f.Minutes is int m && m < 10;

    /// <summary>The message's fuel lines.</summary>
    public static List<string> Lines(FsaHoldFuel f, string destName, string? alternateName, int heldMinutes, double toGoNm, DateTime nowUtc)
    {
        var inv = CultureInfo.InvariantCulture;
        string W(double kg) => FsaWeight.Text(kg);
        var l = new List<string>
        {
            $"Holding pattern detected, {Math.Round(toGoNm).ToString("N0", inv)} nautical miles from {destName}" +
            (heldMinutes >= 1 ? $". You have been in it about {heldMinutes} minute{(heldMinutes == 1 ? "" : "s")}." : "."),
            f.FlowKgH is double flow ? $"Fuel on board {W(Round10(f.FuelOnBoardKg))}, burning about {W(Round10(flow))} an hour."
                                     : $"Fuel on board {W(Round10(f.FuelOnBoardKg))}.",
            $"From here, reaching {destName} and landing takes about {W(f.ToDestinationKg)}.",
            f.AlternateKg > 0
                ? $"Your plan then needs {W(f.AlternateKg)} to fly to the alternate{(alternateName != null ? ", " + alternateName : "")}, and {W(f.ReserveKg)} final reserve."
                : $"Your plan has no alternate fuel. It needs {W(f.ReserveKg)} final reserve.",
        };
        if (f.SpareKg <= 0)
        {
            l.Insert(0, Warning(f, destName));
            return l;
        }
        l.Add($"So leave the hold with no less than {W(f.MinimumKg)} on board.");
        l.Add(f.Minutes is int m
            ? $"That leaves about {W(f.SpareKg)} to burn in the hold: about {m} minute{(m == 1 ? "" : "s")}, until around {nowUtc.AddMinutes(m).ToString("HH:mm", inv)} UTC."
            : $"That leaves about {W(f.SpareKg)} to burn in the hold.");
        l.Add($"At {W(f.MinimumKg)}, leave for {destName}{(f.AlternateKg > 0 ? " or divert: you can still fly the approach, go around, reach the alternate and land with the final reserve" : ": you can still fly the approach and land with the final reserve, but your plan has no fuel for an alternate")}." +
              // the 5-minute call needs the burn, and more than 10 minutes to spare; promise only what will come
              (f.FlowKgH is > 0 && f.Minutes is >= 10 ? " FSA Companion tells you when you are 5 minutes from it, and when you reach it." : " FSA Companion tells you when you reach it."));
        return l;
    }

    /// <summary>Spoken at once when there is nothing to spare.</summary>
    public static string Warning(FsaHoldFuel f, string destName) =>
        $"Fuel warning in the hold: {FsaWeight.Text(Round10(f.FuelOnBoardKg))} on board is no more than the {FsaWeight.Text(f.MinimumKg)} needed for {NeededFor(f, destName)}. Do not hold: continue to {destName}{(f.AlternateKg > 0 ? " or divert" : "")} now.";

    /// <summary>"Lisbon, the alternate and the final reserve", or without the alternate when the plan has no fuel for one.</summary>
    public static string NeededFor(FsaHoldFuel f, string destName) =>
        f.AlternateKg > 0 ? $"{destName}, the alternate and the final reserve" : $"{destName} and the final reserve";

    /// <summary>Spoken when under 10 minutes can be spared.</summary>
    public static string ShortWarning(FsaHoldFuel f, string destName) =>
        $"Holding fuel: only about {f.Minutes} minute{(f.Minutes == 1 ? "" : "s")} to spare. Leave the hold for {destName}{(f.AlternateKg > 0 ? ", or divert," : "")} with no less than {FsaWeight.Text(f.MinimumKg)} on board.";

    /// <summary>The message when the sums cannot be made.</summary>
    public static List<string> NoPlanLines(string destName, int heldMinutes, double toGoNm, double fuelOnBoardKg, double? flowKgH, string why)
    {
        var inv = CultureInfo.InvariantCulture;
        var l = new List<string>
        {
            $"Holding pattern detected, {Math.Round(toGoNm).ToString("N0", inv)} nautical miles from {destName}" +
            (heldMinutes >= 1 ? $". You have been in it about {heldMinutes} minute{(heldMinutes == 1 ? "" : "s")}." : "."),
            $"{why}, so FSA Companion cannot work out how long you can hold.",
        };
        if (fuelOnBoardKg > 0 && flowKgH is double flow && flow > 0)
        {
            int minutes = (int)Math.Floor(fuelOnBoardKg / flow * 60);
            l.Add($"Fuel on board {FsaWeight.Text(Round10(fuelOnBoardKg))}, burning about {FsaWeight.Text(Round10(flow))} an hour: about {minutes / 60} hour{(minutes / 60 == 1 ? "" : "s")} {minutes % 60} minutes until the tanks are empty.");
        }
        else if (fuelOnBoardKg > 0) l.Add($"Fuel on board {FsaWeight.Text(Round10(fuelOnBoardKg))}.");
        l.Add("Keep enough to reach an airport, fly the approach, and land with a reserve.");
        return l;
    }

    private static double Round10(double kg) => Math.Round(kg / 10) * 10;
}
