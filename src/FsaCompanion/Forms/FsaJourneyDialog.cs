using FsaCompanion.Controls;
using FsaCompanion.Services;

namespace FsaCompanion.Forms;

/// <summary>
/// Plan a journey (Roster): the pilot types where they want to end up, Find lists the scheduled flights that get them
/// there, one connecting to the next, and Fly the first flight closes the dialog with OK (<see cref="Journey"/>).
/// The list is read by the screen reader as it fills; nothing is spoken for it.
/// </summary>
internal sealed class FsaJourneyDialog : Form
{
    private readonly TextBox _to = new() { Width = 120, CharacterCasing = CharacterCasing.Upper, MaxLength = 4, AccessibleName = "Destination airport, ICAO code" };
    private readonly DisplayListBox _list = new() { Width = 640, Height = 150, AccessibleName = "Journey" };
    private readonly Button _fly = new() { Text = "&Fly the first flight", AutoSize = true, Enabled = false, DialogResult = DialogResult.OK };
    private readonly Func<string, (List<FsaJourney.Leg> Legs, List<string> Lines)> _find;

    public List<FsaJourney.Leg> Journey { get; private set; } = new();
    public string Destination => _to.Text.Trim().ToUpperInvariant();

    /// <param name="find">The journey to a destination and its lines; no legs = the lines say why.</param>
    public FsaJourneyDialog(string from, string? lastDestination, Func<string, (List<FsaJourney.Leg>, List<string>)> find)
    {
        _find = find;
        Text = "Plan a journey";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(700, 330);
        MinimizeBox = MaximizeBox = false;
        var col = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(8) };
        col.Controls.Add(new Label { Text = $"Where do you want to end up? You are at {from}. Type the airport's ICAO code and press Enter.", AutoSize = true, MaximumSize = new Size(640, 0) });
        var row = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
        row.Controls.Add(new Label { Text = "&Destination:", AutoSize = true, Margin = new Padding(3, 7, 3, 3) });
        row.Controls.Add(_to);
        var find_ = new Button { Text = "Fi&nd the journey", AutoSize = true };
        row.Controls.Add(find_);
        col.Controls.Add(row);
        col.Controls.Add(_list);
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
        buttons.Controls.Add(_fly);
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        buttons.Controls.Add(cancel);
        col.Controls.Add(buttons);
        Controls.Add(col);
        CancelButton = cancel;
        _list.SetLines(new[] { "Type a destination and press Enter." });
        if (!string.IsNullOrWhiteSpace(lastDestination)) _to.Text = lastDestination;
        find_.Click += (_, _) => Find();
        _to.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; Find(); } };
        _list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter && _fly.Enabled) { e.Handled = e.SuppressKeyPress = true; DialogResult = DialogResult.OK; } };
        Shown += (_, _) => { _to.Focus(); _to.SelectAll(); };
    }

    private void Find()
    {
        if (Destination.Length < 3) { _list.SetLines(new[] { "Type the destination's ICAO code first, four letters such as EGLL." }); _fly.Enabled = false; _list.Focus(); return; }
        var (legs, lines) = _find(Destination);
        Journey = legs;
        _list.SetLines(lines);
        _list.AccessibleName = legs.Count > 0 ? $"Journey to {Destination}, {legs.Count} {(legs.Count == 1 ? "flight" : "flights")}" : "Journey";
        _list.SelectedIndex = 0;
        _fly.Enabled = legs.Count > 0;
        _list.Focus();
    }
}
