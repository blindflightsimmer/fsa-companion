using System.Globalization;
using FsaCompanion.Services;

namespace FsaCompanion.Forms;

/// <summary>
/// Challenges, the fifth way to book on the Flight tab: the airline's challenges (FsaChallenges) you have not done
/// yet, done, coming up, or all running; the selected one in full with your progress and who in the airline has
/// completed it; and flights in the schedule that count towards it, to book (or a charter there). The Airline tab
/// has the list of who has completed what.
/// </summary>
public sealed partial class FsAirlinesForm
{
    private const int ChallengesKind = 4;
    private readonly FlowLayoutPanel _challengePanel = Section();
    private readonly TextBox _challengeStatus = StatusBox("Challenges status");
    private readonly ComboBox _challengeShow = Combo("Show challenges", 260);
    private readonly DisplayListBox _challengeList = List("Challenges", 180);
    private readonly DisplayListBox _challengeDetail = List("Challenge", 180);
    private readonly DisplayListBox _challengeFlights = List("Flights for this challenge", 140);
    private readonly DisplayListBox _airlineChallengesList = List("Challenges completed in the airline", 140);
    private List<FsaChallenge> _challengeShown = new();
    private List<FsaChallengeOption> _challengeOptions = new();
    private List<FsaAirlineFlight>? _challengeMine;
    private bool _challengesLoaded;

    private bool ChallengesShown => _bookKind.SelectedIndex == ChallengesKind;

    private void BuildChallengePanel()
    {
        var col = _challengePanel;
        col.Controls.Add(Heading("Status"));
        col.Controls.Add(_challengeStatus);
        var r1 = Row();
        r1.Controls.Add(new Label { Text = "Show:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) });
        r1.Controls.Add(_challengeShow);
        col.Controls.Add(r1);
        col.Controls.Add(Heading("Challenges (Enter finds flights for one)"));
        col.Controls.Add(_challengeList);
        col.Controls.Add(Heading("Challenge"));
        col.Controls.Add(_challengeDetail);
        col.Controls.Add(Heading("Flights for this challenge"));
        col.Controls.Add(_challengeFlights);
        var r2 = Row();
        var find = new Button { Text = "F&ind flights for this challenge", AutoSize = true };
        find.Click += async (_, _) => await SafelyAsync(FindChallengeFlightsAsync);
        var book = new Button { Text = "Book &this flight", AutoSize = true };
        book.Click += async (_, _) => await SafelyAsync(BookChallengeFlightAsync);
        var charter = new Button { Text = "Charter t&o it", AutoSize = true };
        charter.Click += async (_, _) => await SafelyAsync(CharterForChallengeAsync);
        var refresh = new Button { Text = "&Refresh", AutoSize = true };
        refresh.Click += async (_, _) => await SafelyAsync(() => LoadChallengesAsync(refresh: true));
        r2.Controls.Add(find); r2.Controls.Add(book); r2.Controls.Add(charter); r2.Controls.Add(refresh);
        col.Controls.Add(r2);
        _challengeShow.Items.AddRange(new object[] { "Still to do", "Completed by you", "Coming up", "All running now" });
        _challengeShow.SelectedIndex = 0;
        _challengeShow.SelectedIndexChanged += async (_, _) => await SafelyAsync(() => LoadChallengesAsync());
        _challengeList.SelectedIndexChanged += (_, _) => ShowChallengeDetail();
        _challengeList.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; await SafelyAsync(FindChallengeFlightsAsync); } };
        _challengeFlights.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; await SafelyAsync(BookChallengeFlightAsync); } };
    }

    private FsaChallenge? SelectedChallenge()
    {
        int i = _challengeList.SelectedIndex;
        return i >= 0 && i < _challengeShown.Count ? _challengeShown[i] : null;
    }

    /// <summary>Reads the challenges, your flights and the airline's logbook (all usually already read) and fills the list.</summary>
    private async Task LoadChallengesAsync(bool refresh = false)
    {
        _challengeStatus.Text = "Reading the challenges...";
        var all = await _svc.ChallengesAsync();
        _challengeMine = await _svc.MyFlightsAsync(refresh) ?? _challengeMine ?? new List<FsaAirlineFlight>();
        if (_airlineFlights == null || refresh) { _airlineFlights = await _svc.AirlineLogAsync() ?? _airlineFlights; _airlineFlightsAt = DateTime.UtcNow; }
        if (IsDisposed) return;
        _challengesLoaded = true;
        var now = DateTime.UtcNow;
        bool Done(FsaChallenge c) => FsaChallenges.Window(c, now) != null && FsaChallenges.Progress(c, _challengeMine, now).Done;
        var running = all.Where(c => FsaChallenges.IsActive(c, now)).ToList();
        _challengeShown = (_challengeShow.SelectedIndex switch
        {
            1 => running.Where(Done),
            2 => all.Where(c => FsaChallenges.Window(c, now) == null && FsaChallenges.Next(c, now) is { } n && n.from - now < TimeSpan.FromDays(60))
                    .OrderBy(c => FsaChallenges.Next(c, now)!.Value.from),
            3 => running,
            _ => running.Where(c => !Done(c)),
        }).ToList();
        if (_challengeShow.SelectedIndex != 2) _challengeShown = Ordered(_challengeShown, now);
        var lines = _challengeShown.Select(c => ChallengeLine(c, now)).ToList();
        string? keep = SelectedChallenge()?.Id;
        _challengeList.SetLines(lines.Count > 0 ? lines : new List<string> { _challengeShow.SelectedIndex switch
        {
            1 => "You have not completed any of the challenges running now yet.",
            2 => "No seasonal challenges start in the next 60 days.",
            _ => "You have done every challenge running now. Well flown.",
        } });
        int done = running.Count(Done);
        _challengeStatus.Text = $"{running.Count} challenges running now; you have completed {done}. {_challengeShown.Count} shown.";
        _challengeList.AccessibleName = $"Challenges, {_challengeShown.Count}";
        int sel = keep != null ? _challengeShown.FindIndex(c => c.Id == keep) : -1;
        if (_challengeShown.Count > 0) _challengeList.SelectedIndex = Math.Max(0, sel);
        ShowChallengeDetail();
    }

    /// <summary>Seasonal ones first, ending soonest; then this week's, this month's, and the lasting ones; easier first.</summary>
    private static List<FsaChallenge> Ordered(IEnumerable<FsaChallenge> list, DateTime now) =>
        list.OrderBy(c => c.Period.ToLowerInvariant() switch { "season" => 0, "week" => 1, "month" => 2, _ => 3 })
            .ThenBy(c => FsaChallenges.Window(c, now)?.to ?? DateTime.MaxValue)
            .ThenBy(c => c.Difficulty.ToLowerInvariant() switch { "easy" => 0, "medium" => 1, "hard" => 2, _ => 3 })
            .ThenBy(c => c.Title).ToList();

    private string ChallengeLine(FsaChallenge c, DateTime now)
    {
        string when = FsaChallenges.WhenWords(c, now);
        string progress = "";
        if (FsaChallenges.Window(c, now) != null && _challengeMine != null)
        {
            var p = FsaChallenges.Progress(c, _challengeMine, now);
            progress = p.Done ? " Done." : p.Need > 1 && p.Have > 0 ? $" {Math.Min(p.Have, p.Need)} of {p.Need}." : "";
        }
        return $"{c.Title}, {c.Difficulty}, {when}: {c.Task}{progress}";
    }

    /// <summary>The selected challenge in full: the story, the task, your progress, and who has completed it.</summary>
    private void ShowChallengeDetail()
    {
        _challengeOptions.Clear();
        if (SelectedChallenge() is not { } c)
        {
            _challengeDetail.SetLines(Array.Empty<string>());
            _challengeFlights.SetLines(Array.Empty<string>());
            return;
        }
        var now = DateTime.UtcNow;
        var l = new List<string> { $"{c.Title}. {Capital(c.Difficulty)}, {FsaChallenges.WhenWords(c, now)}.", c.Story, $"Task: {c.Task}" };
        if (FsaChallenges.Window(c, now) != null)
        {
            l.AddRange(FsaChallenges.Progress(c, _challengeMine ?? new List<FsaAirlineFlight>(), now, AirportLabel).Lines);
            if (_airlineFlights != null)
            {
                var who = FsaChallenges.CompletedBy(c, _airlineFlights, now);
                l.Add(who.Count == 0 ? "Nobody in the airline has completed it yet."
                    : "Completed in the airline by: " + string.Join(", ", who.Select(w => $"{w.pilot} ({w.when.Day} {w.when.ToString("MMMM", CultureInfo.InvariantCulture)})")) + ".");
            }
        }
        if (c.Period.Equals("always", StringComparison.OrdinalIgnoreCase))
            l.Add("This one can be done any time, and stays done. Others in the airline are counted from the airline's logbook: its last 2,000 flights.");
        _challengeDetail.SetLines(l);
        _challengeDetail.AccessibleName = $"Challenge: {c.Title}";
        _challengeFlights.SetLines(new[] { FsaChallenges.IsAboutPlaces(c.Goal) || c.Goal.Aircraft != null || c.Goal.MinDistanceNm != null || c.Goal.MaxDistanceNm != null || c.Goal.MinHours != null
            ? "Press Find flights for this challenge (Alt+I) to look in the schedule."
            : "Any flight can count towards this one: how you fly it is what matters. Book from the airline schedule or Where to fly next." });
    }

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private async Task FindChallengeFlightsAsync()
    {
        if (SelectedChallenge() is not { } c) { SayResult("Choose a challenge first."); return; }
        _challengeStatus.Text = $"Looking for flights for {c.Title}...";
        var routes = await _svc.RoutesAsync();
        if (IsDisposed) return;
        if (routes == null) { SayResult("The airline schedule could not be read; try again in a moment."); return; }
        var db = _svc.Airports;
        var positions = await Task.Run(() => db?.AllPositions());
        (double lat, double lon)? Pos(string icao) => positions != null && positions.TryGetValue(icao.ToUpperInvariant(), out var p) ? p : null;
        var now = DateTime.UtcNow;
        var visited = (_challengeMine ?? new()).Where(f => FsaChallenges.Window(c, now) is { } w && f.When is { } t && t >= w.from && t <= w.to)
            .Select(f => f.Arr.ToUpperInvariant()).ToHashSet();
        _challengeOptions = FsaChallenges.Options(c, routes, _svc.Pilot?.Location, Pos, visited, AirportLabel);
        if (_challengeOptions.Count == 0)
        {
            string none = FsaChallenges.IsAboutPlaces(c.Goal) && c.Goal.Arrive is { Length: > 0 }
                ? "No flight in the airline's schedule goes there. Charter to it (Alt+O) instead."
                : "No flight in the airline's schedule fits this challenge.";
            _challengeFlights.SetLines(new[] { none });
            _challengeStatus.Text = none;
            SayResult(none);
            return;
        }
        _challengeFlights.SetLines(_challengeOptions.Select(o => o.Line).ToList());
        _challengeFlights.AccessibleName = $"Flights for {c.Title}, {_challengeOptions.Count}";
        _challengeFlights.SelectedIndex = 0;
        _challengeStatus.Text = $"{_challengeOptions.Count} flights for {c.Title}. Book this flight is Alt+T.";
        SayResult($"{_challengeOptions.Count} flight{(_challengeOptions.Count == 1 ? "" : "s")} found for {c.Title}.");
        _challengeFlights.Focus();
    }

    private async Task BookChallengeFlightAsync()
    {
        int i = _challengeFlights.SelectedIndex;
        if (i < 0 || i >= _challengeOptions.Count) { SayResult("Find flights for the challenge first, then choose one."); return; }
        var o = _challengeOptions[i];
        string title = SelectedChallenge()?.Title ?? "Challenge";
        if (await FlyRouteCoreAsync(o.Route, null, $"Challenge: {title}", false, null) && o.Then != null)
            SayResult($"After this flight, book {o.Then.Number} from {AirportLabel(o.Then.Dep)} to {AirportLabel(o.Then.Arr)} to finish it.");
    }

    /// <summary>A charter to the challenge's nearest place still to visit (for places the schedule does not serve).</summary>
    private async Task CharterForChallengeAsync()
    {
        if (SelectedChallenge() is not { Goal.Arrive: { Length: > 0 } arrive } c) { SayResult("This challenge is not about one place, so there is nothing to charter to. Choose flights from the schedule."); return; }
        var now = DateTime.UtcNow;
        var visited = (_challengeMine ?? new()).Where(f => FsaChallenges.Window(c, now) is { } w && f.When is { } t && t >= w.from && t <= w.to)
            .Select(f => f.Arr.ToUpperInvariant()).ToHashSet();
        var left = arrive.Select(a => a.ToUpperInvariant()).Where(a => !visited.Contains(a)).ToList();
        if (left.Count == 0) left = arrive.ToList();
        string target = left[0];
        var db = _svc.Airports;
        if (_svc.Pilot?.Location is { Length: 4 } here && db != null)
        {
            var positions = await Task.Run(() => db.AllPositions());
            if (positions != null && positions.TryGetValue(here.ToUpperInvariant(), out var me))
                target = left.OrderBy(a => positions.TryGetValue(a, out var p) ? FsaFuelCheck.Nm(me.lat, me.lon, p.lat, p.lon) : double.MaxValue).First();
        }
        await CharterToAsync(target);
    }

    /// <summary>The Airline tab's challenge list: the challenges running now that someone has completed, with who
    /// and when; the rest counted at the end.</summary>
    private async Task RenderAirlineChallengesAsync()
    {
        if (_airlineFlights == null) return;
        var all = await _svc.ChallengesAsync();
        if (IsDisposed) return;
        var now = DateTime.UtcNow;
        var lines = new List<string>();
        int nobody = 0;
        foreach (var c in Ordered(all.Where(c => FsaChallenges.IsActive(c, now)), now))
        {
            var who = FsaChallenges.CompletedBy(c, _airlineFlights, now);
            if (who.Count == 0) { nobody++; continue; }
            lines.Add($"{c.Title} ({FsaChallenges.WhenWords(c, now)}): " + string.Join(", ", who.Select(w => $"{w.pilot} ({w.when.Day} {w.when.ToString("MMMM", CultureInfo.InvariantCulture)})")) + ".");
        }
        if (lines.Count == 0) lines.Add("Nobody in the airline has completed a challenge running now yet.");
        if (nobody > 0) lines.Add($"{nobody} more challenges running now that nobody has completed yet. They are under How do you want to book, Challenges, on the Flight tab.");
        _airlineChallengesList.SetLines(lines);
        _airlineChallengesList.AccessibleName = $"Challenges completed in the airline, {lines.Count} lines";
    }
}
