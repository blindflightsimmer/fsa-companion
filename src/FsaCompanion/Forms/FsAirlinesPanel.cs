using FsaCompanion.Services;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Forms;

/// <summary>
/// The FS Airlines tab of the Settings dialog. The airline
/// defaults to BVI virtual and its key (blank fields mean "use the default"); the username and password are only
/// needed for the website features (booked flight, booking, reports) — the password is stored DPAPI-protected.
/// Status lines are read-only TextBoxes so they are in the tab order (the VATSIM panel's rule).
/// </summary>
public class FsAirlinesPanel : UserControl
{
    private readonly CheckBox _events = new() { Text = "Speak FS Airlines flight events (phases, touchdown, report)", AutoSize = true, FlatStyle = FlatStyle.System };
    private readonly CheckBox _acarsSound = new() { Text = "Play the ACARS chime when a message arrives (the sound is Sounds\\acars.wav in the FSA Companion folder; replace it with any WAV you prefer)", AutoSize = true, MaximumSize = new Size(520, 0), FlatStyle = FlatStyle.System };
    private readonly CheckBox _schedule = new() { Text = "Say when an ACARS message arrives (its type only, for example \"ACARS: landing data received\"; the messages are in the In flight view's ACARS list)", AutoSize = true, MaximumSize = new Size(520, 0), FlatStyle = FlatStyle.System };
    private readonly ComboBox _scheduleUpdates = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300, AccessibleName = "ACARS schedule updates in cruise" };
    private static readonly int[] ScheduleChoices = { 30, 60, 0 };
    private readonly ComboBox _quietApproach = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300, AccessibleName = "Quiet on the approach: hold news that can wait" };
    private static readonly int[] QuietChoices = { 0, 3000, 5000, 10000 };
    private readonly CheckBox _guard = new() { Text = "Warn before FS Airlines penalties (taxi speed, 250 knots below 10,000 feet, low altitude, sim rate, parking brake)", AutoSize = true, FlatStyle = FlatStyle.System };
    private readonly CheckBox _report = new() { Text = "Speak the flight report after it is uploaded", AutoSize = true, FlatStyle = FlatStyle.System };
    private readonly CheckBox _labels = new() { Text = "Fix the FS Airlines client's screen reader labels", AutoSize = true, FlatStyle = FlatStyle.System };
    private readonly CheckBox _startClient = new() { Text = "Start the FS Airlines client when FSA Companion starts", AutoSize = true, FlatStyle = FlatStyle.System };
    private readonly CheckBox _clientAutoLogin = new() { Text = "Log the FS Airlines client in automatically (turns on its own Automatic login at startup)", AutoSize = true, MaximumSize = new Size(520, 0), FlatStyle = FlatStyle.System };
    private readonly CheckBox _clientAutosaveOff = new() { Text = "Set the FS Airlines client's autosave to None (a precaution: the client has frozen mid-flight and lost flights; without autosave, Continue Flight after an abort has nothing to continue from)", AutoSize = true, MaximumSize = new Size(520, 0), FlatStyle = FlatStyle.System };
    private readonly CheckBox _clientReadOnlyFuel = new() { Text = "Set the FS Airlines client's fueling method to Read Only (you fuel through the aircraft; airliner add-ons ignore the client's own fuelling)", AutoSize = true, MaximumSize = new Size(520, 0), FlatStyle = FlatStyle.System };
    private readonly CheckBox _hideClient = new() { Text = "Hide the FS Airlines client in the system tray (FSA Companion still reads and works it)", AutoSize = true, MaximumSize = new Size(520, 0), FlatStyle = FlatStyle.System };
    private readonly CheckBox _acknowledge = new() { Text = "Press OK on the FS Airlines client's messages for me when I have not answered within a minute (the client tracks nothing while a message is up; questions with a choice are never answered for you)", AutoSize = true };
    private readonly CheckBox _weather = new() { Text = "Warn me when the destination's weather is poor, with nearby airports that have better weather (checked 200 and 80 miles out)", AutoSize = true };
    private readonly CheckBox _hardLanding = new() { Text = "Exit the FS Airlines client after a landing harder than the limit, so the flight is not submitted", AutoSize = true, FlatStyle = FlatStyle.System };
    private readonly CheckBox _policyPenalty = new() { Text = "Exit the FS Airlines client after a penalty the airline's policy says must not be submitted (wrong airport, crash, very hard landing, gear up or water landing, serious ground accident, out of fuel)", AutoSize = true, MaximumSize = new Size(520, 0), FlatStyle = FlatStyle.System };
    private readonly NumericUpDown _hardLandingLimit = new() { Minimum = 100, Maximum = 3000, Increment = 50, Value = 800, Width = 90, AccessibleName = "Hard landing limit, feet per minute" };
    private readonly TextBox _vaId = new() { Width = 120, AccessibleName = "Airline ID (blank for BVI virtual)" };
    private readonly TextBox _key = new() { Width = 260, AccessibleName = "Airline API key (blank for the built-in BVI key)" };
    private readonly TextBox _user = new() { Width = 260, AccessibleName = "FS Airlines username" };
    private readonly TextBox _password = new() { Width = 260, UseSystemPasswordChar = true, AccessibleName = "FS Airlines password" };
    private readonly TextBox _simbrief = new() { Width = 260, AccessibleName = "SimBrief username" };
    private readonly Button _test = new() { Text = "&Test connection and sign-in", AutoSize = true };
    private readonly TextBox _status = new() { Width = 520, ReadOnly = true, AccessibleName = "Connection status", Text = "Not tested." };
    private string _storedPassword = "";
    /// <summary>What the password box shows for a saved password that has not been touched: never a password itself.</summary>
    internal const string PasswordPlaceholder = "        ";
    private bool _passwordEdited;

    public FsAirlinesPanel()
    {
        AutoScroll = true;
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(12) };
        Label L(string t) => new() { Text = t, AutoSize = true, Margin = new Padding(3, 10, 3, 0) };
        flow.Controls.Add(new Label
        {
            Text = "FSA Companion reads the FS Airlines client, speaks its events and warns before its penalties. " +
                   "Your FS Airlines username and password are only needed for your booked flight, booking, packages, fleet and reports.",
            AutoSize = true, MaximumSize = new Size(520, 0),
        });
        flow.Controls.Add(_events);
        flow.Controls.Add(_schedule);
        flow.Controls.Add(_acarsSound);
        flow.Controls.Add(L("ACARS schedule updates in cruise (the schedule report on reaching cruise comes either way):"));
        _scheduleUpdates.Items.AddRange(new object[] { "At most every 30 minutes", "At most every hour", "Off" });
        flow.Controls.Add(_scheduleUpdates);
        flow.Controls.Add(new Label { Text = "Quiet on the approach: hold news that can wait", AutoSize = true });
        _quietApproach.Items.AddRange(new object[] { "Off", "Below 3,000 feet", "Below 5,000 feet", "Below 10,000 feet" });
        flow.Controls.Add(_quietApproach);
        flow.Controls.Add(_guard);
        flow.Controls.Add(_report);
        flow.Controls.Add(_labels);
        flow.Controls.Add(_startClient);
        flow.Controls.Add(_clientAutoLogin);
        flow.Controls.Add(_clientReadOnlyFuel);
        flow.Controls.Add(_clientAutosaveOff);
        flow.Controls.Add(_hideClient);
        flow.Controls.Add(_acknowledge);
        flow.Controls.Add(_weather);
        _startClient.CheckedChanged += (_, _) => _clientAutoLogin.Enabled = _clientReadOnlyFuel.Enabled = _clientAutosaveOff.Enabled = _startClient.Checked;
        flow.Controls.Add(_policyLocked);
        flow.Controls.Add(_hardLanding);
        flow.Controls.Add(_hardLandingLimitLabel = L("Hard landing limit, feet per minute:"));
        flow.Controls.Add(_hardLandingLimit);
        _hardLanding.CheckedChanged += (_, _) => _hardLandingLimit.Enabled = _hardLanding.Checked;
        flow.Controls.Add(_policyPenalty);
        _vaId.TextChanged += (_, _) => ShowPolicyLock();
        flow.Controls.Add(L("Airline ID (blank for BVI virtual):"));
        flow.Controls.Add(_vaId);
        flow.Controls.Add(L("Airline API key (blank for the built-in BVI key):"));
        flow.Controls.Add(_key);
        flow.Controls.Add(L("FS Airlines username:"));
        flow.Controls.Add(_user);
        flow.Controls.Add(L("FS Airlines password:"));
        flow.Controls.Add(_password);
        flow.Controls.Add(L("SimBrief username (to use your latest SimBrief plan):"));
        flow.Controls.Add(_simbrief);
        flow.Controls.Add(_test);
        flow.Controls.Add(_status);
        Controls.Add(flow);

        _password.TextChanged += (_, _) =>
        {
            // the first change made on top of the placeholder by another way than a key (Paste from the context menu):
            // the placeholder's spaces come out of what was put in
            if (!_passwordEdited && _password.Text.Length > PasswordPlaceholder.Length && _password.Text.Contains(PasswordPlaceholder)
                && !string.IsNullOrEmpty(_storedPassword))
            {
                _passwordEdited = true;
                string typed = _password.Text.Remove(_password.Text.IndexOf(PasswordPlaceholder, StringComparison.Ordinal), PasswordPlaceholder.Length);
                _password.Text = typed;
                _password.SelectionStart = typed.Length;
                return;
            }
            _passwordEdited = true;
        };
        // a saved password shows as a placeholder (spaces behind the password dots). The first key typed replaces
        // ALL of it, wherever the cursor is: typed after or between the spaces, they used to be saved as part of
        // the password
        _password.KeyPress += (_, e) =>
        {
            if (_passwordEdited || _password.Text != PasswordPlaceholder) return;
            if (!char.IsControl(e.KeyChar) || e.KeyChar == '\b') _password.Clear();   // (sets _passwordEdited)
        };
        _password.KeyDown += (_, e) =>
        {
            bool paste = e.Control && e.KeyCode == Keys.V || e.Shift && e.KeyCode == Keys.Insert;
            if ((e.KeyCode == Keys.Delete || paste) && !_passwordEdited && _password.Text == PasswordPlaceholder) _password.Clear();
        };
        _test.Click += async (_, _) => await TestAsync();
    }

    private Label? _hardLandingLimitLabel;

    /// <summary>For BVI virtual the two never-submit rules are the airline's, not the pilot's: they are always on,
    /// and this says so in place of the tick boxes. A read-only text box, so it is reached with Tab.</summary>
    private readonly TextBox _policyLocked = new()
    {
        ReadOnly = true, Multiline = true, Width = 520, Height = 64, TabStop = true,
        AccessibleName = "BVI virtual's never-submit rules",
        Text = "BVI virtual's rules are always on and cannot be changed here: FSA Companion exits the FS Airlines client, so the flight is not submitted, " +
               "after a landing harder than 800 feet per minute, or a wrong airport, crash, very hard landing, gear up or water landing, serious ground accident or out of fuel penalty.",
    };

    private void ShowPolicyLock()
    {
        string va = _vaId.Text.Trim();
        bool locked = va.Length == 0 ? FsaPolicy.RulesLocked(FsaDefaults.VaId) : int.TryParse(va, out int id) && FsaPolicy.RulesLocked(id);
        _policyLocked.Visible = locked;
        _hardLanding.Visible = _hardLandingLimit.Visible = _policyPenalty.Visible = !locked;
        if (_hardLandingLimitLabel != null) _hardLandingLimitLabel.Visible = !locked;
    }

    public void LoadFrom(UserSettings s)
    {
        _events.Checked = s.FsAirlinesSpeakEvents;
        _schedule.Checked = s.SpeakAcars;
        _acarsSound.Checked = s.AcarsSound;
        int sched = Array.IndexOf(ScheduleChoices, s.ScheduleUpdateMinutes);
        _scheduleUpdates.SelectedIndex = sched >= 0 ? sched : 0;
        int quiet = Array.IndexOf(QuietChoices, s.QuietApproachFt);
        _quietApproach.SelectedIndex = quiet >= 0 ? quiet : 2;
        _guard.Checked = s.FsAirlinesPenaltyGuard;
        _report.Checked = s.FsAirlinesSpeakReport;
        _labels.Checked = s.FsAirlinesFixClientLabels;
        _hardLanding.Checked = s.FsAirlinesHardLandingLimitFpm > 0;
        _hardLandingLimit.Value = Math.Clamp(s.FsAirlinesHardLandingLimitFpm > 0 ? s.FsAirlinesHardLandingLimitFpm : 800,
            (int)_hardLandingLimit.Minimum, (int)_hardLandingLimit.Maximum);
        _hardLandingLimit.Enabled = _hardLanding.Checked;
        _policyPenalty.Checked = s.FsAirlinesExitOnPolicyPenalty;
        _startClient.Checked = s.FsAirlinesStartClient;
        _clientAutoLogin.Checked = s.FsAirlinesClientAutoLogin;
        _clientAutoLogin.Enabled = s.FsAirlinesStartClient;
        _clientReadOnlyFuel.Checked = s.FsAirlinesClientReadOnlyFuel;
        _clientReadOnlyFuel.Enabled = s.FsAirlinesStartClient;
        _clientAutosaveOff.Checked = s.FsAirlinesClientAutosaveOff;
        _clientAutosaveOff.Enabled = s.FsAirlinesStartClient;
        _hideClient.Checked = s.FsAirlinesHideClient;
        _acknowledge.Checked = s.FsAirlinesAcknowledgeMessages;
        _weather.Checked = s.WarnDestinationWeather;
        _vaId.Text = s.FsAirlinesVaId > 0 ? s.FsAirlinesVaId.ToString() : "";
        ShowPolicyLock();
        _key.Text = s.FsAirlinesApiKey;
        _user.Text = s.FsAirlinesUsername;
        _simbrief.Text = s.SimBriefUsername;
        _storedPassword = s.FsAirlinesPasswordProtected;
        _password.Text = string.IsNullOrEmpty(_storedPassword) ? "" : PasswordPlaceholder;
        _passwordEdited = false;
    }

    public bool Validate(out string error, out Control? focus)
    {
        error = ""; focus = null;
        if (_vaId.Text.Trim().Length > 0 && (!int.TryParse(_vaId.Text.Trim(), out int id) || id <= 0))
        {
            error = "The airline ID must be a number, or blank for BVI virtual.";
            focus = _vaId;
            return false;
        }
        return true;
    }

    public void ApplyTo(UserSettings s)
    {
        s.FsAirlinesSpeakEvents = _events.Checked;
        s.SpeakAcars = _schedule.Checked;
        s.AcarsSound = _acarsSound.Checked;
        s.ScheduleUpdateMinutes = ScheduleChoices[Math.Max(0, _scheduleUpdates.SelectedIndex)];
        s.QuietApproachFt = QuietChoices[Math.Max(0, _quietApproach.SelectedIndex)];
        s.FsAirlinesPenaltyGuard = _guard.Checked;
        s.FsAirlinesSpeakReport = _report.Checked;
        s.FsAirlinesFixClientLabels = _labels.Checked;
        s.FsAirlinesHardLandingLimitFpm = _hardLanding.Checked ? (int)_hardLandingLimit.Value : 0;
        s.FsAirlinesExitOnPolicyPenalty = _policyPenalty.Checked;
        s.FsAirlinesStartClient = _startClient.Checked;
        s.FsAirlinesClientAutoLogin = _clientAutoLogin.Checked;
        s.FsAirlinesClientReadOnlyFuel = _clientReadOnlyFuel.Checked;
        s.FsAirlinesClientAutosaveOff = _clientAutosaveOff.Checked;
        s.FsAirlinesHideClient = _hideClient.Checked;
        s.FsAirlinesAcknowledgeMessages = _acknowledge.Checked;
        s.WarnDestinationWeather = _weather.Checked;
        s.FsAirlinesVaId = int.TryParse(_vaId.Text.Trim(), out int id) && id > 0 ? id : 0;
        s.FsAirlinesApiKey = _key.Text.Trim();
        s.FsAirlinesUsername = _user.Text.Trim();
        s.FsAirlinesPasswordProtected = PasswordToStore();
        s.SimBriefUsername = _simbrief.Text.Trim();
    }

    private string PasswordToStore() =>
        !_passwordEdited || _password.Text == PasswordPlaceholder ? _storedPassword   // the placeholder is never saved
        : _password.Text.Length == 0 ? "" : FsaSecret.Protect(_password.Text);

    /// <summary>One airline call with the entered key, then a sign-in if a username is given. Uses the values in
    /// the boxes (not yet saved).</summary>
    private async Task TestAsync()
    {
        if (_testing) return;   // a second press while the first test runs
        _testing = true;
        _status.Text = "Testing...";
        bool fromButton = _test.Focused;
        try
        {
            int va = int.TryParse(_vaId.Text.Trim(), out int id) && id > 0 ? id : FsaDefaults.VaId;
            string key = _key.Text.Trim().Length > 0 ? _key.Text.Trim() : FsaDefaults.ApiKey;
            var api = new FsaApiClient(() => (va, key));
            var airline = await api.GetAirlineNameAsync();
            if (!airline.Ok) { _status.Text = airline.Explain() + "."; return; }
            string msg = $"Connected to {airline.Data}.";
            if (_user.Text.Trim().Length > 0)
            {
                string pw = _passwordEdited && _password.Text != PasswordPlaceholder ? _password.Text : FsaSecret.Unprotect(_storedPassword);
                var login = await api.LoginAsync(_user.Text.Trim(), pw);
                msg += login.Ok && login.Data != null && (login.Data.VaId <= 0 || login.Data.VaId == va)
                    ? $" Signed in as {login.Data.Name} {login.Data.Surname}, {login.Data.Rank}, at {login.Data.Location}."
                    : login.Ok ? " " + FsAirlinesService.NotMember + "."
                    // only a refusal means the username or password: a network failure says what it was
                    : login.Status is "INVALID" or "NOT FOUND" or "LOGIN" or "NOT VA MEMBER" || pw.Length == 0
                        ? " Sign-in failed. " + FsAirlinesService.SignInRefused + "."
                        : " Sign-in failed. " + login.Explain() + ".";
            }
            else msg += " Enter your username and password to use your booked flight, booking and reports.";
            _status.Text = msg;
        }
        finally
        {
            _testing = false;
            // focus moves to the result once it is written, so the screen reader reads it (a read-only box
            // changing its text under focus is not announced); the button stays in the tab order meanwhile
            if (fromButton && _test.Focused) _status.Focus();
        }
    }

    private bool _testing;
}
