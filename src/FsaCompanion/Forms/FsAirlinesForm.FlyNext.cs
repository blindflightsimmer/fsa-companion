using FsaCompanion.Infrastructure;
using FsaCompanion.Services;

namespace FsaCompanion.Forms;

/// <summary>
/// The Flight tab's "Flight suggestions" (FsaFlyNext): a short list of scheduled flights worth flying now, each with its
/// reasons, and one button that does the rest — the move when the flight leaves from elsewhere (its cost asked
/// first), the booking with the suggested aircraft chosen, then the offer to plan it in SimBrief. Built from what FSA
/// Companion already keeps: the route list, the airline's log, the pilot's history, the Flight Monitor's live flights;
/// the fleet list is the one read the Fleet tab shares.
/// </summary>
public sealed partial class FsAirlinesForm
{
    private const int WhereNextKind = 1;
    private readonly FlowLayoutPanel _flyNextPanel = Section();
    private readonly TextBox _flyNextStatus = StatusBox("Flight suggestions status");
    private readonly ComboBox _flyNextShow = Combo("Show", 180);
    private readonly ComboBox _flyNextLength = Combo("How long", 160);
    private readonly DisplayListBox _flyNextList = List("Suggestions", 220);
    private List<FlyNextOption> _flyNext = new();
    /// <summary>Show: Real-world routes. The list then holds these instead of the suggestions.</summary>
    private List<RealWorldOption> _realWorldShown = new();
    /// <summary>What the list shows now (real-world routes or suggestions): Fly this one books from that, never from
    /// the other kind's list a slow load has not replaced yet.</summary>
    private bool _flyNextListIsRealWorld;
    private bool RealWorldMode => _flyNextShow.SelectedIndex == 2;
    /// <summary>Show: Today's missions. The list then holds every mission and nothing else.</summary>
    private bool MissionsMode => _flyNextShow.SelectedIndex == 1;
    /// <summary>Show: Challenging weather or Calm weather. The list then holds only flights to such destinations.</summary>
    private WeatherAppeal WeatherMode => _flyNextShow.SelectedIndex switch { 3 => WeatherAppeal.Challenging, 4 => WeatherAppeal.Calm, _ => WeatherAppeal.Neither };
    /// <summary>How long the mixed list waits for the weather before it is shown without it (the answer, when it
    /// comes, is kept for the next look).</summary>
    private static readonly TimeSpan FlyNextWeatherWait = TimeSpan.FromSeconds(4);
    private const int FlyNextWeatherBatch = 35;
    private bool _flyNextLoaded, _flyNextBusy, _flyNextAgain;
    /// <summary>Today's missions, when the list shows them (Show, Today's missions).</summary>
    private List<FsaMission> _missionsShown = new();

    private bool FlyNextShown => _bookKind.SelectedIndex == WhereNextKind;

    private void BuildFlyNextPanel()
    {
        var col = _flyNextPanel;
        col.Controls.Add(Heading("Status"));
        col.Controls.Add(_flyNextStatus);
        var row = Row();
        row.Controls.Add(new Label { Text = "Show:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) });
        row.Controls.Add(_flyNextShow);
        row.Controls.Add(new Label { Text = "How long:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) });
        row.Controls.Add(_flyNextLength);
        col.Controls.Add(row);
        col.Controls.Add(Heading("Suggestions"));
        col.Controls.Add(_flyNextList);
        var buttons = Row();
        var fly = new Button { Text = "Fly &this one", AutoSize = true };
        fly.Click += async (_, _) => await FlySelectedSuggestionAsync();
        var again = new Button { Text = "&New suggestions", AutoSize = true };
        again.Click += async (_, _) => await LoadFlyNextAsync();
        buttons.Controls.Add(fly);
        buttons.Controls.Add(again);
        col.Controls.Add(buttons);
        _flyNextLength.Items.AddRange(new object[] { "Any length", "Up to 2 hours", "2 to 5 hours", "Over 5 hours" });
        _flyNextLength.SelectedIndex = 0;
        _flyNextLength.SelectedIndexChanged += async (_, _) => { if (_flyNextLoaded) await LoadFlyNextAsync(); };
        _flyNextShow.Items.AddRange(new object[] { "Regular suggestions", "Today's missions", "Real-world routes", "Challenging weather", "Calm weather" });
        _flyNextShow.SelectedIndex = 0;
        _flyNextShow.SelectedIndexChanged += async (_, _) => { if (_flyNextLoaded) await LoadFlyNextAsync(); };
        _flyNextList.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; await FlySelectedSuggestionAsync(); } };
    }

    private (int min, int max) FlyNextLength() => _flyNextLength.SelectedIndex switch
    {
        1 => (0, 120),
        2 => (120, 300),
        3 => (300, 0),
        _ => (0, 0),
    };

    /// <summary>Works the suggestions out again. Every source is a kept answer except the fleet list, which is read
    /// at most every few minutes and shared with the Fleet tab.</summary>
    private async Task LoadFlyNextAsync()
    {
        // a change while working (arrowing through How long) is worked out once the current one is done, so the
        // list always matches the length the box shows
        if (_flyNextBusy) { _flyNextAgain = true; return; }
        _flyNextBusy = true;
        _flyNextAgain = false;
        try
        {
            _flyNextStatus.Text = "Working out where to fly next...";
            var login = await _svc.EnsureLoginAsync();
            if (!login.Ok) { _flyNextStatus.Text = login.Explain() + "."; return; }
            string here = login.Data!.Location;
            var routes = await _svc.RoutesAsync();
            // the website's export first (says which aircraft are free, and when each last flew; no API), else the API's list
            var fleet = await _svc.FleetForPlanningAsync();
            // no history read is not "no flights": a promoted pilot would be offered training flights only
            var history = await _svc.MyFlightsAsync();
            if (history == null) { _flyNextStatus.Text = "Your flights could not be read from FS Airlines. Try New suggestions in a moment."; return; }
            var log = _airlineFlights ?? _svc.Api.ParseKeptAirlineLog();
            if (log == null)
            {
                var r = await _svc.Api.GetAirlineFlightsAsync(2000);
                if (r.Ok) { _airlineFlights = r.Data; _airlineFlightsAt = DateTime.UtcNow; log = r.Data; }
            }
            if (IsDisposed) return;
            if (routes == null || fleet == null) { _flyNextStatus.Text = "FS Airlines could not be reached for the schedule or the fleet. Try New suggestions in a moment."; return; }
            var db = _svc.Airports;
            var mine = _svc.Live.Mine?.Flight;
            var flying = (_svc.Live.Flights ?? Array.Empty<FsaLiveFlights.Placed>())
                .Where(p => !ReferenceEquals(p.Flight, mine)).Select(p => (p.Flight.Pilot, p.Flight.To)).ToList();
            var booked = (_svc.Live.Booked ?? Array.Empty<FsaBookedLive>()).Select(b => b.Number).ToList();
            var (min, max) = FlyNextLength();
            string? simType = _svc.SimAircraftIcao is { Length: > 0 } s ? s : null;
            // the navigation database is asked about every airport involved: off the window's thread
            // the rank only matters to a pilot who might still be training (no flights, or only training flights)
            bool? trainee = FsaTraining.Progress(history, routes).NeedsTraining ? await _svc.IsTraineeRankAsync() : null;
            // real-world routes (the nightly file on GitHub; none of FS Airlines' allowance): null when there is none yet
            var real = await _svc.RealWorldRoutesAsync();
            var atc = await VatsimAtcAsync();
            var input = new FlyNextInput(here, routes, fleet, log ?? new List<FsaAirlineFlight>(), history, DateTime.UtcNow,
                icao => db?.GetAirport(icao) is { } a ? (a.Latitude, a.Longitude) : null,
                icao => FsAirlinesService.AirportName(db, icao), simType, max, min, booked, flying, trainee,
                real == null ? null : (dep, arr) => real.TryGetValue(dep + ">" + arr, out var w) ? w : null,
                atc == null ? null : icao => atc.At(icao)?.Words);
            if (RealWorldMode)
            {
                await ShowRealWorldListAsync(input, real != null, trainee == true, here);
                return;
            }
            // the weather at the destinations (the public service, none of FS Airlines' allowance): its own list
            // waits for it, the mixed list only a moment
            var appeal = WeatherMode;
            if (appeal != WeatherAppeal.Neither) _flyNextStatus.Text = "Reading the weather at the destinations...";
            var weather = await FlyNextWeatherAsync(input, appeal != WeatherAppeal.Neither ? TimeSpan.FromSeconds(25) : FlyNextWeatherWait);
            if (IsDisposed) return;
            if (weather is { Reports: > 0 }) input = input with { WeatherAt = icao => weather.At.TryGetValue(icao.Trim(), out var w) ? w : null };
            if (appeal != WeatherAppeal.Neither)
            {
                bool training = FsaTraining.Progress(history, routes, trainee).NeedsTraining;
                await ShowWeatherListAsync(input, appeal, weather, training, here);
                return;
            }
            var (options, lines) = await Task.Run(() =>
            {
                var opts = FsaFlyNext.Suggest(input);
                return (opts, opts.Select(o => FsaFlyNext.Describe(o, icao => db?.GetAirport(icao)?.Name ?? icao)).ToList());
            });
            if (IsDisposed) return;
            // today's missions first (not while training, and only to airports the navigation database knows)
            var allMissions = trainee == true ? new List<FsaMission>()
                : (await _svc.MissionsAsync()).Where(m => db == null || (db.GetAirport(m.To) != null && (m.From.Length == 0 || db.GetAirport(m.From) != null))).ToList();
            if (IsDisposed) return;
            if (MissionsMode)
            {
                // every mission and nothing else
                _missionsShown = allMissions;
                _flyNext = new List<FlyNextOption>();
                _flyNextListIsRealWorld = false;
                _flyNextLoaded = true;
                _flyNextList.SetLines(allMissions.Count > 0 ? allMissions.Select(m => FsaMissions.Line(m, AirportLabel)).ToList()
                    : new List<string> { trainee == true ? "Missions come after training: fly the training flights first (Show, Regular suggestions)." : "No missions today. New ones are written each day." });
                _flyNextList.AccessibleName = $"Today's missions, {allMissions.Count}";
                _flyNextList.SelectedIndex = 0;
                _flyNextStatus.Text = allMissions.Count == 0 ? "No missions today."
                    : $"{allMissions.Count} mission{(allMissions.Count == 1 ? "" : "s")} today. Pick one and press Fly this one, or Enter: you choose the flight or a charter, then book as usual.";
                return;
            }
            // the missions have their own list (Show, Today's missions); this one only says how many there are
            _missionsShown = new List<FsaMission>();
            _flyNext = options;
            _flyNextListIsRealWorld = false;
            _flyNextLoaded = true;
            if (options.Count == 0) lines.Add(trainee == true
                ? "No training flight can be offered right now: no training aircraft is free at a training departure."
                : "Nothing fits right now. Try another length, or Find a flight.");
            _flyNextList.SetLines(lines);
            _flyNextList.AccessibleName = $"Suggestions, {_flyNext.Count}";
            if (lines.Count > 0) _flyNextList.SelectedIndex = 0;
            int away = _flyNext.Count(o => o.NeedsMove);
            _flyNextStatus.Text = (allMissions.Count > 0 ? $"{allMissions.Count} mission{(allMissions.Count == 1 ? "" : "s")} today: choose Today's missions in Show. " : "") + (_flyNext.Count == 0
                ? $"No suggestions from {FsAirlinesService.AirportName(db, here)} {LengthWords()}."
                : $"{_flyNext.Count} suggestions from {FsAirlinesService.AirportName(db, here)}{LengthWords()}" +
                  (away > 0 ? $", {away} of them from another airport, after a move" : "") +
                  ". Pick one and press Fly this one, or Enter.");
        }
        catch (Exception ex)
        {
            Log.Warn("flynext", ex.ToString());
            _flyNextStatus.Text = "Could not work out suggestions: " + ex.Message;
        }
        finally
        {
            _flyNextBusy = false;
            if (_flyNextAgain && !IsDisposed) BeginInvoke(new Action(async () => await LoadFlyNextAsync()));
        }
    }

    /// <summary>Show: Real-world routes. Every scheduled flight from here that real airlines fly, busiest first, each
    /// with the closest-type aircraft here or a note that one can be moved (FsaFlyNext.RealWorldList).</summary>
    private async Task ShowRealWorldListAsync(FlyNextInput input, bool haveFile, bool trainee, string here)
    {
        var db = _svc.Airports;
        _flyNext = new();
        _flyNextLoaded = true;
        if (trainee)
        {
            _realWorldShown = new();
            _flyNextListIsRealWorld = true;
            _flyNextList.SetLines(new[] { "Real-world routes come after training: fly the training flights first (Show: Regular suggestions)." });
            _flyNextStatus.Text = "In training: training flights first.";
            return;
        }
        if (!haveFile)
        {
            _realWorldShown = new();
            _flyNextListIsRealWorld = true;
            _flyNextList.SetLines(new[] { "The real-world routes could not be downloaded. Try New suggestions in a moment." });
            _flyNextStatus.Text = "No real-world routes yet.";
            return;
        }
        var (options, lines) = await Task.Run(() =>
        {
            var opts = FsaFlyNext.RealWorldList(input);
            return (opts, opts.Select(o => FsaFlyNext.DescribeRealWorld(o, icao => FsAirlinesService.AirportName(db, icao))).ToList());
        });
        if (IsDisposed) return;
        _realWorldShown = options;
        _flyNextListIsRealWorld = true;
        if (lines.Count == 0) lines.Add($"No real-world routes from {FsAirlinesService.AirportName(db, here)}{LengthWords()} yet. The figures are refreshed every day; an airport may not have been read yet, or OpenSky may see few flights there.");
        _flyNextList.SetLines(lines);
        _flyNextList.AccessibleName = $"Real-world routes, {options.Count}";
        if (options.Count > 0) _flyNextList.SelectedIndex = 0;
        int noAircraft = options.Count(o => o.Aircraft == null);
        _flyNextStatus.Text = options.Count == 0 ? $"No real-world routes from {FsAirlinesService.AirportName(db, here)}{LengthWords()}."
            : $"{options.Count} real-world routes from {FsAirlinesService.AirportName(db, here)}{LengthWords()}, busiest first" +
              (noAircraft > 0 ? $"; {noAircraft} with no aircraft of the airline here, which Fly this one offers to move" : "") +
              ". Pick one and press Fly this one, or Enter.";
    }

    /// <summary>The weather read for a look: each destination's judgement, how many were asked about and how many had a report.</summary>
    private sealed record FlyNextWeatherRead(Dictionary<string, FlyNextWeather> At, int Asked, int Reports);

    /// <summary>
    /// The present weather at the destinations the suggestions choose from (FsaFlyNext.WeatherCandidates: the best
    /// earners, capped), judged by FsaFlyNextWeather. From PublicMetar only, in batches (its answers are kept ten
    /// minutes, so another look costs nothing; while it is down it is not asked). Null when it did not answer within
    /// <paramref name="wait"/> or failed: the list is then shown without weather, never an error.
    /// </summary>
    private async Task<FlyNextWeatherRead?> FlyNextWeatherAsync(FlyNextInput input, TimeSpan wait)
    {
        try
        {
            var db = _svc.Airports;
            var work = Task.Run(async () =>
            {
                var icaos = FsaFlyNext.WeatherCandidates(input);
                var at = new Dictionary<string, FlyNextWeather>(StringComparer.OrdinalIgnoreCase);
                foreach (var batch in icaos.Chunk(FlyNextWeatherBatch))
                    foreach (var (icao, metar) in await PublicMetar.GetManyAsync(batch))
                        if (FsaFlyNextWeather.Judge(metar, () => db?.GetRunways(icao)) is { } w) at[icao] = w;
                return new FlyNextWeatherRead(at, icaos.Count, at.Count);
            });
            if (await Task.WhenAny(work, Task.Delay(wait)) != work)
            {
                _ = work.ContinueWith(t => Log.Info("flynext", "weather: " + t.Exception?.GetBaseException().Message), TaskContinuationOptions.OnlyOnFaulted);
                Log.Info("flynext", "weather not in time: suggestions without it");
                return null;
            }
            return await work;
        }
        catch (Exception ex)
        {
            Log.Info("flynext", "weather: " + ex.Message);
            return null;
        }
    }

    /// <summary>Show: Challenging weather or Calm weather. One flight for each destination from here whose weather
    /// now is that (FsaFlyNext.WeatherList), best earner first; Fly this one books it like any suggestion.</summary>
    private async Task ShowWeatherListAsync(FlyNextInput input, WeatherAppeal appeal, FlyNextWeatherRead? weather, bool training, string here)
    {
        var db = _svc.Airports;
        string kind = appeal == WeatherAppeal.Challenging ? "challenging" : "calm";
        string from = FsAirlinesService.AirportName(db, here);
        _flyNext = new();
        _flyNextListIsRealWorld = false;
        _flyNextLoaded = true;
        _flyNextList.AccessibleName = $"{(appeal == WeatherAppeal.Challenging ? "Challenging" : "Calm")} weather, 0";
        if (training)
        {
            _flyNextList.SetLines(new[] { "Weather suggestions come after training: fly the training flights first (Show: Regular suggestions)." });
            _flyNextStatus.Text = "In training: training flights first.";
            return;
        }
        if (weather == null || weather is { Asked: > 0, Reports: 0 })
        {
            _flyNextList.SetLines(new[] { "The weather could not be read right now. Try New suggestions in a moment." });
            _flyNextStatus.Text = "No weather right now.";
            return;
        }
        var (options, lines) = await Task.Run(() =>
        {
            var opts = FsaFlyNext.WeatherList(input, appeal);
            return (opts, opts.Select(o => FsaFlyNext.DescribeWeather(o, icao => FsAirlinesService.AirportName(db, icao))).ToList());
        });
        if (IsDisposed) return;
        _flyNext = options;
        if (lines.Count == 0) lines.Add(weather.Asked == 0
            ? $"No flight can be offered from {from}{LengthWords()} right now. Try another length, or Find a flight."
            : $"No destination from {from}{LengthWords()} has {(appeal == WeatherAppeal.Challenging ? "challenging weather that is still flyable" : "clearly calm weather")} right now. The weather was read at {weather.Reports} of them.");
        _flyNextList.SetLines(lines);
        _flyNextList.AccessibleName = $"{(appeal == WeatherAppeal.Challenging ? "Challenging" : "Calm")} weather, {options.Count}";
        if (options.Count > 0) _flyNextList.SelectedIndex = 0;
        _flyNextStatus.Text = options.Count == 0 ? $"No destinations with {kind} weather from {from}{LengthWords()}."
            : $"{options.Count} {(options.Count == 1 ? "destination" : "destinations")} with {kind} weather now from {from}{LengthWords()}, of {weather.Reports} with a weather report" +
              ". Pick one and press Fly this one, or Enter.";
    }

    /// <summary>
    /// A mission, through the usual steps. With a departure (the event says where people come from): the flights
    /// between the two airports, with a charter and (for managers) a new schedule route beside them, after the move
    /// there. Without one: the airline's aircraft that can fly to the destination, nearest the pilot first; the one
    /// chosen gives the departure, and the same steps follow. A cargo mission's charter carries no passengers.
    /// </summary>
    private async Task FlyMissionAsync(FsaMission m)
    {
        if (!BookingOpen()) return;
        using var chain = BeginChain();
        string title = "Mission: " + m.Title;
        string? from = m.From.Length > 0 ? m.From : null;
        string? preferIcao = null;
        if (from == null)
        {
            NoteForNextDialog($"{m.Why} {m.Task} You can fly this from any airport. These are the airline's aircraft that can reach {AirportLabel(m.To)}, nearest you first; the Sort box puts those nearest the destination first. The aircraft you choose sets where you leave from.");
            if (_svc.Airports == null) from = null;   // no navigation database: the flights into the airport, and a charter from here
            else
            {
                if (await PickAircraftToAsync(m.To, _svc.Pilot?.Location ?? "", null, title) is not { } chosen) return;
                from = chosen.Airport;
                preferIcao = chosen.Sample.Icao;
            }
        }
        else NoteForNextDialog($"{m.Why} {m.Task}");
        if (m.Cargo) NoteForNextDialog("This is a cargo mission: book a charter and it carries cargo only.");
        _missionFreight = m.Cargo;
        try { await FlyBetweenAsync(from, m.To, title, preferIcao: preferIcao); }
        finally { _missionFreight = false; }
        if (!IsDisposed && _svc.Booked is { } b && Same(b.Arr, m.To)) Log.Info("missions", $"booked mission {m.Id} {b.Dep}-{b.Arr}");
    }

    /// <summary>A charter booked now is for a cargo mission: it starts with passengers limited to none.</summary>
    private bool _missionFreight;

    /// <summary>Once a day, when there are missions: they are named, queued behind whatever is being read.</summary>
    private async Task SayMissionsOnceAsync()
    {
        try
        {
            if (_missionsSaidThisSession || _hasFlight) return;
            var missions = await _svc.MissionsAsync();
            if (IsDisposed || missions.Count == 0) return;
            _missionsSaidThisSession = true;
            if (FsAirlinesService.MissionsNotSaidToday(missions[0].Id)) _announcer.AnnounceWithQueue(FsaMissions.Today(missions));
        }
        catch (Exception ex) { Log.Info("missions", ex.Message); }
    }

    private bool _missionsSaidThisSession;

    private string LengthWords() => _flyNextLength.SelectedIndex switch
    {
        1 => ", up to 2 hours",
        2 => ", 2 to 5 hours",
        3 => ", over 5 hours",
        _ => "",
    };

    /// <summary>The one button: move if needed (the move asks and gives its cost), book with the suggested aircraft
    /// chosen in the aircraft list, then offer SimBrief.</summary>
    private async Task FlySelectedSuggestionAsync()
    {
        int i = _flyNextList.SelectedIndex;
        if (RealWorldMode != _flyNextListIsRealWorld) { SayResult("The list is still loading. Try again in a moment."); return; }
        if (RealWorldMode)
        {
            if (i < 0 || i >= _realWorldShown.Count) return;
            var rw = _realWorldShown[i];
            // the closest type to what really flies it: the aircraft here, else the type seen most (for a move)
            if (await FlyRouteAsync(rw.Route, rw.Aircraft, "Real-world route", preferIcao: rw.Aircraft?.Icao ?? FsaRealWorldRoutes.TopType(rw.Real)))
                Log.Info("flynext", $"booked real-world {rw.Route.Number} {rw.Route.Dep}-{rw.Route.Arr} ({rw.Real.Flights} flights)");
            return;
        }
        if (MissionsMode)
        {
            if (i >= 0 && i < _missionsShown.Count) await SafelyAsync(() => FlyMissionAsync(_missionsShown[i]));
            return;
        }
        if (i < 0 || i >= _flyNext.Count) return;
        var o = _flyNext[i];
        if (await FlyRouteAsync(o.Route, o.Aircraft, "Flight suggestions", training: o.Route.FlightType == 1))
            Log.Info("flynext", $"booked {o.Route.Number} {o.Route.Dep}-{o.Route.Arr} for {string.Join(", ", o.Reasons.Select(r => r.Kind))}");
    }

    /// <summary>
    /// A route from start to dispatch: the move when it leaves from somewhere else than the pilot (the move asks and
    /// gives its cost), the booking with this aircraft chosen in the aircraft list (any that can fly it is still
    /// offered), then the offer to plan it in SimBrief. Shared by Flight suggestions and the training welcome.
    /// </summary>
    private Task<bool> FlyRouteAsync(FsaRoute route, FsaAircraft? aircraft, string title, bool training = false, string? preferIcao = null, string lead = "",
        bool aircraftJustLanded = false) =>
        FlyRouteCoreAsync(route, aircraft, title, training, preferIcao, lead, aircraftJustLanded);

    /// <summary>
    /// Everything a scheduled flight needs before it is booked, in the order that pays for nothing unused: is an
    /// aircraft free at the departure (read NOW: a suggestion made earlier may name an aircraft that has since
    /// flown away or been booked); the pilot's own move agreed (cost, Yes or No); an aircraft moved there if none is
    /// free (its own price question); only then the pilot's move. False when the pilot said No or something failed
    /// (already said). <paramref name="aircraft"/>: the one suggested, if any; returned: the one to book, if known.
    /// </summary>
    /// <param name="aircraftJustLanded">The aircraft is known to be at the departure: the pilot's last flight
    /// landed it there (a roster). The fleet list, kept ten minutes, may still show it where it took off from.</param>
    private async Task<(bool ready, FsaAircraft? aircraft)> PrepareDepartureAsync(FsaRoute route, FsaAircraft? aircraft, string why, bool training = false, string? preferIcao = null,
        bool aircraftJustLanded = false)
    {
        // a training flight is flown in the training fleet, and the training fleet flies nothing else (FsaTraining.FitsFlight)
        training = training || FsaTraining.IsTrainingRoute(route);
        bool Fits(FsaAircraft a) => a.FreeForBooking && FsaFlyNext.Allowed(route, a) && FsaTraining.FitsFlight(a, training)
                                    && (!training || a.Condition >= FsaFlyNext.MinCondition);
        var fleet = await _svc.FleetListAsync();
        if (aircraft != null && aircraftJustLanded) aircraft = aircraft with { Location = route.Dep };
        else if (aircraft != null && fleet?.FirstOrDefault(a => a.Id == aircraft.Id) is { } now)
            aircraft = now.FreeForBooking && Same(now.Location, route.Dep) && FsaTraining.FitsFlight(now, training) ? now : null;   // where it is now, not when suggested
        else if (aircraft != null && !Same(aircraft.Location, route.Dep)) aircraft = null;
        bool aircraftThere = aircraft != null
                             || fleet == null || fleet.Any(a => Fits(a) && Same(a.Location, route.Dep));   // unreadable: let booking say
        // a training flight with no training aircraft there: pilots in training cannot move aircraft, so say what to do
        if (!aircraftThere && training)
        {
            SayResult($"No training aircraft is free at {route.Dep} for {route.Number} right now. Pick a training flight with one waiting, or ask a manager to move a training aircraft there.");
            return (false, null);
        }
        var answer = await AskMoveAsync(route.Dep, why);
        if (answer is MoveAnswer.No or MoveAnswer.Failed) return (false, null);
        if (!aircraftThere)
        {
            string none = FsaFlyNext.NoAircraftWords(route, route.Dep, fleet, _svc.TypeNameById);
            var (handled, arrived) = await OfferAircraftMoveAsync(route.Dep, route, route.Arr, none, preferIcao: preferIcao);
            if (arrived == null)
            {
                // one utterance: a second SayResult would cut the reason off
                if (!handled) SayResult(none + (answer == MoveAnswer.Yes ? " You were not moved there." : ""));
                else if (answer == MoveAnswer.Yes) SayResult($"No aircraft was moved to {route.Dep} for {route.Number}, so you were not moved there.");
                return (false, null);
            }
            aircraft = arrived;
        }
        if (answer == MoveAnswer.Yes && !await PerformMoveAsync(route.Dep)) return (false, null);
        return (true, aircraft);
    }

    private async Task<bool> FlyRouteCoreAsync(FsaRoute route, FsaAircraft? aircraft, string title, bool training, string? preferIcao, string lead,
        bool aircraftJustLanded = false)
    {
        using var chain = BeginChain();
        try
        {
            if (!BookingOpen()) return false;
            var (ready, there) = await PrepareDepartureAsync(route, aircraft, lead + $"{route.Number} leaves from {route.Dep}.", training, preferIcao ?? aircraft?.Icao, aircraftJustLanded);
            if (!ready) return false;
            aircraft = there ?? aircraft;
            if (!await BookRouteAsync(route, aircraft?.Icao ?? preferIcao, aircraft?.Id, lead, trainingAircraftOnly: training || FsaTraining.IsTrainingRoute(route))) return false;
            if (MessageBox.Show(this, $"{route.Number} is booked. Plan it in SimBrief now?", Step("Plan in SimBrief", title),
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                await PlanInSimBriefAsync();
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("flynext", ex.ToString());
            SayResult("Something went wrong booking " + route.Number + ": " + ex.Message);
            return false;
        }
    }

    /// <summary>
    /// The welcome for a pilot with no flights on record (CompanionApp asks, once the sign-in says so): training
    /// explained and the training flights to start with. Shown when this window is in front, else as soon as it is
    /// next brought up — never over the simulator. Start training goes on to move, book and SimBrief.
    /// </summary>
    public async Task OfferTrainingAsync(bool onlyWhileTraining = false, FsaAirlineFlight? justFiled = null)
    {
        try
        {
            var login = await _svc.EnsureLoginAsync();
            if (!login.Ok || IsDisposed) return;
            var history = await _svc.HistoryOrEmptyAsync();
            if (history == null) { if (!onlyWhileTraining) SayResult("Your flights could not be read from FS Airlines; try again in a moment."); return; }
            if (justFiled != null && history.All(f => f.Id != justFiled.Id)) history = history.Prepend(justFiled).ToList();
            // first from what is kept, at no cost: a pilot with ordinary flights on record is past training, and this
            // runs at every start for every pilot
            var routes = await _svc.RoutesAsync() ?? new List<FsaRoute>();
            var before = FsaTraining.Progress(history, routes);
            if (!before.NeedsTraining && !before.JustCompleted && history.Count > 0)
            {
                if (!onlyWhileTraining) SayResult("You have finished training. Flight suggestions suggests flights from the whole schedule.");
                return;
            }
            // possibly in training: the rank decides, and the training flights are read fresh (they are set on the website)
            bool? trainee = await _svc.IsTraineeRankAsync();
            // read again when the copy held is over 2 hours old: the training flags change on the website, rarely
            routes = await _svc.RoutesAsync(refresh: true, youngEnough: TimeSpan.FromHours(2)) ?? routes;
            var fleet = await _svc.FleetForPlanningAsync() ?? new List<FsaAircraft>();
            if (IsDisposed) return;
            var db = _svc.Airports;
            var progress = FsaTraining.Progress(history, routes, trainee);
            if (!progress.NeedsTraining)
            {
                if (!onlyWhileTraining) SayResult("You have finished training. Flight suggestions suggests flights from the whole schedule.");
                return;
            }
            var choices = FsaTraining.Choices(routes, fleet, login.Data!.Location, progress.LastTraining);
            var intro = progress.Flown == 0
                ? FsaTraining.Intro(login.Data.Name, _svc.Live.AirlineName ?? "the airline", choices.Count, FsAirlinesService.AirportName(db, login.Data.Location))
                : FsaTraining.Continue(login.Data.Name, progress, choices.FirstOrDefault(), icao => db?.GetAirport(icao)?.Name ?? icao);
            var lines = choices.Select(c => FsaTraining.Describe(c, icao => db?.GetAirport(icao)?.Name ?? icao)).ToList();
            Log.Info("training", $"new pilot welcome: {choices.Count} training flights ({string.Join(", ", choices.Select(c => c.Route.Number + ":" + string.Join("/", c.Waiting.Select(a => a.Registration))))})");
            bool shown = PostWindow(() =>
            {
                var dlg = new FsaTrainingDialog(intro, lines, OpenPolicy, progress.Flown == 0 ? "Welcome: your training flights" : "Training: your next flight");
                dlg.Started += i => BeginInvoke(new Action(async () => await FlyRouteAsync(choices[i].Route, choices[i].Aircraft, "Training", training: true)));
                dlg.FormClosed += (_, _) =>
                {
                    if (!dlg.DontShowAgain) return;
                    Settings.TrainingWelcomeDismissed = true;
                    SettingsManager.Save();
                };
                return dlg;
            });
            if (!shown) _announcer.AnnounceWithQueue(progress.Flown == 0
                ? "Welcome. You have no flights yet, so you start with training. Bring FSA Companion to the front to see your training flights."
                : $"Training: {(progress.ToGo == 1 ? "one training flight" : $"{progress.ToGo} training flights")} at 100 percent to go. Bring FSA Companion to the front for the next one.");
        }
        catch (Exception ex) { Log.Warn("training", ex.ToString()); }
    }
}
