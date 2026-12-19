using FsaCompanion.Infrastructure;
using FsaCompanion.Services;

namespace FsaCompanion.Forms;

/// <summary>
/// The briefing room: what the flight ahead looks like before it is planned in SimBrief. The verdict first, then
/// "Leaving" (when the pilot means to go: changing it works the whole briefing out again for the new landing time),
/// the extra fuel (a box starting on what dispatch suggests, each choice with its weight and what it costs the
/// airline, and under it whether the airline's dispatchers sign that figure off), the other suggestions as tick
/// boxes, then each section (Departure, Arrival, En route, How the fuel was worked out) as a list of its own under
/// its own heading, so Tab moves from part to part, as in the flight debrief. Nothing is spoken when it opens: the
/// screen reader lands on the verdict. A briefing worked out AGAIN (Leaving changed, or Refresh) is a change the
/// pilot did not read, so its headline is spoken once.
/// Closes with <see cref="DialogResult.OK"/> for Plan in SimBrief (<see cref="Choice"/> holds what was chosen;
/// null with "Plan without the suggestions"), anything else to leave without planning. A fuel figure dispatch has
/// not signed off is questioned first ("are you sure?", No by default).
/// </summary>
internal sealed class FsaBriefingRoomDialog : Form
{
    private readonly Func<DateTime, bool, bool, Task<BriefingView>> _load;
    private readonly Action<string> _say;
    private readonly ComboBox _leaving;
    private readonly CheckBox _vatsim;
    private readonly DisplayListBox _verdict;
    private readonly FlowLayoutPanel _body;
    private readonly Button _plan, _planWithout, _refresh;
    private readonly Label _credit;
    private readonly List<(BriefingSuggestionKind kind, CheckBox box)> _boxes = new();
    private readonly DateTime _openedUtc = DateTime.UtcNow;
    private readonly bool _planning;
    private readonly IReadOnlyList<LeavingChoice> _leavingChoices;
    private ComboBox? _fuel;
    private TextBox? _dispatch;
    private BriefingView? _view;
    private int _run;
    private bool _filling;

    /// <summary>What the pilot chose; null when the window closed with "Plan without the suggestions".</summary>
    public BriefingChoice? Choice { get; private set; }

    /// <summary>The departure the last briefing was worked out for (also when planning without suggestions).</summary>
    public DateTime DepartureUtc => _view?.DepartureUtc ?? ChosenDeparture();

    /// <summary>The "Flying on VATSIM" box as the pilot left it.</summary>
    public bool OnVatsim => _vatsim.Checked;

    /// <param name="load">Works the briefing out for a departure time; the flags ask for fresh data (Refresh) and
    /// say whether the flight is on VATSIM (off: VATSIM is neither read nor mentioned).</param>
    /// <param name="planning">False when opened only to read (a flight already under way): the planning buttons
    /// and the choices are left out.</param>
    /// <param name="planOutUtc">The off-block time of the pilot's latest SimBrief plan for this flight, offered in
    /// Leaving and chosen first when it is later than now and within a day (null: none).</param>
    public FsaBriefingRoomDialog(string title, Func<DateTime, bool, bool, Task<BriefingView>> load, Action<string> say, bool onVatsim, bool planning = true,
        DateTime? planOutUtc = null)
    {
        _leavingChoices = BriefingLeaving.Choices(_openedUtc, planOutUtc);
        _load = load;
        _say = say;
        _planning = planning;
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(800, 660);
        var font = new Font("Segoe UI", 10f);
        var bold = new Font("Segoe UI", 10f, FontStyle.Bold);
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(6) };

        panel.Controls.Add(new Label { Text = "Verdict", AutoSize = true, Margin = new Padding(3, 4, 3, 2), Font = bold });
        _verdict = new DisplayListBox { Width = 750, AccessibleName = "Verdict", Font = font };
        _verdict.SetLines(new[] { "Working out the briefing." });
        _verdict.Height = 3 * _verdict.ItemHeight + 8;
        panel.Controls.Add(_verdict);

        panel.Controls.Add(new Label { Text = "&Leaving", AutoSize = true, Margin = new Padding(3, 8, 3, 2), Font = bold });
        _leaving = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 360, AccessibleName = "Leaving", Font = font };
        foreach (var c in _leavingChoices) _leaving.Items.Add(c.Words);
        _leaving.SelectedIndex = BriefingLeaving.DefaultIndex(_leavingChoices, _openedUtc);
        _leaving.SelectedIndexChanged += async (_, _) => { if (!_filling) await ChangedAsync(); };
        panel.Controls.Add(_leaving);
        _vatsim = new CheckBox { Text = "Flying on &VATSIM", Checked = onVatsim, AutoSize = true, FlatStyle = FlatStyle.System, Font = font, Margin = new Padding(3, 8, 3, 2) };
        _vatsim.CheckedChanged += async (_, _) => { if (!_filling) await ChangedAsync(); };
        panel.Controls.Add(_vatsim);

        _body = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0) };
        panel.Controls.Add(_body);
        _credit = new Label { AutoSize = true, Margin = new Padding(3, 8, 3, 2), Visible = false };
        panel.Controls.Add(_credit);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
        _plan = new Button { Text = "&Plan in SimBrief", AutoSize = true, Enabled = false, Visible = planning };
        _plan.Click += (_, _) => Finish(withSuggestions: true);
        _planWithout = new Button { Text = "Plan &without the suggestions", AutoSize = true, Visible = false };
        _planWithout.Click += (_, _) => Finish(withSuggestions: false);
        _refresh = new Button { Text = "&Refresh", AutoSize = true, Enabled = false };
        _refresh.Click += async (_, _) => await LoadAsync(fresh: true, again: true);
        var close = new Button { Text = "&Close", DialogResult = DialogResult.Cancel, AutoSize = true };
        buttons.Controls.AddRange(new Control[] { _plan, _planWithout, _refresh, close });
        Controls.Add(panel);
        Controls.Add(buttons);
        CancelButton = close;
        Shown += async (_, _) =>
        {
            _verdict.Focus();
            await LoadAsync(fresh: false, again: false);
        };
    }

    private DateTime ChosenDeparture() =>
        _leavingChoices[_leaving.SelectedIndex >= 0 ? _leaving.SelectedIndex : BriefingLeaving.DefaultIndex(_leavingChoices, _openedUtc)].At;

    private int ChosenFuelMinutes() => _fuel is { SelectedIndex: >= 0 } f ? f.SelectedIndex * FsaDispatch.StepMinutes : _view?.ExtraFuelMinutes ?? 0;

    private int _changes;

    /// <summary>Leaving or the VATSIM box changed. Arrowing through the choices changes it at every key, so the
    /// briefing is worked out only once the choice has rested for a moment, never once a key.</summary>
    private async Task ChangedAsync()
    {
        int change = ++_changes;
        ++_run;   // an answer still on its way is for a choice already left
        _plan.Enabled = _refresh.Enabled = false;
        await Task.Delay(600);
        if (IsDisposed || change != _changes) return;
        await LoadAsync(fresh: false, again: true);
    }

    /// <summary>Works the briefing out (again). Only the newest run is shown: a slow answer for a time the pilot has
    /// since moved off is dropped.</summary>
    private async Task LoadAsync(bool fresh, bool again)
    {
        int run = ++_run;
        _plan.Enabled = _refresh.Enabled = false;
        if (again)
        {
            _verdict.SetLines(new[] { "Working out the briefing again." });
            _verdict.AccessibleName = "Verdict";
        }
        BriefingView view;
        // off the window's thread: the reading of forecasts, the VATSIM feed and the database must never hold up
        // the keys or the screen reader
        var departure = ChosenDeparture();
        bool onVatsim = _vatsim.Checked;
        try { view = await Task.Run(() => _load(departure, fresh, onVatsim)); }
        catch (Exception ex)
        {
            Log.Warn("briefing", $"briefing room: {ex.Message}");
            view = new BriefingView(new[] { "The briefing could not be worked out: " + ex.Message, "You can still plan in SimBrief." },
                Array.Empty<BriefingSuggestion>(), Array.Empty<DebriefSection>(), ChosenDeparture());
        }
        if (IsDisposed || run != _run) return;
        Show(view);
        _plan.Enabled = _refresh.Enabled = true;
        // worked out again: the verdict changed away from where the pilot is reading, so its headline is said once
        if (again) _say("Briefing worked out again. " + view.Headline);
    }

    private void Show(BriefingView view)
    {
        _view = view;
        _filling = true;
        try
        {
            _verdict.SetLines(view.Verdict.ToList());
            _verdict.AccessibleName = $"Verdict, {view.Verdict.Count} {(view.Verdict.Count == 1 ? "line" : "lines")}";
            _verdict.Height = Math.Clamp(view.Verdict.Count, 2, 6) * _verdict.ItemHeight + 8;
            if (_verdict.Items.Count > 0 && _verdict.SelectedIndex < 0) _verdict.SelectedIndex = 0;

            bool hadFocus = _body.ContainsFocus;
            _body.SuspendLayout();
            foreach (Control c in _body.Controls.Cast<Control>().ToList()) { _body.Controls.Remove(c); c.Dispose(); }
            _boxes.Clear();
            _fuel = null;
            _dispatch = null;
            var font = new Font("Segoe UI", 10f);
            var bold = new Font("Segoe UI", 10f, FontStyle.Bold);
            if (_planning && view.FuelChoice)
            {
                _body.Controls.Add(new Label { Text = "&Extra fuel", AutoSize = true, Margin = new Padding(3, 8, 3, 2), Font = bold });
                _fuel = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 620, AccessibleName = "Extra fuel", Font = font };
                int top = Math.Max(FsaDispatch.MaxMinutes, view.ExtraFuelMinutes);
                for (int m = 0; m <= top; m += FsaDispatch.StepMinutes)
                    _fuel.Items.Add(FsaDispatch.ChoiceWords(m, view.ExtraFuelMinutes, view.HoldingKgPerMinute is > 0 ? m * view.HoldingKgPerMinute : null, view.FuelPricePerKg));
                _fuel.SelectedIndex = Math.Min(_fuel.Items.Count - 1, view.ExtraFuelMinutes / FsaDispatch.StepMinutes);
                _body.Controls.Add(_fuel);
                // whether dispatch signs the chosen figure off: a read-only box, so it is a Tab stop of its own
                _dispatch = new TextBox { ReadOnly = true, Width = 750, AccessibleName = "Dispatch", Font = font, Text = FsaDispatch.Line(view.ExtraFuelMinutes, view.ExtraFuelMinutes) };
                _fuel.SelectedIndexChanged += (_, _) => { if (_dispatch != null && _view is { } v) _dispatch.Text = FsaDispatch.Line(v.ExtraFuelMinutes, ChosenFuelMinutes()); };
                _body.Controls.Add(_dispatch);
            }
            if (view.Suggestions.Count > 0)
            {
                _body.Controls.Add(new Label { Text = "Suggestions", AutoSize = true, Margin = new Padding(3, 8, 3, 2), Font = bold });
                foreach (var s in view.Suggestions)
                {
                    if (_planning)
                    {
                        var box = new CheckBox { Text = s.Words, Checked = true, AutoSize = true, MaximumSize = new Size(740, 0), FlatStyle = FlatStyle.System, Font = font };
                        _body.Controls.Add(box);
                        _boxes.Add((s.Kind, box));
                    }
                }
                if (!_planning)
                {
                    var list = new DisplayListBox { Width = 750, AccessibleName = $"Suggestions, {view.Suggestions.Count}", Font = font };
                    list.SetLines(view.Suggestions.Select(s => s.Words).ToList());
                    list.Height = Math.Min(view.Suggestions.Count, 8) * list.ItemHeight + 8;
                    list.SelectedIndex = 0;
                    _body.Controls.Add(list);
                }
            }
            foreach (var s in view.Sections.Where(s => s.Lines.Count > 0))
            {
                _body.Controls.Add(new Label { Text = s.Title, AutoSize = true, Margin = new Padding(3, 8, 3, 2), Font = bold });
                var list = new DisplayListBox { Width = 750, AccessibleName = $"{s.Title}, {s.Lines.Count} {(s.Lines.Count == 1 ? "line" : "lines")}", Font = font };
                list.SetLines(s.Lines.ToList());
                list.Height = Math.Min(s.Lines.Count, 8) * list.ItemHeight + 8;
                list.SelectedIndex = 0;
                _body.Controls.Add(list);
            }
            _body.ResumeLayout();
            _credit.Text = view.Credit ?? "";
            _credit.Visible = !string.IsNullOrEmpty(view.Credit);
            bool anything = view.Suggestions.Count > 0 || view.ExtraFuelMinutes > 0;
            _plan.Text = anything ? "&Plan in SimBrief with these" : "&Plan in SimBrief";
            _planWithout.Visible = _planning && anything;
            AcceptButton = _planning ? _plan : null;
            // the part the pilot was reading was rebuilt under them: back to the verdict, which says what changed
            if (hadFocus) _verdict.Focus();
        }
        finally { _filling = false; }
    }

    private void Finish(bool withSuggestions)
    {
        if (_view is not { } view) return;
        if (!withSuggestions) Choice = null;
        else
        {
            int fuel = ChosenFuelMinutes();
            // a figure dispatch has not signed off is the pilot's to take, after being asked once
            double? more = view.HoldingKgPerMinute is > 0 && view.FuelPricePerKg is > 0
                ? (fuel - view.ExtraFuelMinutes) * view.HoldingKgPerMinute.Value * view.FuelPricePerKg.Value : null;
            if (FsaDispatch.Question(view.ExtraFuelMinutes, fuel, view.FuelReason, more) is { } question &&
                MessageBox.Show(this, question, FsaDispatch.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                _fuel?.Focus();
                return;
            }
            Choice = BriefingChoice.From(view, _boxes.Where(b => b.box.Checked).Select(b => b.kind).ToHashSet(), fuel);
        }
        DialogResult = DialogResult.OK;
        Close();
    }
}
