using System.Globalization;
using FsaCompanion.Services;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Forms;

/// <summary>The FS Airlines window's Packages tab, the career list (on Logbook), the ready-to-fly check and the divert helper.</summary>
public sealed partial class FsAirlinesForm
{
    // =====================================================================
    // Packages tab
    // =====================================================================

    private readonly TextBox _pkgStatus = StatusBox("Packages status");
    private readonly ComboBox _pkgWithin = Combo("Within distance", 160);
    private readonly ComboBox _pkgSort = Combo("Sort", 200);
    private readonly TextBox _pkgFind = new() { Width = 160, AccessibleName = "Find destination", AccessibleDescription = "Type an airport code or a city to narrow the destinations." };
    private readonly System.Windows.Forms.Timer _pkgFindTimer = new() { Interval = 350 };
    private readonly DisplayListBox _pkgDestList = List("Destinations", 220);
    private readonly DisplayListBox _pkgList = List("Packages to the destination", 180);
    private List<FsaPackageDestination>? _pkgDestinations;
    private string? _pkgIcao;
    private DateTime _pkgAt = DateTime.MinValue;
    private List<FsaPackageDestination> _shownDestinations = new();

    private TabPage BuildPackagesTab()
    {
        var page = new TabPage("Packages");
        var col = Column();
        col.Controls.Add(Heading("Status"));
        col.Controls.Add(_pkgStatus);
        var f = Row();
        f.Controls.Add(new Label { Text = "Within:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }); f.Controls.Add(_pkgWithin);
        f.Controls.Add(new Label { Text = "Sort:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }); f.Controls.Add(_pkgSort);
        f.Controls.Add(new Label { Text = "Fin&d:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }); f.Controls.Add(_pkgFind);
        col.Controls.Add(f);
        col.Controls.Add(Heading("Destinations with packages waiting at your airport (Enter shows them)"));
        col.Controls.Add(_pkgDestList);
        var buttons = Row();
        Button B(string t, Func<Task> a) { var b = new Button { Text = t, AutoSize = true }; b.Click += async (_, _) => await a(); return b; }
        buttons.Controls.Add(B("Show &packages", ShowPackagesForSelectedAsync));
        buttons.Controls.Add(B("&Load packages onto an aircraft", () => SelectedDestination() is { } d ? LoadPackagesAsync(d.Icao, null) : NoDestination()));
        buttons.Controls.Add(B("&Charter there", () => CharterToAsync(SelectedDestination()?.Icao)));
        buttons.Controls.Add(B("&Refresh", async () => { using (FsaCallGate.Fresh()) await LoadPackageDestinationsAsync(); }));
        col.Controls.Add(buttons);
        col.Controls.Add(Heading("Packages to the destination"));
        col.Controls.Add(_pkgList);
        page.Controls.Add(col);

        _pkgWithin.Items.AddRange(new object[] { "Any distance", "500 nautical miles", "1,000 nautical miles", "2,000 nautical miles", "3,000 nautical miles", "5,000 nautical miles" });
        _pkgWithin.SelectedIndex = 0;
        _pkgSort.Items.AddRange(new object[] { "Most weight first", "Most packages first", "Nearest first", "Airport code, A to Z", "City, A to Z" });
        // the list is over a thousand destinations: typing a code or a city narrows it (a moment after the last key)
        _pkgFindTimer.Tick += (_, _) => { _pkgFindTimer.Stop(); ApplyPackageFilter(); };
        _pkgFind.TextChanged += (_, _) => { _pkgFindTimer.Stop(); _pkgFindTimer.Start(); };
        _pkgFind.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Down && e.KeyCode != Keys.Enter) return;
            e.Handled = e.SuppressKeyPress = true;
            _pkgFindTimer.Stop();
            ApplyPackageFilter();
            _pkgDestList.Focus();
        };
        Disposed += (_, _) => _pkgFindTimer.Dispose();
        _pkgSort.SelectedIndex = 0;
        _pkgWithin.SelectedIndexChanged += (_, _) => ApplyPackageFilter();
        _pkgSort.SelectedIndexChanged += (_, _) => ApplyPackageFilter();
        _pkgDestList.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; await ShowPackagesForSelectedAsync(); } };
        return page;
    }

    private Task NoDestination() { SayResult("Choose a destination first."); return Task.CompletedTask; }

    private FsaPackageDestination? SelectedDestination() =>
        _pkgDestList.SelectedIndex >= 0 && _pkgDestList.SelectedIndex < _shownDestinations.Count ? _shownDestinations[_pkgDestList.SelectedIndex] : null;

    private async Task LoadPackageDestinationsAsync()
    {
        _pkgStatus.Text = "Loading packages...";
        var login = await _svc.EnsureLoginAsync();
        string? here = login.Ok ? login.Data!.Location : null;
        if (string.IsNullOrEmpty(here)) { _pkgStatus.Text = login.Ok ? "FS Airlines did not say where you are." : login.Explain() + "."; return; }
        var r = await _svc.PackageDestinationsAsync(here);
        if (!r.Ok || r.Data == null) { _pkgStatus.Text = r.Explain() + "."; return; }
        _pkgDestinations = r.Data;
        _pkgIcao = here;
        _pkgAt = DateTime.UtcNow;
        ApplyPackageFilter();
        _pkgStatus.Text = FormattableString.Invariant($"{r.Data.Sum(d => d.Count):N0} packages waiting at {here}, for {r.Data.Count:N0} destinations.");
        if (_hasFlight) ApplyStage();   // the Flight tab's Load packages button follows what is waiting
    }

    private void ApplyPackageFilter()
    {
        if (_pkgDestinations == null) return;
        double max = _pkgWithin.SelectedIndex switch { 1 => 500, 2 => 1000, 3 => 2000, 4 => 3000, 5 => 5000, _ => double.MaxValue };
        string find = _pkgFind.Text.Trim();
        var q = _pkgDestinations.Where(d => d.DistanceNm <= max && FsaPackageFind.Matches(d.Icao, d.City, find));
        q = _pkgSort.SelectedIndex switch
        {
            1 => q.OrderByDescending(d => d.Count),
            2 => q.OrderBy(d => d.DistanceNm),
            3 => q.OrderBy(d => d.Icao, StringComparer.OrdinalIgnoreCase),
            4 => q.OrderBy(d => d.City, StringComparer.OrdinalIgnoreCase).ThenBy(d => d.Icao, StringComparer.OrdinalIgnoreCase),
            _ => q.OrderByDescending(d => d.TotalKg),
        };
        _shownDestinations = q.ToList();
        _pkgDestList.SetLines(_shownDestinations.Select(d =>
            FormattableString.Invariant($"{d.Icao} {d.City}, {d.DistanceNm:N0} nautical miles, bearing {d.Bearing:000}: {d.Count} packages, {FsaWeight.Text(d.TotalKg)}") +
            (d.BySize.Count > 1 ? " (" + string.Join(", ", d.BySize.OrderBy(s => s.Key).Select(s => FormattableString.Invariant($"{s.Value} of {FsaWeight.Text(s.Key)}"))) + ")" : "")).ToList());
        _pkgDestList.AccessibleName = $"Destinations, {_shownDestinations.Count} found";
        if (_shownDestinations.Count == 0 && find.Length > 0)
            _pkgDestList.SetLines(new[] { $"No packages are waiting here for a destination matching {find}." });
        else if (_pkgDestList.SelectedIndex < 0 && _shownDestinations.Count > 0) _pkgDestList.SelectedIndex = 0;
    }

    private async Task ShowPackagesForSelectedAsync()
    {
        if (SelectedDestination() is not { } d) { await NoDestination(); return; }
        _pkgStatus.Text = $"Loading the packages to {d.Icao}...";
        var (page, error) = await _svc.PackagesAsync(d.Icao, 100000);
        if (page == null) { _pkgStatus.Text = (error ?? "The packages could not be read") + "."; SayResult(_pkgStatus.Text); return; }
        var list = page.Packages.Where(p => p.Destination.EndsWith(d.Icao, StringComparison.OrdinalIgnoreCase)).ToList();
        _pkgList.SetLines(list.Select(p => FormattableString.Invariant($"{FsaWeight.Text(p.SizeKg)}, {(p.Priority ? "priority, " : "")}pays {p.Payment:N0} v$, since {p.Date}")).ToList());
        _pkgList.AccessibleName = $"Packages to {d.Icao}, {list.Count}";
        _pkgStatus.Text = FormattableString.Invariant($"{list.Count} packages to {d.Icao}: {FsaWeight.Text(list.Sum(p => p.SizeKg))}, paying {list.Sum(p => p.Payment):N0} v$, {list.Count(p => p.Priority)} priority.");
        _pkgList.Focus();
        if (_pkgList.Items.Count > 0) _pkgList.SelectedIndex = 0;
    }

    /// <summary>
    /// Fills one aircraft with the best packages to <paramref name="destIcao"/> that fit it (priority, then pay),
    /// after the pilot confirms. <paramref name="aircraftId"/> picks the aircraft (the booked one); otherwise the
    /// pilot chooses from the aircraft the Packages page can load.
    /// </summary>
    private Task LoadPackagesAsync(string destIcao, int? aircraftId) =>
        OnceAsync("packages", false, async () => { await LoadPackagesCoreAsync(destIcao, aircraftId); return true; });

    /// <summary>
    /// Before a flight is booked: offers to load the best packages to its destination onto the chosen aircraft, so
    /// FS Airlines fills only what is left with its own cargo (booked first, that cargo takes the room and no package
    /// fits; packages pay several times more per kg). Silent when there is nothing to offer. Returns the kg loaded.
    /// </summary>
    private async Task<double> OfferPackagesBeforeBookingAsync(int aircraftId, int typeId, string icao, string dep, string dest)
    {
        try
        {
            string statusBefore = _pkgStatus.Text;
            var room = await _svc.PreBookingRoomAsync(aircraftId, typeId, icao, dep, dest);
            double kg = await LoadPackagesCoreAsync(dest, aircraftId, room);
            // an offer that ended with nothing to say must not leave the Packages tab reading "Loading..." for good
            if (kg <= 0 && (_pkgStatus.Text.StartsWith("Loading the packages to", StringComparison.Ordinal) || _pkgStatus.Text.StartsWith("Checking the aircraft", StringComparison.Ordinal)))
                _pkgStatus.Text = statusBefore;
            return kg;
        }
        catch (Exception ex)
        {
            Log.Info("packages", $"offer before booking: {ex.Message}");   // never in the way of the booking
            return 0;
        }
    }

    /// <param name="beforeBooking">The room worked out for an aircraft about to be booked; null for the Packages
    /// tab and the booked flight. With it, nothing is said when there is nothing to load.</param>
    private async Task<double> LoadPackagesCoreAsync(string destIcao, int? aircraftId, FsAirlinesService.PackageRoom? beforeBooking = null)
    {
        bool pre = beforeBooking != null;
        _pkgStatus.Text = $"Loading the packages to {destIcao}...";
        var (page, error) = await _svc.PackagesAsync(destIcao, 100000);
        if (page == null) { if (!pre) SayResult((error ?? "The packages could not be read") + "."); return 0; }
        if (page.Aircraft.Count == 0) { if (!pre) SayResult("No aircraft at your airport can take packages."); return 0; }
        FsaPackageAircraft? ac = aircraftId is int id ? page.Aircraft.FirstOrDefault(a => a.AircraftId == id) : null;
        if (ac == null)
        {
            if (pre) return 0;
            if (aircraftId != null) { SayResult("The booked aircraft is not at your airport, so it cannot take packages here."); return 0; }
            using var pick = new FsaPickDialog($"Load packages to {destIcao}", "Aircraft",
                page.Aircraft.Select(a => FormattableString.Invariant($"{a.Label}, free payload {FsaWeight.Text(a.AvailableKg)}, packages up to {FsaWeight.Text(a.MaxPackageKg)}")).ToList(), "&Choose");
            if (pick.ShowDialog(this) != DialogResult.OK || pick.ChosenIndex < 0) return 0;
            ac = page.Aircraft[pick.ChosenIndex];
        }
        var candidates = page.Packages.Where(p => p.Destination.EndsWith(destIcao, StringComparison.OrdinalIgnoreCase)).ToList();
        // the load is limited by FS Airlines' free payload and, for the booked aircraft, by the room left under its
        // maximum zero fuel weight (FS Airlines' figure knows nothing of that), worked out afresh each time
        _pkgStatus.Text = "Checking the aircraft's maximum zero fuel weight...";
        // before a booking nothing is loaded on a guess: with no room worked out, FS Airlines' free payload alone
        // would let the packages and a full cabin pass the maximum zero fuel weight
        if (pre && (candidates.Count == 0 || beforeBooking!.RoomKg == null)) return 0;
        var room = beforeBooking ?? await _svc.PackageRoomAsync(ac.AircraftId);
        if (room.RoomKg is <= 0) { if (!pre) SayResult(room.Note + " No more packages fit."); return 0; }
        double limit = room.RoomKg is double r ? Math.Min(ac.AvailableKg, r) : ac.AvailableKg;
        bool zfwLimits = room.RoomKg is double r2 && r2 < ac.AvailableKg;
        var chosen = FsaPackagePicker.Pick(candidates, limit, ac.MaxPackageKg);
        if (chosen.Count == 0)
        {
            if (pre) return 0;
            SayResult(zfwLimits
                ? FsaPayloadRoom.NoneFitWords(destIcao, limit, room.MzfwKg, room.Source, room.ZfwKg, room.Charter)
                : FormattableString.Invariant($"No packages to {destIcao} fit {ac.Label}: free payload {FsaWeight.Text(ac.AvailableKg)}, packages up to {FsaWeight.Text(ac.MaxPackageKg)}."));
            return 0;
        }
        double kg = chosen.Sum(p => p.SizeKg);
        int leftOut = candidates.Count(p => ac.MaxPackageKg <= 0 || p.SizeKg <= ac.MaxPackageKg) - chosen.Count;
        string summary = (pre ? "Before the flight is booked: packages pay more than FS Airlines' own cargo, which fills whatever room is left once you book. " : "") +
                         FormattableString.Invariant($"Load {chosen.Count} packages to {destIcao} onto {ac.Label}: {FsaWeight.Text(kg)}, ") +
                         FormattableString.Invariant($"paying {chosen.Sum(p => p.Payment):N0} v$, {chosen.Count(p => p.Priority)} of them priority. ") +
                         (zfwLimits
                             ? FormattableString.Invariant($"The maximum zero fuel weight leaves room for {FsaWeight.Text(limit)} (FS Airlines' free payload is {FsaWeight.Text(ac.AvailableKg)}). ")
                             : FormattableString.Invariant($"Free payload {FsaWeight.Text(ac.AvailableKg)}. ")) +
                         room.Note + " " +
                         // the question names what Yes loads: "Load them?" straight after the left-out count read as
                         // "load the ones that do not fit", and a pilot answered on that reading (2026-12-03)
                         (leftOut > 0 ? $"{leftOut} more {(leftOut == 1 ? "package does" : "packages do")} not fit and will stay behind. " : "") +
                         (chosen.Count == 1
                             ? (leftOut > 0 ? "Load the 1 package that fits?" : "Load this package?")
                             : (leftOut > 0 ? $"Load the {chosen.Count} packages that fit?" : $"Load these {chosen.Count} packages?"));
        bool yes = MessageBox.Show(this, summary, Step("Load packages?", "FS Airlines packages"), MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        Log.Info("packages", $"load question for {chosen.Count} packages to {destIcao} on {ac.AircraftId}: {(yes ? "Yes" : "No")}");
        if (!yes)
        {
            // No (the default button, so Enter answers it) used to end in silence, which a pilot took for a load that
            // FS Airlines never confirmed (2026-12-03): say plainly that nothing was loaded
            _pkgStatus.Text = "No packages loaded.";
            if (!pre) SayResult("No packages loaded.");
            return 0;
        }
        var (ok, message) = await _svc.LoadPackagesAsync(ac, chosen);
        _pkgStatus.Text = message;
        if (ok && _hasFlight) await RefreshFlightAsync();   // the booked flight lists what is on board
        if (!pre || !ok) SayResult(message);
        return ok ? kg : 0;
    }

    /// <summary>
    /// Offers to unload the packages this pilot loaded onto the booked aircraft. Returns false when the pilot
    /// chose Cancel (stop whatever was going on), true otherwise (unloaded, kept, or none to unload).
    /// </summary>
    private async Task<bool> OfferUnloadAsync(FsaBookedFlight b, bool beforeCancel) =>
        (await OfferUnloadCoreAsync(b, beforeCancel ? UnloadMoment.BeforeCancel : UnloadMoment.Asked)).go;

    /// <summary>When the unload is offered: the pilot's own Unload button, before a cancel, or after one.</summary>
    private enum UnloadMoment { Asked, BeforeCancel, AfterCancel }

    /// <summary>
    /// The offer itself. <c>go</c> is false when the pilot chose Cancel (stop whatever was going on); <c>found</c>
    /// says whether any of the pilot's packages were found on the aircraft. Only the pilot's own Unload button says
    /// so when there are none.
    /// </summary>
    private async Task<(bool go, bool found)> OfferUnloadCoreAsync(FsaBookedFlight b, UnloadMoment when)
    {
        bool beforeCancel = when == UnloadMoment.BeforeCancel;
        var mine = await _svc.MyLoadedPackagesAsync(b.Aircraft);
        if (mine.Count == 0)
        {
            if (when == UnloadMoment.Asked) SayResult("You have no packages loaded on the booked aircraft here.");
            return (true, false);
        }
        double release = mine.Sum(m => m.ReleaseValue);
        string question = when switch
        {
            UnloadMoment.BeforeCancel => "Unload them before cancelling?",
            UnloadMoment.AfterCancel => "They are still on board now the booking is cancelled. Unload them?",
            _ => "Unload them?",
        };
        string text = FormattableString.Invariant($"You loaded {mine.Count} packages onto {b.Aircraft?.Registration} ({FsaWeight.Text(mine.Sum(m => m.Package.SizeKg))}). ") +
                      FormattableString.Invariant($"{question} Releasing them costs {release:N0} v$.");
        var answer = MessageBox.Show(this, text, "FS Airlines packages",
            beforeCancel ? MessageBoxButtons.YesNoCancel : MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1);
        if (answer == DialogResult.Cancel) return (false, true);
        if (answer != DialogResult.Yes) return (true, true);
        var (ok, message) = await _svc.ReleasePackagesAsync(b.AircraftId, mine.Select(m => m.Package).ToList());
        // asked to unload first and it did not work: the booking is NOT cancelled (the fine would be charged and
        // the packages left on the aircraft)
        if (!ok && beforeCancel) { SayResult(message.TrimEnd('.') + ". The booking was not cancelled."); return (false, true); }
        SayResult(message);
        if (ok) await AfterUnloadAsync(b);
        return (true, true);
    }

    /// <summary>After an unload: the booked flight's "Packages on board" line and the Unload button follow what the
    /// aircraft carries now — the answer the unload's own check just read, kept, so no new call.</summary>
    private async Task AfterUnloadAsync(FsaBookedFlight b)
    {
        if (b.AircraftId <= 0 || _svc.Booked?.AircraftId != b.AircraftId) return;
        FsaResult<List<FsaLoadedPackage>> onBoard;
        using (FsaCallGate.Kept()) onBoard = await _svc.Api.GetAircraftPackagesAsync(b.AircraftId);
        if (IsDisposed || !onBoard.Ok || onBoard.Data == null) return;
        var forHere = onBoard.Data.Where(p => p.Arrival == b.Arr).ToList();

        _onBoardLine = onBoard.Data.Count == 0 ? "Packages on board: none"
            : FormattableString.Invariant($"Packages on board: {onBoard.Data.Count} ({FsaWeight.Text(onBoard.Data.Sum(p => p.SizeKg))}), {forHere.Count} for {b.Arr} paying {forHere.Sum(p => p.Payment):N0} v$");
        _onBoardFor = b.AircraftId;
        _onBoardKg = onBoard.Data.Sum(p => p.SizeKg);
        var lines = _flightList.Items.Cast<object>().Select(o => o.ToString() ?? "").ToList();
        int at = lines.FindIndex(l => l.StartsWith("Packages on board:", StringComparison.Ordinal));
        if (at >= 0 && lines[at] != _onBoardLine) { lines[at] = _onBoardLine; _flightList.SetLines(lines); }
        ApplyStage();
    }

    private async Task CharterToAsync(string? icao)
    {
        if (string.IsNullOrEmpty(icao)) { SayResult("Choose a destination first."); return; }
        await CharterBetweenAsync(null, icao, "Charter");
    }

    // =====================================================================
    // career (the top of the Logbook tab)
    // =====================================================================

    private readonly DisplayListBox _careerList = List("My career", 200);

    private async Task LoadCareerAsync()
    {
        var (lines, error) = await _svc.CareerAsync();
        if (IsDisposed) return;
        // the on-time and landing-conditions records are FSA Companion's own (kept on this computer), so they show even
        // when FS Airlines cannot be read
        _careerList.SetLines((lines ?? new List<string> { (error ?? "Your career could not be read") + "." })
            .Concat(FsaOnTimeRecord.CareerLines(_svc.OnTimeRecord()))
            .Concat(_svc.LandingRecord().CareerLines()).ToList());
    }

    /// <summary>The Passport, Airports visited and Aircraft types windows: the pilot's whole FS Airlines record (read
    /// for the challenges anyway, kept ten minutes), worked out away from the window's thread.</summary>
    private async Task ShowRecordAsync(string title, string listName, Func<IReadOnlyList<FsaAirlineFlight>, List<string>> build)
    {
        _reportStatus.Text = $"Reading your flights for the {title.ToLowerInvariant()}...";
        var history = await _svc.HistoryOrEmptyAsync();
        if (IsDisposed) return;
        if (history == null) { _reportStatus.Text = "Your flights could not be read. Try again in a moment."; SayResult(_reportStatus.Text); return; }
        var lines = await Task.Run(() => build(history));
        if (IsDisposed) return;
        _reportStatus.Text = "";
        using var dlg = new FsaNoticeDialog(title, listName, lines);
        dlg.ShowDialog(this);
    }

    /// <summary>The All flights window: the same whole record as the passport's, by year and month.</summary>
    private async Task ShowAllFlightsAsync()
    {
        _reportStatus.Text = "Reading all your flights...";
        var history = await _svc.HistoryOrEmptyAsync();
        if (IsDisposed) return;
        _reportStatus.Text = history == null ? "Your flights could not be read. Try again in a moment."
            : history.Count == 0 ? "No flight reports yet." : "";
        if (history is not { Count: > 0 }) { SayResult(_reportStatus.Text); return; }
        using var dlg = new FsaAllFlightsDialog(history, AirportLabel, async id =>
        {
            var r = await _svc.Api.GetReportDetailAsync(id);
            if (r.Ok && r.Data is { } d) return ReportLines(d);
            SayResult(r.Explain());
            return null;
        });
        dlg.ShowDialog(this);
    }

    // =====================================================================
    // the ready-to-fly check (before the client's Fly!)
    // =====================================================================

    /// <summary>True to go ahead with Fly!: silent when everything matches (or nothing can be compared), otherwise
    /// the mismatches in one box — OK presses Fly! anyway, Cancel does not.</summary>
    private async Task<bool> ReadyToFlyAsync()
    {
        _clientStatus.Text = "Checking the aircraft against your booking...";
        List<string>? warnings;
        try { warnings = await _svc.ReadyCheckAsync(plan: await BookedPlanAsync()); }
        catch (Exception ex) { FsaCompanion.Infrastructure.Log.Warn("fsairlines", $"ready check: {ex.Message}"); warnings = null; }
        if (warnings is not { Count: > 0 }) return true;
        string text = "Before Fly!, FS Airlines may not accept this:\n\n" + string.Join("\n", warnings.Select(w => "- " + w)) +
                      "\n\nPress OK to press Fly! anyway, or Cancel to fix it first.";
        return MessageBox.Show(this, text, "FS Airlines ready check", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.OK;
    }

    // =====================================================================
    // divert helper (on the client's divert page)
    // =====================================================================

    private static bool IsDivertPage(FsaPage page) =>
        page.Controls.Any(c => c.Control.Id == 34) || page.Title.StartsWith("Divert", StringComparison.OrdinalIgnoreCase);

    private List<(string icao, string line)> _nearby = new();
    private DateTime _nearbyAt = DateTime.MinValue;
    private bool _nearbyLoading;

    /// <summary>Refreshes the nearby-airport list in the background (database work off the window's thread), at
    /// most every 30 s; the divert helper shows whatever is ready and is rebuilt when it arrives.</summary>
    private async Task RefreshNearbyAsync()
    {
        if (_nearbyLoading || (DateTime.UtcNow - _nearbyAt).TotalSeconds < 30) return;
        _nearbyLoading = true;
        try
        {
            var list = await Task.Run(() => _svc.NearbyAirports());
            list = await _svc.WithWeatherAsync(list);   // the first few with their weather, so a diversion is not into worse
            bool changed = _nearbyAt == DateTime.MinValue   // the first answer replaces "Finding nearby airports"
                           || !list.Select(n => n.line).SequenceEqual(_nearby.Select(n => n.line));
            _nearby = list;
            _nearbyAt = DateTime.UtcNow;
            if (changed) _controlsKey = "";   // rebuild the controls only when the list really changed (focus is kept otherwise)
        }
        finally { _nearbyLoading = false; }
    }

    private void AddDivertHelper(FsaPage page)
    {
        var nearby = _nearby;
        bool firstRead = _nearbyAt == DateTime.MinValue;
        _ = RefreshNearbyAsync();   // self-limited to every 30 s: the list follows the aircraft
        var edit = page.Controls.FirstOrDefault(c => c.Control.Kind == FsaControlKind.Edit && c.InContent && c.Control.Id != 116);
        _clientControls.Controls.Add(new Label { Text = "Nearby airports to divert to:", AutoSize = true, Margin = new Padding(3, 8, 3, 2) });
        var combo = Combo("Nearby airports to divert to", 600);
        foreach (var (_, line) in nearby) combo.Items.Add(line);
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
        else combo.Items.Add(firstRead ? "Finding nearby airports..." : "No airports found nearby (the navigation database or the sim position is not available)");
        _clientControls.Controls.Add(combo);
        var use = new Button { Text = "Put it in the divert box", AutoSize = true, MinimumSize = new Size(220, 0), Enabled = edit != null };
        use.Click += (_, _) =>
        {
            if (edit == null) return;
            if (nearby.Count == 0) { SayResult(firstRead ? "Nearby airports are still being found." : "No nearby airport to put in."); return; }
            if (combo.SelectedIndex < 0 || combo.SelectedIndex >= nearby.Count) return;
            string icao = nearby[combo.SelectedIndex].icao;
            IntPtr w = _svc.ClientWindow;
            int id = edit.Control.Id;
            _clientValues[id] = icao;
            _ = Task.Run(() => FsaClientWindow.SetText(w, id, icao));
            var box = FindClientControl(id);
            if (box is TextBox tb) tb.Text = icao;
            SayResult($"{icao} entered. Press Confirm Divert to divert.");
        };
        _clientControls.Controls.Add(use);
    }
}

/// <summary>Pure: whether a package destination matches what was typed in Find (every word in the code or the city).</summary>
internal static class FsaPackageFind
{
    public static bool Matches(string icao, string city, string find)
    {
        foreach (string word in find.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (!icao.Contains(word, StringComparison.OrdinalIgnoreCase) && !city.Contains(word, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }
}
