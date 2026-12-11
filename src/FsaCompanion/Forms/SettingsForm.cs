using FsaCompanion.Controls;
using FsaCompanion.Infrastructure;
using FsaCompanion.NavData;

namespace FsaCompanion.Forms;

/// <summary>
/// Settings: an FS Airlines tab (sign-in, airline, what is spoken) and a General tab (speech, hotkeys, the
/// navigation database). Works on a copy; OK saves it, Cancel throws it away. Status lines are read-only TextBoxes
/// so a screen reader reaches them with Tab.
/// </summary>
public sealed class SettingsForm : Form
{
    private readonly UserSettings _settings;
    private readonly FsAirlinesPanel _fsa = new() { Dock = DockStyle.Fill };
    private readonly ComboBox _speech = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 420, AccessibleName = "Speech output" };
    private readonly CheckBox _hotkeys = new()
    {
        Text = "Use the global hotkeys: one shows this window, one speaks the status, from any program",
        AutoSize = true, FlatStyle = FlatStyle.System,
    };
    private readonly ComboBox _hotkeyMods = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, AccessibleName = "Hotkey modifier keys" };
    private readonly ComboBox _showKey = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 100, AccessibleName = "Key that shows this window" };
    private readonly ComboBox _statusKey = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 100, AccessibleName = "Key that speaks the status" };
    private readonly ComboBox _acarsKey = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 100, AccessibleName = "Key that reads ACARS messages" };
    private readonly CheckBox _updates = new() { Text = "Check for a new version when FSA Companion starts", AutoSize = true, FlatStyle = FlatStyle.System };
    private readonly CheckBox _welcome = new() { Text = "When FSA Companion starts, say your pilot location and who leads the standings this week", AutoSize = true, FlatStyle = FlatStyle.System };
    private readonly CheckBox _liveNotices = new() { Text = "Say when another pilot of the airline starts a flight or lands", AutoSize = true, FlatStyle = FlatStyle.System };
    private readonly CheckBox _competition = new() { Text = "Speak and show the friendly competition: places climbed, personal bests, firsts and milestones after a flight, and the Monday recap and who passed you when FSA Companion starts, in a window as well", AutoSize = true, MaximumSize = new Size(520, 0), FlatStyle = FlatStyle.System };
    private readonly CheckBox _messages = new() { Text = "Show new crew-centre messages in a window when they arrive (spoken when FSA Companion is not in front)", AutoSize = true, MaximumSize = new Size(520, 0), FlatStyle = FlatStyle.System };
    private readonly CheckBox _stands = new() { Text = "Suggest a stand the booked aircraft fits, at departure and on arrival", AutoSize = true, FlatStyle = FlatStyle.System };
    private readonly CheckBox _briefingRoom = new() { Text = "Open the briefing room before SimBrief: weather at your landing time, VATSIM events and traffic, winds on the way, and the extra fuel dispatch suggests", AutoSize = true, MaximumSize = new Size(520, 0), FlatStyle = FlatStyle.System };
    private readonly CheckBox _vatsimAtc = new() { Text = "Say which airports have ATC online on VATSIM when I book, and suggest flights to them in Flight suggestions", AutoSize = true, MaximumSize = new Size(520, 0), FlatStyle = FlatStyle.System };
    private readonly CheckBox _vatsimStands = new() { Text = "Check suggested stands against VATSIM, so a stand another pilot is parked on is not suggested", AutoSize = true, MaximumSize = new Size(520, 0), FlatStyle = FlatStyle.System };
    private readonly CheckBox _pauseOnUpset = new() { Text = "Pause the simulator if the aircraft upsets from 10,000 feet up (bank beyond 40 degrees, a steep pitch or dive, or the stall warning), so it can still be recovered when you get back", AutoSize = true, MaximumSize = new Size(520, 0), FlatStyle = FlatStyle.System };
    private readonly CheckBox _debrief = new() { Text = "After a report is filed, open the flight debrief: approach, landing, the flight, race the clock and money, with Share my flight", AutoSize = true, MaximumSize = new Size(520, 0), FlatStyle = FlatStyle.System };
    private readonly ComboBox _weightUnit = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 360, AccessibleName = "Weights" };
    private readonly ComboBox _distanceUnit = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 360, AccessibleName = "Runway lengths and distances" };
    private readonly CheckBox _scheduleRoutes = new() { Text = "When I book a scheduled flight with Find a flight, update that flight's route and times in the airline schedule from my SimBrief plan (only if your account may edit the schedule)", AutoSize = true, MaximumSize = new Size(520, 0), FlatStyle = FlatStyle.System };
    private readonly TextBox _navPath = new() { Width = 420, AccessibleName = "Navigation database file (blank to find it automatically)" };
    private readonly Button _browse = new() { Text = "&Browse...", AutoSize = true };
    private readonly TextBox _navStatus = new() { Width = 520, ReadOnly = true, AccessibleName = "Navigation database status" };

    public SettingsForm(UserSettings current)
    {
        _settings = current.Clone();
        Text = "FSA Companion Settings";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(640, 600);
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;

        var tabs = new AccessibleTabControl { Dock = DockStyle.Fill, AccessibleName = "" };
        var fsaPage = new TabPage("FS Airlines");
        fsaPage.Controls.Add(_fsa);
        tabs.TabPages.Add(fsaPage);
        tabs.TabPages.Add(BuildGeneralTab());

        var ok = new Button { Text = "OK", DialogResult = DialogResult.None, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(8) };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        Controls.Add(tabs);
        Controls.Add(buttons);
        AcceptButton = ok;
        CancelButton = cancel;
        ok.Click += (_, _) => Save();

        _fsa.LoadFrom(_settings);
        _speech.Items.AddRange(new object[] { "Screen reader (NVDA, JAWS and others)", "Windows speech (used only when no screen reader is running)" });
        _speech.SelectedIndex = _settings.AnnouncementMode == "SAPI" ? 1 : 0;
        _hotkeys.Checked = _settings.GlobalHotkeys;
        _hotkeyMods.Items.AddRange(HotkeyChoice.ModifierNames);
        _hotkeyMods.SelectedItem = HotkeyChoice.Modifiers(_settings.HotkeyModifiers);
        _showKey.Items.AddRange(HotkeyChoice.KeyNames);
        _showKey.SelectedItem = HotkeyChoice.Key(_settings.ShowWindowHotkey, HotkeyChoice.DefaultShowKey);
        _statusKey.Items.AddRange(HotkeyChoice.KeyNames);
        _statusKey.SelectedItem = HotkeyChoice.Key(_settings.StatusHotkey, HotkeyChoice.DefaultStatusKey);
        _acarsKey.Items.AddRange(HotkeyChoice.KeyNames);
        _acarsKey.SelectedItem = HotkeyChoice.Key(_settings.AcarsHotkey, HotkeyChoice.DefaultAcarsKey);
        _updates.Checked = _settings.CheckForUpdates;
        _welcome.Checked = _settings.SpeakWelcome;
        _competition.Checked = _settings.SpeakCompetitionNews;
        _messages.Checked = _settings.ShowCrewCentreMessages;
        _liveNotices.Checked = _settings.SpeakLiveFlightNotices;
        _stands.Checked = _settings.SuggestStands;
        _vatsimStands.Checked = _settings.CheckVatsimStands;
        _vatsimAtc.Checked = _settings.ShowVatsimAtc;
        _briefingRoom.Checked = _settings.BriefingRoom;
        _scheduleRoutes.Checked = _settings.UpdateScheduleRoutes;
        _weightUnit.Items.AddRange(new object[] { "As my FS Airlines account", "Kilograms", "Pounds" });
        _weightUnit.SelectedIndex = _settings.WeightUnit switch { "kg" => 1, "lbs" => 2, _ => 0 };
        _distanceUnit.Items.AddRange(new object[] { "Feet and metres", "Feet", "Metres" });
        _distanceUnit.SelectedIndex = _settings.DistanceUnit switch { "feet" => 1, "metres" => 2, _ => 0 };
        _debrief.Checked = _settings.ShowFlightDebrief;
        _pauseOnUpset.Checked = _settings.PauseOnUpset;
        _navPath.Text = _settings.NavDatabasePath;
        _navPath.TextChanged += (_, _) => ShowNavStatus();
        _browse.Click += (_, _) => Browse();
        ShowNavStatus();
    }

    private TabPage BuildGeneralTab()
    {
        var page = new TabPage("General");
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(12) };
        Label L(string t) => new() { Text = t, AutoSize = true, Margin = new Padding(3, 10, 3, 0), MaximumSize = new Size(560, 0) };
        flow.Controls.Add(L("Speech output:"));
        flow.Controls.Add(_speech);
        flow.Controls.Add(_hotkeys);
        string modsHelp = "Ctrl+Alt+Shift is least likely to clash with the simulator, MSFS Blind " +
                          "Assist or your screen reader. On some keyboards Ctrl+Alt is the AltGr key, so a Ctrl+Alt " +
                          "hotkey can stop you typing a character.";
        flow.Controls.Add(L("Hotkey modifier keys. " + modsHelp));
        _hotkeyMods.AccessibleDescription = modsHelp;   // the label is not in the tab order
        flow.Controls.Add(_hotkeyMods);
        flow.Controls.Add(L("Key that shows this window:"));
        flow.Controls.Add(_showKey);
        flow.Controls.Add(L("Key that speaks the status:"));
        flow.Controls.Add(_statusKey);
        flow.Controls.Add(L("Key that reads ACARS messages:"));
        flow.Controls.Add(_acarsKey);
        flow.Controls.Add(_updates);
        flow.Controls.Add(_welcome);
        flow.Controls.Add(_competition);
        flow.Controls.Add(_liveNotices);
        flow.Controls.Add(_messages);
        flow.Controls.Add(_stands);
        flow.Controls.Add(_vatsimStands);
        flow.Controls.Add(_vatsimAtc);
        flow.Controls.Add(_briefingRoom);
        flow.Controls.Add(_debrief);
        flow.Controls.Add(_pauseOnUpset);
        flow.Controls.Add(_scheduleRoutes);
        flow.Controls.Add(L("Weights (fuel, cargo, packages, the load sheet and every ACARS message). \"As my FS Airlines account\" uses the same unit as the FS Airlines client's own pages."));
        flow.Controls.Add(_weightUnit);
        flow.Controls.Add(L("Runway lengths and distances in the takeoff and landing data:"));
        flow.Controls.Add(_distanceUnit);
        string navHelp = "It names airports, suggests a landing runway, lists nearby " +
                         "airports when diverting and powers the wrong-airport warning. FSA Companion finds the one " +
                         "MSFS Blind Assist builds by itself; leave this blank unless yours is elsewhere.";
        flow.Controls.Add(L("Navigation database (optional). " + navHelp));
        _navPath.AccessibleDescription = navHelp;
        var row = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
        row.Controls.Add(_navPath);
        row.Controls.Add(_browse);
        flow.Controls.Add(row);
        flow.Controls.Add(_navStatus);
        page.Controls.Add(flow);
        return page;
    }

    private bool _autoLooked;
    private string? _autoFound;

    /// <summary>The database found by itself, looked for once while the window is open (the search scans the running
    /// processes, so not on every key typed in the box).</summary>
    private string? AutoDatabase()
    {
        if (!_autoLooked) { _autoFound = NavDatabase.Find(null)?.DatabasePath; _autoLooked = true; }
        return _autoFound;
    }

    private void ShowNavStatus()
    {
        string chosen = _navPath.Text.Trim();
        string? auto = chosen.Length > 0 && File.Exists(chosen) ? null : AutoDatabase();
        _navStatus.Text = chosen.Length > 0
            ? File.Exists(chosen)
                ? $"Using {chosen}."
                : "That file does not exist." + (auto != null ? $" Until it does, {auto} is used." : "")
            : auto != null
                ? $"Using {auto}."
                : "No navigation database found. Without one, airports are named by their codes and the runway suggestion, nearby airports and wrong-airport warning are unavailable. MSFS Blind Assist builds one.";
    }

    private void Browse()
    {
        using var dlg = new OpenFileDialog { Title = "Choose a navigation database", Filter = "SQLite database (*.sqlite)|*.sqlite|All files (*.*)|*.*" };
        if (dlg.ShowDialog(this) == DialogResult.OK) _navPath.Text = dlg.FileName;
    }

    /// <summary>Focus on a control wherever it is: its tab page is selected first (a control on a page that is not
    /// showing cannot take the focus, so the pilot was left on OK with nothing pointing at the problem).</summary>
    private static void FocusOnItsTab(Control? c)
    {
        if (c == null) return;
        for (Control? p = c.Parent; p != null; p = p.Parent)
            if (p is TabPage page && page.Parent is TabControl tabs) { tabs.SelectedTab = page; break; }
        c.Focus();
    }

    private void Save()
    {
        if (!_fsa.Validate(out string error, out Control? focus))
        {
            MessageBox.Show(this, error, "Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            FocusOnItsTab(focus);
            return;
        }
        if (_hotkeys.Checked && (Equals(_showKey.SelectedItem, _statusKey.SelectedItem) || Equals(_acarsKey.SelectedItem, _showKey.SelectedItem)
                                 || Equals(_acarsKey.SelectedItem, _statusKey.SelectedItem)))
        {
            MessageBox.Show(this, "The three hotkeys need different keys.", "Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            FocusOnItsTab(Equals(_showKey.SelectedItem, _statusKey.SelectedItem) ? _statusKey : _acarsKey);
            return;
        }
        _fsa.ApplyTo(_settings);
        _settings.HotkeyModifiers = HotkeyChoice.Modifiers(_hotkeyMods.SelectedItem as string);
        _settings.ShowWindowHotkey = HotkeyChoice.Key(_showKey.SelectedItem as string, HotkeyChoice.DefaultShowKey);
        _settings.StatusHotkey = HotkeyChoice.Key(_statusKey.SelectedItem as string, HotkeyChoice.DefaultStatusKey);
        _settings.AcarsHotkey = HotkeyChoice.Key(_acarsKey.SelectedItem as string, HotkeyChoice.DefaultAcarsKey);
        _settings.AnnouncementMode = _speech.SelectedIndex == 1 ? "SAPI" : "ScreenReader";
        _settings.GlobalHotkeys = _hotkeys.Checked;
        _settings.CheckForUpdates = _updates.Checked;
        _settings.SpeakWelcome = _welcome.Checked;
        _settings.SpeakCompetitionNews = _competition.Checked;
        _settings.ShowCrewCentreMessages = _messages.Checked;
        _settings.SpeakLiveFlightNotices = _liveNotices.Checked;
        _settings.SuggestStands = _stands.Checked;
        _settings.CheckVatsimStands = _vatsimStands.Checked;
        _settings.ShowVatsimAtc = _vatsimAtc.Checked;
        _settings.BriefingRoom = _briefingRoom.Checked;
        _settings.UpdateScheduleRoutes = _scheduleRoutes.Checked;
        _settings.WeightUnit = _weightUnit.SelectedIndex switch { 1 => "kg", 2 => "lbs", _ => "account" };
        _settings.DistanceUnit = _distanceUnit.SelectedIndex switch { 1 => "feet", 2 => "metres", _ => "both" };
        _settings.ShowFlightDebrief = _debrief.Checked;
        _settings.PauseOnUpset = _pauseOnUpset.Checked;
        _settings.NavDatabasePath = _navPath.Text.Trim();
        SettingsManager.Replace(_settings);
        DialogResult = DialogResult.OK;
        Close();
    }
}
