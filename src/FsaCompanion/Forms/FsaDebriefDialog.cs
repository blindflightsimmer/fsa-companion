using FsaCompanion.Services;

namespace FsaCompanion.Forms;

/// <summary>
/// The flight debrief after a report is filed: one list, read line by line, each section opened by its heading line
/// ("Landing:"), so the first-letter keys and Home/End move through it. Share my flight copies the WhatsApp-ready
/// summary (FlightShare) to the clipboard and says so — the copy is invisible otherwise.
/// </summary>
internal sealed class FsaDebriefDialog : Form
{
    /// <param name="nextTraining">A pilot in training: a Next training flight button, which closes the debrief with
    /// <see cref="DialogResult.Yes"/> so the caller opens the training window — one window at a time.</param>
    public FsaDebriefDialog(string title, IReadOnlyList<DebriefSection> sections, string? shareText, Action<string> say, bool nextTraining = false)
    {
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(760, 520);
        var lines = Lines(sections);
        var list = new DisplayListBox { Dock = DockStyle.Fill, AccessibleName = $"{title}, {lines.Count} lines", Font = new Font("Segoe UI", 10f) };
        list.SetLines(lines);
        if (lines.Count > 1) list.SelectedIndex = 1;   // the verdict itself, under its heading
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
        var close = new Button { Text = "&Close", DialogResult = DialogResult.OK, AutoSize = true };
        if (shareText != null)
        {
            var share = new Button { Text = "&Share my flight", AutoSize = true };
            share.Click += (_, _) =>
            {
                try
                {
                    Clipboard.SetText(shareText);
                    say("Copied your flight. Paste it into WhatsApp or anywhere else.");
                }
                catch (Exception ex) { say("Could not copy: " + ex.Message); }
            };
            buttons.Controls.Add(share);
        }
        if (nextTraining)
            buttons.Controls.Add(new Button { Text = "Next &training flight", DialogResult = DialogResult.Yes, AutoSize = true });
        buttons.Controls.Add(close);
        Controls.Add(list);
        Controls.Add(buttons);
        AcceptButton = close;
        CancelButton = close;
    }

    /// <summary>The sections as list lines: each heading on its own line ending in a colon, then its lines.</summary>
    public static List<string> Lines(IReadOnlyList<DebriefSection> sections)
    {
        var l = new List<string>();
        foreach (var s in sections.Where(s => s.Lines.Count > 0))
        {
            l.Add(s.Title + ":");
            l.AddRange(s.Lines);
        }
        return l;
    }
}
