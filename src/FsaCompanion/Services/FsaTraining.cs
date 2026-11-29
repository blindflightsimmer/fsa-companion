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
    /// Where the pilot stands. Still in training while every flight on record is a training flight (by its two
    /// airports) and fewer than <see cref="TrainingProgress.Required"/> of them scored 100 percent — a pilot with
    /// other flights has been promoted already. <see cref="TrainingProgress.JustCompleted"/> is true when the latest
    /// flight is the training flight that made it.
    /// </summary>
    public static TrainingProgress Progress(IReadOnlyList<FsaAirlineFlight> history, IReadOnlyList<FsaRoute> routes)
    {
        var keys = new HashSet<string>(routes.Where(r => r.FlightType == 1).Select(r => Key(r.Dep, r.Arr)));
        var ordered = history.OrderByDescending(f => f.When).ToList();
        var training = ordered.Where(f => keys.Contains(Key(f.Dep, f.Arr))).ToList();
        int passed = training.Count(f => f.Rating >= 100);
        bool onlyTraining = training.Count == ordered.Count;
        var latest = ordered.FirstOrDefault();
        bool justCompleted = onlyTraining && passed >= TrainingProgress.Required && latest != null
                             && keys.Contains(Key(latest.Dep, latest.Arr)) && latest.Rating >= 100
                             && training.Skip(1).Count(f => f.Rating >= 100) == TrainingProgress.Required - 1;
        return new TrainingProgress(ordered.Count == 0 || (onlyTraining && passed < TrainingProgress.Required),
            training.Count, passed, training.FirstOrDefault(), justCompleted);
    }

    private static string Key(string dep, string arr) => dep.ToUpperInvariant() + ">" + arr.ToUpperInvariant();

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
        $"Congratulations, {firstName}! That is your second training flight at 100 percent: you have met {airline}'s training requirement. " +
        "The airline's staff will promote you on FS Airlines; after that the whole schedule is yours, and Where to fly next is a good place to start.";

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
