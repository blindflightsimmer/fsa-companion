using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>Why a flight is suggested.</summary>
public enum FlyNextKind { MoneyMaker, SomewhereNew, LonelyAircraft, HomesickAircraft, Favourite, LongHaulChallenge, LandingChallenge, RaceChallenge,
    LandingPractice, KeepStreak, FlyTogether, ChangeOfScenery, Training, RealWorld, AtcOnline, DustOffType, ChallengingWeather, CalmWeather }

/// <summary>One reason: its kind, a light first line, then the facts behind it.</summary>
public sealed record FlyNextReason(FlyNextKind Kind, string Lead, string Detail)
{
    public string Title => Kind switch
    {
        FlyNextKind.MoneyMaker => "Money maker",
        FlyNextKind.SomewhereNew => "Somewhere new",
        FlyNextKind.LonelyAircraft => "Lonely aircraft",
        FlyNextKind.HomesickAircraft => "Homesick aircraft",
        FlyNextKind.Favourite => "Your favourite",
        FlyNextKind.LongHaulChallenge => "Long-haul challenge",
        FlyNextKind.LandingChallenge => "Landing challenge",
        FlyNextKind.RaceChallenge => "Race challenge",
        FlyNextKind.LandingPractice => "Landing practice",
        FlyNextKind.KeepStreak => "Keep your streak",
        FlyNextKind.FlyTogether => "Fly together",
        FlyNextKind.ChangeOfScenery => "Change of scenery",
        FlyNextKind.Training => "Training flight",
        FlyNextKind.RealWorld => "Real-world route",
        FlyNextKind.AtcOnline => "ATC online",
        FlyNextKind.DustOffType => "Dust off a type",
        FlyNextKind.ChallengingWeather => "Challenging weather",
        FlyNextKind.CalmWeather => "Calm weather",
        _ => "",
    };

    public string Text => $"{Title}: {Lead} {Detail}";
}

/// <summary>One suggestion: a scheduled route and the aircraft to fly it with, and why.</summary>
public sealed record FlyNextOption(FsaRoute Route, FsaAircraft Aircraft, List<FlyNextReason> Reasons, bool NeedsMove,
    double EstimatedEarned, int Minutes, double DistanceNm);

/// <summary>One line of Flight suggestions's Real-world routes list: a scheduled flight from here that real airlines fly,
/// and the airline's free aircraft here of the closest type, or null when none here can fly it (one can be moved).</summary>
public sealed record RealWorldOption(FsaRoute Route, FsaAircraft? Aircraft, FsaRealWorldRoute Real, int Minutes, double DistanceNm);

/// <summary>What the suggestions are worked out from: the airline's data FSA Companion already keeps.</summary>
public sealed record FlyNextInput(
    string PilotLocation,
    IReadOnlyList<FsaRoute> Routes,
    IReadOnlyList<FsaAircraft> Fleet,
    IReadOnlyList<FsaAirlineFlight> AirlineLog,
    IReadOnlyList<FsaAirlineFlight> MyHistory,
    DateTime NowUtc,
    Func<string, (double lat, double lon)?>? Position = null,
    Func<string, string>? AirportName = null,
    string? SimAircraftIcao = null,
    int MaxMinutes = 0,
    int MinMinutes = 0,
    IReadOnlyCollection<string>? BookedNow = null,
    IReadOnlyList<(string pilot, string arr)>? FlyingNow = null,
    bool? TraineeRank = null,
    Func<string, string, FsaRealWorldRoute?>? RealWorld = null,
    Func<string, string?>? AtcAt = null,
    Func<string, FlyNextWeather?>? WeatherAt = null);

/// <summary>
/// Pure: "Flight suggestions" — a short list of scheduled flights worth flying now, each with an aircraft and the
/// reasons, a light line first and then the facts. The rules (every number below is a constant in this class):
/// <list type="bullet">
/// <item><b>Money maker</b>: the two flights from here that earn most for each hour flown — the airline log's average
/// earnings on the route when it has <see cref="MinRouteFlights"/> or more flights, else the log's median earnings per
/// mile for that aircraft type (any type when it has fewer than <see cref="TypePayMinFlights"/>) times the
/// distance.</item>
/// <item><b>Somewhere new</b>: an airport the pilot has never landed at, best paying first.</item>
/// <item><b>Lonely aircraft</b>: an aircraft parked here that has not flown for <see cref="LonelyDays"/> days or more
/// (or not at all in the airline's recent log), longest first, each given its own flight.</item>
/// <item><b>Homesick aircraft</b>: an aircraft elsewhere, away for <see cref="AwayDays"/> days or more from its base —
/// the airport it departs from most, at least <see cref="BaseMinFlights"/> times and <see cref="BaseMinShare"/> of
/// its departures — on the scheduled flight back there (a move first).</item>
/// <item><b>Your favourite</b>: the type the pilot flew in <see cref="FavouriteMin"/> or more of their last
/// <see cref="FavouriteOf"/> flights, on the best-paying flight from here for one of those.</item>
/// <item><b>Long-haul challenge</b>: the longest flight from here, if at least <see cref="LongHaulMinMinutes"/> minutes
/// and longer than the pilot's longest flight on record.</item>
/// <item><b>Landing challenge</b>: to the airport where the airline lands hardest — an average of at least
/// <see cref="HardLandingFpm"/> feet per minute over <see cref="LandingMinFlights"/> or more landings.</item>
/// <item><b>Race challenge</b>: a route whose record someone else holds, from <see cref="RaceMinFlights"/> or more
/// timed flights.</item>
/// </list>
/// And three that adapt to what has just happened:
/// <list type="bullet">
/// <item><b>Landing practice</b>: after the pilot's last landing came in at <see cref="PracticeAfterFpm"/> feet per
/// minute or more, the shortest flight from here, at least <see cref="PracticeMinMinutes"/> minutes.</item>
/// <item><b>Keep your streak</b>: when the pilot has a run of weeks going and has not flown yet this week, the
/// shortest flight from here.</item>
/// <item><b>Fly together</b>: another of the airline's pilots is flying right now to an airport this pilot can fly
/// to from here (FS Airlines' public Flight Monitor, no API).</item>
/// </list>
/// And two more:
/// <list type="bullet">
/// <item><b>ATC online</b>: flights from here to an airport with a controller on VATSIM right now (tower, ground,
/// delivery, approach), those with ATC at this end too first, at most <see cref="AtcOffers"/>. Only with
/// <see cref="FlyNextInput.AtcAt"/> (VATSIM's live feed, none of the FS Airlines allowance).</item>
/// <item><b>Dust off a type</b>: a type the pilot has flown <see cref="DustOffMinFlights"/> or more times but not for
/// <see cref="DustOffDays"/> days, on the best-paying flight from here with one of them free.</item>
/// </list>
/// And two from the weather now (<see cref="FsaFlyNextWeather"/>; only with <see cref="FlyNextInput.WeatherAt"/>, the
/// public aviation weather service, none of the FS Airlines allowance): <b>Challenging weather</b> — a destination
/// whose weather is demanding but not poor — and <b>Calm weather</b>, <see cref="WeatherOffers"/> of each, the best
/// earner first. An airport with no report is never offered for its weather.
/// Then, at the end, a few from other airports, each after a move: <b>Homesick aircraft</b> above, and <b>Change of
/// scenery</b> — the best flight for each hour flown from the airline's busiest airports (the most departures in its
/// log), at most <see cref="SceneryMax"/>. A pilot with no flights on record is offered the airline's <b>Training
/// flights</b> (the schedule's flight type 1, wherever they leave from, in FsaTraining's order) and nothing else.
/// Only routes that operate today and are free for booking are offered, each with an aircraft at its departure of a
/// type the route allows, that can fly that far (<see cref="FsaAircraftRange"/>) and is in at least
/// <see cref="MinCondition"/> percent condition — the sim's loaded type first, then the best condition. Lengths come
/// from the distance at a typical block speed, because the schedule's own times are often stale (measured on BVI's
/// list: Copenhagen to Santiago de Compostela read 50 minutes). Nothing here asks FS Airlines anything.
/// </summary>
public static class FsaFlyNext
{
    public const int MaxOptions = 8, MaxElsewhere = 4, SceneryMax = 2, HubsConsidered = 6, MinRouteFlights = 2, LonelyDays = 7, AwayDays = 3, BaseMinFlights = 3, FavouriteMin = 4,
        RealWorldOffers = 2, FavouriteOf = 10, LongHaulMinMinutes = 360, HardLandingFpm = 250, LandingMinFlights = 5, RaceMinFlights = 3, MinCondition = 60,
        PracticeAfterFpm = 400, PracticeMinMinutes = 40, TypePayMinFlights = 5, AtcOffers = 2, DustOffDays = 60, DustOffMinFlights = 3,
        WeatherOffers = 1, WeatherAirportsChecked = 70;
    public const double BaseMinShare = 0.4;

    /// <summary>Block time from distance: 440 knots over the distance plus 25 minutes of taxi, climb and descent.</summary>
    public static int MinutesFor(double distanceNm) => distanceNm <= 0 ? 0 : (int)Math.Round(distanceNm / 440 * 60 + 25);

    /// <summary>
    /// Flight suggestions's Real-world routes list: EVERY scheduled flight from the pilot's airport, operating today and
    /// free to book, that real airlines fly (<see cref="FlyNextInput.RealWorld"/>), busiest first, within the length
    /// asked. Each with the airline's free aircraft here of the closest type to what really flies it (exact type, then
    /// family, then any that can fly it), best condition first; none when none here can, so Fly this one offers a move.
    /// </summary>
    public static List<RealWorldOption> RealWorldList(FlyNextInput x)
    {
        var list = new List<RealWorldOption>();
        if (x.RealWorld == null) return list;
        string here = x.PilotLocation.Trim().ToUpperInvariant();
        char today = (char)('0' + ((int)x.NowUtc.DayOfWeek == 0 ? 7 : (int)x.NowUtc.DayOfWeek));
        var booked = new HashSet<string>(x.BookedNow ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        var herePos = x.Position?.Invoke(here);
        // light aircraft are not airline flying (the roster's rule): never suggested; the training fleet flies training flights only
        var parked = x.Fleet.Where(a => a.FreeForBooking && !FsaRoster.IsGeneralAviation(a) && a.Condition >= MinCondition && a.Location.Equals(here, StringComparison.OrdinalIgnoreCase)).ToList();
        // training flights (flight type 1) are for a pilot still in training only
        bool training = FsaTraining.Progress(x.MyHistory, x.Routes, x.TraineeRank).NeedsTraining;
        foreach (var r in x.Routes.Where(r => r.Dep.Equals(here, StringComparison.OrdinalIgnoreCase) && r.State == 0 && (training || r.FlightType != 1)
                                              && (r.Days.Length == 0 || r.Days.Contains(today)) && !booked.Contains(r.Number)))
        {
            if (x.RealWorld(r.Dep, r.Arr) is not { } w) continue;
            double nm = herePos is { } p1 && x.Position?.Invoke(r.Arr) is { } p2 ? FlightDebrief.Metres(p1.lat, p1.lon, p2.lat, p2.lon) / 1852 : 0;
            int minutes = nm > 0 ? MinutesFor(nm) : r.DurationMinutes;
            if (x.MinMinutes > 0 && (minutes == 0 || minutes < x.MinMinutes)) continue;
            if (x.MaxMinutes > 0 && (minutes == 0 || minutes > x.MaxMinutes)) continue;
            string?[] wanted = w.Types.OrderByDescending(kv => kv.Value).Select(kv => (string?)kv.Key).ToArray();
            var ac = parked.Where(a => Allowed(r, a) && FsaTraining.FitsFlight(a, FsaTraining.IsTrainingRoute(r)) && FsaAircraftRange.CanFly(a.Icao, nm))
                .OrderBy(a => FsaRealWorldRoutes.Closeness(a.Icao, wanted)).ThenBy(a => FsaRealWorldRoutes.SizeGap(a.Icao, w, nm))
                .ThenByDescending(a => a.Condition).FirstOrDefault();
            list.Add(new RealWorldOption(r, ac, w, minutes, nm));
        }
        return list.OrderByDescending(o => o.Real.Flights).ThenBy(o => o.Route.Number, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Why the Real-world routes list is empty: nothing recorded from here, routes recorded but none in the airline's
    /// schedule, or scheduled ones that cannot be flown now. GCLP had two recorded routes, to islands the airline does
    /// not fly to, and was told it "may not have been read yet".
    /// </summary>
    /// <param name="recorded">Real-world routes in the file from here.</param>
    public static string RealWorldEmptyReason(FlyNextInput x, string airport, int recorded)
    {
        string here = x.PilotLocation.Trim();
        const string thin = " The figures come from volunteers' receivers, which miss many flights at some airports.";
        const string instead = " Regular suggestions, in the Show box, do not need these figures.";
        if (recorded == 0) return $"No real-world routes are recorded from {airport}.{thin}{instead}";
        string some = recorded == 1 ? $"1 real-world route is recorded from {airport}" : $"{recorded} real-world routes are recorded from {airport}";
        int scheduled = x.Routes.Count(r => r.Dep.Equals(here, StringComparison.OrdinalIgnoreCase) && x.RealWorld?.Invoke(r.Dep, r.Arr) != null);
        if (scheduled == 0) return $"{some}, but {(recorded == 1 ? "it is not" : "none is")} in the airline's schedule.{thin}{instead}";
        bool length = x.MinMinutes > 0 || x.MaxMinutes > 0;
        return $"{some}, but none of the airline's flights on {(recorded == 1 ? "it" : "them")} can be offered now: they do not operate today, are booked{(length ? ", or are not the length you chose" : "")}.{instead}";
    }

    /// <summary>"BVI0949 to Heathrow, about 1 hour 35 minutes. Flown 10 times on 30 November in the real world, mostly
    /// A320 family. Aircraft here: G-ABCD, A320neo, one of the types that flies it."</summary>
    public static string DescribeRealWorld(RealWorldOption o, Func<string, string> airportName)
    {
        string length = o.Minutes > 0 ? $", about {FsaOnTime.Span(o.Minutes)}" : "";
        string aircraft = o.Aircraft is { } a
            ? $" Aircraft here: {a.Registration}, {FsaLiveTracker.ShortTypeName(a.Icao)}{(FsaRealWorldRoutes.FlownBy(o.Real, a.Icao) ? ", one of the types that flies it" : "")}."
            : " None of the airline's aircraft here can fly it: Fly this one offers to move one here.";
        return $"{o.Route.Number} to {airportName(o.Route.Arr)}{length}. {FsaRealWorldRoutes.Describe(o.Real)}{aircraft}";
    }

    public static List<FlyNextOption> Suggest(FlyNextInput x) => Work(x, null);

    /// <summary>A flight from the pilot's airport that could be suggested: the route, the aircraft for it, what it
    /// should earn.</summary>
    private sealed record Candidate(FsaRoute Route, FsaAircraft Aircraft, double Earned, int Minutes, double DistanceNm);

    /// <summary>The flights from here the suggestions choose from, best earner first; none for a pilot in training.</summary>
    private static List<Candidate> Candidates(FlyNextInput x)
    {
        var list = new List<Candidate>();
        Work(x, list);
        return list;
    }

    /// <summary>The destinations whose weather is worth asking for: those of the flights the suggestions choose from,
    /// best earner first, at most <see cref="WeatherAirportsChecked"/>. Empty for a pilot in training.</summary>
    public static List<string> WeatherCandidates(FlyNextInput x) =>
        Candidates(x).Select(c => c.Route.Arr.Trim().ToUpperInvariant()).Distinct().Take(WeatherAirportsChecked).ToList();

    /// <summary>
    /// Flight suggestions's Challenging weather and Calm weather lists: every destination that can be flown to from
    /// here whose weather now (<see cref="FlyNextInput.WeatherAt"/>) has that appeal, one flight for each (its best
    /// earner), best earner first. Empty for a pilot in training, and with no weather.
    /// </summary>
    public static List<FlyNextOption> WeatherList(FlyNextInput x, WeatherAppeal appeal)
    {
        var list = new List<FlyNextOption>();
        if (x.WeatherAt == null || appeal == WeatherAppeal.Neither) return list;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in Candidates(x))
        {
            if (!seen.Add(c.Route.Arr.Trim())) continue;
            if (x.WeatherAt(c.Route.Arr) is not { } w || w.Appeal != appeal) continue;
            list.Add(new FlyNextOption(c.Route, c.Aircraft, new List<FlyNextReason> { WeatherReason(w, Named(x, c.Route.Arr)) }, false,
                c.Earned, c.Minutes, c.DistanceNm));
        }
        return list;
    }

    /// <summary>"Challenging weather: Dublin, wind 240 at 22 knots gusting 35, about 14 knots across runway 28L.
    /// BVI0412, about 1 hour 10 minutes, with G-ABCD (A320neo)."</summary>
    public static string DescribeWeather(FlyNextOption o, Func<string, string> airportName)
    {
        var reason = o.Reasons[0];
        string length = o.Minutes > 0 ? $", about {FsaOnTime.Span(o.Minutes)}" : "";
        string tired = FsaAircraftHealth.Low(o.Aircraft.Condition) ? $" {o.Aircraft.Registration} is below 95 percent condition." : "";
        return $"{reason.Title}: {airportName(o.Route.Arr)}, {reason.Detail} {o.Route.Number}{length}, with {o.Aircraft.Registration} ({FsaLiveTracker.ShortTypeName(o.Aircraft.Icao)}).{tired}";
    }

    private static string Named(FlyNextInput x, string icao) => x.AirportName?.Invoke(icao) is { Length: > 0 } n ? n : icao;

    private static FlyNextReason WeatherReason(FlyNextWeather w, string airport) =>
        new(w.Appeal == WeatherAppeal.Challenging ? FlyNextKind.ChallengingWeather : FlyNextKind.CalmWeather, $"at {airport} now,", w.Words + ".");

    /// <summary>The suggestions; or, with <paramref name="candidates"/>, only the flights from here they would choose
    /// from, put in that list best earner first (and nothing returned).</summary>
    private static List<FlyNextOption> Work(FlyNextInput x, List<Candidate>? candidates)
    {
        string here = x.PilotLocation.Trim().ToUpperInvariant();
        char today = (char)('0' + ((int)x.NowUtc.DayOfWeek == 0 ? 7 : (int)x.NowUtc.DayOfWeek));   // FS Airlines: 1 = Monday
        var booked = new HashSet<string>(x.BookedNow ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);

        var positions = new Dictionary<string, (double lat, double lon)?>(StringComparer.OrdinalIgnoreCase);
        (double lat, double lon)? Pos(string icao)
        {
            if (positions.TryGetValue(icao, out var p)) return p;
            return positions[icao] = x.Position?.Invoke(icao);
        }
        var distance = new Dictionary<int, double>();
        double Dist(FsaRoute r)
        {
            if (distance.TryGetValue(r.Id, out double d)) return d;
            d = Pos(r.Dep) is { } p1 && Pos(r.Arr) is { } p2 ? FlightDebrief.Metres(p1.lat, p1.lon, p2.lat, p2.lon) / 1852 : 0;
            return distance[r.Id] = d;
        }
        int Minutes(FsaRoute r) => Dist(r) > 0 ? MinutesFor(Dist(r)) : r.DurationMinutes;
        bool Fits(FsaRoute r)
        {
            int m = Minutes(r);
            if (x.MinMinutes > 0 && (m == 0 || m < x.MinMinutes)) return false;
            if (x.MaxMinutes > 0 && (m == 0 || m > x.MaxMinutes)) return false;
            return true;
        }

        var routes = x.Routes.Where(r => r.State == 0 && (r.Days.Length == 0 || r.Days.Contains(today)) && !booked.Contains(r.Number)
                                         && !r.Dep.Equals(r.Arr, StringComparison.OrdinalIgnoreCase)).ToList();
        // a pilot who has finished training is not offered the training flights (flight type 1) again
        var progress = FsaTraining.Progress(x.MyHistory, x.Routes, x.TraineeRank);
        if (!progress.NeedsTraining) routes = routes.Where(r => r.FlightType != 1).ToList();
        // only aircraft free to book (the website's export says; the API's list does not, and counts as free)
        var fleet = x.Fleet.Where(a => a.FreeForBooking).ToList();
        // light aircraft (the general aviation fleet, a Cessna or TBM wherever it is) are not airline flying, so no
        // suggestion offers one — the roster's rule (FsaRoster.IsGeneralAviation). Nor does a flight that is not a training
        // flight offer a training-fleet aircraft (RA-ELL at EGLL was suggested for EGLL-EDDM): those wait for trainees.
        // The training choices below keep the whole fleet.
        var airliners = fleet.Where(a => !FsaRoster.IsGeneralAviation(a) && !FsaTraining.InTrainingFleet(a)).ToList();
        var byAirport = airliners.Where(a => a.Location.Length > 0 && a.Condition >= MinCondition).GroupBy(a => a.Location.ToUpperInvariant())
            .ToDictionary(g => g.Key, g => g.ToList());

        // ---- what the logs say ----
        var paid = x.AirlineLog.Where(f => f.Earned > 0).ToList();
        var routeAverage = paid.GroupBy(f => Key(f.Dep, f.Arr)).Where(g => g.Count() >= MinRouteFlights)
            .ToDictionary(g => g.Key, g => (avg: g.Average(f => f.Earned), n: g.Count()));
        var perMile = paid.Where(f => f.Distance > 50).Select(f => f.Earned / f.Distance).OrderBy(v => v).ToList();
        double medianPerMile = perMile.Count > 0 ? perMile[perMile.Count / 2] : 0;
        // what each type earns per mile: a small jet is not credited an airliner's money
        var typePerMile = paid.Where(f => f.Distance > 50).GroupBy(f => f.AircraftType.ToUpperInvariant()).Where(g => g.Count() >= TypePayMinFlights)
            .ToDictionary(g => g.Key, g => { var v = g.Select(f => f.Earned / f.Distance).OrderBy(e => e).ToList(); return v[v.Count / 2]; });
        // when each aircraft last flew: the export's own date where there is one, else the log's latest flight
        var lastFlown = x.AirlineLog.Where(f => f.AircraftId > 0 && f.When != null).GroupBy(f => f.AircraftId)
            .ToDictionary(g => g.Key, g => g.Max(f => f.When!.Value));
        foreach (var a in fleet.Where(a => a.LastFlightUtc != null)) lastFlown[a.Id] = a.LastFlightUtc!.Value;
        var baseOf = new Dictionary<int, (string icao, int n, int of)>();
        foreach (var g in x.AirlineLog.Where(f => f.AircraftId > 0).GroupBy(f => f.AircraftId))
        {
            var top = g.GroupBy(f => f.Dep.ToUpperInvariant()).OrderByDescending(d => d.Count()).First();
            if (top.Count() >= BaseMinFlights && top.Count() >= BaseMinShare * g.Count()) baseOf[g.Key] = (top.Key, top.Count(), g.Count());
        }
        var landedAt = new HashSet<string>(x.MyHistory.Select(f => f.Arr.ToUpperInvariant()));
        var mineOnRoute = new HashSet<string>(x.MyHistory.Select(f => Key(f.Dep, f.Arr)));
        var recent = x.MyHistory.OrderByDescending(f => f.When).Take(FavouriteOf).ToList();
        var favourite = recent.GroupBy(f => f.AircraftType.ToUpperInvariant()).OrderByDescending(g => g.Count()).FirstOrDefault();
        int myLongest = x.MyHistory.Select(f => f.BlockMinutes > 0 ? f.BlockMinutes : (int)(f.Hours * 60)).DefaultIfEmpty(0).Max();
        var hardAirports = x.AirlineLog.Where(f => f.LandingVs != 0).GroupBy(f => f.Arr.ToUpperInvariant())
            .Where(g => g.Count() >= LandingMinFlights).Select(g => (icao: g.Key, avg: g.Average(f => Math.Abs(f.LandingVs)), n: g.Count()))
            .Where(a => a.avg >= HardLandingFpm).ToDictionary(a => a.icao);
        var records = x.AirlineLog.Where(FlightRace.Raceable).GroupBy(f => Key(f.Dep, f.Arr)).Where(g => g.Count() >= RaceMinFlights)
            .ToDictionary(g => g.Key, g => (best: g.MinBy(f => f.BlockMinutes)!, n: g.Count()));
        int myPilotId = x.MyHistory.FirstOrDefault()?.PilotId ?? 0;

        string Name(string icao) => x.AirportName?.Invoke(icao) is { Length: > 0 } n ? n : icao;
        double Estimate(FsaRoute r, FsaAircraft? with = null) => routeAverage.TryGetValue(Key(r.Dep, r.Arr), out var a) ? a.avg
            : (with != null && typePerMile.TryGetValue(with.Icao.ToUpperInvariant(), out var t) ? t : medianPerMile) * Dist(r);
        bool CanFly(FsaRoute r, FsaAircraft a) => Allowed(r, a) && FsaAircraftRange.CanFly(a.Icao, Dist(r));
        FsaAircraft? AircraftFor(FsaRoute r, Func<FsaAircraft, bool>? only = null) =>
            byAirport.TryGetValue(r.Dep.ToUpperInvariant(), out var there)
                ? there.Where(a => CanFly(r, a) && (only == null || only(a)))
                    .OrderByDescending(a => x.SimAircraftIcao != null && a.Icao.Equals(x.SimAircraftIcao, StringComparison.OrdinalIgnoreCase))
                    .ThenByDescending(a => a.Condition).FirstOrDefault()
                : null;

        var options = new Dictionary<int, FlyNextOption>();
        bool Offer(FsaRoute r, FsaAircraft a, FlyNextReason reason)
        {
            if (options.TryGetValue(r.Id, out var o))
            {
                // another reason for the same flight joins it only when it is about the same aircraft
                if (o.Aircraft.Id != a.Id || o.Reasons.Any(e => e.Kind == reason.Kind)) return false;
                o.Reasons.Add(reason);
                return true;
            }
            options[r.Id] = new FlyNextOption(r, a, new List<FlyNextReason> { reason }, !r.Dep.Equals(here, StringComparison.OrdinalIgnoreCase),
                Estimate(r, a), Minutes(r), Dist(r));
            return true;
        }

        var fromHere = routes.Where(r => r.Dep.Equals(here, StringComparison.OrdinalIgnoreCase) && Fits(r))
            .Select(r => (r, a: AircraftFor(r))).Where(p => p.a != null).Select(p => (p.r, a: p.a!)).ToList();

        // ---- a pilot in training: the training flights and nothing else, the way back first ----
        if (progress.NeedsTraining)
        {
            foreach (var c in FsaTraining.Choices(routes, fleet, here, progress.LastTraining).Where(c => c.Aircraft != null))
                Offer(c.Route, c.Aircraft!, new(FlyNextKind.Training, "everyone starts here.",
                    "New pilots fly the airline's training flights, in its training aircraft, and need a 100 percent rating on two of them to be promoted."));
            return options.Values.ToList();
        }
        if (candidates != null)
        {
            candidates.AddRange(fromHere.Select(p => new Candidate(p.r, p.a, Estimate(p.r, p.a), Minutes(p.r), Dist(p.r)))
                .OrderByDescending(c => c.Earned).ThenBy(c => c.Route.Number, StringComparer.Ordinal));
            return new List<FlyNextOption>();
        }

        // ---- money makers: best earnings for the time it takes (a pilot's evening is the limit, not the map) ----
        double PerHour(FsaRoute r, FsaAircraft a) => Minutes(r) > 0 ? Estimate(r, a) / (Minutes(r) / 60.0) : 0;
        foreach (var (r, a) in fromHere.Where(p => PerHour(p.r, p.a) > 0).OrderByDescending(p => PerHour(p.r, p.a)).Take(2))
            Offer(r, a, routeAverage.TryGetValue(Key(r.Dep, r.Arr), out var avg)
                ? new(FlyNextKind.MoneyMaker, "the airline's accountants would like a word.",
                    $"Flights on this route earned the airline about {Money(avg.avg)} on average over {avg.n} flights in the log, about {Money(PerHour(r, a))} for every hour flown.")
                : new(FlyNextKind.MoneyMaker, "a good earner for the time it takes.",
                    $"About {Money(Estimate(r, a))}, about {Money(PerHour(r, a))} an hour, judged from its distance and what the airline's {FsaLiveTracker.ShortTypeName(a.Icao)} flights earn per mile."));

        // ---- real-world routes: the airline's flights from here that real airlines fly too (FsaRealWorldRoutes), the
        // busiest first, each with an aircraft of a type seen on it where one is here ----
        if (x.RealWorld != null)
        {
            int real = 0;
            foreach (var (r, any, w) in fromHere.Select(p => (p.r, p.a, w: x.RealWorld(p.r.Dep, p.r.Arr))).Where(p => p.w != null)
                         .OrderByDescending(p => p.w!.Flights).Select(p => (p.r, p.a, p.w!)))
            {
                var a = AircraftFor(r, ac => FsaRealWorldRoutes.FlownBy(w, ac.Icao)) ?? any;
                string typeNote = FsaRealWorldRoutes.FlownBy(w, a.Icao)
                    ? $" The {FsaLiveTracker.ShortTypeName(a.Icao)} here is one of the types that flies it." : "";
                if (Offer(r, a, new(FlyNextKind.RealWorld, "fly it the way the real airlines do.", FsaRealWorldRoutes.Describe(w) + typeNote))
                    && ++real >= RealWorldOffers) break;
            }
        }

        // ---- ATC online: controllers waiting at the other end, and best of all at this end too ----
        if (x.AtcAt != null)
        {
            string? atcHere = x.AtcAt(here);
            int atc = 0;
            foreach (var (r, a, words) in fromHere.Select(p => (p.r, p.a, words: x.AtcAt(p.r.Arr))).Where(p => p.words != null)
                         .OrderByDescending(p => Estimate(p.r)).Select(p => (p.r, p.a, p.words!)))
            {
                string detail = $"On VATSIM now: {words} at {r.Arr}" + (atcHere != null
                    ? $", and {atcHere} here at {here}."
                    : $". No tower, ground or approach is online here at {here} yet.");
                if (Offer(r, a, new(FlyNextKind.AtcOnline, $"controllers are waiting at {Name(r.Arr)}.", detail)) && ++atc >= AtcOffers) break;
            }
        }

        // ---- the weather now: one demanding destination (never a poor one) and one calm one ----
        if (x.WeatherAt != null)
        {
            var judged = fromHere.Select(p => (p.r, p.a, w: x.WeatherAt(p.r.Arr))).Where(p => p.w != null)
                .OrderByDescending(p => Estimate(p.r, p.a)).ThenBy(p => p.r.Number, StringComparer.Ordinal).ToList();
            foreach (var appeal in new[] { WeatherAppeal.Challenging, WeatherAppeal.Calm })
            {
                int offered = 0;
                foreach (var (r, a, w) in judged.Where(p => p.w!.Appeal == appeal))
                    if (Offer(r, a, WeatherReason(w!, Name(r.Arr))) && ++offered >= WeatherOffers) break;
            }
        }

        // ---- dust off a type: one the pilot knows but has not flown for a while ----
        var rusty = x.MyHistory.Where(f => f.AircraftType.Trim().Length > 0 && f.When != null)
            .GroupBy(f => f.AircraftType.Trim().ToUpperInvariant())
            .Select(g => (type: g.Key, flights: g.Count(), hours: g.Sum(f => f.Hours), last: g.Max(f => f.When!.Value)))
            .Where(t => t.flights >= DustOffMinFlights && (x.NowUtc - t.last).TotalDays >= DustOffDays)
            .OrderByDescending(t => t.hours).ToList();
        foreach (var t in rusty)
        {
            var pick = fromHere.Select(p => (p.r, a: AircraftFor(p.r, ac => ac.Icao.Equals(t.type, StringComparison.OrdinalIgnoreCase))))
                .Where(p => p.a != null && (!options.ContainsKey(p.r.Id) || options[p.r.Id].Aircraft.Id == p.a.Id))
                .OrderByDescending(p => Estimate(p.r, p.a)).FirstOrDefault();
            if (pick.r == null) continue;
            string name = FsaLiveTracker.ShortTypeName(t.type);
            Offer(pick.r, pick.a!, new(FlyNextKind.DustOffType, $"the {name} misses you.",
                $"You have flown it {t.flights} times, {FsaLeaderboard.Hours(t.hours)}, but not for {FsaPassport.Ago(x.NowUtc - t.last)}."));
            break;
        }

        // ---- somewhere new ----
        int fresh = 0;
        foreach (var (r, a) in fromHere.Where(p => !landedAt.Contains(p.r.Arr.ToUpperInvariant())).OrderByDescending(p => Estimate(p.r)))
            if (Offer(r, a, new(FlyNextKind.SomewhereNew, $"{Name(r.Arr)} has never seen you.", x.MyHistory.Count == 1 ? $"You have not landed at {r.Arr} on your one flight." : $"You have not landed at {r.Arr} in any of your {x.MyHistory.Count} flights."))
                && ++fresh >= 2) break;

        // ---- lonely aircraft here ----
        if (byAirport.TryGetValue(here, out var parked))
        {
            int lonely = 0;
            var byIdle = parked.OrderBy(a => lastFlown.TryGetValue(a.Id, out var w) ? w : DateTime.MinValue).ToList();
            // "the longest" is said only of the aircraft that really has waited longest, not the first one with a route
            var longestIdle = byIdle.FirstOrDefault();
            foreach (var a in byIdle)
            {
                bool logged = lastFlown.TryGetValue(a.Id, out var last);
                if (logged && (x.NowUtc - last).TotalDays < LonelyDays) break;
                var r = fromHere.Select(p => p.r).Where(rt => !options.ContainsKey(rt.Id) && CanFly(rt, a))
                    .OrderByDescending(rt => baseOf.TryGetValue(a.Id, out var b) && rt.Arr.Equals(b.icao, StringComparison.OrdinalIgnoreCase))
                    .ThenByDescending(rt => Estimate(rt, a)).FirstOrDefault();
                if (r == null) continue;
                string lead = Pick(a.Id, $"{a.Registration} is feeling lonely in {Name(here)}.", $"{a.Registration} is bored of being in {Name(here)}.",
                    $"{a.Registration} is ready to get out of {Name(here)}.");
                Offer(r, a, new(FlyNextKind.LonelyAircraft, lead, logged
                    ? $"It last flew {Ago(x.NowUtc - last)}{(a == longestIdle && byIdle.Count > 1 ? ", the longest of the aircraft parked here" : "")}."
                    : "It has not flown in the airline's recent log at all."));
                if (++lonely >= 2) break;
            }
        }

        // ---- your favourite ----
        if (favourite != null && favourite.Count() >= FavouriteMin)
        {
            string type = favourite.Key;
            var pick = fromHere.Where(p => p.a.Icao.Equals(type, StringComparison.OrdinalIgnoreCase) || AircraftFor(p.r, ac => ac.Icao.Equals(type, StringComparison.OrdinalIgnoreCase)) != null)
                .Select(p => (p.r, a: p.a.Icao.Equals(type, StringComparison.OrdinalIgnoreCase) ? p.a : AircraftFor(p.r, ac => ac.Icao.Equals(type, StringComparison.OrdinalIgnoreCase))!))
                .Where(p => !options.ContainsKey(p.r.Id) || options[p.r.Id].Aircraft.Id == p.a.Id)
                .OrderByDescending(p => Estimate(p.r)).FirstOrDefault();
            if (pick.r != null)
                Offer(pick.r, pick.a, new(FlyNextKind.Favourite, $"you have been loving the {FsaLiveTracker.ShortTypeName(type)} lately.",
                    $"{favourite.Count()} of your last {recent.Count} flights were in one. Here is another for it."));
        }

        // ---- challenges ----
        // long haul: longer than anything this pilot has flown, and properly long
        var longest = routes.Where(r => r.Dep.Equals(here, StringComparison.OrdinalIgnoreCase) && Minutes(r) >= LongHaulMinMinutes && Minutes(r) > myLongest)
            .Select(r => (r, a: AircraftFor(r))).Where(p => p.a != null).OrderByDescending(p => Minutes(p.r)).FirstOrDefault();
        if (longest.r != null && (x.MaxMinutes == 0 || Minutes(longest.r) <= x.MaxMinutes) && Minutes(longest.r) >= x.MinMinutes)
            Offer(longest.r, longest.a!, new(FlyNextKind.LongHaulChallenge, "pack a sandwich.",
                $"At about {FlightDebrief.Duration(Minutes(longest.r) * 60)} it would be your longest flight on record" +
                (myLongest > 0 ? $"; your longest so far is {FlightDebrief.Duration(myLongest * 60)}." : ".")));

        // landing: where the airline lands hardest
        var landing = fromHere.Where(p => hardAirports.ContainsKey(p.r.Arr.ToUpperInvariant()))
            .OrderByDescending(p => hardAirports[p.r.Arr.ToUpperInvariant()].avg).FirstOrDefault();
        if (landing.r != null)
        {
            var h = hardAirports[landing.r.Arr.ToUpperInvariant()];
            Offer(landing.r, landing.a, new(FlyNextKind.LandingChallenge, $"{Name(landing.r.Arr)} has been catching pilots out.",
                $"The airline's last {h.n} landings there averaged {Math.Round(h.avg):N0} feet per minute. Beat it."));
        }

        // race: a record someone else holds
        var race = fromHere.Where(p => records.TryGetValue(Key(p.r.Dep, p.r.Arr), out var rec) && rec.best.PilotId != myPilotId)
            .OrderByDescending(p => records[Key(p.r.Dep, p.r.Arr)].n).FirstOrDefault();
        if (race.r != null)
        {
            var rec = records[Key(race.r.Dep, race.r.Arr)];
            Offer(race.r, race.a, new(FlyNextKind.RaceChallenge, $"{rec.best.Pilot} holds the record.",
                $"{FlightDebrief.Duration(rec.best.BlockMinutes * 60)} block to block in {FlightRace.AOrAn(FsaLiveTracker.ShortTypeName(rec.best.AircraftType))}, the fastest of {rec.n} flights on this route. Can you beat it?"));
        }

        // ---- adapting to what has just happened ----
        var lastMine = x.MyHistory.OrderByDescending(f => f.When).FirstOrDefault();
        if (lastMine is { LandingVs: not 0 } lm && Math.Abs(lm.LandingVs) >= PracticeAfterFpm)
        {
            var hop = fromHere.Where(p => Minutes(p.r) >= PracticeMinMinutes).OrderBy(p => Minutes(p.r)).FirstOrDefault();
            if (hop.r != null)
                Offer(hop.r, hop.a, new(FlyNextKind.LandingPractice, "practice makes perfect.",
                    $"Your last landing, at {lm.Arr}, came in at {Math.Abs(lm.LandingVs):N0} feet per minute. This is the shortest flight from here, about {FlightDebrief.Duration(Minutes(hop.r) * 60)}, for another go."));
        }
        var (weeks, flownThisWeek) = FsaCompetition.WeekStreak(x.MyHistory.Where(f => f.When != null).Select(f => f.When!.Value), x.NowUtc);
        if (weeks >= 2 && !flownThisWeek)
        {
            var quick = fromHere.OrderBy(p => Minutes(p.r)).FirstOrDefault();
            if (quick.r != null)
                Offer(quick.r, quick.a, new(FlyNextKind.KeepStreak, $"{weeks} weeks in a row so far.",
                    $"You have not flown yet this week; this is the quickest flight from here, about {FlightDebrief.Duration(Minutes(quick.r) * 60)}, to keep the run going."));
        }
        foreach (var (pilot, arr) in x.FlyingNow ?? Array.Empty<(string, string)>())
        {
            var join = fromHere.Where(p => p.r.Arr.Equals(arr, StringComparison.OrdinalIgnoreCase)).OrderBy(p => Minutes(p.r)).FirstOrDefault();
            if (join.r == null) continue;
            Offer(join.r, join.a, new(FlyNextKind.FlyTogether, $"{pilot} is on the way to {Name(arr)} right now.",
                "Head there too and you will share the airport, and maybe the frequency."));
            break;
        }

        // ---- homesick aircraft elsewhere: the flight home, after a move ----
        int home = 0;
        foreach (var a in airliners.Where(a => a.Condition >= MinCondition && a.Location.Length > 0 && !a.Location.Equals(here, StringComparison.OrdinalIgnoreCase)
                                             && baseOf.TryGetValue(a.Id, out var b) && !b.icao.Equals(a.Location, StringComparison.OrdinalIgnoreCase)
                                             && (!lastFlown.TryGetValue(a.Id, out var w) || (x.NowUtc - w).TotalDays >= AwayDays))
                     .OrderBy(a => lastFlown.TryGetValue(a.Id, out var w) ? w : DateTime.MinValue))
        {
            var b = baseOf[a.Id];
            var r = routes.Where(rt => rt.Dep.Equals(a.Location, StringComparison.OrdinalIgnoreCase) && rt.Arr.Equals(b.icao, StringComparison.OrdinalIgnoreCase)
                                       && !options.ContainsKey(rt.Id) && CanFly(rt, a) && Fits(rt)).FirstOrDefault();
            if (r == null) continue;
            string lead = Pick(a.Id, $"{a.Registration} is bored of being in {Name(a.Location)}.", $"{a.Registration} misses home.",
                $"{a.Registration} is ready to get out of {Name(a.Location)}.");
            Offer(r, a, new(FlyNextKind.HomesickAircraft, lead,
                $"Its base is {Name(b.icao)}, where {b.n} of its {b.of} logged flights began" +
                (lastFlown.TryGetValue(a.Id, out var last) ? $", and it last flew {Ago(x.NowUtc - last)}." : ".") + " This flight takes it home."));
            if (++home >= 2) break;
        }

        // ---- a change of scenery: the best flight from the airline's busiest airports (after a move) ----
        var hubs = x.AirlineLog.GroupBy(f => f.Dep.ToUpperInvariant()).Select(g => (icao: g.Key, n: g.Count()))
            .OrderByDescending(h => h.n).Take(HubsConsidered).Where(h => h.icao != here).ToList();
        int scenery = 0;
        foreach (var (hub, n) in hubs)
        {
            var best = routes.Where(rt => rt.Dep.Equals(hub, StringComparison.OrdinalIgnoreCase) && !options.ContainsKey(rt.Id) && Fits(rt))
                .Select(rt => (r: rt, a: AircraftFor(rt))).Where(p => p.a != null)
                .OrderByDescending(p => PerHour(p.r, p.a!)).FirstOrDefault();
            if (best.r == null) continue;
            Offer(best.r, best.a!, new(FlyNextKind.ChangeOfScenery, "fancy somewhere else for a change?",
                $"{Name(hub)} is one of the airline's busiest airports: {n} of the {x.AirlineLog.Count} flights in its log started there. This is its best earner for the time, about {Money(PerHour(best.r, best.a!))} an hour."));
            if (++scenery >= SceneryMax) break;
        }

        // the pilot's own airport first, then a few from elsewhere at the end; training always leads
        var ordered = options.Values.OrderByDescending(o => o.Reasons.Any(r => r.Kind == FlyNextKind.Training))
            .ThenByDescending(o => o.Reasons.Count).ThenByDescending(o => o.EstimatedEarned).ToList();
        return ordered.Where(o => !o.NeedsMove || o.Reasons.Any(r => r.Kind == FlyNextKind.Training)).Take(MaxOptions)
            .Concat(ordered.Where(o => o.NeedsMove && o.Reasons.All(r => r.Kind != FlyNextKind.Training)).Take(MaxElsewhere)).ToList();
    }

    /// <summary>The option as one list line: the flight, then each reason (its light line, then the facts).</summary>
    public static string Describe(FlyNextOption o, Func<string, string>? airportName = null)
    {
        string Name(string icao) => airportName?.Invoke(icao) is { Length: > 0 } n && !n.Equals(icao, StringComparison.OrdinalIgnoreCase) ? $"{n} ({icao})" : icao;
        string length = o.Minutes > 0 ? $", about {FlightDebrief.Duration(o.Minutes * 60)}" : "";
        string dist = o.DistanceNm > 0 ? $", {Math.Round(o.DistanceNm):N0} nautical miles" : "";
        string move = o.NeedsMove ? $" It leaves from {o.Route.Dep}, so you would move there first." : "";
        string tired = FsaAircraftHealth.Low(o.Aircraft.Condition) ? $" {o.Aircraft.Registration} is below 95 percent condition." : "";
        return $"{o.Route.Number}, {Name(o.Route.Dep)} to {Name(o.Route.Arr)}{length}{dist}, with {o.Aircraft.Registration} ({FsaLiveTracker.ShortTypeName(o.Aircraft.Icao)}). " +
               string.Join(" ", o.Reasons.Select(r => r.Text)) + move + tired;
    }

    /// <summary>An aircraft of this type may fly the route ("-1" in its type list is all aircraft).</summary>
    public static bool Allowed(FsaRoute r, FsaAircraft a)
    {
        string list = r.AircraftTypes.Trim();
        if (list.Length == 0 || list == "-1") return true;
        if (a.TypeId <= 0) return false;
        return list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Contains(a.TypeId.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Why no aircraft can be booked for <paramref name="r"/> at <paramref name="at"/>, in words. A flight whose
    /// schedule entry names aircraft types is only offered those types: with other aircraft standing at the airport,
    /// "No aircraft is available" on its own read as a fault (BVI0367 from EGNX, 2026-12-05: 737-800 only, and the
    /// airport held an MD-11, an A320neo and three light aircraft). <paramref name="typeName"/> names a type id, or
    /// null when it is not known; the fleet's own rows are asked next.
    /// </summary>
    public static string NoAircraftWords(FsaRoute r, string at, IReadOnlyCollection<FsaAircraft>? fleet, Func<int, string?>? typeName = null)
    {
        string list = r.AircraftTypes.Trim();
        if (list.Length == 0 || list == "-1") return $"No aircraft is free at {at} for {r.Number}.";
        var names = new List<string>();
        bool allNamed = true;
        foreach (string part in list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string? name = int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) ? typeName?.Invoke(id) : null;
            if (string.IsNullOrWhiteSpace(name) && fleet?.FirstOrDefault(a => a.TypeId == id && a.TypeId > 0) is { } known)
                name = $"{known.Manufacturer} {known.TypeName}".Trim();
            if (string.IsNullOrWhiteSpace(name)) { allNamed = false; continue; }
            if (!names.Contains(name, StringComparer.OrdinalIgnoreCase)) names.Add(name);
        }
        string only = !allNamed || names.Count == 0 ? "certain aircraft types"
            : names.Count <= 3 ? "the " + Join(names)
            : $"the {string.Join(", ", names.Take(3))} and {names.Count - 3} more types";
        string text = $"{r.Number} is only flown with {only}, and none is free at {at}.";
        var others = fleet?.Where(a => a.FreeForBooking && string.Equals(a.Location, at, StringComparison.OrdinalIgnoreCase) && !Allowed(r, a)
                                       && FsaTraining.FitsFlight(a, FsaTraining.IsTrainingRoute(r)))
            .Select(a => $"{a.Manufacturer} {a.TypeName}".Trim()).Where(n => n.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (others is { Count: > 0 })
            text += $" The aircraft free there, {Join(others.Take(5).ToList())}{(others.Count > 5 ? " and others" : "")}, cannot fly it.";
        return text;

        static string Join(IReadOnlyList<string> n) =>
            n.Count == 1 ? n[0] : string.Join(", ", n.Take(n.Count - 1)) + " or " + n[^1];
    }

    /// <summary>An aircraft of the airline's training fleet that is a jet (a type of airliner range; the Mooneys are not).</summary>
    public static bool TrainingJet(FsaAircraft a) =>
        a.FleetName.Contains("training", StringComparison.OrdinalIgnoreCase) && FsaAircraftRange.Of(a.Icao) is >= 1300;

    /// <summary>One of the phrasings, the same one every time for the same aircraft.</summary>
    private static string Pick(int seed, params string[] choices) => choices[Math.Abs(seed) % choices.Length];

    private static string Ago(TimeSpan t)
    {
        int d = (int)t.TotalDays;
        return d <= 0 ? "earlier today" : d == 1 ? "yesterday" : $"{d} days ago";
    }

    private static string Key(string dep, string arr) => dep.ToUpperInvariant() + ">" + arr.ToUpperInvariant();

    /// <summary>The app's one rounding of an estimate (to the nearest 100 below 10,000), so a small sum is not "0 v$".</summary>
    internal static string Money(double v) => v > 0 && v < 50 ? "less than 50 v$" : FsaEarningsEstimate.Money(v);
}
