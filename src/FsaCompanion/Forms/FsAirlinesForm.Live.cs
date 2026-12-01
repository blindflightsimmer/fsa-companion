using System.Globalization;
using FsaCompanion.Services;

namespace FsaCompanion.Forms;

/// <summary>
/// The Live flights tab: the airline's pilots in the air right now and where they are, from FS Airlines' public
/// Flight Monitor (the website, never the API: none of the shared key's allowance). Enter on a flight opens its
/// details. Below: the airline's booked flights that have not started (in the hangar) and its last five flights.
/// The lists follow the tracker (<see cref="FsaLiveTracker"/>), which reads every minute while this tab
/// is shown and every two minutes otherwise, off the UI thread.
/// </summary>
public sealed partial class FsAirlinesForm
{
    private readonly TextBox _liveStatus = StatusBox("Live flights status");
    private readonly DisplayListBox _liveList = List("Live flights", 220);
    private readonly DisplayListBox _timingsList = List("Your timings", 130);
    private readonly DisplayListBox _bookedLiveList = List("Booked, in the hangar", 120);
    private readonly DisplayListBox _recentLiveList = List("Last 5 flights", 140);
    /// <summary>The flight behind each line of the list, by key, so a refresh never moves the pilot's place.</summary>
    private List<FsaLiveFlights.Placed> _liveShown = new();

    private TabPage BuildLiveTab()
    {
        var page = new TabPage("Live flights");
        var col = Column();
        col.Controls.Add(Heading("Status"));
        col.Controls.Add(_liveStatus);
        col.Controls.Add(Heading("Live flights (press Enter for details)"));
        col.Controls.Add(_liveList);
        var row = Row();
        var details = new Button { Text = "&Details", AutoSize = true };
        details.Click += (_, _) => ShowLiveDetails();
        var refresh = new Button { Text = "&Refresh", AutoSize = true };
        refresh.Click += async (_, _) => await RefreshLiveAsync(force: true);
        row.Controls.Add(details);
        row.Controls.Add(refresh);
        col.Controls.Add(row);
        col.Controls.Add(Heading("Your timings (against your SimBrief plan)"));
        col.Controls.Add(_timingsList);
        col.Controls.Add(Heading("Booked, in the hangar (not started yet)"));
        col.Controls.Add(_bookedLiveList);
        col.Controls.Add(Heading("Last 5 flights"));
        col.Controls.Add(_recentLiveList);
        page.Controls.Add(col);
        _liveList.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; ShowLiveDetails(); } };
        _liveList.DoubleClick += (_, _) => ShowLiveDetails();
        _liveStatus.Text = "Reading FS Airlines' Flight Monitor...";

        _svc.Live.Updated += OnLiveUpdated;
        FormClosed += (_, _) => _svc.Live.Updated -= OnLiveUpdated;
        VisibleChanged += (_, _) => UpdateLiveWatch();
        Resize += (_, _) => UpdateLiveWatch();
        return page;
    }

    private void OnLiveUpdated()
    {
        if (IsDisposed) return;
        RenderLive();
    }

    /// <summary>Tells the tracker whether the tab is being looked at (it reads more often, with phases, then).</summary>
    private void UpdateLiveWatch() =>
        _svc.Live.TabShown = _tabs.SelectedIndex == LiveTab && Visible && WindowState != FormWindowState.Minimized;

    private async Task RefreshLiveAsync(bool force)
    {
        UpdateLiveWatch();
        if (force) _liveStatus.Text = "Reading FS Airlines' Flight Monitor...";
        await _svc.Live.RefreshAsync(force);
        if (!IsDisposed) RenderLive();
    }

    private void RenderLive()
    {
        var live = _svc.Live;
        string at = live.FlightsAtUtc == default ? "" : live.FlightsAtUtc.ToString("HH:mm", CultureInfo.InvariantCulture) + " UTC";
        if (live.Flights is not { } flights)
        {
            _liveStatus.Text = live.LastError is { } e0 ? $"Live flights unavailable: {e0}. Trying again by itself." : "Reading FS Airlines' Flight Monitor...";
            RenderBookedAndRecent();
            return;
        }
        var mine = live.Mine;
        var ordered = flights.OrderBy(p => ReferenceEquals(p, mine) ? 0 : 1)
            .ThenBy(p => p.Flight.Pilot, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Flight.Number, StringComparer.OrdinalIgnoreCase).ToList();
        var me = _svc.MySimPosition();
        string? schedule = _svc.OnTimeBrief();
        var lines = ordered.Select(p => FsaLiveFlights.ListLine(p, ReferenceEquals(p, mine), FsaLiveTracker.ShortTypeName, me, schedule)).ToList();
        // the line the pilot is on is not rewritten while it is still the same flight (the screen reader would read
        // it again every minute); it shows the new position when they move off it or press Enter
        int sel = _liveList.SelectedIndex;
        if (_liveList.Focused && sel >= 0 && sel < ordered.Count && sel < _liveShown.Count && _liveShown[sel].Flight.Key == ordered[sel].Flight.Key
            && _liveList.Items.Count == ordered.Count && _liveList.Items[sel] is string kept)
            lines[sel] = kept;
        _liveShown = ordered;
        if (lines.Count == 0) lines.Add("Nobody from the airline is flying right now.");
        _liveList.SetLines(lines);
        _liveList.AccessibleName = $"Live flights, {ordered.Count}";
        string airline = live.AirlineName ?? "the airline";
        string count = ordered.Count switch { 0 => "Nobody is flying", 1 => "1 pilot flying", _ => $"{ordered.Count} pilots flying" };
        string error = live.LastError is { } e ? $" The last read failed ({e}); this list is from {at}." : "";
        string bookedNote = live.Booked is { Count: > 0 } bk ? (bk.Count == 1 ? " 1 flight booked, in the hangar." : $" {bk.Count} flights booked, in the hangar.") : "";
        _liveStatus.Text = ordered.Count == 0 && live.LastError == null
            ? $"Nobody from {airline} is flying right now. Checked at {at}.{bookedNote}"
            : $"{count} for {airline}. Updated at {at}.{bookedNote}{error}";
        RenderBookedAndRecent();
    }

    private void RenderBookedAndRecent()
    {
        var timings = _svc.TimingsLines();
        // the line the pilot is on keeps its words while it is the same time (the expected times move every minute,
        // and a rewritten line is read again); it shows the new figure when they move off it
        int tsel = _timingsList.SelectedIndex;
        if (_timingsList.Focused && tsel >= 0 && tsel < timings.Count && _timingsList.Items.Count == timings.Count
            && _timingsList.Items[tsel] is string keptLine && keptLine.Split(':')[0] == timings[tsel].Split(':')[0])
            timings[tsel] = keptLine;
        _timingsList.SetLines(timings);
        _timingsList.AccessibleName = "Your timings";
        var live = _svc.Live;
        var booked = live.Booked is { } b
            ? b.Select(FsaLiveFlights.BookedLine).ToList()
            : new List<string> { "Not read yet." };
        if (booked.Count == 0) booked.Add("No flights booked and waiting.");
        _bookedLiveList.SetLines(booked);
        _bookedLiveList.AccessibleName = $"Booked, in the hangar, {live.Booked?.Count ?? 0}";
        var db = _svc.Airports;
        var recent = live.Recent is { } r
            ? r.Select(x => FsaLiveFlights.RecentLine(x, icao => FsaLiveFlights.Speakable(FsAirlinesService.AirportName(db, icao)), FsaLiveTracker.ShortTypeName)).ToList()
            : new List<string> { _svc.HasLogin ? "Not read yet." : "Sign in to FS Airlines in Settings to see the airline's last flights." };
        if (recent.Count == 0) recent.Add("No flights yet.");
        _recentLiveList.SetLines(recent);
        _recentLiveList.AccessibleName = $"Last 5 flights, {live.Recent?.Count ?? 0}";
    }

    private void ShowLiveDetails()
    {
        int sel = _liveList.SelectedIndex;
        if (sel < 0 || sel >= _liveShown.Count) { SayResult(_liveShown.Count == 0 ? "Nobody is flying right now." : "Choose a flight first."); return; }
        // the newest read of that flight, which may be newer than the line on screen
        string key = _liveShown[sel].Flight.Key;
        var p = _svc.Live.Flights?.FirstOrDefault(f => f.Flight.Key == key) ?? _liveShown[sel];
        var lines = FsaLiveFlights.Details(p, DateTime.UtcNow, FsaLiveTracker.AircraftTypeName);
        string who = p.Flight.Pilot.Length > 0 ? p.Flight.Pilot : p.Flight.Number;
        using var dlg = new FsaPickDialog($"{who}, {p.Flight.Number}", "Flight details", lines, "&Close");
        dlg.ShowDialog(this);
    }
}
