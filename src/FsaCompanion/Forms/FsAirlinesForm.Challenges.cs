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
    private const int ChallengesKind = 2;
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
    private DateTime _challengesReadAt = DateTime.MinValue;
    // worked out once per load: your progress in each challenge running now, and who in the airline has done each
    private Dictionary<string, FsaChallengeProgress> _challengeProgress = new();
    private readonly Dictionary<string, List<(int pilotId, string pilot, DateTime when)>> _challengeWho = new();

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
        col.Controls.Add(Heading("Challenges (Enter flies one, step by step)"));
        col.Controls.Add(_challengeList);
        col.Controls.Add(Heading("Challenge"));
        col.Controls.Add(_challengeDetail);
        col.Controls.Add(Heading("Flights for this challenge"));
        col.Controls.Add(_challengeFlights);
        var r2 = Row();
        var fly = new Button { Text = "F&ly this challenge", AutoSize = true };
        fly.Click += async (_, _) => await SafelyAsync(FlyChallengeAsync);
        var find = new Button { Text = "F&ind flights for this challenge", AutoSize = true };
        find.Click += async (_, _) => await SafelyAsync(FindChallengeFlightsAsync);
        var book = new Button { Text = "Book &this flight", AutoSize = true };
        book.Click += async (_, _) => await SafelyAsync(BookChallengeFlightAsync);
        var charter = new Button { Text = "Charter t&o it", AutoSize = true };
        charter.Click += async (_, _) => await SafelyAsync(CharterForChallengeAsync);
        var refresh = new Button { Text = "&Refresh", AutoSize = true };
        refresh.Click += async (_, _) => await SafelyAsync(() => LoadChallengesAsync(refresh: true));
        r2.Controls.Add(fly); r2.Controls.Add(find); r2.Controls.Add(book); r2.Controls.Add(charter); r2.Controls.Add(refresh);
        col.Controls.Add(r2);
        _challengeShow.Items.AddRange(new object[] { "Still to do", "Completed by you", "Coming up", "All running now" });
        _challengeShow.SelectedIndex = 0;
        _challengeShow.SelectedIndexChanged += async (_, _) => await SafelyAsync(() => LoadChallengesAsync());
        _challengeList.SelectedIndexChanged += (_, _) => ShowChallengeDetail();
        _challengeList.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; await SafelyAsync(FlyChallengeAsync); } };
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
        string? keep = SelectedChallenge()?.Id;   // before the list is replaced: the pilot stays on the same challenge
        var all = await _svc.ChallengesAsync();
        // a report filed since the flights were read: read them again, so the place just flown to counts
        // (not a fresh history read: straight after the upload FS Airlines may not list the report yet, and that
        // answer was then kept for a day without it; the filed flight is added from the airline's log instead)
        bool afterReport = _challengesReadAt < _svc.LastReportFiledUtc;
        if (afterReport) await _svc.ReportListedAsync();   // the wait for the report to be listed, when one is under way
        _challengeMine = await _svc.MyFlightsAsync(refresh) ?? _challengeMine ?? new List<FsaAirlineFlight>();
        _challengesReadAt = DateTime.UtcNow;
        if (_airlineFlights == null || refresh || afterReport) { _airlineFlights = await _svc.AirlineLogAsync() ?? _airlineFlights; _airlineFlightsAt = DateTime.UtcNow; }
        if (IsDisposed) return;
        _challengesLoaded = true;
        var now = DateTime.UtcNow;
        var running = all.Where(c => FsaChallenges.IsActive(c, now)).ToList();
        var mineNow = _challengeMine;
        _challengeProgress = await Task.Run(() => running.ToDictionary(c => c.Id, c => FsaChallenges.Progress(c, mineNow, now, AirportLabel)));
        _challengeWho.Clear();
        if (IsDisposed) return;
        bool Done(FsaChallenge c) => _challengeProgress.TryGetValue(c.Id, out var p) && p.Done;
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
        if (_challengeProgress.TryGetValue(c.Id, out var p))
            progress = p.Done ? " Done." : p.Need > 1 && p.Have > 0 ? $" {Math.Min(p.Have, p.Need)} of {p.Need}." : "";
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
        if (c.SmallOnlyNote(AirportLabel) is { } small) l.Add(small);
        if (FsaChallenges.Window(c, now) != null)
        {
            if (_challengeProgress.TryGetValue(c.Id, out var p)) l.AddRange(p.Lines);
            if (_airlineFlights != null)
            {
                if (!_challengeWho.TryGetValue(c.Id, out var who)) _challengeWho[c.Id] = who = FsaChallenges.CompletedBy(c, _airlineFlights, now);
                l.Add(WhoLine(c, who, "Completed in the airline by: "));
            }
        }
        if (c.Period.Equals("always", StringComparison.OrdinalIgnoreCase))
            l.Add($"This one can be done any time, and stays done. Flights count from {FsaChallenges.LastingStart(c).Day} {FsaChallenges.LastingStart(c).ToString("MMMM yyyy", CultureInfo.InvariantCulture)}.");
        _challengeDetail.SetLines(l);
        _challengeDetail.AccessibleName = $"Challenge: {c.Title}";
        _challengeFlights.SetLines(new[] { FsaChallenges.IsAboutPlaces(c.Goal) || c.Goal.Aircraft != null || c.Goal.MinDistanceNm != null || c.Goal.MaxDistanceNm != null || c.Goal.MinHours != null
            ? "Press Find flights for this challenge (Alt+I) to look in the schedule."
            : "Any flight can count towards this one: how you fly it is what matters. Book from the airline schedule or Flight suggestions." });
    }

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>Who has completed it, with the day each did.</summary>
    private static string WhoLine(FsaChallenge c, List<(int pilotId, string pilot, DateTime when)> who, string lead)
    {
        if (who.Count == 0) return "Nobody in the airline has completed it yet.";
        return lead + string.Join(", ", who.Select(w => $"{w.pilot} ({w.when.Day} {w.when.ToString("MMMM", CultureInfo.InvariantCulture)})")) + ".";
    }

    /// <summary>A typical type for an aircraft challenge, so the aircraft list starts on one that counts.</summary>
    private static string? TypeFor(FsaChallengeGoal g) => g.Aircraft?.FirstOrDefault() switch
    {
        null => null,
        "B74" => "B744", "A38" => "A388", "B77" => "B77W", "A35" => "A359", "B78" => "B789", "A34" => "A346", "A33" => "A333", "B76" => "B763",
        var t => t.Length == 4 ? t : null,
    };

    private async Task FindChallengeFlightsAsync()
    {
        if (SelectedChallenge() is not { } c) { SayResult("Choose a challenge first."); return; }
        string id = c.Id;
        _challengeStatus.Text = $"Looking for flights for {c.Title}...";
        var routes = await _svc.RoutesAsync();
        if (IsDisposed) return;
        if (routes == null) { SayResult("The airline schedule could not be read; try again in a moment."); return; }
        var db = _svc.Airports;
        var positions = await Task.Run(() => db?.AllPositions());
        // the pilot moved to another challenge while this was read: these flights are not for the one now shown
        if (IsDisposed || SelectedChallenge()?.Id != id) return;
        (double lat, double lon)? Pos(string icao) => positions != null && positions.TryGetValue(icao.ToUpperInvariant(), out var p) ? p : null;
        var now = DateTime.UtcNow;
        var visited = (_challengeMine ?? new()).Where(f => FsaChallenges.Window(c, now) is { } w && f.When is { } t && t >= w.from && t <= w.to)
            .Select(f => f.Arr.ToUpperInvariant()).ToHashSet();
        _challengeOptions = FsaChallenges.Options(c, routes, _svc.Pilot?.Location, Pos, visited, AirportLabel);
        string? tour = FsaChallenges.Tour(c, routes, _svc.Pilot?.Location, visited, Pos, AirportLabel);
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
        // the suggested order goes in the message box below the list, so the list stays one flight per line
        if (tour != null) _challengeStatus.Text = tour;
        _challengeFlights.SetLines(_challengeOptions.Select(o => o.Line).ToList());
        _challengeFlights.AccessibleName = $"Flights for {c.Title}, {_challengeOptions.Count}";
        _challengeFlights.SelectedIndex = 0;
        if (tour == null) _challengeStatus.Text = $"{_challengeOptions.Count} flights for {c.Title}. Book this flight is Alt+T.";
        // focus first (the list's name already gives the count), then the suggested order queued behind it
        _challengeFlights.Focus();
        if (tour != null) _announcer.AnnounceWithQueue(tour);
    }

    /// <summary>
    /// Flies the selected challenge step by step. Where from: where you are, or an airport you type. Where to: for a
    /// route challenge, its routes (those from where you are first); for a list of places, the ones still to visit,
    /// each saying whether the airline has a scheduled flight there from your departure; for a country or continent
    /// challenge, an airport you type that counts. Then the scheduled flights, or a charter, or a new schedule route
    /// when there is none, with you and an aircraft moved there first if need be (the cost said before anything is
    /// paid), the booking and SimBrief: the same steps as the VATSIM tab.
    /// </summary>
    private async Task FlyChallengeAsync()
    {
        if (SelectedChallenge() is not { } c) { SayResult("Choose a challenge first."); return; }
        var now = DateTime.UtcNow;
        if (FsaChallenges.Window(c, now) is not { } window) { SayResult($"{c.Title} is not running now: {FsaChallenges.WhenWords(c, now)}."); return; }
        if (!BookingOpen()) return;
        using var chain = BeginChain();
        var login = await _svc.FreshPilotAsync();
        if (!login.Ok) { SayResult(login.Explain()); return; }
        string here = login.Data!.Location;
        // what still counts: your flights read afresh, so the place you have just flown to is not offered again
        var mine = await _svc.MyFlightsAsync(refresh: true) ?? _challengeMine ?? new List<FsaAirlineFlight>();
        _challengeMine = mine;
        _challengesReadAt = DateTime.UtcNow;
        if (FsaChallenges.Progress(c, mine, now).Done) { SayResult($"You have already completed {c.Title}."); return; }
        var visited = mine.Where(f => f.When is { } t && t >= window.from && t <= window.to).Select(f => f.Arr.ToUpperInvariant()).ToHashSet();
        string title = $"Challenge: {c.Title}";
        string? type = TypeFor(c.Goal);
        // in the dialogs that follow (a list's first line, read as it opens), not spoken: the dialog cut it off
        if (c.Goal.Aircraft is { Length: > 0 })
            NoteForNextDialog($"Only {string.Join(", ", c.Goal.Aircraft.Select(AircraftFamily))} counts for {c.Title}: choose one in the aircraft list.");
        var legs = FsaChallenges.Legs(c, visited, here);

        // a route challenge: choose the route; its departure is then the departure
        if (c.Goal.Between is { Length: 2 })
        {
            if (legs.Count == 0) { SayResult("This challenge names no route to fly."); return; }
            var labels = legs.Select(l => $"{AirportLabel(l.Dep!)} to {AirportLabel(l.Arr)}" + (Same(l.Dep!, here) ? ", from where you are" : $", after a move to {l.Dep}")).ToList();
            using var pick = new FsaPickDialog(Step(title), "Which way to fly", labels, "&Next", note: TakeNote());
            if (pick.ShowDialog(this) != DialogResult.OK || pick.ChosenIndex < 0) return;
            var leg = legs[pick.ChosenIndex];
            await FlyBetweenAsync(leg.Dep, leg.Arr, title, type);
            return;
        }

        // the departure: where you are, or another airport
        string? dep = AskDeparture(title, here);
        if (dep == null) return;

        if (legs.Count > 0)
        {
            // the places still to visit, each with whether a scheduled flight goes there from the departure
            var routes = await _svc.RoutesAsync() ?? new List<FsaRoute>();
            var choices = legs.Where(l => !Same(l.Arr, dep) && (l.Dep == null || Same(l.Dep, dep)))
                .Select(l => (l, flights: VatsimFlights.Scheduled(routes, dep, l.Arr, here, now).Count))
                .OrderByDescending(x => x.flights > 0).ThenBy(x => AirportLabel(x.l.Arr)).ToList();
            if (choices.Count == 0) { SayResult($"Nothing still to visit for {c.Title} can be flown from {AirportLabel(dep)}."); return; }
            var labels = choices.Select(x => $"{AirportLabel(x.l.Arr)}: " + (x.flights == 0 ? "no scheduled flight, a charter or a new schedule route"
                : x.flights == 1 ? "1 scheduled flight" : $"{x.flights} scheduled flights") + (c.IsSmallOnly(x.l.Arr) ? ". Short runway: small aircraft only" : "")).ToList();
            using var pick = new FsaPickDialog(Step($"{title}: where to from {AirportLabel(dep)}?"), "Where to", labels, "&Next", note: TakeNote());
            if (pick.ShowDialog(this) != DialogResult.OK || pick.ChosenIndex < 0) return;
            await FlyBetweenAsync(dep, choices[pick.ChosenIndex].l.Arr, title, type);
            return;
        }

        if (FsaChallenges.IsAboutPlaces(c.Goal))
        {
            // a country or continent challenge: the pilot names an airport that counts
            if (AskAirport(title, $"{c.Task} Fly from {dep} to which airport? Type its ICAO code.") is not { } arr) return;
            if (!FsaChallenges.PlaceQualifies(c.Goal, dep, arr)) { SayResult($"A flight from {dep} to {arr} does not count for {c.Title}. {c.Task}"); return; }
            if (c.Goal.DistinctCountries > 0 && FsaChallenges.CountryForCount(arr) is { } ct && visited.Any(v => FsaChallenges.CountryForCount(v) == ct))
            { SayResult($"You have already been to {ct} for {c.Title}. Choose an airport in another country."); return; }
            await FlyBetweenAsync(dep, arr, title, type);
            return;
        }

        // about how the flight is flown (a type, a length, a landing): any flight from the departure, the task said first
        NoteForNextDialog(c.Task);
        await FlyBetweenAsync(dep, null, title, type);
    }

    /// <summary>Where the challenge flight leaves from: where the pilot is, or an airport they type; null when cancelled.</summary>
    private string? AskDeparture(string title, string here)
    {
        using var pick = new FsaPickDialog(Step($"{title}: where from?"), "Start from",
            new[] { $"Fly from where I am, {AirportLabel(here)}", "Fly from another airport (you are asked to move there once you choose a flight)" }, "&Next", note: TakeNote());
        if (pick.ShowDialog(this) != DialogResult.OK || pick.ChosenIndex < 0) return null;
        return pick.ChosenIndex == 0 ? here : AskAirport(title, "Fly from which airport? Type its ICAO code.");
    }

    private async Task BookChallengeFlightAsync()
    {
        int i = _challengeFlights.SelectedIndex;
        if (i < 0 || i >= _challengeOptions.Count) { SayResult("Find flights for the challenge first, then choose one."); return; }
        var o = _challengeOptions[i];
        var ch = SelectedChallenge();
        string title = ch?.Title ?? "Challenge";
        string? type = ch != null ? TypeFor(ch.Goal) : null;
        using var chain = BeginChain();
        if (ch?.Goal.Aircraft is { Length: > 0 })
            NoteForNextDialog($"Only {string.Join(", ", ch.Goal.Aircraft.Select(a => AircraftFamily(a)))} counts for {title}: choose one in the aircraft list.");
        if (await FlyRouteCoreAsync(o.Route, null, $"Challenge: {title}", false, type, "") && o.Then != null)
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
    private static string AircraftFamily(string prefix) => prefix switch
    {
        "B74" => "a 747", "A38" => "an A380", "B77" => "a 777", "A35" => "an A350", "B78" => "a 787", "A34" => "an A340", "A33" => "an A330", "B76" => "a 767",
        _ => prefix,
    };

    private async Task RenderAirlineChallengesAsync()
    {
        try { await RenderAirlineChallengesCoreAsync(); }
        catch (Exception ex) { FsaCompanion.Infrastructure.Log.Warn("challenges", $"airline list: {ex.Message}"); }
    }

    private async Task RenderAirlineChallengesCoreAsync()
    {
        if (_airlineFlights == null) return;
        var all = await _svc.ChallengesAsync();
        if (IsDisposed) return;
        var now = DateTime.UtcNow;
        var lines = new List<string>();
        int nobody = 0;
        var flights = _airlineFlights;
        var results = await Task.Run(() => Ordered(all.Where(c => FsaChallenges.IsActive(c, now)), now)
            .Select(c => (c, who: FsaChallenges.CompletedBy(c, flights, now))).ToList());
        if (IsDisposed) return;
        foreach (var (c, who) in results)
        {
            if (who.Count == 0) { nobody++; continue; }
            lines.Add(WhoLine(c, who, $"{c.Title} ({FsaChallenges.WhenWords(c, now)}): "));
        }
        if (lines.Count == 0) lines.Add("Nobody in the airline has completed a challenge running now yet.");
        if (nobody > 0) lines.Add($"{nobody} more challenges running now that nobody has completed yet. They are under How do you want to book, Challenges, on the Flight tab.");
        _airlineChallengesList.SetLines(lines);
        _airlineChallengesList.AccessibleName = $"Challenges completed in the airline, {lines.Count} lines";
    }
}
