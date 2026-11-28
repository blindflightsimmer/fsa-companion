namespace FsaCompanion.Services;

/// <summary>
/// The airline's hard-landing rule: a landing FS Airlines records as harder than the limit
/// (<see cref="Infrastructure.UserSettings.FsAirlinesHardLandingLimitFpm"/>, 800 feet per minute by default) must not
/// be submitted. The report uploads only after End flight, minutes after the touchdown, so there is time: once the
/// aircraft has slowed on the ground, the client's own Exit is pressed and its "Abort flight?" question answered
/// Yes. Exit keeps the booking (it goes back to the hangar at the departure airport), which is why Exit is used
/// and the client is never killed. Waiting for the aircraft to slow keeps all of this out of the landing roll.
/// Pure: <see cref="Step"/> says what to do next, <see cref="FsAirlinesService"/> does it.
/// </summary>
public sealed class FsaHardLandingAbort
{
    public enum Stage { Idle, WaitingToSlow, ExitPressed, Closed, Failed }

    public enum Act { None, PressExit, AnswerQuestion, Closed, Failed }

    /// <summary>Ground speed below which the landing roll is over.</summary>
    public const double SlowKts = 40;
    /// <summary>How long after Exit the client's question may take to appear before Exit is pressed again.</summary>
    public static readonly TimeSpan QuestionWait = TimeSpan.FromSeconds(8);
    /// <summary>How long after answering the client may take to close.</summary>
    public static readonly TimeSpan CloseWait = TimeSpan.FromSeconds(12);
    public const int MaxExitPresses = 2, MaxAnswers = 3;

    public Stage Current { get; private set; } = Stage.Idle;
    public int TouchdownFpm { get; private set; }
    public int LimitFpm { get; private set; }
    /// <summary>Why closing failed, for the pilot (Failed only).</summary>
    public string FailReason { get; private set; } = "";

    /// <summary>Under way: the flight must not be ended, and the client's question is FSA Companion's to answer.</summary>
    public bool Active => Current is Stage.WaitingToSlow or Stage.ExitPressed;

    /// <summary>The flight must not be ended: closing is under way, or failed and is the pilot's to do.</summary>
    public bool BlocksEndFlight => Active || Current == Stage.Failed;

    private DateTime _exitAt;
    private DateTime? _answeredAt;
    private int _exitPresses, _answers;

    /// <summary>Whether a touchdown breaks the rule. A limit of 0 or less switches the rule off.</summary>
    public static bool OverLimit(int touchdownFpm, int limitFpm) => limitFpm > 0 && Math.Abs(touchdownFpm) > limitFpm;

    /// <summary>A touchdown over the limit. A second one (a bounce, a touch-and-go) while already arming keeps the harder.</summary>
    public void Arm(int touchdownFpm, int limitFpm, DateTime now)
    {
        if (Active)
        {
            if (Math.Abs(touchdownFpm) > Math.Abs(TouchdownFpm)) TouchdownFpm = touchdownFpm;
            return;
        }
        Current = Stage.WaitingToSlow;
        TouchdownFpm = touchdownFpm;
        LimitFpm = limitFpm;
        FailReason = "";
        _answeredAt = null;
        _exitPresses = _answers = 0;
    }

    /// <summary>A new flight: the rule starts afresh.</summary>
    public void Reset()
    {
        Current = Stage.Idle;
        FailReason = "";
    }

    /// <param name="clientAlive">The client's window still exists.</param>
    /// <param name="slowOnGround">True when the sim says the aircraft is on the ground below <see cref="SlowKts"/>,
    /// false when it says otherwise, null when there is no fresh sim reading.</param>
    /// <param name="exitAvailable">The client's Exit button is showing.</param>
    /// <param name="questionButtons">The labels of the client's open question's buttons, or null when none is open.</param>
    /// <returns>What to do, and for <see cref="Act.AnswerQuestion"/> which button to press.</returns>
    public (Act act, int button) Step(DateTime now, bool clientAlive, bool? slowOnGround, bool exitAvailable, IReadOnlyList<string>? questionButtons)
    {
        if (!Active) return (Act.None, -1);
        if (!clientAlive)
        {
            Current = Stage.Closed;
            return (Act.Closed, -1);
        }

        if (Current == Stage.WaitingToSlow)
        {
            if (questionButtons != null) return (Act.None, -1);   // a question of the client's own is open: the pilot's to answer first
            // no deadline: nothing is submitted before End flight, so after a touch-and-go this waits for the final
            // landing to slow rather than closing the client in the air. With no sim reading at all it goes at once.
            if (slowOnGround == false) return (Act.None, -1);
            return PressExit(now, exitAvailable);
        }

        // Exit pressed: answer the client's question, then wait for it to close
        if (questionButtons != null)
        {
            int yes = Affirmative(questionButtons);
            if (yes < 0) return Fail("it asked something FSA Companion does not recognise");
            if (_answeredAt is { } at && now - at < TimeSpan.FromSeconds(3)) return (Act.None, -1);   // give the answer time to land
            if (_answers >= MaxAnswers) return Fail("it kept asking");
            _answers++;
            _answeredAt = now;
            return (Act.AnswerQuestion, yes);
        }
        if (_answeredAt is { } answered)
            return now - answered > CloseWait ? Fail("it did not close after the question was answered") : (Act.None, -1);
        if (now - _exitAt <= QuestionWait) return (Act.None, -1);
        return _exitPresses < MaxExitPresses ? PressExit(now, exitAvailable) : Fail("it did not respond to Exit");
    }

    private (Act, int) PressExit(DateTime now, bool exitAvailable)
    {
        if (!exitAvailable) return Fail("its Exit button is not showing");
        Current = Stage.ExitPressed;
        _exitAt = now;
        _exitPresses++;
        return (Act.PressExit, -1);
    }

    private (Act, int) Fail(string reason)
    {
        Current = Stage.Failed;
        FailReason = reason;
        return (Act.Failed, -1);
    }

    /// <summary>The Yes button (else OK) of a question, or -1.</summary>
    public static int Affirmative(IReadOnlyList<string> labels)
    {
        static string Clean(string s) => s.Replace("&", "").Trim();
        for (int i = 0; i < labels.Count; i++) if (Clean(labels[i]).Equals("Yes", StringComparison.OrdinalIgnoreCase)) return i;
        for (int i = 0; i < labels.Count; i++) if (Clean(labels[i]).Equals("OK", StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    /// <summary>Spoken at the touchdown.</summary>
    public static string ArmedText(int touchdownFpm, int limitFpm) =>
        $"That is harder than the airline's limit of {limitFpm} feet per minute, so this flight must not be submitted. " +
        "Once you have slowed down, FSA Companion will exit the FS Airlines client. Your booking is kept.";

    /// <summary>Spoken, and shown in the dialog, once the client has closed.</summary>
    public static string ClosedText(int touchdownFpm, int limitFpm, string departure) =>
        $"FSA Companion exited the FS Airlines client because FS Airlines recorded a touchdown of {Math.Abs(touchdownFpm)} feet per minute, " +
        $"harder than the airline's limit of {limitFpm}. The flight was not submitted. Your booking is kept" +
        (departure.Length > 0 ? $", back in the hangar at {departure}." : ".");

    /// <summary>Spoken when the client could not be closed: the pilot must do it.</summary>
    public static string FailedText(string reason) =>
        $"FSA Companion could not exit the FS Airlines client: {reason}. Do not end the flight. " +
        "Press Exit in the FS Airlines client and answer Yes to abort, so it is not submitted.";
}
