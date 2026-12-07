using FsaCompanion.Infrastructure;
using FsaCompanion.Sim;

namespace FsaCompanion.Services;

/// <summary>Pure: whether the approach's quiet time is on (see <see cref="FsAirlinesService.SayRoutine"/>).</summary>
public static class FsaQuietApproach
{
    /// <summary>On the ground, quiet lasts while the landing roll is faster than this.</summary>
    public const double RollKts = 40;
    /// <summary>A climb back above the limit by this much (a go-around, a missed approach) ends it.</summary>
    public const double ReleaseAboveFt = 500;

    /// <param name="was">Quiet on the last frame.</param>
    /// <param name="limitFt">The pilot's setting: quiet below this height above the ground; 0 is off.</param>
    /// <param name="pastClimb">Cruise was reached or the descent has begun: the climb-out is never the approach.</param>
    public static bool Quiet(bool was, int limitFt, bool onGround, double groundSpeedKts, double aglFt, bool pastClimb)
    {
        if (limitFt <= 0) return false;
        if (onGround) return was && groundSpeedKts >= RollKts;   // through the landing roll, then released
        if (!pastClimb) return false;
        return was ? aglFt < limitFt + ReleaseAboveFt : aglFt < limitFt;
    }
}

/// <summary>
/// Quiet on the approach (the pilot, 2026-12-07): below a height the pilot sets, on the way down, news that can wait
/// is not spoken: other pilots' flights starting and ending, their reports, competition and airline news and schedule
/// updates. Penalties, warnings, the client's questions, stands, the touchdown and everything
/// about the landing itself are spoken as always. Once the landing roll is over (or after a go-around) what was held is
/// said in one go: "3 messages held during the approach: ...". ACARS messages still arrive in the list at once; only
/// their announcement waits.
/// </summary>
public sealed partial class FsAirlinesService
{
    private readonly List<string> _quietHeld = new();
    private bool _quiet;
    private DateTime _quietSeenUtc;

    /// <summary>Quiet now: the latch is set, the flight is still under way and sim frames are still coming (a flight
    /// aborted or a simulator lost on the approach must not hold the news until the next flight).</summary>
    public bool QuietNow => _quiet && Guard.FlightActive && DateTime.UtcNow - _quietSeenUtc < TimeSpan.FromSeconds(10);

    /// <summary>Every sim frame of a flight.</summary>
    private void StepQuiet(SimConnectManager.FsaGuardData f)
    {
        bool was = _quiet;
        _quietSeenUtc = DateTime.UtcNow;
        _quiet = FsaQuietApproach.Quiet(was, S.QuietApproachFt, f.OnGround > 0.5, f.GroundSpeedKts, f.AglFt, _cruise.CruiseReached || _cruise.Descending);
        if (_quiet && !was) Log.Info("quiet", $"approach quiet on at {f.AglFt:0} ft above the ground");
        if (was && !_quiet) ReleaseQuiet();
    }

    /// <summary>Something that can wait: spoken now, or after the landing when the approach is quiet.</summary>
    private void SayRoutine(string text)
    {
        if (QuietNow)
        {
            _quietHeld.Add(text);
            Log.Info("quiet", $"held until after the landing: {text}");
            return;
        }
        if (_quiet || _quietHeld.Count > 0) { _quiet = false; ReleaseQuiet(); }   // the latch outlived its flight
        Say(text);
    }

    private void ReleaseQuiet()
    {
        if (_quietHeld.Count == 0) return;
        var held = _quietHeld.Distinct().ToList();
        _quietHeld.Clear();
        Log.Info("quiet", $"approach quiet over: saying {held.Count} held");
        Say(held.Count == 1 ? held[0] : $"{held.Count} messages held during the approach: {string.Join(" ", held.Select(Sentence))}");
    }

    private static string Sentence(string s) => s.TrimEnd().EndsWith('.') || s.TrimEnd().EndsWith('!') || s.TrimEnd().EndsWith('?') ? s.Trim() : s.Trim() + ".";
}
