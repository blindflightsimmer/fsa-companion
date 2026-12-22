using System.Globalization;
using FsaCompanion.Services;

namespace FsaCompanion.Forms;

/// <summary>
/// The Logbook's All flights window: every flight the pilot has flown, by year and month. Each choice says how many
/// flights it has, so the count is read with it and nothing needs announcing; the list below changes in place. Enter
/// on a flight reads its report into the list under it. Opens on the newest year, whole year.
/// </summary>
internal sealed class FsaAllFlightsDialog : Form
{
    private readonly IReadOnlyList<FsaAirlineFlight> _history;
    private readonly Func<string, string> _airportName;
    private readonly Func<int, Task<List<string>?>> _readReport;
    private readonly ComboBox _year = Box("Year"), _month = Box("Month");
    private readonly DisplayListBox _list = new() { Width = 750, Height = 270, Font = new Font("Segoe UI", 10f) };
    private readonly DisplayListBox _report = new() { Width = 750, Height = 180, AccessibleName = "Report", Font = new Font("Segoe UI", 10f) };
    private readonly List<(int year, int flights)> _years;
    private List<int?> _months = new();
    private List<FsaAirlineFlight> _shown = new();
    private bool _filling, _reading;

    /// <param name="readReport">Reads one flight's report as lines; null when it could not be read (already said).</param>
    public FsaAllFlightsDialog(IReadOnlyList<FsaAirlineFlight> history, Func<string, string> airportName, Func<int, Task<List<string>?>> readReport)
    {
        _history = history;
        _airportName = airportName;
        _readReport = readReport;
        _years = FsaFlightHistory.Years(history);

        Text = $"All flights, {FsaFlightHistory.Count(_years.Sum(y => y.flights))}";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(800, 660);
        var col = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(8) };
        var pick = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
        pick.Controls.Add(Caption("&Year:"));
        pick.Controls.Add(_year);
        pick.Controls.Add(Caption("&Month:"));
        pick.Controls.Add(_month);
        col.Controls.Add(pick);
        col.Controls.Add(Caption("&Flights (Enter opens the report):"));
        col.Controls.Add(_list);
        col.Controls.Add(Caption("&Report:"));
        col.Controls.Add(_report);
        // no AcceptButton: Enter in the list opens the report
        var close = new Button { Text = "&Close", DialogResult = DialogResult.Cancel, AutoSize = true };
        col.Controls.Add(close);
        CancelButton = close;
        Controls.Add(col);

        foreach (var (y, n) in _years) _year.Items.Add($"{y}, {FsaFlightHistory.Count(n)}");
        _year.SelectedIndexChanged += (_, _) => FillMonths();
        _month.SelectedIndexChanged += (_, _) => { if (!_filling) FillList(); };
        _list.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; await OpenReportAsync(); } };
        _list.DoubleClick += async (_, _) => await OpenReportAsync();
        if (_years.Count > 0) _year.SelectedIndex = 0;
    }

    /// <summary>The months of the chosen year; the month already chosen is kept when that year has flights in it.</summary>
    private void FillMonths()
    {
        if (_year.SelectedIndex < 0) return;
        int? keep = _month.SelectedIndex >= 0 ? _months[_month.SelectedIndex] : null;
        var (year, total) = _years[_year.SelectedIndex];
        var months = FsaFlightHistory.Months(_history, year);
        _filling = true;
        _months = months.Select(m => (int?)m.month).Prepend(null).ToList();
        _month.Items.Clear();
        _month.Items.Add($"Whole year, {FsaFlightHistory.Count(total)}");
        foreach (var (m, n) in months) _month.Items.Add($"{MonthName(m)}, {FsaFlightHistory.Count(n)}");
        _month.SelectedIndex = Math.Max(0, _months.IndexOf(keep));
        _filling = false;
        FillList();
    }

    private void FillList()
    {
        if (_year.SelectedIndex < 0 || _month.SelectedIndex < 0) return;
        int year = _years[_year.SelectedIndex].year;
        int? month = _months[_month.SelectedIndex];
        _shown = FsaFlightHistory.In(_history, year, month);
        _list.SetLines(_shown.Select(f => FsaFlightHistory.Line(f, _airportName, FsaLiveTracker.ShortTypeName)).ToList());
        _list.AccessibleName = $"{(month is int m ? MonthName(m) + " " : "")}{year}, {FsaFlightHistory.Count(_shown.Count)}";
        if (_shown.Count > 0) _list.SelectedIndex = 0;
        // the report shown belonged to the list before
        _report.SetLines(new List<string>());
        _report.AccessibleName = "Report";
    }

    /// <summary>One at a time: a second Enter while the first is read would ask FS Airlines twice.</summary>
    private async Task OpenReportAsync()
    {
        if (_reading || _list.SelectedIndex < 0 || _list.SelectedIndex >= _shown.Count) return;
        var flight = _shown[_list.SelectedIndex];
        _reading = true;
        try
        {
            var lines = await _readReport(flight.Id);
            // closed, or another month chosen, while it was read
            if (IsDisposed || !Visible || lines == null || !_shown.Contains(flight)) return;
            _report.SetLines(lines);
            _report.AccessibleName = $"Report for {flight.Number}, {flight.Dep} to {flight.Arr}";
            if (_report.Items.Count > 0) _report.SelectedIndex = 0;
            _report.Focus();
        }
        finally { _reading = false; }
    }

    private static string MonthName(int month) => CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(month);

    private static Label Caption(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(3, 7, 3, 2) };

    private static ComboBox Box(string name) => ComboTypeAhead.Attach(new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, AccessibleName = name });
}
