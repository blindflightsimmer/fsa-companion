using FsaCompanion.Controls;
using FsaCompanion.Services;

namespace FsaCompanion.Forms;

/// <summary>
/// "My tours" in How do you want to book (2026-12-08): the tours the pilot has joined and not finished, one line each
/// with its next leg, and Fly the next leg, the same steps as on the Tours tab. Finding, joining and following a tour
/// stay on the Tours tab, which is there whether a flight is booked or not; this is only the booking end of it.
/// Everything shown is the pilot's own progress file: nothing is read from FS Airlines to show the list.
/// </summary>
public sealed partial class FsAirlinesForm
{
    private const int MyToursKind = 4;
    private readonly FlowLayoutPanel _myToursPanel = Section();
    private readonly TextBox _myToursStatus = StatusBox("My tours status");
    private readonly DisplayListBox _myToursList = List("My tours", 150);
    private List<FsaTourEntry> _myTours = new();
    private string _myToursShownKey = "\0";

    private bool MyToursShown => _bookKind.SelectedIndex == MyToursKind;

    private void BuildMyToursPanel(FlowLayoutPanel tabCol)
    {
        var col = _myToursPanel;
        col.Controls.Add(Heading("Status"));
        col.Controls.Add(_myToursStatus);
        col.Controls.Add(Heading("My tours (Enter flies the next leg, step by step)"));
        col.Controls.Add(_myToursList);
        var row = Row();
        var fly = new Button { Text = "Fly the &next leg", AutoSize = true };
        fly.Click += async (_, _) => await SafelyAsync(FlyMyTourAsync);
        var open = new Button { Text = "Open the &Tours tab", AutoSize = true };
        open.Click += (_, _) => _tabs.SelectedIndex = ToursTab;
        row.Controls.Add(fly); row.Controls.Add(open);
        col.Controls.Add(row);
        _myToursList.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; await SafelyAsync(FlyMyTourAsync); } };
        tabCol.Controls.Add(_myToursPanel);
    }

    /// <summary>The joined, unfinished tours, the newest first, each with its next leg. The list is only refilled
    /// when it has changed, so the line the pilot is on stays put.</summary>
    private void LoadMyTours()
    {
        string here = _svc.Pilot?.Location ?? "";
        _myTours = _svc.TourState.Tours.Where(e => e.Active && e.LegsDone < e.Tour.Legs).OrderByDescending(e => e.JoinedUtc).ToList();
        var lines = _myTours.Select(e =>
        {
            var (dep, arr) = e.Tour.Leg(e.LegsDone);
            string from = here.Length == 0 ? "" : Same(dep, here) ? ", from your airport" : $", after a move to {dep}";
            return $"{e.Tour.Name}, leg {e.LegsDone + 1} of {e.Tour.Legs}: {AirportLabel(dep)} to {AirportLabel(arr)}{from}";
        }).ToList();
        string key = string.Join("\n", lines);
        if (key == _myToursShownKey) return;
        _myToursShownKey = key;
        int keep = _myToursList.SelectedIndex;
        _myToursList.SetLines(lines);
        if (lines.Count > 0) _myToursList.SelectedIndex = Math.Clamp(keep, 0, lines.Count - 1);
        _myToursStatus.Text = lines.Count == 0
            ? "You have not joined a tour, or have finished them all. Tours are on the Tours tab: choose one there and press Join this tour."
            : (lines.Count == 1 ? "You are on 1 tour." : $"You are on {lines.Count} tours.") + " Choose one and press Enter to fly its next leg.";
    }

    private async Task FlyMyTourAsync()
    {
        int k = _myToursList.SelectedIndex;
        if (k < 0 || k >= _myTours.Count) { SayResult(_myTours.Count == 0 ? _myToursStatus.Text : "Choose a tour in the list first."); return; }
        await FlyNextTourLegAsync(_myTours[k].Tour);
        if (!IsDisposed) LoadMyTours();
    }
}
