using FsaCompanion.Controls;

namespace FsaCompanion.Forms;

/// <summary>
/// A list of changes read line by line (a heading line per version, then its changes), with one or two buttons:
/// the update offer ("Update now" / "Later") and Help, What's new ("Close"). Focus starts in the list, on its
/// first line, so the screen reader reads the title, the list's name and the newest version at once; Enter in the
/// list presses the first button.
/// </summary>
internal sealed class FsaChangesDialog : Form
{
    public FsaChangesDialog(string title, string intro, IReadOnlyList<string> lines, string acceptText, string? cancelText)
    {
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(820, 560);
        MinimizeBox = false;
        ShowInTaskbar = false;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var label = new Label { Text = intro, AutoSize = true, MaximumSize = new Size(780, 0), Margin = new Padding(6, 8, 6, 6) };
        var list = new DisplayListBox { Dock = DockStyle.Fill, AccessibleName = $"{intro} What is new, {lines.Count} lines", Font = new Font("Segoe UI", 10f) };
        list.SetLines(lines);
        if (lines.Count > 0) list.SelectedIndex = 0;
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Dock = DockStyle.Fill };
        var accept = new Button { Text = acceptText, AutoSize = true, DialogResult = DialogResult.Yes };
        buttons.Controls.Add(accept);
        if (cancelText != null)
        {
            var cancel = new Button { Text = cancelText, AutoSize = true, DialogResult = DialogResult.No };
            buttons.Controls.Add(cancel);
            CancelButton = cancel;
        }
        else CancelButton = accept;
        list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; accept.PerformClick(); } };
        layout.Controls.Add(label, 0, 0);
        layout.Controls.Add(list, 0, 1);
        layout.Controls.Add(buttons, 0, 2);
        Controls.Add(layout);
        Shown += (_, _) => list.Focus();
    }
}
