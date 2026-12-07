namespace FsaCompanion.Forms;

/// <summary>
/// The welcome for a pilot with no flights on record: what training is (the intro list, read line by line), the
/// training flights to pick from, and Start training, Read the policy and Later. Start training closes the window and
/// hands the chosen flight back (<see cref="Started"/>), so the move, booking and SimBrief questions that follow are
/// never stacked over it.
/// </summary>
internal sealed class FsaTrainingDialog : Form
{
    /// <summary>The index of the training flight the pilot started with; raised after the window has closed.</summary>
    public event Action<int>? Started;

    /// <summary>True when the pilot ticked "Do not show this again".</summary>
    public bool DontShowAgain => _dontShow.Checked;

    private readonly CheckBox _dontShow = new() { Text = "&Do not show this again", AutoSize = true, FlatStyle = FlatStyle.System };

    public FsaTrainingDialog(IReadOnlyList<string> intro, IReadOnlyList<string> choices, Action openPolicy, string title = "Welcome: your training flights")
    {
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(780, 560);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var about = new DisplayListBox { Dock = DockStyle.Fill, AccessibleName = $"About training, {intro.Count} lines", Font = new Font("Segoe UI", 10f) };
        about.SetLines(intro);
        if (intro.Count > 0) about.SelectedIndex = 0;
        var flights = new DisplayListBox { Dock = DockStyle.Fill, AccessibleName = $"Training flights, {choices.Count}", Font = new Font("Segoe UI", 10f) };
        flights.SetLines(choices.Count > 0 ? choices : new[] { "No training flights in the schedule right now." });
        if (choices.Count > 0) flights.SelectedIndex = 0;
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Dock = DockStyle.Fill };
        var start = new Button { Text = "&Start training with this flight", AutoSize = true, Enabled = choices.Count > 0 };
        var policy = new Button { Text = "Read the &policy", AutoSize = true };
        var later = new Button { Text = "&Later", AutoSize = true, DialogResult = DialogResult.Cancel };
        start.Click += (_, _) =>
        {
            int i = flights.SelectedIndex;
            if (i < 0 || i >= choices.Count) return;
            DialogResult = DialogResult.OK;
            FormClosed += (_, _) => Started?.Invoke(i);
            Close();
        };
        policy.Click += (_, _) => openPolicy();
        flights.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; start.PerformClick(); } };
        buttons.Controls.Add(start);
        buttons.Controls.Add(policy);
        buttons.Controls.Add(later);
        layout.Controls.Add(about, 0, 0);
        layout.Controls.Add(new Label { Text = "Training flights:", AutoSize = true, Margin = new Padding(3, 8, 3, 2) }, 0, 1);
        layout.Controls.Add(flights, 0, 2);
        layout.Controls.Add(buttons, 0, 3);
        layout.Controls.Add(_dontShow, 0, 4);
        Controls.Add(layout);
        CancelButton = later;
    }
}
