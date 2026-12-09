namespace FsaCompanion.Services;

/// <summary>Where a pilot stands in training: training flights flown, how many at 100 percent, the last one.</summary>
public sealed record TrainingProgress(bool NeedsTraining, int Flown, int Passed, FsaAirlineFlight? LastTraining, bool JustCompleted)
{
    public const int Required = 2;
    public int ToGo => Math.Max(0, Required - Passed);
}

/// <summary>One training flight a new pilot can start with, and the training aircraft waiting at its departure.</summary>
public sealed record TrainingChoice(FsaRoute Route, IReadOnlyList<FsaAircraft> Waiting, bool AtPilotAirport)
{
    /// <summary>The one to suggest: a jet first, then the best condition; null when none is waiting.</summary>
    public FsaAircraft? Aircraft => Waiting.FirstOrDefault();
}

/// <summary>
/// Pure: the welcome a pilot sees the first time they sign in with no flights on record. BVI's policy: "New pilots
/// fly two training flights at the set locations. You need a 100 percent rating on both to be promoted." The set
/// locations are the schedule's TRAINING flights (the route list's flight type 1), read from the schedule so the app
/// follows when the airline changes them — set 2026-11-29 to BVI0103 Heathrow to Frankfurt, BVI0104 back, BVI0124
/// Atlanta to Miami and BVI0123 back. They are flown in any aircraft of the airline's training fleet (his rule, the
/// same day), so only those are offered: the ones free to book at the departure, jets before the Mooneys.
/// </summary>
public static class FsaTraining
{
    /// <summary>An aircraft of the airline's training fleet (by the fleet's name).</summary>
    public static bool InTrainingFleet(FsaAircraft a) => a.FleetName.Contains("training", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether an aircraft may fly a flight: the training fleet flies training flights only, and a training flight is
    /// flown only in the training fleet (his rule, 2026-12-09: RA-ELL, a training A320, was offered for EGLL-EDDM).
    /// </summary>
    public static bool FitsFlight(FsaAircraft a, bool trainingFlight) => trainingFlight == InTrainingFleet(a);

    /// <summary>A training flight: the schedule's flight type 1.</summary>
    public static bool IsTrainingRoute(FsaRoute r) => r.FlightType == 1;

    /// <summary>
    /// Whether a bookable aircraft is in the training fleet, from whatever names its fleet: the fleet list's row for
    /// the same aircraft (<paramref name="fromFleetList"/>), else its own fleet name or fleet id. Null when nothing
    /// says (no row, no name, no known fleet id) — never guessed as "not training".
    /// </summary>
    public static bool? IsTrainingAircraft(FsaAircraft bookable, FsaAircraft? fromFleetList, IReadOnlyDictionary<int, string> fleetNames)
    {
        foreach (var a in fromFleetList is null ? new[] { bookable } : new[] { fromFleetList, bookable })
        {
            if (a.FleetName.Length > 0) return InTrainingFleet(a);
            if (a.FleetId > 0 && fleetNames.TryGetValue(a.FleetId, out var n)) return n.Contains("training", StringComparison.OrdinalIgnoreCase);
        }
        return null;
    }

    /// <summary>
    /// Where the pilot stands. Still in training while every flight on record is a training flight (by its two
    /// airports, and by its flight number when the logbook row has one: a charter flown between the same two
    /// airports is not a training flight and must not count towards passing) and fewer than <see cref="TrainingProgress.Required"/> of them scored 100 percent — a pilot with
    /// other flights has been promoted already. <see cref="TrainingProgress.JustCompleted"/> is true when the latest
    /// flight is the training flight that made it.
    /// </summary>
    public static TrainingProgress Progress(IReadOnlyList<FsaAirlineFlight> history, IReadOnlyList<FsaRoute> routes, bool? traineeRank = null)
    {
        // the rank is the airline's own say (his rule, 2026-11-29): above the training rank, training is over
        if (traineeRank == false) return new TrainingProgress(false, 0, 0, null, false);
        // each training pair, with the flight numbers the schedule gives it
        var numbers = routes.Where(r => r.FlightType == 1).GroupBy(r => Key(r.Dep, r.Arr))
            .ToDictionary(g => g.Key, g => g.Select(r => r.Number).ToList());
        bool IsTraining(FsaAirlineFlight f) => numbers.TryGetValue(Key(f.Dep, f.Arr), out var known)
                                               && (string.IsNullOrWhiteSpace(f.Number) || known.Any(n => SameNumber(n, f.Number)));
        var ordered = history.OrderByDescending(f => f.When).ToList();
        var training = ordered.Where(IsTraining).ToList();
        int passed = training.Count(f => f.Rating >= 100);
        // with the training rank known, other flights (a charter) do not mean promoted; without it, they do
        bool onlyTraining = traineeRank == true || training.Count == ordered.Count;
        var latest = ordered.FirstOrDefault();
        bool justCompleted = onlyTraining && passed >= TrainingProgress.Required && latest != null
                             && IsTraining(latest) && latest.Rating >= 100
                             && training.Skip(1).Count(f => f.Rating >= 100) == TrainingProgress.Required - 1;
        return new TrainingProgress(ordered.Count == 0 || (onlyTraining && passed < TrainingProgress.Required),
            training.Count, passed, training.FirstOrDefault(), justCompleted);
    }

    private static string Key(string dep, string arr) => dep.ToUpperInvariant() + ">" + arr.ToUpperInvariant();

    /// <summary>Whether a logbook row's flight number is the schedule's: the same letters and digits, whatever the
    /// case, spaces or dashes ("BVI0103", "bvi 0103"); or the same number where one of them has no airline letters
    /// ("0103" or "103" for "BVI0103"). Pure.</summary>
    internal static bool SameNumber(string scheduled, string flown)
    {
        static string Norm(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        static string Digits(string s) => new string(s.Where(char.IsDigit).ToArray()).TrimStart('0');
        string a = Norm(scheduled), b = Norm(flown);
        if (a.Length == 0 || b.Length == 0) return false;
        if (a == b) return true;
        bool bare = !a.Any(char.IsLetter) || !b.Any(char.IsLetter);
        return bare && Digits(a).Length > 0 && Digits(a) == Digits(b);
    }

    /// <summary>The training flights: the way back from the last training flight first (its return), then those
    /// with a training aircraft waiting, then those from the pilot's own airport, then by flight number.</summary>
    public static List<TrainingChoice> Choices(IReadOnlyList<FsaRoute> routes, IReadOnlyList<FsaAircraft> fleet, string pilotLocation,
        FsaAirlineFlight? lastTraining = null)
    {
        var training = fleet.Where(a => InTrainingFleet(a) && a.FreeForBooking && a.Condition >= FsaFlyNext.MinCondition).ToList();
        return routes.Where(r => r.FlightType == 1 && r.State == 0)
            .Select(r => new TrainingChoice(r,
                training.Where(a => a.Location.Equals(r.Dep, StringComparison.OrdinalIgnoreCase) && FsaFlyNext.Allowed(r, a))
                    .OrderByDescending(a => FsaAircraftRange.Of(a.Icao) is >= 1300).ThenByDescending(a => a.Condition).ToList(),
                r.Dep.Equals(pilotLocation, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(c => lastTraining != null && c.Route.Dep.Equals(lastTraining.Arr, StringComparison.OrdinalIgnoreCase)
                                    && c.Route.Arr.Equals(lastTraining.Dep, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(c => c.Waiting.Count > 0)
            .ThenByDescending(c => c.AtPilotAirport)
            .ThenBy(c => c.Route.Number, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>The lines for a pilot part-way through training: how it went and what is next.</summary>
    public static List<string> Continue(string firstName, TrainingProgress p, TrainingChoice? next, Func<string, string>? airportName = null)
    {
        string Name(string icao) => airportName?.Invoke(icao) is { Length: > 0 } n ? n : icao;
        var l = new List<string>();
        if (p.LastTraining is { } last)
            l.Add(last.Rating >= 100
                ? $"Well done, {firstName}: {last.Number}, {Name(last.Dep)} to {Name(last.Arr)}, scored 100 percent. {(p.ToGo == 1 ? "One training flight to go." : $"{p.ToGo} training flights to go.")}"
                : $"{last.Number}, {Name(last.Dep)} to {Name(last.Arr)}, scored {last.Rating:0.#} percent. Training needs 100 percent, so it does not count; fly another. {(p.ToGo == 1 ? "One training flight at 100 percent to go." : $"{p.ToGo} training flights at 100 percent to go.")}");
        if (next != null && p.LastTraining is { } lt && next.Route.Dep.Equals(lt.Arr, StringComparison.OrdinalIgnoreCase) && next.Route.Arr.Equals(lt.Dep, StringComparison.OrdinalIgnoreCase))
            l.Add($"Next, the way back: {next.Route.Number}, {Name(next.Route.Dep)} to {Name(next.Route.Arr)}, is first in the list below." +
                  (next.Waiting.Count > 0 ? $" {next.Waiting[0].Registration} is waiting there." : " No training aircraft is free there right now, so pick another below."));
        l.Add("Pick a training flight below and press Start training: FSA Companion moves you there if you are not already (telling you the cost first), lets you choose one of the training aircraft waiting there, books it and offers SimBrief.");
        return l;
    }

    /// <summary>The congratulations when the training flight that completes training comes in.</summary>
    public static string Congratulations(string firstName, string airline) =>
        $"Congratulations, {firstName}! That is your second training flight at 100 percent: you have completed {airline}'s training in FSA Companion. " +
        "Please ask a manager to confirm your training is complete, so they can promote you on FS Airlines. Meanwhile the whole schedule is open to you here, and Flight suggestions is a good place to start.";

    /// <summary>
    /// Whether a rank is the airline's training rank: its number or name matches a rank whose name or short name says
    /// training (BVI's is "pilot school", short "trainee"). Null when the rank is not known.
    /// </summary>
    public static bool? IsTraineeRank(int rankId, string rankText, IReadOnlyDictionary<int, string>? rankNames)
    {
        static bool Training(string s) => s.Contains("school", StringComparison.OrdinalIgnoreCase) || s.Contains("trainee", StringComparison.OrdinalIgnoreCase)
                                          || s.Contains("training", StringComparison.OrdinalIgnoreCase);
        if (rankId > 0 && rankNames != null && rankNames.TryGetValue(rankId, out var name) && name.Length > 0) return Training(name);
        if (rankText.Trim().Length > 0)
        {
            if (rankNames != null && int.TryParse(rankText.Trim(), out int id) && rankNames.TryGetValue(id, out var byId)) return Training(byId);
            return Training(rankText);
        }
        return null;
    }

    /// <summary>The welcome's opening lines.</summary>
    public static List<string> Intro(string firstName, string airline, int trainingFlights, string pilotLocation)
    {
        var l = new List<string>
        {
            $"Welcome to {airline}, {firstName}!",
            "You have not flown a flight with FS Airlines yet, so you start with training.",
            "New pilots fly two training flights and need a 100 percent rating on both to be promoted. They are flown in the airline's training aircraft.",
            "Finishing them means you have read the airline's policy, so read it first: the Read the policy button opens it.",
        };
        l.Add(trainingFlights == 0
            ? "The airline's schedule has no training flights at the moment. Ask in the airline's groups which flights to fly."
            : $"The airline's training flights are listed below. Pick one and press Start training: FSA Companion moves you there from {pilotLocation} if you are not there already (telling you the cost first), lets you choose one of the training aircraft waiting there, books the flight and offers to plan it in SimBrief.");
        l.Add("To land a 100 percent flight: no penalties, a landing under 800 feet per minute, and follow the checks after landing that the policy describes. FSA Companion warns you before most penalties as you fly.");
        return l;
    }

    /// <summary>One training flight as a list line.</summary>
    public static string Describe(TrainingChoice c, Func<string, string>? airportName = null)
    {
        string Name(string icao) => airportName?.Invoke(icao) is { Length: > 0 } n && !n.Equals(icao, StringComparison.OrdinalIgnoreCase) ? $"{n} ({icao})" : icao;
        string Ac(FsaAircraft a) => $"{a.Registration} ({FsaLiveTracker.ShortTypeName(a.Icao)})";
        string waiting = c.Waiting.Count switch
        {
            0 => "no training aircraft is free there right now",
            1 => $"training aircraft {Ac(c.Waiting[0])} is waiting there",
            _ => $"training aircraft waiting there: {FsaCompetition.Names(c.Waiting.Select(Ac).ToList())}",
        };
        string where = c.AtPilotAirport ? "It leaves from where you are." : "You would move there first.";
        return $"{c.Route.Number}, {Name(c.Route.Dep)} to {Name(c.Route.Arr)}: {waiting}. {where}";
    }
}
