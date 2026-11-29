namespace FsaCompanion.Services;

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

    /// <summary>The training flights: those with a training aircraft waiting first, then those from the pilot's own
    /// airport, then by flight number.</summary>
    public static List<TrainingChoice> Choices(IReadOnlyList<FsaRoute> routes, IReadOnlyList<FsaAircraft> fleet, string pilotLocation)
    {
        var training = fleet.Where(a => InTrainingFleet(a) && a.FreeForBooking && a.Condition >= FsaFlyNext.MinCondition).ToList();
        return routes.Where(r => r.FlightType == 1 && r.State == 0)
            .Select(r => new TrainingChoice(r,
                training.Where(a => a.Location.Equals(r.Dep, StringComparison.OrdinalIgnoreCase) && FsaFlyNext.Allowed(r, a))
                    .OrderByDescending(a => FsaAircraftRange.Of(a.Icao) is >= 1300).ThenByDescending(a => a.Condition).ToList(),
                r.Dep.Equals(pilotLocation, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(c => c.Waiting.Count > 0)
            .ThenByDescending(c => c.AtPilotAirport)
            .ThenBy(c => c.Route.Number, StringComparer.Ordinal)
            .ToList();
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
