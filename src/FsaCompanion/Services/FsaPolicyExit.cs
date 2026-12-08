namespace FsaCompanion.Services;

/// <summary>
/// The airline's rule that some flights must never be submitted (<see cref="FsaPolicy"/>): a landing FS Airlines
/// records as harder than the limit (<see cref="Infrastructure.UserSettings.FsAirlinesHardLandingLimitFpm"/>, 800 feet
/// per minute by default), or a penalty such as wrong airport or crash. The report uploads only after End flight,
/// minutes after the touchdown, so there is time: once the aircraft has slowed on the ground, the client's own Exit
/// is pressed and its "Abort flight?" question ("Confirm to abort the flight", OK or Cancel) answered OK. Exit keeps the booking (it goes back to the hangar at
/// the departure airport), which is why Exit is used and the client is never killed. Waiting for the aircraft to
/// slow keeps all of this out of the landing roll. Pure: <see cref="Step"/> says what to do next,
/// <see cref="FsAirlinesService"/> does it.
/// </summary>
public sealed class FsaPolicyExit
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
    /// <summary>Why the flight must not be submitted, as a clause ("FS Airlines gave a wrong airport penalty"); every
    /// reason found, joined with "and".</summary>
    public string Reason { get; private set; } = "";
    /// <summary>Why closing failed, for the pilot (Failed only).</summary>
    public string FailReason { get; private set; } = "";

    /// <summary>Under way: the flight must not be ended, and the client's question is FSA Companion's to answer.</summary>
    public bool Active => Current is Stage.WaitingToSlow or Stage.ExitPressed;

    /// <summary>The flight must not be ended: closing is under way, or failed and is the pilot's to do.</summary>
    public bool BlocksEndFlight => Active || Current == Stage.Failed;

    private bool _immediate;
    /// <summary>The exit does not wait for the aircraft to slow (a crash).</summary>
    public bool Immediate => _immediate;
    private DateTime _exitAt;
    private DateTime? _answeredAt;
    private int _exitPresses, _answers;

    /// <summary>Whether a touchdown breaks the hard-landing rule. A limit of 0 or less switches it off.</summary>
    public static bool OverLimit(int touchdownFpm, int limitFpm) => limitFpm > 0 && Math.Abs(touchdownFpm) > limitFpm;

    /// <summary>
    /// A reason this flight must not be submitted. Returns true when it is NEW (the caller says it); a reason
    /// already known, or arriving once the client has been exited, returns false. While already arming, a further
    /// reason (a wrong airport after a hard landing) is added, not restarted.
    /// </summary>
    /// <param name="immediate">Exit at once, without waiting for the aircraft to slow: a crash has ended the
    /// flight, there is no landing roll to keep out of, and the sooner the client is out the less can be uploaded.</param>
    public bool Arm(string reason, DateTime now, bool immediate = false)
    {
        LastArmAddedReason = false;
        if (Current == Stage.Closed || Reason.Contains(reason, StringComparison.OrdinalIgnoreCase)) return false;
        if (immediate) _immediate = true;
        if (Active || Current == Stage.Failed)
        {
            LastArmAddedReason = Reason.Length > 0;
            Reason = Reason.Length == 0 ? reason : $"{Reason}, and {reason}";
            return true;
        }
        Current = Stage.WaitingToSlow;
        _immediate = immediate;
        Reason = reason;
        FailReason = "";
        _answeredAt = null;
        _exitPresses = _answers = 0;
        return true;
    }

    /// <summary>The last <see cref="Arm"/> that returned true added its reason to a rule already under way (so only the
    /// new reason is worth saying: <see cref="AddedText"/>), rather than starting the rule.</summary>
    public bool LastArmAddedReason { get; private set; }

    /// <summary>The client logged that it aborted the flight after our Exit: the rule has done its job, even if
    /// the client stays open. True when this finished it.</summary>
    public bool MarkAborted()
    {
        if (Current != Stage.ExitPressed) return false;
        Current = Stage.Closed;
        return true;
    }

    /// <summary>A new flight, or one the client stopped itself: the rule starts afresh.</summary>
    public void Reset()
    {
        Current = Stage.Idle;
        Reason = "";
        FailReason = "";
        _exitMissingSince = null;
        _immediate = false;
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
            // no deadline: nothing is submitted before End flight, so after a touch-and-go (or a penalty in the air)
            // this waits for the landing to slow rather than closing the client in the air. With no sim reading at
            // all it goes at once.
            if (slowOnGround == false && !_immediate) return (Act.None, -1);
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

    /// <summary>How long the Exit button may go unseen before giving up: one read of a busy client that misses it
    /// (a 250 ms timeout) must not hand a flight that should not be submitted back to the pilot for good.</summary>
    public static readonly TimeSpan ExitButtonWait = TimeSpan.FromSeconds(10);
    private DateTime? _exitMissingSince;

    private (Act, int) PressExit(DateTime now, bool exitAvailable)
    {
        if (!exitAvailable)
        {
            _exitMissingSince ??= now;
            return now - _exitMissingSince.Value < ExitButtonWait ? (Act.None, -1) : Fail("its Exit button is not showing");
        }
        _exitMissingSince = null;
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

    private static string Sentence(string clause) => clause.Length == 0 ? clause : char.ToUpperInvariant(clause[0]) + clause[1..];

    /// <summary>Spoken when a reason is found.</summary>
    public static string ArmedText(string reason, bool immediate = false) =>
        $"{Sentence(reason)}, so under the airline's policy this flight must not be submitted. " +
        (immediate ? "FSA Companion is exiting the FS Airlines client now. Your booking is kept."
                   : "Once you have slowed down, FSA Companion will exit the FS Airlines client. Your booking is kept.");

    /// <summary>Spoken for a further reason while the rule is already under way: the reason alone (the rule was said
    /// moments ago), and that the exit is now at once when this reason makes it so.</summary>
    public static string AddedText(string reason, bool immediate = false) =>
        $"Also, {reason}." + (immediate ? " FSA Companion is exiting the FS Airlines client now." : "");

    /// <summary>The rule's sentence after the touchdown rate has just been said ("FS Airlines touchdown rate 850 feet
    /// per minute."): the limit, without the rate again.</summary>
    public static string HardLandingRuleText(int limitFpm, bool added = false) =>
        added ? AddedText($"that is harder than the airline's limit of {limitFpm} feet per minute", immediate: true)
              : ArmedText($"that is harder than the airline's limit of {limitFpm} feet per minute", immediate: true);

    /// <summary>Spoken, and shown in the dialog, once the client has closed.</summary>
    /// <param name="startsClient">FSA Companion starts the client again itself and deletes the saved flight
    /// (<see cref="FsaPolicyHold"/>); otherwise the pilot is told to.</param>
    public static string ClosedText(string reason, string departure, bool startsClient = false) =>
        $"FSA Companion exited the FS Airlines client because {reason}. The flight was not submitted. Your booking is kept. " +
        (startsClient
            ? "FSA Companion is starting the client again, and deletes the aborted flight if the client has saved it, so you can fly it again"
            : "Start the FS Airlines client again and press Delete Flight if it offers it, then fly the flight again") +
        (departure.Length > 0 ? $" from {departure}." : ".") +
        (startsClient ? "" : " Do not press Continue Flight.");

    /// <summary>Spoken when the client could not be closed: the pilot must do it.</summary>
    public static string FailedText(string reason) =>
        $"FSA Companion could not exit the FS Airlines client: {reason}. Do not end the flight. " +
        "Press Exit in the FS Airlines client and answer OK to abort, so it is not submitted.";
}
