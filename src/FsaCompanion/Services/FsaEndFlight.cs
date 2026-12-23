namespace FsaCompanion.Services;

/// <summary>
/// Says what the FS Airlines client is doing between End flight and the uploaded report, because the client itself
/// says nothing: End flight only opens a page with the report's comment, a second button there sends it, and while it
/// sends the client's window is frozen, which looks and sounds like a crash. Pilots pressed End flight again and again
/// (2026-12-23: 38 s on the page, then 18 s frozen while FS Airlines' server was slow to answer).
///
/// Pure: told about the client's log and page, and asked once a second what is due. What the logs of seven flights
/// showed: "Button clicked: End flight", the page (its comment box), then "FlightTimer.dArriveSeconds" in the second
/// the report starts to go, whichever button sent it (End flight again on most, Next on one; twice nobody pressed
/// anything and it went by itself 301 s after End flight), then "Report uploaded successfully" 1 to 18 s later.
/// </summary>
public sealed class FsaEndFlight
{
    public enum Stage { Idle, Pressed, Page, Sending }

    /// <summary>One reminder this long after the page opened: long enough to type a short comment.</summary>
    public const int RemindSeconds = 30;
    /// <summary>A normal upload is done by now: past it, the pilot is told it is still going.</summary>
    public const int StillSendingSeconds = 15;
    /// <summary>Past this, it may not have gone through.</summary>
    public const int NoAnswerSeconds = 120;
    /// <summary>The page gone this long with nothing sent: the pilot left it.</summary>
    public const int PageGoneSeconds = 5;

    private DateTime _since, _pageSeen;
    private string _button = "";
    private bool _saidPage, _reminded, _saidSending, _saidStill;

    public Stage Current { get; private set; }

    /// <summary>The page is waiting for the pilot, or the report is on its way: the client's silence is expected.</summary>
    public bool Active => Current is Stage.Page or Stage.Sending;

    /// <summary>The report is going and has not taken too long: another press would only be queued up.</summary>
    public bool Sending => Current == Stage.Sending;

    public void Reset() => Current = Stage.Idle;

    /// <summary>An event from the client's log, while a flight is under way.</summary>
    public void OnLog(FsaLogEventKind kind, DateTime nowUtc)
    {
        switch (kind)
        {
            case FsaLogEventKind.EndFlightPressed when Current == Stage.Idle:
                Current = Stage.Pressed;
                _since = nowUtc;
                _saidPage = _reminded = _saidSending = _saidStill = false;
                break;
            case FsaLogEventKind.ReportSending when Current != Stage.Sending:
                Current = Stage.Sending;
                _since = nowUtc;
                _saidSending = _saidStill = false;
                break;
            case FsaLogEventKind.ReportUploaded or FsaLogEventKind.ReportUploadFailed or FsaLogEventKind.FlightAborted
                or FsaLogEventKind.FlightStarted or FsaLogEventKind.ClientReset:
                Reset();
                break;
        }
    }

    /// <summary>The client's page, as last read.</summary>
    /// <param name="commentBox">The report's comment box is showing.</param>
    /// <param name="sendButton">The caption of the button there that sends the report, or empty when it could not be read.</param>
    public void OnPage(bool commentBox, string sendButton, DateTime nowUtc)
    {
        if (commentBox)
        {
            if (Current == Stage.Pressed) { Current = Stage.Page; _since = nowUtc; }
            if (sendButton.Length > 0) _button = sendButton;
            _pageSeen = nowUtc;
        }
        else if (Current == Stage.Page && (nowUtc - _pageSeen).TotalSeconds >= PageGoneSeconds) Reset();
    }

    /// <summary>What to say now, or null. Each line once.</summary>
    /// <param name="important">The line is said even with the client's events silenced.</param>
    public string? Due(DateTime nowUtc, out bool important)
    {
        important = false;
        double s = (nowUtc - _since).TotalSeconds;
        string press = _button.Length == 0 ? "use the button that sends it"
            : _button.Equals("End flight", StringComparison.OrdinalIgnoreCase) ? "press End flight again to send it" : $"press {_button} to send it";
        switch (Current)
        {
            case Stage.Page when !_saidPage:
                _saidPage = true;
                return $"The report is not sent yet. Add a comment if you like, then {press}.";
            case Stage.Page when !_reminded && s >= RemindSeconds:
                _reminded = true;
                return $"The report is still waiting: {press}. The client sends it by itself about 5 minutes after End flight.";
            case Stage.Sending when s >= NoAnswerSeconds:
                Reset();
                important = true;
                return "The FS Airlines client has been sending the report for 2 minutes with no answer. It may not have gone through. Leave the client open: "
                     + "if it could not send it, it offers Upload Report.";
            case Stage.Sending when !_saidStill && s >= StillSendingSeconds:
                _saidSending = _saidStill = true;
                return "Still sending. FS Airlines is slow to answer. Leave the client open, no need to press anything.";
            case Stage.Sending when !_saidSending:
                _saidSending = true;
                return "Sending the report. The client may stop responding for a moment.";
        }
        return null;
    }
}
