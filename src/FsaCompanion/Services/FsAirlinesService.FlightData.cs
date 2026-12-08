using FsaCompanion.Infrastructure;
using FsaCompanion.Sim;

namespace FsaCompanion.Services;

/// <summary>
/// The app's flight data monitoring during an FS Airlines flight: what a real airline's FDM / FOQA programme flags
/// (<see cref="FsaFlightDataWatch"/>). Each exceedance is an ACARS message telling the pilot what was seen and that
/// it goes to the airline with the report, and the flight's events are written AUTOMATICALLY into the client's
/// "Comment for the report" box (after the pilot's own words), so they are filed with the report on FS Airlines
/// where the airline's managers see them (the pilot, 2026-12-07: "put it in client comments, automatically").
/// </summary>
public sealed partial class FsAirlinesService
{
    /// <summary>The client's "Comment for the report" edit box.</summary>
    private const int FsaClientCommentId = 116;

    private readonly FsaFlightDataWatch _flightData = new();
    private DateTime _flightDataCheckedUtc = DateTime.MinValue;

    private void StepFlightData(SimConnectManager.FsaGuardData d, FsaBookedFlight b)
    {
        if (SimFrozenInAir) return;   // paused: the attitude is a frozen picture, not flying
        var started = _flightData.Step(DateTime.UtcNow, d.OnGround > 0.5, d.AglFt, d.BankDeg, d.PitchDeg, d.GForce,
            d.VerticalSpeedFpm, d.GearHandle > 0.5, d.GroundSpeedKts, d.HeadingTrueDeg);
        // stopped on the ground: whatever was still running is final
        var ended = _flightData.TakeEnded(all: d.OnGround > 0.5 && d.GroundSpeedKts < 1);
        if (started.Count == 0 && ended.Count == 0)
        {
            // the box is checked again every 30 seconds while there is something to file: the pilot typing their own
            // comment (here or in the client) can write over the block, and it must still be there at End flight
            if ((DateTime.UtcNow - _flightDataCheckedUtc).TotalSeconds >= 30) WriteFlightDataComment();
            return;
        }
        if (EnsureAcars() is not { } log) return;
        string hq = HeadquartersName(b);
        foreach (var e in started)
        {
            log.FlightData.Add(e);
            Log.Info("fdm", $"{e.Kind}: {e.Words}");
            Acars(FsaAcars.Report($"fdm-{e.Kind}-{e.Utc.Ticks}", "Flight data exceedance", new[]
            {
                $"Flight data: {e.Words}.",
                $"Please watch {e.WatchWhat}. This has been recorded and will be reported to {hq} with your flight report.",
            }, DateTime.UtcNow), "flight data exceedance", repeat: true);
        }
        // an episode's worst value replaces what was recorded when it began
        foreach (var e in ended)
        {
            int i = log.FlightData.FindIndex(x => x.Kind == e.Kind && x.Utc == e.Utc);
            if (i >= 0) log.FlightData[i] = e; else log.FlightData.Add(e);
            Log.Info("fdm", $"{e.Kind} ended: worst {e.Words}");
        }
        SaveAcars();
        WriteFlightDataComment();
    }

    private readonly FsaUpsetGuard _upset = new();

    /// <summary>
    /// The upset guard (<see cref="FsaUpsetGuard"/>): an upset from 10,000 feet up pauses the simulator and says why,
    /// so a pilot who stepped away comes back to an aircraft that can still be recovered. Every frame, flight booked or
    /// not; the setting turns it off.
    /// </summary>
    /// <summary>Raised when the upset guard has paused the simulator, with what was said.</summary>
    public event Action<string>? SimulatorPausedForUpset;

    /// <summary>True while the simulator is still held by the upset guard's pause.</summary>
    public bool UpsetPaused => _upset.Paused;

    /// <summary>Releases the simulator's pause; false when the simulator could not be told.</summary>
    public bool ResumeSimulator()
    {
        bool ok = _sim.ResumeSimulator();
        Log.Info("upset", ok ? "simulator resumed from FSA Companion" : "resume failed");
        return ok;
    }

    private void StepUpsetGuard(SimConnectManager.FsaGuardData d, bool moved)
    {
        if (!S.PauseOnUpset) { _upset.Reset(); return; }
        if (_upset.Step(DateTime.UtcNow, d.OnGround > 0.5, d.AglFt, d.BankDeg, d.PitchDeg, d.VerticalSpeedFpm, d.StallWarning > 0.5, moved,
            d.IasKts, d.PressureAltitudeFt) is not { } why)
            return;
        string level = d.PressureAltitudeFt >= 10000 ? $"flight level {Math.Round(d.PressureAltitudeFt / 100):0}" : $"{d.PressureAltitudeFt:N0} feet";
        Log.Warn("upset", "before the pause: " + _upset.Trace(DateTime.UtcNow));
        bool paused = _sim.PauseSimulator();
        string said = paused
            ? $"Aircraft upset: {why} at {level}, {d.IasKts:0} knots. Simulator paused. To carry on, press Resume simulator in the FSA Companion window, then recover the aircraft."
            : $"Aircraft upset: {why} at {level}, {d.IasKts:0} knots. The simulator could not be paused.";
        Log.Warn("upset", said);
        _warnings.Add((DateTime.UtcNow, said));
        _announcer.Announce(said);
        if (paused) SimulatorPausedForUpset?.Invoke(said);
        if (Guard.FlightActive && EnsureAcars() is { } log)
        {
            Acars(FsaAcars.Report($"upset-{DateTime.UtcNow.Ticks}", "Aircraft upset", new[]
            {
                $"{why} at {level}, {d.IasKts:0} knots indicated, bank {Math.Abs(d.BankDeg):0} degrees, " +
                $"pitch {Math.Abs(d.PitchDeg):0} degrees {(d.PitchDeg <= 0 ? "nose up" : "nose down")}.",
                paused ? "FSA Companion paused the simulator so the aircraft can be recovered. Press Resume simulator in the FSA Companion window to carry on. To recover: autopilot off; if stalled, push forward to unload; roll the wings level; then recover the speed and the altitude."
                       : "FSA Companion could not pause the simulator.",
            }, DateTime.UtcNow), "aircraft upset", repeat: true);
            SaveAcars();
        }
    }

    /// <summary>"BVI HQ" from the flight number's airline letters; "the airline" for a charter or without them.</summary>
    private static string HeadquartersName(FsaBookedFlight b)
    {
        string code = new string((b.Number ?? "").TakeWhile(char.IsLetter).ToArray());
        return !b.IsCharter && code.Length is >= 2 and <= 4 ? $"{code.ToUpperInvariant()} HQ" : "the airline";
    }

    /// <summary>
    /// Puts the delay reason the pilot gave and the flight's events into the client's report comment, after the pilot's
    /// own text, when the client shows the box. Read first, so what the pilot typed is kept; written only when it
    /// changes. Off the UI thread: both are messages to another program's window, which can be slow to answer.
    /// </summary>
    /// <param name="boxNew">The client has just shown the box: nothing seen in it before counts.</param>
    private void WriteFlightDataComment(bool boxNew = false)
    {
        _flightDataCheckedUtc = DateTime.UtcNow;
        // only for the flight under way: the last flight's log is kept until the next one starts, and its lines must
        // not go into the next flight's comment
        if (!Guard.FlightActive || _acars is not { } log || Booked is not { } b || !log.IsFor(FlightKey(b), b.Dep, b.Arr)) return;
        var list = log.FlightData.ToList();
        string? delay = FsaFlightDataWatch.DelayLine(log.DelayReason, log.DelayLateMinutes);
        IntPtr w = _client;
        if ((list.Count == 0 && delay == null) || w == IntPtr.Zero || !_lastControlIds.Contains(FsaClientCommentId)) return;
        if (boxNew) _commentSeen = null;
        _ = Task.Run(() =>
        {
            try
            {
                string now = FsaClientWindow.GetText(w, FsaClientCommentId);
                string want = FsaFlightDataWatch.Comment(now, list, delay);
                if (want == now) { _commentSeen = now; return; }
                // the box changed since the last look and not by this app: the pilot is typing in it. Replacing the
                // text now would lose the words typed between this read and the write and throw the caret to the
                // start, so this look only notes the text; the next (30 seconds on, or the next event) writes
                string? seen = _commentSeen;
                _commentSeen = now;
                if (seen != null && seen != now) return;
                if (FsaClientWindow.SetText(w, FsaClientCommentId, want))
                {
                    _commentSeen = want;
                    Log.Info("fdm", $"report comment: {want.Replace(Environment.NewLine, " | ")}");
                }
            }
            catch (Exception ex) { Log.Warn("fdm", $"report comment: {ex.Message}"); }
        });
    }

    /// <summary>The comment box's text at the last look (after this app's own write, what it wrote).</summary>
    private volatile string? _commentSeen;
}
