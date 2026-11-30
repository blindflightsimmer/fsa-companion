using FsaCompanion.Services;

namespace FsaCompanion.Forms;

/// <summary>
/// The flight debrief after a report is filed: each section (Verdict, Landing, Approach, The flight, Penalties, Race
/// the clock, Money and fuel, Training, Friendly competition) its own list under its own heading, so Tab moves from
/// section to section and each says its name and how many lines it has — never one long list. Share my flight copies
/// the WhatsApp-ready summary (FlightShare) to the clipboard and says so — the copy is invisible otherwise.
/// </summary>
internal sealed class FsaDebriefDialog : Form
{
    /// <param name="nextTraining">A pilot in training: a Next training flight button, which closes the debrief with
    /// <see cref="DialogResult.Yes"/> so the caller opens the training window — one window at a time.</param>
    public FsaDebriefDialog(string title, IReadOnlyList<DebriefSection> sections, string? shareText, Action<string> say, bool nextTraining = false)
    {
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(780, 600);
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(6) };
        DisplayListBox? first = null;
        foreach (var s in sections.Where(s => s.Lines.Count > 0))
        {
            panel.Controls.Add(new Label { Text = s.Title, AutoSize = true, Margin = new Padding(3, 8, 3, 2), Font = new Font("Segoe UI", 10f, FontStyle.Bold) });
            var list = new DisplayListBox { Width = 730, AccessibleName = $"{s.Title}, {s.Lines.Count} {(s.Lines.Count == 1 ? "line" : "lines")}", Font = new Font("Segoe UI", 10f) };
            list.SetLines(s.Lines.ToList());
            // tall enough for its lines (up to eight; longer ones scroll), so each section shows as a block of its own
            list.Height = Math.Min(s.Lines.Count, 8) * list.ItemHeight + 8;
            list.SelectedIndex = 0;
            panel.Controls.Add(list);
            first ??= list;
        }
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
        Controls.Add(panel);
        Controls.Add(buttons);
        AcceptButton = close;
        CancelButton = close;
        // the verdict first, so the window opens on how the flight went
        if (first != null) Shown += (_, _) => first.Focus();
    }

    /// <summary>The sections as list lines: each heading on its own line ending in a colon, then its lines (for
    /// anything that wants the debrief as text).</summary>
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
