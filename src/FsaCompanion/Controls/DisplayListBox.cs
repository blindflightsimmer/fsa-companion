using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace FsaCompanion.Forms
{
    /// <summary>
    /// Standard read-only, screen-reader-navigable status list: the ListBox setup proven by the
    /// MainForm status display, packaged so every live display window shares one configuration
    /// and one reconcile path (<see cref="DisplayList.UpdateInPlace"/> — only changed rows are
    /// rewritten, so the NVDA cursor never jumps and only a changed row re-announces while
    /// focused). Windows swap their multiline TextBox for this and call
    /// <see cref="SetLines"/>/<see cref="SetText"/> instead of DisplayText.SetPreserveCaret.
    /// </summary>
    public class DisplayListBox : ListBox
    {
        public DisplayListBox()
        {
            SelectionMode = SelectionMode.One;
            IntegralHeight = false;
            HorizontalScrollbar = true;
            TabStop = true;
            Font = new Font("Consolas", 10f);
            var menu = new ContextMenuStrip();
            menu.Items.Add("&Copy this line", null, (_, _) => Copy(all: false));
            menu.Items.Add("Copy &all lines", null, (_, _) => Copy(all: true));
            ContextMenuStrip = menu;
        }

        /// <summary>Speaks what a copy did (set once by the app; the clipboard gives a screen reader nothing to read).</summary>
        public static Action<string>? Announce { get; set; }

        /// <summary>Ctrl+A was pressed: the next Ctrl+C copies every line. Any other key forgets it.</summary>
        private bool _allMarked;

        /// <summary>
        /// Copying, so a pilot can paste what a list says (to send it to someone): Ctrl+C copies the line the cursor is
        /// on, Ctrl+A then Ctrl+C copies the whole list, and the context menu (Applications key or Shift+F10) offers both.
        /// </summary>
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Control && !e.Alt && e.KeyCode == Keys.A)
            {
                e.Handled = e.SuppressKeyPress = true;
                _allMarked = true;
                Announce?.Invoke(Items.Count == 1 ? "1 line selected. Press Ctrl+C to copy it." : $"All {Items.Count} lines selected. Press Ctrl+C to copy them.");
                return;
            }
            if (e.Control && !e.Alt && e.KeyCode == Keys.C)
            {
                e.Handled = e.SuppressKeyPress = true;
                Copy(_allMarked || SelectedIndex < 0);
                _allMarked = false;
                return;
            }
            if (e.KeyCode is not (Keys.ControlKey or Keys.ShiftKey or Keys.Menu)) _allMarked = false;
            base.OnKeyDown(e);
        }

        private void Copy(bool all)
        {
            var lines = all ? Items.Cast<object>().Select(o => o?.ToString() ?? "").ToList()
                : SelectedItem is { } one ? new List<string> { one.ToString() ?? "" } : new List<string>();
            if (lines.Count == 0) { Announce?.Invoke("Nothing to copy."); return; }
            try
            {
                Clipboard.SetText(string.Join(Environment.NewLine, lines));
                Announce?.Invoke(lines.Count == 1 ? "Copied." : $"Copied {lines.Count} lines.");
            }
            catch (System.Runtime.InteropServices.ExternalException) { Announce?.Invoke("Could not copy: another program is using the clipboard. Try again."); }
        }

        /// <summary>
        /// When true, character keys that no KeyPress handler consumed are marked handled so the
        /// native ListBox incremental type-ahead can never move the selection. Set this on
        /// displays whose character keys are INPUT (the RMP routes digits to the radio); leave
        /// false on read-only displays, where first-letter navigation is harmless and matches
        /// the MainForm status list.
        /// </summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool SuppressTypeAhead { get; set; }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e); // caller KeyPress handlers run first (RMP digit routing)
            if (SuppressTypeAhead && !e.Handled)
                e.Handled = true;
        }

        /// <summary>Reconcile the items to <paramref name="lines"/> in place. No-ops when unchanged.</summary>
        public void SetLines(IReadOnlyList<string> lines) => DisplayList.UpdateInPlace(this, lines);

        /// <summary>Split a joined multi-line string into rows and reconcile (same newline split
        /// as MainForm.UpdateDisplayText, so blank separator rows are preserved as items).</summary>
        public void SetText(string joined)
            => SetLines((joined ?? "").Split(new[] { "\r\n", "\n" }, StringSplitOptions.None));
    }
}
