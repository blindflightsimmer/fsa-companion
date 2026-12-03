namespace FsaCompanion.Forms;

/// <summary>What a roster should be: how many flights, the time the pilot has today, the aircraft, whether the day
/// ends back where it starts, and (for pilots who may add routes) real-world routes the airline does not fly yet.</summary>
internal sealed class FsaRosterDialog : Form
{
    private readonly ComboBox _mode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 560, AccessibleName = "How to make the roster" };
    private readonly NumericUpDown _flights = new() { Minimum = 1, Maximum = Services.FsaRoster.MaxFlights, Value = 3, Width = 80 };
    private readonly NumericUpDown _hours = new() { Minimum = 1, Maximum = 18, DecimalPlaces = 1, Increment = 0.5m, Value = 8, Width = 80 };
    private readonly ComboBox _aircraft = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 560 };
    private readonly CheckBox _home = new() { Text = "&End the day back where it starts", AutoSize = true, Checked = true };
    private readonly CheckBox _real = new() { AutoSize = true, MaximumSize = new Size(600, 0),
        Text = "Also use &real-world routes the airline does not fly yet (you add each one to the schedule when you get to it)" };

    public int Flights => (int)_flights.Value;
    public decimal Hours => _hours.Value;
    public int AircraftIndex => _aircraft.SelectedIndex;
    public bool EndHome => _home.Checked;
    public bool RealWorld => _real.Visible && _real.Checked;
    /// <summary>"I'll pick the flights myself": an empty roster the pilot adds flights to.</summary>
    public bool Manual => _mode.SelectedIndex == 1;

    public FsaRosterDialog(IReadOnlyList<string> aircraft, int aircraftIndex, bool canAddRoutes, int flights, decimal hours, bool home, bool real, bool manual = false)
    {
        Text = "Create roster";
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        var col = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Padding = new Padding(10) };
        Label L(string t) => new() { Text = t, AutoSize = true, Margin = new Padding(3, 8, 3, 2) };
        _flights.Value = Math.Clamp(flights, 1, Services.FsaRoster.MaxFlights);
        _hours.Value = Math.Clamp(hours, _hours.Minimum, _hours.Maximum);
        _flights.AccessibleName = "How many flights today";
        _hours.AccessibleName = "Time you have today, in hours, flying and turnarounds";
        _aircraft.AccessibleName = "Aircraft";
        _aircraft.Items.AddRange(aircraft.Cast<object>().ToArray());
        if (_aircraft.Items.Count > 0) _aircraft.SelectedIndex = Math.Clamp(aircraftIndex, 0, _aircraft.Items.Count - 1);
        _home.Checked = home;
        _real.Visible = canAddRoutes;
        _real.Checked = canAddRoutes && real;
        _mode.Items.AddRange(new object[] { "Build it for me from the airline's schedule", "I'll pick the flights myself, one after another" });
        _mode.SelectedIndex = manual ? 1 : 0;
        col.Controls.Add(L("&How do you want to make your roster:"));
        col.Controls.Add(_mode);
        col.Controls.Add(L("How many &flights today:"));
        col.Controls.Add(_flights);
        col.Controls.Add(L("&Time you have today, in hours (flying and 45-minute turnarounds):"));
        col.Controls.Add(_hours);
        col.Controls.Add(L("&Aircraft:"));
        col.Controls.Add(_aircraft);
        col.Controls.Add(_home);
        col.Controls.Add(_real);
        var row = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
        var ok = new Button { Text = "&Create roster", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        row.Controls.Add(ok);
        row.Controls.Add(cancel);
        col.Controls.Add(row);
        Controls.Add(col);
        AcceptButton = ok;
        CancelButton = cancel;
        void Apply()
        {
            bool auto = _mode.SelectedIndex == 0;
            foreach (Control c in col.Controls) if (c != _mode && c != row && c is not Label) c.Enabled = auto;
            ok.Text = auto ? "&Create roster" : "&Start picking flights";
        }
        _mode.SelectedIndexChanged += (_, _) => Apply();
        Apply();
        Shown += (_, _) => _mode.Focus();
    }
}
