using System.Globalization;
using FsaCompanion.Controls;
using FsaCompanion.Infrastructure;
using FsaCompanion.Services;

namespace FsaCompanion.Forms;

/// <summary>
/// The Tours tab: the tour catalogue with filters, the pilot's own tours, each tour's flights (scheduled or not, flown
/// or next), who else is flying it, and Fly the next leg, which goes through the usual steps (the pilot's move, an
/// aircraft moved there when none is free, a scheduled flight or a charter or a new schedule route, SimBrief).
/// A tour is separate from any booking: fly other flights and come back, the tour is where you left it.
/// </summary>
public sealed partial class FsAirlinesForm
{
    private const int ToursTab = 7;
    private readonly TextBox _tourStatus = StatusBox("Tours status");
    private readonly ComboBox _tourShow = Combo("Show", 210);
    private readonly ComboBox _tourKind = Combo("Kind of tour", 140);
    private readonly ComboBox _tourRegion = Combo("Region", 150);
    private readonly ComboBox _tourLength = Combo("Length", 190);
    private readonly ComboBox _tourAircraft = Combo("Aircraft", 190);
    private readonly TextBox _tourSearch = new() { Width = 170, AccessibleName = "Search tours by name, airport code or aircraft" };
    private readonly DisplayListBox _tourList = List("Tours", 180);
    private readonly DisplayListBox _tourDetail = List("Tour", 230);
    private readonly Button _tourJoin = new() { Text = "&Join this tour", AutoSize = true };
    private readonly Button _tourFly = new() { Text = "Fly the &next leg", AutoSize = true };
    private List<FsaTour> _toursAll = new();
    private List<FsaTour> _toursShown = new();
    private List<FsaTour> _toursFeatured = new();
    private List<FsaTour> _toursSpotlight = new();
    private List<FsaTourPilot> _tourBoard = new();
    private List<FsaRoute>? _tourRoutes;
    private IReadOnlyDictionary<string, (double lat, double lon)>? _tourPositions;
    private bool _toursLoaded;
    private DateTime _toursReadAt = DateTime.MinValue;
    private int _tourDetailVersion;
    private bool _tourFilling;
    /// <summary>The list is being refilled: its selection moving is not the pilot choosing a tour (one detail render at the end).</summary>
    private bool _tourApplying;
    /// <summary>Waits for the filter boxes to rest before the list is refilled (see <see cref="TourFilterChanged"/>).</summary>
    private readonly System.Windows.Forms.Timer _tourFilterTimer = new() { Interval = 350 };

    private const int TourShowFeatured = 0, TourShowMine = 1, TourShowAll = 2, TourShowCompleted = 3, TourShowOthers = 4;
    private static readonly string[] TourAircraftKeys = { "", "regional", "narrow", "wide", "a380", "type", "cargo" };

    private TabPage BuildToursTab()
    {
        var page = new TabPage("Tours");
        var col = Column();
        col.Controls.Add(Heading("Status"));
        col.Controls.Add(_tourStatus);
        var f1 = Row();
        f1.Controls.Add(new Label { Text = "Show:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }); f1.Controls.Add(_tourShow);
        f1.Controls.Add(new Label { Text = "Kind:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }); f1.Controls.Add(_tourKind);
        f1.Controls.Add(new Label { Text = "Region:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }); f1.Controls.Add(_tourRegion);
        var f2 = Row();
        f2.Controls.Add(new Label { Text = "Length:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }); f2.Controls.Add(_tourLength);
        f2.Controls.Add(new Label { Text = "Aircraft:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }); f2.Controls.Add(_tourAircraft);
        f2.Controls.Add(new Label { Text = "Search:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }); f2.Controls.Add(_tourSearch);
        col.Controls.Add(f1);
        col.Controls.Add(f2);
        col.Controls.Add(Heading("Tours"));
        col.Controls.Add(_tourList);
        col.Controls.Add(Heading("The tour chosen: its flights, and who is flying it"));
        col.Controls.Add(_tourDetail);
        var buttons = Row();
        buttons.Controls.Add(_tourFly);
        buttons.Controls.Add(_tourJoin);
        var refresh = new Button { Text = "&Refresh", AutoSize = true };
        buttons.Controls.Add(refresh);
        col.Controls.Add(buttons);
        page.Controls.Add(col);

        _tourFilling = true;
        _tourShow.Items.AddRange(new object[] { "Featured this month", "My tours", "All tours", "Completed by me", "Flown by other pilots" });
        _tourShow.SelectedIndex = TourShowFeatured;
        _tourLength.Items.AddRange(new object[] { "Any length", "Short, up to 10 hours", "Medium, 10 to 30 hours", "Long, over 30 hours" });
        _tourLength.SelectedIndex = 0;
        _tourAircraft.Items.AddRange(new object[] { "Any aircraft", "Regional aircraft", "Narrow-body", "Wide-body", "A380", "One aircraft type", "Cargo" });
        _tourAircraft.SelectedIndex = 0;
        _tourKind.Items.Add("Any kind"); _tourKind.SelectedIndex = 0;
        _tourRegion.Items.Add("Any region"); _tourRegion.SelectedIndex = 0;
        _tourFilling = false;

        EventHandler changed = (_, _) => { if (!_tourFilling) TourFilterChanged(); };
        _tourFilterTimer.Tick += (_, _) => { _tourFilterTimer.Stop(); if (!IsDisposed) ApplyTourFilter(); };
        Disposed += (_, _) => _tourFilterTimer.Dispose();
        _tourShow.SelectedIndexChanged += changed;
        _tourKind.SelectedIndexChanged += changed;
        _tourRegion.SelectedIndexChanged += changed;
        _tourLength.SelectedIndexChanged += changed;
        _tourAircraft.SelectedIndexChanged += changed;
        _tourSearch.TextChanged += changed;
        _tourList.SelectedIndexChanged += (_, _) => { if (_tourApplying) return; UpdateTourButtons(); _ = SafelyAsync(RenderTourDetailAsync); };
        _tourList.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; _tourDetail.Focus(); } };
        _tourJoin.Click += async (_, _) => await SafelyAsync(JoinOrLeaveTourAsync);
        _tourFly.Click += async (_, _) => await SafelyAsync(() => OnceAsync("tour-fly", false, async () => { await FlyNextTourLegAsync(); return true; }));
        refresh.Click += async (_, _) => await SafelyAsync(() => LoadToursAsync(refresh: true));
        return page;
    }

    /// <summary>
    /// A filter box changed. The list is refilled a moment later, not inside the box's own change: refilling 170 rows
    /// at once sent the screen reader hundreds of list events in the middle of the box's own value change, so the first
    /// arrow press in Show seemed to hang and the new choice was never read (reported 5 December 2026). Waiting also
    /// means holding an arrow key, or typing in Search, refills the list once, when the pilot stops.
    /// </summary>
    private void TourFilterChanged()
    {
        _tourFilterTimer.Stop();
        _tourFilterTimer.Start();
    }

    private FsaTour? SelectedTour() =>
        _tourList.SelectedIndex >= 0 && _tourList.SelectedIndex < _toursShown.Count ? _toursShown[_tourList.SelectedIndex] : null;

    /// <summary>The catalogue, the pilot's own progress (from their flights) and who else is on which tour (from the
    /// airline's logbook). Nothing here books or pays anything.</summary>
    private async Task LoadToursAsync(bool refresh = false)
    {
        if (_toursLoaded && !refresh && _toursReadAt >= _svc.LastReportFiledUtc && DateTime.UtcNow - _toursReadAt < TimeSpan.FromMinutes(30))
        {
            ApplyTourFilter(keepSelection: true);
            return;
        }
        _tourStatus.Text = "Loading the tours...";
        string? keep = SelectedTour()?.Id;
        _toursAll = await _svc.ToursAsync();
        if (IsDisposed) return;
        _toursFeatured = FsaTours.Featured(_toursAll, DateTime.UtcNow);
        _toursSpotlight = FsaTours.Spotlight(_toursAll, DateTime.UtcNow);
        // each of these is an extra: the tours still list when one cannot be read
        var late = new List<string>();
        try
        {
            if (_svc.Pilot == null && _svc.HasLogin) await _svc.EnsureLoginAsync();
            late = await AfterFlightForToursAsync(refreshList: false);
            _tourBoard = await _svc.TourBoardAsync();
            _tourRoutes = await _svc.RoutesAsync() ?? _tourRoutes;
            if (_tourPositions == null && _svc.Airports is NavData.NavDatabase db) _tourPositions = await Task.Run(() => db.AllPositions());
        }
        catch (Exception ex) { Log.Warn("tours", ex.ToString()); }
        if (IsDisposed) return;
        // a leg (or the whole tour) counted only now, because its report was not in yet after the flight: said now
        if (late.Count > 0) _announcer.AnnounceWithQueue(string.Join(" ", late));
        _toursLoaded = true;
        _toursReadAt = DateTime.UtcNow;
        _tourFilling = true;
        try
        {
            FillTourCombo(_tourKind, "Any kind", _toursAll.Select(t => t.Kind));
            FillTourCombo(_tourRegion, "Any region", _toursAll.Select(t => t.Region));
        }
        finally { _tourFilling = false; }
        ApplyTourFilter(keepId: keep);
    }

    private static void FillTourCombo(ComboBox box, string any, IEnumerable<string> values)
    {
        string? was = box.SelectedIndex > 0 ? box.SelectedItem as string : null;
        var items = values.Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(v => v, StringComparer.OrdinalIgnoreCase).ToList();
        box.Items.Clear();
        box.Items.Add(any);
        foreach (var v in items) box.Items.Add(v);
        int i = was == null ? 0 : box.Items.IndexOf(was);
        box.SelectedIndex = i < 0 ? 0 : i;
    }

    /// <summary>The joined tour's own copy when there is one (its stops never change under the pilot), else the catalogue's.</summary>
    private FsaTour TourAsFlown(FsaTour t) => _svc.TourState.Find(t.Id) is { Active: true } e ? WithHardApproaches(e.Tour) : t;

    /// <summary>
    /// A tour as the pilot joined it is a copy made at that moment. One joined before hard approaches were marked has
    /// none marked, so its skill-tour warning and ", a hard approach" on the leg were never said: they are taken from
    /// the catalogue's tour of the same id, for the airports the copy still has.
    /// </summary>
    private FsaTour WithHardApproaches(FsaTour flown)
    {
        if (flown.Hard != null) return flown;
        var now = _toursAll.FirstOrDefault(t => t.Id.Equals(flown.Id, StringComparison.OrdinalIgnoreCase));
        if (now?.Hard is not { Length: > 0 } hard) return flown;
        var keep = hard.Where(a => flown.Airports.Contains(a, StringComparer.OrdinalIgnoreCase)).ToArray();
        if (keep.Length > 0) flown.Hard = keep;
        return flown;
    }

    private void ApplyTourFilter(bool keepSelection = false, string? keepId = null)
    {
        if (!_toursLoaded) return;
        _tourFilterTimer.Stop();
        keepId ??= keepSelection || _tourList.SelectedIndex >= 0 ? SelectedTour()?.Id : null;
        var state = _svc.TourState;
        var now = DateTime.UtcNow;
        // the pilot's own tours stay listed even when the catalogue no longer has them (their own copy is shown)
        var catalogue = _toursAll.Concat(state.Tours.Where(e => _toursAll.All(t => !t.Id.Equals(e.TourId, StringComparison.OrdinalIgnoreCase))).Select(e => e.Tour)).ToList();
        IEnumerable<FsaTour> source = _tourShow.SelectedIndex switch
        {
            TourShowFeatured => _toursSpotlight.Concat(_toursFeatured.Where(f => _toursSpotlight.All(s => s.Id != f.Id))),
            TourShowMine => catalogue.Where(t => state.Find(t.Id) is { Active: true })
                .OrderByDescending(t => state.Find(t.Id)!.JoinedUtc),
            TourShowCompleted => catalogue.Where(t => state.Find(t.Id) is { Completions.Count: > 0 })
                .OrderByDescending(t => state.Find(t.Id)!.Completions[^1]),
            TourShowOthers => catalogue.Where(t => _tourBoard.Any(b => b.Tour.Id == t.Id && (b.Completed || FsaTours.StillFlying(b, now))))
                .OrderByDescending(t => _tourBoard.Where(b => b.Tour.Id == t.Id && (b.Completed || FsaTours.StillFlying(b, now))).Max(b => b.Progress.LastLegUtc ?? DateTime.MinValue)),
            _ => catalogue.OrderBy(t => t.Kind, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase),
        };
        _toursShown = FsaTours.Filter(source,
            _tourKind.SelectedIndex > 0 ? _tourKind.SelectedItem as string : null,
            _tourRegion.SelectedIndex > 0 ? _tourRegion.SelectedItem as string : null,
            _tourLength.SelectedIndex > 0 ? _tourLength.SelectedIndex - 1 : null,
            _tourAircraft.SelectedIndex > 0 ? TourAircraftKeys[_tourAircraft.SelectedIndex] : null,
            _tourSearch.Text);
        var lines = _toursShown.Select(t => TourLine(t, now)).ToList();
        if (lines.Count == 0)
            lines.Add(_tourShow.SelectedIndex switch
            {
                TourShowMine => "You have not joined a tour yet. Choose Featured this month or All tours, pick one, and press Join this tour or Fly the next leg.",
                TourShowCompleted => "You have not completed a tour yet.",
                TourShowOthers => "No other pilot is seen on a tour in the airline's logbook.",
                _ => "No tour matches these filters.",
            });
        int i = keepId == null ? -1 : _toursShown.FindIndex(t => t.Id.Equals(keepId, StringComparison.OrdinalIgnoreCase));
        _tourApplying = true;
        try
        {
            // a different set of tours is put in whole (one reset, then the rows): rewriting it row by row is two list
            // changes a row. The same set with a changed line or two (after a flight) is still updated in place, so a
            // pilot reading the list keeps their place.
            bool sameSet = _tourList.Items.Count == lines.Count && _tourList.Focused;
            if (sameSet) _tourList.SetLines(lines);
            else if (!lines.SequenceEqual(_tourList.Items.Cast<object>().Select(o => o?.ToString() ?? "")))
            {
                _tourList.BeginUpdate();
                try { _tourList.Items.Clear(); _tourList.Items.AddRange(lines.Cast<object>().ToArray()); }
                finally { _tourList.EndUpdate(); }
            }
            string listName = $"Tours, {_toursShown.Count}";
            if (_tourList.AccessibleName != listName) _tourList.AccessibleName = listName;
            if (_tourList.Items.Count > 0)
            {
                int want = i >= 0 ? i : 0;
                if (_tourList.SelectedIndex != want) _tourList.SelectedIndex = want;
            }
        }
        finally { _tourApplying = false; }
        int mine = state.Tours.Count(e => e.Active);
        string status = $"{_toursShown.Count} tour{(_toursShown.Count == 1 ? "" : "s")} shown of {_toursAll.Count}." +
                        (mine > 0 ? $" You are on {mine}." : "") +
                        (_toursSpotlight.Count > 0 ? " " + FsaTours.SpotlightWords(_toursSpotlight) : "") +
                        (_toursFeatured.Count > 0 ? $" Tour of the month: {_toursFeatured[0].Name}." : "");
        if (_tourStatus.Text != status) _tourStatus.Text = status;
        UpdateTourButtons();
        _ = SafelyAsync(RenderTourDetailAsync);
    }

    private string TourLine(FsaTour t, DateTime now)
    {
        var e = _svc.TourState.Find(t.Id);
        string mine = e switch
        {
            { Active: true } => $", you: {e.LegsDone} of {e.Tour.Legs} flown",
            { Completions.Count: 1 } => $", completed {e.Completions[0].ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}",
            { Completions.Count: > 1 } => $", completed {e.Completions.Count} times",
            _ => "",
        };
        int flying = _tourBoard.Count(b => b.Tour.Id == t.Id && FsaTours.StillFlying(b, now));
        string others = flying == 0 ? "" : flying == 1 ? ", 1 other pilot flying it" : $", {flying} other pilots flying it";
        string month = _toursFeatured.Count > 0 && _toursFeatured[0].Id == t.Id ? ", tour of the month" : _toursFeatured.Any(f => f.Id == t.Id) && _tourShow.SelectedIndex != TourShowFeatured ? ", featured" : "";
        if (_toursSpotlight.Any(s => s.Id == t.Id)) month = ", spotlight" + month;
        var shown = e is { Active: true } ? WithHardApproaches(e.Tour) : t;
        string hard = shown.HasHardApproach ? ", with hard approaches" : "";
        return FormattableString.Invariant($"{shown.Name}{month}, {shown.Kind}, {shown.Region}, {FsaTours.FlightsWords(shown.Legs)}, {shown.TimeWords()}, {shown.Nm:N0} nautical miles, {shown.AircraftWords()}{hard}{mine}{others}");
    }

    private void UpdateTourButtons()
    {
        var t = SelectedTour();
        var e = t == null ? null : _svc.TourState.Find(t.Id);
        _tourJoin.Enabled = _tourFly.Enabled = t != null;
        _tourJoin.Text = e is { Active: true } ? "&Leave this tour" : e is { Completions.Count: > 0 } ? "&Join this tour again" : "&Join this tour";
        _tourFly.Text = e is { Active: true } ? $"Fly the &next leg ({Math.Min(e.LegsDone + 1, e.Tour.Legs)} of {e.Tour.Legs})" : "Fly the &next leg";
    }

    private double? TourLegNm(string dep, string arr) =>
        _tourPositions != null && _tourPositions.TryGetValue(dep, out var a) && _tourPositions.TryGetValue(arr, out var b)
            ? FlightDebrief.Metres(a.lat, a.lon, b.lat, b.lon) / 1852 : null;

    private async Task RenderTourDetailAsync()
    {
        int version = ++_tourDetailVersion;
        if (SelectedTour() is not { } chosen)
        {
            _tourDetail.SetLines(Array.Empty<string>());
            _tourDetail.AccessibleName = "Tour";
            return;
        }
        var entry = _svc.TourState.Find(chosen.Id);
        var t = entry is { Active: true } ? WithHardApproaches(entry.Tour) : chosen;
        // airport names come from the navigation database: read off the window's thread the first time each is needed
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var db = _svc.Airports;
        await Task.Run(() => { foreach (var a in t.Airports.Distinct()) names[a] = FsAirlinesService.AirportName(db, a); });
        if (IsDisposed || version != _tourDetailVersion) return;
        var now = DateTime.UtcNow;
        var lines = new List<string> { t.Blurb.Length > 0 ? t.Blurb : t.Name };
        string typed = t.Types is { Length: > 0 } ? $" Only flights in the {FsaTours.TypeWords(t.Types)} count." : "";
        string cargo = t.Cargo ? " A cargo tour: load packages where there are any." : "";
        lines.Add(FormattableString.Invariant($"{FsaTours.FlightsWords(t.Legs)}, {t.TimeWords()}, {t.Nm:N0} nautical miles in all, {t.AircraftWords()}.{typed}{cargo} {(t.HasHardApproach ? "Every airport has an ILS, but this is a skill tour: " + FsaTours.HardWords(t.Hard!.Select(a => names[a]).ToList()) : "Every airport has an ILS.")}"));
        int done = entry?.LegsDone ?? 0;
        if (entry is { Active: true })
        {
            var (nd, na) = t.Leg(Math.Min(done, t.Legs - 1));
            lines.Add($"You joined on {entry.JoinedUtc.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}. {done} of {t.Legs} flown. Next: leg {done + 1}, {names[nd]} to {names[na]}.");
        }
        else if (entry is { Completions.Count: > 0 })
            lines.Add($"You completed this tour on {entry.Completions[^1].ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}" + (entry.Completions.Count > 1 ? $", {entry.Completions.Count} times in all." : ".") + " Join this tour again flies it afresh.");
        else lines.Add("You have not joined this tour. Join this tour starts it; Fly the next leg joins it and goes on to book the first flight. Flights count from when you join.");
        for (int i = 0; i < t.Legs; i++)
        {
            var (dep, arr) = t.Leg(i);
            string nm = TourLegNm(dep, arr) is { } d ? FormattableString.Invariant($", {d:N0} nautical miles, {t.LegTimeWords(d)}") : "";
            var scheduled = _tourRoutes?.Where(r => Same(r.Dep, dep) && Same(r.Arr, arr)).Select(r => r.Number).Distinct().Take(3).ToList();
            string how = scheduled == null ? "" : scheduled.Count > 0 ? $", scheduled as {string.Join(", ", scheduled)}" : ", no scheduled flight: a charter, or add it to the schedule";
            string state = entry is { Active: true } ? (i < done ? ", flown" : i == done ? ", your next flight" : "") : "";
            string hardLeg = t.Hard != null && t.Hard.Contains(arr, StringComparer.OrdinalIgnoreCase) ? ", a hard approach" : "";
            lines.Add($"Leg {i + 1}: {names[dep]} to {names[arr]}{nm}{hardLeg}{how}{state}");
        }
        var others = _tourBoard.Where(b => b.Tour.Id == chosen.Id).OrderByDescending(b => b.Progress.LastLegUtc).ToList();
        var flying = others.Where(b => FsaTours.StillFlying(b, now)).ToList();
        var finished = others.Where(b => b.Completed).ToList();
        if (flying.Count + finished.Count == 0) lines.Add("No other pilot is seen on this tour in the airline's logbook.");
        foreach (var b in flying)
            lines.Add($"On this tour: {b.Pilot}, {b.Progress.LegsDone} of {b.Tour.Legs} flown, last flight {b.Progress.LastLegUtc?.ToString("d MMMM", CultureInfo.InvariantCulture)}");
        foreach (var b in finished)
            lines.Add($"Completed it: {b.Pilot}, {b.Progress.LastLegUtc?.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}");
        if (flying.Count + finished.Count > 0)
            lines.Add($"Other pilots are shown once they have flown this tour's first {FsaTours.LegsNeeded(t)} flights in order: FS Airlines has nowhere to record that a pilot joined.");
        _tourDetail.SetLines(lines);
        _tourDetail.AccessibleName = $"Tour: {t.Name}, {lines.Count} lines";
    }

    private async Task JoinOrLeaveTourAsync()
    {
        if (SelectedTour() is not { } t) { SayResult("Choose a tour first."); return; }
        var state = _svc.TourState;
        if (state.Find(t.Id) is { Active: true } e)
        {
            string lost = e.LegsDone > 0 ? $" The {FsaTours.FlightsWords(e.LegsDone)} you have flown on it will no longer count." : "";
            if (MessageBox.Show(this, $"Leave the {e.Tour.Name} tour?{lost}", "Tours", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            state.Leave(t.Id);
            state.Save();
            ApplyTourFilter(keepId: t.Id);
            SayResult($"Left the {t.Name} tour.");
            return;
        }
        // a tour flown in one aircraft type the airline does not have is not joined: nothing on it could count
        string typed = "";
        if (t.Types is { Length: > 0 })
        {
            var fleet = await _svc.FleetListAsync();
            if (fleet != null && !fleet.Any(a => t.TypeFits(a.Icao)))
            {
                SayResult($"The {t.Name} tour is flown in the {FsaTours.TypeWords(t.Types)}, and the airline has none. Its flights would not count in another aircraft, so it was not joined.");
                return;
            }
            typed = $" It counts only in the {FsaTours.TypeWords(t.Types)}.";
        }
        JoinTour(t);
        var (dep, arr) = t.Leg(0);
        ApplyTourFilter(keepId: t.Id);
        SayResult($"Joined the {t.Name} tour, {FsaTours.FlightsWords(t.Legs)}. The first is {AirportLabel(dep)} to {AirportLabel(arr)}.{typed} Fly the next leg books it.");
    }

    private FsaTourEntry JoinTour(FsaTour t)
    {
        var e = _svc.TourState.Join(t, DateTime.UtcNow);
        _svc.TourState.Save();
        Log.Info("tours", $"joined {t.Id} ({t.Legs} legs)");
        return e;
    }

    /// <summary>
    /// The tour's next flight through the usual steps: the airline's scheduled flights between the two airports, or a
    /// charter, or a new schedule route for a pilot who may add one; the pilot's move there (its cost asked), an
    /// aircraft moved there when none is free, the booking, SimBrief. A tour not joined yet is joined first.
    /// </summary>
    /// <param name="tour">The tour to fly (My tours on the Flight tab); null: the one chosen on the Tours tab.</param>
    private async Task FlyNextTourLegAsync(FsaTour? tour = null)
    {
        if ((tour ?? SelectedTour()) is not { } chosen) { SayResult("Choose a tour first."); return; }
        if (!BookingOpen()) return;
        using var chain = BeginChain();
        // progress first: a leg flown since the tab was loaded must not be offered again
        var late = await AfterFlightForToursAsync(refreshList: false);
        if (late.Count > 0) _announcer.AnnounceWithQueue(string.Join(" ", late));
        var state = _svc.TourState;
        var entry = state.Find(chosen.Id);
        if (entry is { Active: false })
        {
            if (MessageBox.Show(this, $"You have completed the {entry.Tour.Name} tour. Fly it again from the start?", "Tours",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            entry = null;
        }
        string lead = "";
        // a tour flown in one aircraft type the airline does not have is not joined: nothing on it could count
        List<FsaAircraft>? fleet = null;
        var planned = entry?.Tour ?? chosen;
        if (planned.Types is { Length: > 0 })
        {
            fleet = await _svc.FleetListAsync();
            if (fleet != null && !fleet.Any(a => planned.TypeFits(a.Icao)))
            {
                SayResult($"The {planned.Name} tour is flown in the {FsaTours.TypeWords(planned.Types)}, and the airline has none. Its flights would not count in another aircraft" +
                          (entry == null ? ", so it was not joined." : "."));
                return;
            }
        }
        if (entry == null) { entry = JoinTour(chosen); lead = $"Joined the {chosen.Name} tour. "; }
        var t = entry.Tour;
        if (entry.LegsDone >= t.Legs) { ApplyTourFilter(keepId: t.Id); SayResult($"The {t.Name} tour is complete."); return; }
        int leg = entry.LegsDone;
        var (dep, arr) = t.Leg(leg);
        ApplyTourFilter(keepId: t.Id);
        // a tour flown in one aircraft type: the aircraft choice starts on it, and the pilot hears the rule first
        string? prefer = null;
        if (t.Types is { Length: > 0 })
        {
            prefer = fleet?.Where(a => t.TypeFits(a.Icao)).OrderBy(a => Same(a.Location, dep) ? 0 : 1).ThenBy(a => a.FreeForBooking ? 0 : 1).FirstOrDefault()?.Icao;
            lead += $"This tour counts only in the {FsaTours.TypeWords(t.Types)}. ";
        }
        if (t.Cargo) lead += "A cargo tour: load packages for the flight if there are any. ";
        // in the next dialog (its first line, and read as it opens), not spoken: a dialog opening cut the sentence off
        NoteForNextDialog(lead + $"Leg {leg + 1} of {t.Legs}: {AirportLabel(dep)} to {AirportLabel(arr)}.");
        await FlyBetweenAsync(dep, arr, $"{t.Name}, leg {leg + 1} of {t.Legs}", prefer);
        if (!IsDisposed && _tabs.SelectedIndex == ToursTab) ApplyTourFilter(keepId: t.Id);
    }

    /// <summary>
    /// Another pilot's tour may be waiting for this aircraft: its last flight was a leg of their tour, not long ago,
    /// and their next leg leaves from where it stands. Asks before it is booked (No by default); true to go on.
    /// Never in the way when nothing is known (no logbook, no tours).
    /// </summary>
    private async Task<bool> TourAircraftOkAsync(int aircraftId, string registration, string at, string verb = "Book")
    {
        try
        {
            var log = await _svc.AirlineLogAsync();
            if (log == null) return true;
            var board = await _svc.TourBoardAsync();
            var waiting = FsaTours.AircraftWaitingFor(aircraftId, board, log, _svc.Pilot?.PilotId ?? 0, DateTime.UtcNow, at);
            if (waiting == null) return true;
            var p = waiting.Progress;
            string when = p.LastLegUtc is { } l ? ((DateTime.UtcNow - l).TotalDays < 1 ? "today" : (DateTime.UtcNow - l).TotalDays < 2 ? "yesterday" : $"{(int)(DateTime.UtcNow - l).TotalDays} days ago") : "recently";
            var (nd, na) = waiting.Tour.Leg(p.LegsDone);
            string text = $"{waiting.Pilot} last flew {registration} {when}, on leg {p.LegsDone} of {waiting.Tour.Legs} of the {waiting.Tour.Name} tour, " +
                          $"and may be coming back for it: their next flight is {AirportLabel(nd)} to {AirportLabel(na)}.\n\n{verb} {registration} anyway?";
            Log.Info("tours", $"aircraft {registration} may be waiting for {waiting.Pilot} ({waiting.Tour.Id})");
            return MessageBox.Show(this, text, Step($"{verb} {registration} anyway?", "Tours"), MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }
        catch (Exception ex) { Log.Warn("tours", ex.Message); return true; }
    }

    /// <summary>After a report is filed: the pilot's tours move on, and the news is returned for the debrief and said
    /// (a leg flown and what comes next, or the tour completed).</summary>
    private async Task<List<string>> AfterFlightForToursAsync(bool refreshList = true)
    {
        var news = new List<string>();
        try
        {
            var (advanced, finished) = await _svc.UpdateMyToursAsync();
            foreach (var e in advanced)
            {
                if (finished.Contains(e))
                    news.Add($"You have completed the {e.Tour.Name} tour: {FsaTours.FlightsWords(e.Tour.Legs)}, {e.Tour.Nm.ToString("N0", CultureInfo.InvariantCulture)} nautical miles. Congratulations!");
                else
                {
                    var (dep, arr) = e.Tour.Leg(e.LegsDone);
                    news.Add($"That was leg {e.LegsDone} of {e.Tour.Legs} of the {e.Tour.Name} tour. Next: {AirportLabel(dep)} to {AirportLabel(arr)}. Fly the next leg is under My tours on the Flight tab, and on the Tours tab.");
                }
                Log.Info("tours", $"{e.TourId}: {e.LegsDone} of {e.Tour.Legs}");
            }
            if (advanced.Count > 0 && _toursLoaded && refreshList) ApplyTourFilter(keepSelection: true);
        }
        catch (Exception ex) { Log.Warn("tours", ex.ToString()); }
        return news;
    }

    /// <summary>", but this tour counts only in the A350" when a flight between a tour's next two airports is in an
    /// aircraft the tour does not count; "" otherwise.</summary>
    private string TourWrongTypeWords(string dep, string arr, string? aircraftType)
    {
        if (string.IsNullOrWhiteSpace(aircraftType) || _svc.MyTourLegWords(dep, arr, aircraftType) != null) return "";
        var e = _svc.TourState.Tours.FirstOrDefault(x => x.Active && x.LegsDone < x.Tour.Legs && x.Tour.Types is { Length: > 0 }
                                                         && Same(x.Tour.Leg(x.LegsDone).dep, dep) && Same(x.Tour.Leg(x.LegsDone).arr, arr));
        return e == null ? "" : $" This is the next flight of your {e.Tour.Name} tour, but that tour counts only in the {FsaTours.TypeWords(e.Tour.Types!)}: in this aircraft it will not count.";
    }

    /// <summary>The words for one of the airline's filed flights that was a tour leg, the pilot's own or another's.</summary>
    private string? ReportTourWords(FsaAirlineFlight f)
    {
        if (f.PilotId != 0 && f.PilotId == _svc.Pilot?.PilotId)
        {
            foreach (var e in _svc.TourState.Tours)
            {
                int i = e.ReportIds.IndexOf(f.Id);
                if (i >= 0) return i + 1 >= e.Tour.Legs ? $"the last leg of the {e.Tour.Name} tour" : $"leg {i + 1} of {e.Tour.Legs} of the {e.Tour.Name} tour";
            }
            return null;
        }
        return FsaTours.LegWords(_tourBoard, f.PilotId, f.Id);
    }
}
