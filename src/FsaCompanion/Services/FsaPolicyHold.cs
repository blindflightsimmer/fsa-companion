namespace FsaCompanion.Services;

/// <summary>
/// What follows a never-submit exit (<see cref="FsaPolicyExit"/>), until the flight can be flown again. Exiting the
/// client aborts the flight, but FS Airlines can keep it saved: the client, started again, may then show its
/// aborted-flight page with Continue Flight and Delete Flight. Continue Flight would carry on the very flight that
/// must not be submitted, so while this hold is on:
/// <list type="bullet">
/// <item>the client is started again (when FSA Companion starts the client at all);</item>
/// <item>on the aborted-flight page, Delete Flight is pressed, which puts the booking back in the hangar;</item>
/// <item>Continue Flight is refused, and a flight that is under way again all the same is exited again
/// (<see cref="Act.Rearm"/>).</item>
/// </list>
/// The hold is short: it ends once the saved flight is deleted, or once the client is back with nothing saved (the
/// booking is then simply flown again with Fly!). It is kept in memory only, so it can never outlive the session and
/// stand in the way of a later, good flight. Pure: <see cref="Step"/> says what to do, <see cref="FsAirlinesService"/> does it.
/// </summary>
public sealed class FsaPolicyHold
{
    public enum Act { None, StartClient, PressDelete, Deleted, Ready, Rearm, DeleteFailed }

    public const int MaxStarts = 3, MaxDeletePresses = 3;
    /// <summary>How long after the exit the client is started again (its process must be gone first).</summary>
    public static readonly TimeSpan StartWait = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan StartRetry = TimeSpan.FromSeconds(20);
    public static readonly TimeSpan DeleteRetry = TimeSpan.FromSeconds(8);
    /// <summary>How long the client must be up, logged in and without a saved flight before the hold ends; also how
    /// long after the exit a flight still showing is the client leaving its page, not a continued flight.</summary>
    public static readonly TimeSpan SettleWait = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(12);

    public bool Active { get; private set; }
    /// <summary>Why the flight must not be submitted (the exit's reason).</summary>
    public string Reason { get; private set; } = "";
    public string Departure { get; private set; } = "";
    /// <summary>The client has shown its aborted-flight page since the exit: a flight under way after that, without
    /// the saved flight having been deleted, is that flight continued.</summary>
    public bool SawSavedFlight { get; private set; }

    private DateTime _since, _nextStart;
    private DateTime? _settledSince, _deletePressedAt, _pageGoneSince;
    private int _starts, _deletePresses;
    private bool _failSaid;

    public void Begin(string reason, string departure, DateTime now)
    {
        Active = true;
        Reason = reason;
        Departure = departure;
        SawSavedFlight = false;
        _since = now;
        _nextStart = now + StartWait;
        _settledSince = _deletePressedAt = _pageGoneSince = null;
        _starts = _deletePresses = 0;
        _failSaid = false;
    }

    public void Clear()
    {
        Active = false;
        SawSavedFlight = false;
    }

    /// <summary>The client logged "Flight started!". True when that is the saved flight carried on (the caller exits
    /// it again); false when it is a new flight from Fly!, which ends the hold.</summary>
    public bool FlightStarted()
    {
        if (!Active) return false;
        if (SawSavedFlight) return true;
        Clear();
        return false;
    }

    /// <param name="clientAlive">The client's window exists.</param>
    /// <param name="loginShowing">The client is on its login page.</param>
    /// <param name="savedFlightPage">The client's aborted-flight page (Continue Flight / Delete Flight) is showing.</param>
    /// <param name="flightShowing">The client shows a flight under way (its End flight button).</param>
    /// <param name="canStartClient">FSA Companion starts the client (the pilot's setting).</param>
    public Act Step(DateTime now, bool clientAlive, bool loginShowing, bool savedFlightPage, bool flightShowing, bool canStartClient)
    {
        if (!Active) return Act.None;
        if (now - _since > MaxAge) { Clear(); return Act.None; }

        if (!clientAlive)
        {
            _settledSince = _pageGoneSince = null;
            if (!canStartClient || _starts >= MaxStarts || now < _nextStart) return Act.None;
            _starts++;
            _nextStart = now + StartRetry;
            return Act.StartClient;
        }

        if (savedFlightPage)
        {
            SawSavedFlight = true;
            _settledSince = _pageGoneSince = null;
            if (_deletePresses >= MaxDeletePresses)
            {
                if (_failSaid || now - _deletePressedAt!.Value < DeleteRetry) return Act.None;
                _failSaid = true;
                return Act.DeleteFailed;
            }
            if (_deletePressedAt is { } at && now - at < DeleteRetry) return Act.None;
            _deletePresses++;
            _deletePressedAt = now;
            return Act.PressDelete;
        }

        // a flight under way: the saved flight continued. Not in the first moments after the exit, when the client
        // can still be showing the page it is leaving
        if (flightShowing && now - _since >= SettleWait) return Act.Rearm;
        if (loginShowing || flightShowing) { _settledSince = _pageGoneSince = null; return Act.None; }

        if (SawSavedFlight)
        {
            // the saved-flight page has gone and no flight is under way: it was deleted (by us or by the pilot)
            _pageGoneSince ??= now;
            if (now - _pageGoneSince.Value < TimeSpan.FromSeconds(3)) return Act.None;
            Clear();
            return Act.Deleted;
        }
        _settledSince ??= now;
        if (now - _settledSince.Value < SettleWait) return Act.None;
        Clear();
        return Act.Ready;
    }

    /// <summary>Spoken when Delete Flight could not be pressed.</summary>
    public const string DeleteFailedText =
        "FSA Companion could not press Delete Flight in the FS Airlines client. Press Delete Flight yourself on the Flight tab: the saved flight must not be continued.";

    public static string DeletedText(string departure) =>
        "The flight that was not submitted has been deleted in the FS Airlines client, so your booking is back in the hangar" +
        (departure.Length > 0 ? $" at {departure}" : "") + ". Press Fly! when you are ready to fly it again.";

    public const string ReadyText =
        "The FS Airlines client is running with no saved flight to settle. Your booking is kept: press Fly! when you are ready to fly it again.";

    public static string ContinuedText(string reason) =>
        $"This flight was continued, but {reason}, so it still must not be submitted. FSA Companion is exiting the FS Airlines client again.";

    /// <summary>Said when Continue Flight is pressed in FSA Companion during the hold.</summary>
    public static string ContinueRefusedText(string reason) =>
        $"Not continued: {reason}, so under the airline's policy this flight must not be submitted. Delete Flight puts it back in the hangar, to fly again.";
}
