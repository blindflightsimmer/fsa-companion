using System.Globalization;
using FsaCompanion.Services;

namespace FsaCompanion.Forms;

/// <summary>
/// The In flight view's ACARS section: the flight's company messages, newest first, "(new)" until opened; under it
/// the selected message, one fact per line (a list, so a screen reader arrows through it line by line and never says
/// "edit, read only"); and, for the company's delay question, the reasons and Send. Enter on a message goes to its
/// text. Refreshed with the In flight list; the line the pilot is on keeps its words until they move off it.
/// </summary>
public sealed partial class FsAirlinesForm
{
    private readonly Label _acarsHeading = Heading("ACARS messages (newest first; Enter reads one, Delete removes one)");
    private readonly DisplayListBox _acarsList = List("ACARS messages", 140);
    private readonly Label _acarsMessageHeading = Heading("Message");
    // a read-only text box, not a list: NVDA moves through it by word and character as well as by line, and each new
    // message starts at its first line (a list kept the line reached in the previous message)
    private readonly TextBox _acarsMessage = new()
    {
        Multiline = true, ReadOnly = true, WordWrap = false, ScrollBars = ScrollBars.Both, Width = 760, Height = 220,
        AccessibleName = "ACARS message", TabStop = true, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 10f),
    };
    private readonly FlowLayoutPanel _acarsReply = Row();
    private readonly ComboBox _acarsReason = Combo("Delay reason", 360);
    private readonly Button _acarsSend = new() { Text = "Se&nd reason", AutoSize = true };
    private readonly FlowLayoutPanel _acarsRequest = Row();
    private readonly TextBox _acarsRequestIcao = new() { Width = 80, MaxLength = 4, CharacterCasing = CharacterCasing.Upper, AccessibleName = "Airport for a weather request, ICAO code" };
    private readonly Button _acarsRequestButton = new() { Text = "Re&quest weather", AutoSize = true };
    private List<string> _acarsIds = new();
    private string? _acarsShownId;
    private bool _acarsOn, _acarsRendering;

    private void BuildAcarsPanel(FlowLayoutPanel col)
    {
        col.Controls.Add(_acarsHeading);
        col.Controls.Add(_acarsList);
        col.Controls.Add(_acarsMessageHeading);
        col.Controls.Add(_acarsMessage);
        _acarsReply.Controls.Add(new Label { Text = "Reason for the delay:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) });
        _acarsReply.Controls.Add(_acarsReason);
        _acarsReply.Controls.Add(_acarsSend);
        col.Controls.Add(_acarsReply);
        _acarsRequest.Controls.Add(new Label { Text = "Weather request, airport (ICAO):", AutoSize = true, Margin = new Padding(3, 6, 3, 3) });
        _acarsRequest.Controls.Add(_acarsRequestIcao);
        _acarsRequest.Controls.Add(_acarsRequestButton);
        col.Controls.Add(_acarsRequest);
        _acarsRequestButton.Click += async (_, _) => await RequestAcarsWeatherAsync();
        _acarsRequestIcao.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; await RequestAcarsWeatherAsync(); } };
        _acarsReason.Items.AddRange(FsaAcars.DelayReasons);
        _acarsReason.SelectedIndex = 0;
        _acarsList.SelectedIndexChanged += (_, _) => { if (!_acarsRendering) ShowAcarsMessage(markRead: _acarsList.Focused); };
        _acarsList.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; ShowAcarsMessage(markRead: true); AcarsMessageToTop(); _acarsMessage.Focus(); }
            else if (e.KeyCode == Keys.Delete) { e.Handled = e.SuppressKeyPress = true; DeleteAcarsMessage(); }
        };
        _acarsList.GotFocus += (_, _) => ShowAcarsMessage(markRead: true);
        _acarsSend.Click += (_, _) => SendAcarsReason();
        SetAcarsVisible(false);
    }

    private void SetAcarsVisible(bool on)
    {
        _acarsOn = on;
        _acarsHeading.Visible = _acarsList.Visible = _acarsMessageHeading.Visible = _acarsMessage.Visible = _acarsRequest.Visible = on;
        _acarsReply.Visible = on && SelectedAcars() is { ReplyOptions: not null, Reply: null };
    }

    private FsaAcarsMessage? SelectedAcars()
    {
        int i = _acarsList.SelectedIndex;
        return i >= 0 && i < _acarsIds.Count ? _svc.AcarsMessages.FirstOrDefault(m => m.Id == _acarsIds[i]) : null;
    }

    private static string AcarsLine(FsaAcarsMessage m) =>
        $"{m.Utc.ToString("HH:mm", CultureInfo.InvariantCulture)} UTC, {m.Title}" + (m.ReplyOptions != null && m.Reply == null ? ", answer needed" : "") + (m.Read ? "" : " (new)");

    /// <summary>The message list from the service, the pilot's place kept by message, not by position (a new message
    /// arrives at the top).</summary>
    private void RenderAcars()
    {
        if (!_acarsOn) return;
        _acarsRendering = true;
        try { RenderAcarsCore(); }
        finally { _acarsRendering = false; }
        ShowAcarsMessage(markRead: false);
    }

    private void RenderAcarsCore()
    {
        var msgs = _svc.AcarsMessages;
        string? keep = SelectedAcars()?.Id;
        var lines = msgs.Select(AcarsLine).ToList();
        // the line the pilot is on keeps its words while it is the same message (it would be read again)
        if (_acarsList.Focused && keep != null && msgs.ToList().FindIndex(m => m.Id == keep) is int at and >= 0
            && _acarsList.SelectedIndex >= 0 && _acarsList.SelectedIndex < _acarsList.Items.Count && _acarsList.Items[_acarsList.SelectedIndex] is string kept)
            lines[at] = kept;
        _acarsIds = msgs.Select(m => m.Id).ToList();
        if (lines.Count == 0)
        {
            _acarsList.SetLines(new[] { "No messages yet. The final load sheet, takeoff data and departure weather come when the flight starts; a report at each stage; the arrival weather and landing data about 200 miles out." });
            _acarsList.AccessibleName = "ACARS messages, none yet";
            SetAcarsMessageText("");
            _acarsShownId = null;
            _acarsReply.Visible = false;
            return;
        }
        _acarsList.SetLines(lines);
        int unread = msgs.Count(m => !m.Read);
        _acarsList.AccessibleName = unread > 0 ? $"ACARS messages, {msgs.Count}, {unread} new" : $"ACARS messages, {msgs.Count}";
        int sel = keep != null ? _acarsIds.IndexOf(keep) : -1;
        if (sel < 0) sel = 0;
        if (_acarsList.SelectedIndex != sel) _acarsList.SelectedIndex = sel;
    }

    /// <summary>The selected message in the message list, and the delay reasons when it asks for one.</summary>
    private void ShowAcarsMessage(bool markRead)
    {
        if (SelectedAcars() is not { } m)
        {
            SetAcarsMessageText("");
            _acarsShownId = null;
            _acarsReply.Visible = false;
            return;
        }
        string text = string.Join(Environment.NewLine, new[] { $"{m.Title}, received {m.Utc.ToString("HH:mm", CultureInfo.InvariantCulture)} UTC." }.Concat(m.Lines));
        if (_acarsShownId != m.Id || _acarsMessage.Text != text)
        {
            bool sameMessage = _acarsShownId == m.Id;
            _acarsShownId = m.Id;
            _acarsMessage.AccessibleName = $"ACARS message: {m.Title}";
            // a message whose text changed (a reply sent) keeps the reader where they were; a new one starts at the top
            int caret = sameMessage ? Math.Min(_acarsMessage.SelectionStart, text.Length) : 0;
            SetAcarsMessageText(text, caret);
        }
        _acarsReply.Visible = _acarsOn && m.ReplyOptions != null && m.Reply == null;
        if (markRead && !m.Read) _svc.MarkAcarsRead(m.Id);
    }

    /// <summary>The message box's text with the caret at <paramref name="caret"/> and nothing selected: a text box
    /// tabbed into after its text was set selects all of it, and the screen reader then reads the whole message in one
    /// breath instead of its first line.</summary>
    private void SetAcarsMessageText(string text, int caret = 0)
    {
        _acarsMessage.Text = text;
        _acarsMessage.Select(caret, 0);
        _acarsMessage.ScrollToCaret();
    }

    /// <summary>Enter on a message: read it from the top, wherever the box was left.</summary>
    private void AcarsMessageToTop()
    {
        _acarsMessage.Select(0, 0);
        _acarsMessage.ScrollToCaret();
    }

    /// <summary>A weather request: the airport's report, forecast and ATIS as a message; the result is said, and the
    /// new message selected so the next Tab reads it.</summary>
    private bool _acarsRequesting;

    private async Task RequestAcarsWeatherAsync()
    {
        // a busy flag, not disabling the button: disabling the focused button moves the screen reader elsewhere
        if (_acarsRequesting) return;
        _acarsRequesting = true;
        try
        {
            string said = await _svc.RequestAcarsWeatherAsync(_acarsRequestIcao.Text);
            RenderAcars();
            if (said.Contains("received") && _acarsList.Items.Count > 0) { _acarsList.SelectedIndex = 0; ShowAcarsMessage(markRead: false); }
            SayResult(said);
        }
        finally { _acarsRequesting = false; }
    }

    /// <summary>Delete on a message: gone from the list, the next one (or the one above, at the end) selected.</summary>
    private void DeleteAcarsMessage()
    {
        if (SelectedAcars() is not { } m) return;
        int at = _acarsList.SelectedIndex;
        _svc.DeleteAcars(m.Id);
        _acarsShownId = null;
        _acarsRendering = true;
        try
        {
            RenderAcarsCore();
            if (_acarsIds.Count > 0) _acarsList.SelectedIndex = Math.Min(at, _acarsIds.Count - 1);
        }
        finally { _acarsRendering = false; }
        ShowAcarsMessage(markRead: false);
        SayResult($"{m.Title} deleted.");
    }

    private void SendAcarsReason()
    {
        if (SelectedAcars() is not { ReplyOptions: not null, Reply: null } m) { SayResult("Choose the delay question in the ACARS list first."); return; }
        string reason = _acarsReason.SelectedItem as string ?? FsaAcars.DelayReasons[^1];
        _svc.SendDelayReason(m.Id, reason);
        _acarsReply.Visible = false;
        _acarsShownId = null;
        ShowAcarsMessage(markRead: false);
        SayResult($"Delay reason sent: {reason}.");
        _acarsList.Focus();
    }
}
