using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>
/// Pauses the simulator when the aircraft upsets while it should be cruising quietly, so a pilot who has stepped away
/// comes back to an aircraft that can still be recovered instead of a crash (the pilot, 2026-12-07, after an iniBuilds
/// A350 rolled itself into a stall at FL340 with nobody at the controls: "if at cruise and aircraft goes beyond certain
/// limits, pause the sim until you get back"). Pure apart from its own state, one call a frame (once a second).
/// <list type="bullet">
/// <item>Only from 10,000 feet above the ground, airborne: no approach, take-off or deliberate low flying is touched.</item>
/// <item>Upset: bank beyond 40 degrees, pitch beyond 25 nose up or 15 nose down, each for 5 seconds (2 until 2026-12-08, when a pilot at FL370 was paused on two
/// samples of 50 degrees he never saw; a real upset holds far longer than 5); descending
/// faster than 8,000 feet a minute for 3 seconds (a practice emergency descent stays under it); or the stall warning.</item>
/// <item>The upset BUILDING: the wings rocking (the bank swinging past 15 degrees each way, three reversals in 20
/// seconds) while the speed falls 12 knots (the last 10 seconds' average against that of a minute ago). The A350 of
/// 2026-12-07 never held 40 degrees of bank before it stalled: it rocked side to side every second while the autopilot
/// held the altitude and the speed bled from 297 to 205 knots in two minutes. This catches it at about 280 knots, 80
/// seconds before the stall. A speed loss ALONE is never an upset: a pilot slowing for a hold or a speed restriction at
/// a held level looks exactly the same (a 35-knot rule was built and removed for that).</item>
/// <item>One pause an episode. Once the pilot unpauses, nothing pauses again until the aircraft has flown inside calm
/// limits (bank under 25, pitch inside 15 up and 10 down, under 3,000 feet a minute, no stall warning) for a minute:
/// a pilot recovering an upset must never be paused in the middle of it.</item>
/// </list>
/// </summary>
public sealed class FsaUpsetGuard
{
    public const double MinAglFt = 10000, BankDeg = 40, PitchUpDeg = 25, PitchDownDeg = 15, SinkFpm = 8000;
    public const int CalmSeconds = 60, HeldSeconds = 5;

    private enum State { Armed, Paused, Recovering }

    private State _state = State.Armed;
    private int _bank, _pitch, _sink, _stall, _calm, _moving;
    private DateTime _pausedUtc;
    private readonly List<(DateTime Utc, double Ias, double Alt, double Bank)> _history = new();

    /// <summary>True while the guard is waiting for the pilot to unpause the simulator it paused.</summary>
    public bool Paused => _state == State.Paused;

    /// <summary>
    /// One frame. Returns why the simulator should be paused NOW ("bank 47 degrees"), once per episode, or null.
    /// </summary>
    /// <param name="pitchDeg">The simulator's PLANE PITCH DEGREES: NEGATIVE is nose up.</param>
    /// <param name="moved">The aircraft's position changed since the last frame (a paused simulator's does not).</param>
    public string? Step(DateTime utc, bool onGround, double aglFt, double bankDeg, double pitchDeg, double vsFpm,
        bool stallWarning, bool moved, double iasKts = double.NaN, double altitudeFt = double.NaN)
    {
        double bank = Math.Abs(bankDeg), up = -pitchDeg;
        switch (_state)
        {
            case State.Paused:
                // the pilot is back once the aircraft moves again, two frames running (the frame or two after the
                // pause command can still be moving), and not before the pause has had a few seconds to take
                _moving = moved ? _moving + 1 : 0;
                if (_moving >= 2 && (utc - _pausedUtc).TotalSeconds >= 3) { _state = State.Recovering; _calm = 0; }
                return null;
            case State.Recovering:
                bool calm = onGround || (bank < 25 && up < 15 && up > -10 && Math.Abs(vsFpm) < 3000 && !stallWarning);
                _calm = calm && moved ? _calm + 1 : calm ? _calm : 0;
                if (_calm >= CalmSeconds) Reset();
                return null;
        }
        if (onGround || aglFt < MinAglFt || !moved)
        {
            _bank = _pitch = _sink = _stall = 0;
            if (onGround || aglFt < MinAglFt) _history.Clear();
            return null;
        }
        if (!double.IsNaN(iasKts) && !double.IsNaN(altitudeFt))
        {
            _history.Add((utc, iasKts, altitudeFt, bankDeg));
            _history.RemoveAll(h => (utc - h.Utc).TotalSeconds > 95);
        }
        _bank = bank > BankDeg ? _bank + 1 : 0;
        _pitch = up > PitchUpDeg || up < -PitchDownDeg ? _pitch + 1 : 0;
        _sink = vsFpm < -SinkFpm ? _sink + 1 : 0;
        // two frames running, like bank and pitch: one stray stall-warning sample (turbulence, an add-on's glitch)
        // must not pause the simulator, and with it the client's tracking, while the pilot is away
        _stall = stallWarning ? _stall + 1 : 0;
        string? why = _stall >= 2 ? "stall warning"
            : _bank >= HeldSeconds ? $"bank {bank:0} degrees"
            : _pitch >= HeldSeconds ? (up > 0 ? $"pitch {up:0} degrees nose up" : $"pitch {-up:0} degrees nose down")
            : _sink >= 3 ? $"descending {Math.Abs(vsFpm).ToString("N0", CultureInfo.InvariantCulture)} feet a minute"
            : Building(utc);
        if (why == null) return null;
        _state = State.Paused;
        _pausedUtc = utc;
        _moving = 0;
        return why;
    }

    /// <summary>The upset building (see the class remarks), or null.</summary>
    private string? Building(DateTime utc)
    {
        double? Avg(double fromSec, double toSec, Func<(DateTime Utc, double Ias, double Alt, double Bank), double> f)
        {
            var w = _history.Where(h => (utc - h.Utc).TotalSeconds is var a && a >= fromSec && a <= toSec).ToList();
            return w.Count >= 3 ? w.Average(f) : null;
        }
        if (Avg(0, 10, h => h.Ias) is not double now) return null;
        // the wings rocking while the speed falls
        var recent = _history.Where(h => (utc - h.Utc).TotalSeconds <= 20).ToList();
        int reversals = 0, sign = 0;
        foreach (var h in recent.Where(h => Math.Abs(h.Bank) > 8))
        {
            int sg = Math.Sign(h.Bank);
            if (sign != 0 && sg != sign) reversals++;
            sign = sg;
        }
        bool rocking = reversals >= 3 && recent.Max(h => h.Bank) >= 15 && recent.Min(h => h.Bank) <= -15;
        if (rocking && Avg(40, 60, h => h.Ias) is double before && before - now >= 12)
            return $"the wings rocking and the speed falling, {before - now:0} knots in a minute";
        return null;
    }

    /// <summary>The last 30 seconds the guard saw, for the log: "-3s bank 50 ias 245 alt 37000; ...".</summary>
    public string Trace(DateTime utc) => string.Join("; ", _history.Where(h => (utc - h.Utc).TotalSeconds <= 30)
        .Select(h => string.Create(CultureInfo.InvariantCulture, $"-{(utc - h.Utc).TotalSeconds:0}s bank {h.Bank:0} ias {h.Ias:0} alt {h.Alt:0}")));

    public void Reset()
    {
        _state = State.Armed;
        _bank = _pitch = _sink = _stall = _calm = _moving = 0;
        _history.Clear();
    }
}
