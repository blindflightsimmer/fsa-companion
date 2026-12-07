using System.Globalization;
using FsaCompanion.Services;

namespace FsaCompanion.Forms;

/// <summary>
/// Add to schedule: the website's Insert Route form, filled in from the trip, for the pilot to check. Every field
/// has a label that is also its accessible name. The website's own defaults for BVI are kept (daily, all aircraft,
/// sim rate 16, the standard ticket price), and "Book it now" is ticked, so the usual case is Enter, Enter.
/// </summary>
internal sealed class FsaAddRouteDialog : Form
{
    private readonly TextBox _number = Box("Flight number", 90, FsaPlanMatch.MaxNumber, upper: true);
    private readonly TextBox _dep = Box("From, ICAO", 90, FsaPlanMatch.MaxIcao, upper: true);
    private readonly TextBox _arr = Box("To, ICAO", 90, FsaPlanMatch.MaxIcao, upper: true);
    private readonly TextBox _depTime = Box("Departure time, UTC, four digits", 70, 5);
    private readonly TextBox _arrTime = Box("Arrival time, UTC, four digits", 70, 5);
    private readonly CheckBox[] _days;
    private readonly TextBox _route = Box("Route (optional)", 520, FsaPlanMatch.MaxRoute);
    private readonly TextBox _remarks = Box("Remarks (optional)", 360, FsaPlanMatch.MaxRemarks);
    private readonly TextBox _stops = Box("Technical stops, ICAO codes separated by spaces (optional)", 360, FsaPlanMatch.MaxRemarks, upper: true);
    private readonly ComboBox _aircraft = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 420, AccessibleName = "Aircraft" };
    private readonly ComboBox _simRate = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 80, AccessibleName = "Maximum sim rate" };
    private readonly TextBox _price = Box("Ticket price in v$ (blank for the standard price)", 80, 4);
    // the website's Limit passengers and Limit cargo (kg), as the charter booking shows them: a box to tick, then the number
    private readonly CheckBox _limitPax = new() { Text = "Limit passengers to", AutoSize = true, FlatStyle = FlatStyle.System };
    private readonly NumericUpDown _limitPaxValue = new() { Minimum = 1, Maximum = 99999, Width = 90, Enabled = false, AccessibleName = "Passenger limit" };
    private readonly CheckBox _limitCargo = new() { Text = "Limit cargo to (kg)", AutoSize = true, FlatStyle = FlatStyle.System };
    private readonly NumericUpDown _limitCargoValue = new() { Minimum = 1, Maximum = 999999, Increment = 500, Width = 100, Enabled = false, AccessibleName = "Cargo limit in kilograms" };
    private readonly CheckBox _bookNow = new() { Text = "&Book it now", Checked = true, AutoSize = true, FlatStyle = FlatStyle.System };
    private readonly List<int?> _aircraftIds = new();

    public FsaNewRoute? Result { get; private set; }
    public bool BookNow => _bookNow.Checked;

    public FsaAddRouteDialog(FsaRouteForm form, FsaNewRoute initial, string tripIcao, IReadOnlyList<FsaAircraft> fleet)
    {
        Text = "Add to schedule";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(640, 620);
        MinimizeBox = MaximizeBox = false;
        var col = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(10) };

        void Field(string label, Control c)
        {
            col.Controls.Add(new Label { Text = label + ":", AutoSize = true, Margin = new Padding(3, 8, 3, 0) });
            col.Controls.Add(c);
        }

        Field("Flight number (the website's next number)", _number);
        Field("From, ICAO", _dep);
        Field("To, ICAO", _arr);
        Field("Departure time, UTC, four digits", _depTime);
        Field("Arrival time, UTC, four digits", _arrTime);
        col.Controls.Add(new Label { Text = "Days it operates:", AutoSize = true, Margin = new Padding(3, 8, 3, 0) });
        var dayRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Width = 580 };
        string[] names = CultureInfo.InvariantCulture.DateTimeFormat.DayNames;
        _days = Enumerable.Range(0, 7).Select(i => new CheckBox
        {
            Text = names[(i + 1) % 7], AutoSize = true, FlatStyle = FlatStyle.System,   // Monday first, as the website
            Checked = initial.Days.Contains((char)('1' + i)),
        }).ToArray();
        dayRow.Controls.AddRange(_days);
        col.Controls.Add(dayRow);
        Field("Route (optional)", _route);
        Field("Remarks (optional)", _remarks);
        Field("Technical stops (optional)", _stops);
        Field("Aircraft", _aircraft);
        Field("Maximum sim rate", _simRate);
        Field("Ticket price in v$ (blank for the standard price)", _price);
        col.Controls.Add(new Label { Text = "Load limits, for every pilot who books this flight (unticked: no limit):", AutoSize = true, Margin = new Padding(3, 8, 3, 0) });
        foreach (var (box, value) in new (CheckBox, NumericUpDown)[] { (_limitPax, _limitPaxValue), (_limitCargo, _limitCargoValue) })
        {
            var row = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
            row.Controls.Add(box);
            row.Controls.Add(value);
            col.Controls.Add(row);
            box.CheckedChanged += (_, _) => value.Enabled = box.Checked;
        }
        _limitPax.Checked = initial.PaxLimit is int;
        if (initial.PaxLimit is int pl) _limitPaxValue.Value = Math.Clamp(pl, (int)_limitPaxValue.Minimum, (int)_limitPaxValue.Maximum);
        _limitCargo.Checked = initial.CargoLimitKg is int;
        if (initial.CargoLimitKg is int cl) _limitCargoValue.Value = Math.Clamp(cl, (int)_limitCargoValue.Minimum, (int)_limitCargoValue.Maximum);
        col.Controls.Add(_bookNow);

        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(3, 12, 3, 3) };
        var ok = new Button { Text = "&Add to schedule", AutoSize = true };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        ok.Click += (_, _) => Submit();
        buttons.Controls.Add(ok);
        buttons.Controls.Add(cancel);
        col.Controls.Add(buttons);
        Controls.Add(col);
        AcceptButton = ok;
        CancelButton = cancel;

        _number.Text = initial.Number;
        _dep.Text = initial.Dep;
        _arr.Text = initial.Arr;
        _depTime.Text = initial.DepTime >= 0 ? initial.DepTime.ToString("0000", CultureInfo.InvariantCulture) : "";
        _arrTime.Text = initial.ArrTime >= 0 ? initial.ArrTime.ToString("0000", CultureInfo.InvariantCulture) : "";
        _route.Text = initial.Route;

        // All aircraft first (how the airline's routes are set up), then the trip's own type, then every type
        _aircraft.Items.Add("All aircraft");
        _aircraftIds.Add(null);
        var tripTypes = fleet.Where(a => tripIcao.Length > 0 && string.Equals(a.Icao, tripIcao, StringComparison.OrdinalIgnoreCase))
            .Select(a => a.TypeId).Where(id => id > 0).ToHashSet();
        foreach (var (id, label) in form.AircraftTypes.Where(t => tripTypes.Contains(t.id)))
        {
            _aircraft.Items.Add($"Only the {label} (your type)");
            _aircraftIds.Add(id);
        }
        foreach (var (id, label) in form.AircraftTypes.Where(t => !tripTypes.Contains(t.id)))
        {
            _aircraft.Items.Add("Only the " + label);
            _aircraftIds.Add(id);
        }
        _aircraft.SelectedIndex = 0;
        foreach (int r in new[] { 1, 2, 4, 8, 16 }) _simRate.Items.Add(r.ToString(CultureInfo.InvariantCulture));
        _simRate.SelectedItem = initial.SimRate.ToString(CultureInfo.InvariantCulture);
        if (_simRate.SelectedIndex < 0) _simRate.SelectedIndex = _simRate.Items.Count - 1;

        // the times are the field most likely to need typing (a trip back has none)
        Shown += (_, _) => (_depTime.Text.Length == 0 ? _depTime : _number).Focus();
    }

    private static TextBox Box(string name, int width, int max, bool upper = false) => new()
    {
        Width = width, MaxLength = max, AccessibleName = name, CharacterCasing = upper ? CharacterCasing.Upper : CharacterCasing.Normal,
    };

    private void Submit()
    {
        int? price = null;
        if (_price.Text.Trim().Length > 0)
        {
            if (!int.TryParse(_price.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int p)) { Refuse("The ticket price must be a whole number, or blank.", _price); return; }
            price = p;
        }
        var route = new FsaNewRoute(
            _number.Text.Trim(), _dep.Text.Trim(), _arr.Text.Trim(),
            FsaPlanMatch.ParseTime(_depTime.Text), FsaPlanMatch.ParseTime(_arrTime.Text),
            string.Concat(Enumerable.Range(0, 7).Where(i => _days[i].Checked).Select(i => (char)('1' + i))),
            _route.Text.Trim(), _remarks.Text.Trim(), _stops.Text.Trim(),
            _aircraftIds[Math.Max(0, _aircraft.SelectedIndex)],
            int.Parse((string)_simRate.SelectedItem!, CultureInfo.InvariantCulture), price,
            _limitPax.Checked ? (int)_limitPaxValue.Value : null, _limitCargo.Checked ? (int)_limitCargoValue.Value : null);
        if (FsaPlanMatch.Validate(route) is { } error)
        {
            Control focus = error.Contains("flight number") ? _number : error.Contains("departure airport") ? _dep
                : error.Contains("destination") || error.Contains("same airport") ? _arr : error.Contains("departure time") ? _depTime
                : error.Contains("arrival time") ? _arrTime : error.Contains("day") ? _days[0] : error.Contains("route") ? _route
                : error.Contains("remarks") ? _remarks : error.Contains("technical") ? _stops
                : error.Contains("passenger limit") ? _limitPaxValue : error.Contains("cargo limit") ? _limitCargoValue : _price;
            Refuse(error, focus);
            return;
        }
        Result = route;
        DialogResult = DialogResult.OK;
    }

    private void Refuse(string message, Control focus)
    {
        MessageBox.Show(this, message, "Add to schedule", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        focus.Focus();
    }
}
