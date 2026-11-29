namespace FsaCompanion.Services;

/// <summary>
/// Which of the client's phase changes are spoken. The client's own Climb / Cruise / Descent comes from the vertical
/// speed and flickers whenever the aircraft is roughly level: on an approach level at 4,000 feet (2026-11-29) its log
/// said Cruise, Climb, Cruise, Climb, Cruise inside 20 seconds, and each was spoken. Those three are therefore spoken
/// only once one has held for <see cref="SettleSeconds"/> and differs from the last one spoken; every other phase
/// (boarding, taxi, take-off, landed, on blocks) is spoken at once, as before. The status line still shows the
/// client's phase as it is.
/// </summary>
public sealed class FsaPhaseSpeech
{
    public const int SettleSeconds = 30;

    private static readonly HashSet<string> Airborne = new(StringComparer.OrdinalIgnoreCase) { "Climb", "Cruise", "Descent" };

    private string? _spoken;
    private string? _pending;
    private DateTime _pendingSince;

    /// <summary>A phase line from the client's log; returns the phase to speak now, or null.</summary>
    public string? OnPhase(string phase, DateTime now)
    {
        if (!Airborne.Contains(phase))
        {
            _pending = null;
            if (string.Equals(phase, _spoken, StringComparison.OrdinalIgnoreCase)) return null;
            _spoken = phase;
            return phase;
        }
        if (string.Equals(phase, _spoken, StringComparison.OrdinalIgnoreCase)) { _pending = null; return null; }
        if (!string.Equals(phase, _pending, StringComparison.OrdinalIgnoreCase)) { _pending = phase; _pendingSince = now; }
        return Settled(now);
    }

    /// <summary>Called every second: the pending phase, once it has held long enough.</summary>
    public string? Tick(DateTime now) => Settled(now);

    /// <summary>A phase already known without being spoken now (read back from the log after a restart).</summary>
    public void Seed(string? phase) { _spoken = phase; _pending = null; }

    /// <summary>A new flight (or an aborted one): nothing spoken yet.</summary>
    public void Reset() { _spoken = null; _pending = null; }

    private string? Settled(DateTime now)
    {
        if (_pending == null || (now - _pendingSince).TotalSeconds < SettleSeconds) return null;
        _spoken = _pending;
        _pending = null;
        return _spoken;
    }
}
