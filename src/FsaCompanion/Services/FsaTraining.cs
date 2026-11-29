namespace FsaCompanion.Services;

/// <summary>One training flight a new pilot can start with, and the aircraft to fly it in when one is waiting.</summary>
public sealed record TrainingChoice(FsaRoute Route, FsaAircraft? Aircraft, bool AtPilotAirport);

/// <summary>
/// Pure: the welcome a pilot sees the first time they sign in with no flights on record. BVI's policy: "New pilots
/// fly two training flights at the set locations. You need a 100 percent rating on both to be promoted." The set
/// locations are the schedule's TRAINING flights (the route list's flight type 1 — measured 2026-11-29: BVI0103
/// Heathrow to Frankfurt, BVI0104 Frankfurt to Heathrow, BVI1572 Dallas Fort Worth to Atlanta), read from the
/// schedule so the app follows when the airline changes them; the aircraft are the training fleet's jets
/// (Heathrow's 737-800 N0245PG that day), else any free aircraft of an allowed type at the departure.
/// </summary>
public static class FsaTraining
{
    /// <summary>The training flights, those with an aircraft waiting first (a training-fleet jet before any other),
    /// then those from the pilot's own airport.</summary>
    public static List<TrainingChoice> Choices(IReadOnlyList<FsaRoute> routes, IReadOnlyList<FsaAircraft> fleet, string pilotLocation)
    {
        var free = fleet.Where(a => a.FreeForBooking && a.Condition >= FsaFlyNext.MinCondition).ToList();
        return routes.Where(r => r.FlightType == 1 && r.State == 0)
            .Select(r =>
            {
                var here = free.Where(a => a.Location.Equals(r.Dep, StringComparison.OrdinalIgnoreCase) && FsaFlyNext.Allowed(r, a)).ToList();
                var ac = here.Where(FsaFlyNext.TrainingJet).OrderByDescending(a => a.Condition).FirstOrDefault()
                         ?? here.Where(a => FsaAircraftRange.Of(a.Icao) is >= 1300).OrderByDescending(a => a.Condition).FirstOrDefault();
                return new TrainingChoice(r, ac, r.Dep.Equals(pilotLocation, StringComparison.OrdinalIgnoreCase));
            })
            .OrderByDescending(c => c.Aircraft != null && FsaFlyNext.TrainingJet(c.Aircraft))
            .ThenByDescending(c => c.Aircraft != null)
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
            "New pilots fly two training flights and need a 100 percent rating on both to be promoted.",
            "Finishing them means you have read the airline's policy, so read it first: the Read the policy button opens it.",
        };
        l.Add(trainingFlights == 0
            ? "The airline's schedule has no training flights at the moment. Ask in the airline's groups which flights to fly."
            : $"The airline's training flights are listed below. Pick one and press Start training: FSA Companion moves you there from {pilotLocation} if you are not there already (telling you the cost first), lets you choose the aircraft, books the flight and offers to plan it in SimBrief.");
        l.Add("To land a 100 percent flight: no penalties, a landing under 800 feet per minute, and follow the checks after landing that the policy describes. FSA Companion warns you before most penalties as you fly.");
        return l;
    }

    /// <summary>One training flight as a list line.</summary>
    public static string Describe(TrainingChoice c, Func<string, string>? airportName = null)
    {
        string Name(string icao) => airportName?.Invoke(icao) is { Length: > 0 } n && !n.Equals(icao, StringComparison.OrdinalIgnoreCase) ? $"{n} ({icao})" : icao;
        string aircraft = c.Aircraft == null
            ? "no training aircraft is waiting there now; the aircraft list shows what can fly it"
            : $"{c.Aircraft.Registration}, {FsaLiveTracker.ShortTypeName(c.Aircraft.Icao)}{(FsaFlyNext.TrainingJet(c.Aircraft) ? " from the training fleet" : "")}, is waiting there";
        string where = c.AtPilotAirport ? "It leaves from where you are." : "You would move there first.";
        return $"{c.Route.Number}, {Name(c.Route.Dep)} to {Name(c.Route.Arr)}: {aircraft}. {where}";
    }
}
