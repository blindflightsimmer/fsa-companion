namespace FsaCompanion.Services;

/// <summary>
/// When FSA Companion may take a picture of the FS Airlines client's window. Before and after a flight: whenever it
/// likes (every poll). DURING a flight only with a reason — the client's controls or message box changed, its log
/// wrote something that changes its page (a penalty, an event, a new phase), FSA Companion itself pressed or typed
/// something, the pilot asked — plus one look every <see cref="SafetyNet"/> so nothing painted can be missed for
/// long. A capture makes the client redraw its whole window, and the client's mid-flight freezes (2026-11-29) are
/// not explained; hundreds of forced redraws a flight are the one thing FSA Companion did to its drawing.
/// Everything the timed captures read in flight has another source: penalties and events are in the client's log
/// (every "Penalty - …" the page can show is also written as a blackbox event), the phase and touchdown too, and
/// the figures come from the sim.
/// </summary>
public sealed class FsaCapturePolicy
{
    public static readonly TimeSpan SafetyNet = TimeSpan.FromMinutes(5);
    /// <summary>The client repaints a moment after the event that changes its page: a capture sooner than this
    /// after the reason may still show the old page, so the reason stays open for one more.</summary>
    public static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(1.5);

    private readonly object _gate = new();
    /// <summary>One more look this long after a reason: a page whose text is filled in late (the client waiting on
    /// its server) changes nothing else that would say so.</summary>
    public static readonly TimeSpan FollowUp = TimeSpan.FromSeconds(10);

    private bool _wanted = true, _followUp;
    private DateTime _wantedAt = DateTime.MinValue, _lastCapture = DateTime.MinValue;

    /// <summary>Something happened that can change what the client's page shows.</summary>
    public void Want(DateTime nowUtc)
    {
        lock (_gate) { _wanted = true; _followUp = true; _wantedAt = nowUtc; }
    }

    /// <summary>In flight: a capture is due (a reason is open, or the safety net's time has come).</summary>
    public bool Due(DateTime nowUtc)
    {
        lock (_gate) return _wanted || (_followUp && nowUtc - _wantedAt >= FollowUp) || nowUtc - _lastCapture >= SafetyNet;
    }

    public bool Allowed(DateTime nowUtc, bool flightActive) => !flightActive || Due(nowUtc);

    public void Captured(DateTime nowUtc)
    {
        lock (_gate)
        {
            _lastCapture = nowUtc;
            if (nowUtc - _wantedAt >= SettleTime) _wanted = false;
            if (nowUtc - _wantedAt >= FollowUp) _followUp = false;
        }
    }

    /// <summary>
    /// A line of the client's log that changes its page: any event FSA Companion acts on (a phase that is not the
    /// one already known — the client repeats its phase every minute), or a blackbox event other than the routine
    /// flap, gear, light and altitude lines (penalties, failures, "Restored Flight" are all blackbox events).
    /// </summary>
    public static bool IsReason(FsaLogEvent e, string line, string? knownPhase)
    {
        if (e.Kind == FsaLogEventKind.Phase) return !string.Equals(e.Text, knownPhase, StringComparison.Ordinal);
        // the report is being sent: a picture asked for now waits on a frozen window (the page change is a reason itself)
        if (e.Kind is FsaLogEventKind.EndFlightPressed or FsaLogEventKind.ReportSending) return false;
        if (e.Kind != FsaLogEventKind.None) return true;
        int i = line.IndexOf("Event logged:", StringComparison.Ordinal);
        if (i < 0) return false;
        string what = line[(i + 13)..].Trim();
        return !(what.StartsWith("Flaps", StringComparison.OrdinalIgnoreCase) || what.StartsWith("Gear", StringComparison.OrdinalIgnoreCase)
                 || what.StartsWith("Landing Lights", StringComparison.OrdinalIgnoreCase) || what.StartsWith("Altitude", StringComparison.OrdinalIgnoreCase));
    }
}
