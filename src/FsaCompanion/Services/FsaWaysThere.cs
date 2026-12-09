namespace FsaCompanion.Services;

/// <summary>
/// "How do I get to this airport?" (Find a flight with From left empty): the airline's free aircraft that have
/// the range to fly there from where they are parked, one line per type per airport, so the pilot can choose where
/// to start from. The airport asked about first (the one in From, else where the pilot is), then the airports
/// nearest it. Pure.
/// </summary>
public static class FsaWaysThere
{
    /// <param name="Airport">Where the aircraft are parked.</param>
    /// <param name="Sample">One of them (for the type's name).</param>
    /// <param name="Count">How many free aircraft of this type are parked there.</param>
    /// <param name="TripNm">From there to the destination.</param>
    /// <param name="AwayNm">From the pilot to there; 0 when it is the pilot's airport, null when the pilot's position is not known.</param>
    public sealed record Option(string Airport, FsaAircraft Sample, int Count, double TripNm, double? AwayNm);

    public const int MaxOptions = 80;

    public static List<Option> Aircraft(IEnumerable<FsaAircraft> fleet, Func<string, (double lat, double lon)?> position, string destination, string pilotAt)
    {
        var options = new List<Option>();
        if (position(destination) is not { } dest) return options;
        var me = pilotAt.Length > 0 ? position(pilotAt) : null;
        // the training fleet flies training flights only (FsaTraining.FitsFlight): never a way there
        foreach (var group in fleet.Where(a => a.FreeForBooking && !FsaTraining.InTrainingFleet(a) && a.Location.Length > 0 && !Same(a.Location, destination))
                     .GroupBy(a => (Airport: a.Location.ToUpperInvariant(), Type: a.Icao.ToUpperInvariant())))
        {
            if (position(group.Key.Airport) is not { } at) continue;
            double trip = Nm(at, dest);
            if (!FsaAircraftRange.CanFly(group.Key.Type, trip)) continue;
            // a light aircraft of a type the table does not know (the general aviation fleet): a short hop only
            if (FsaAircraftRange.Of(group.Key.Type) == null && FsaRoster.IsGeneralAviation(group.First()) && trip > 500) continue;
            double? away = Same(group.Key.Airport, pilotAt) ? 0 : me is { } m ? Nm(m, at) : null;
            options.Add(new Option(group.Key.Airport, group.First(), group.Count(), trip, away));
        }
        return options.OrderBy(o => o.AwayNm ?? double.MaxValue).ThenBy(o => o.TripNm).ThenBy(o => o.Sample.Icao, StringComparer.Ordinal)
            .Take(MaxOptions).ToList();
    }

    /// <summary>"Boeing 737-800 at Dublin, EIDW: 1,250 nautical miles to EFRO. 3 free. 420 nautical miles from you."</summary>
    /// <param name="near">The airport the distances are measured from when it is not where the pilot is (the one in
    /// From): "At EGNX." and "40 nautical miles from EGNX." Null for the pilot's own airport.</param>
    public static string Line(Option o, string typeName, string airportLabel, string destination, string? near = null) =>
        (FormattableString.Invariant($"{typeName} at {airportLabel}: {o.TripNm:N0} nautical miles to {destination}. {o.Count} free. ") +
        o.AwayNm switch
        {
            0 => near != null ? $"At {near}." : "You are there.",
            double nm => FormattableString.Invariant($"{nm:N0} nautical miles from {near ?? "you"}."),
            _ => "",
        }).TrimEnd();

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    private static double Nm((double lat, double lon) a, (double lat, double lon) b) => FlightDebrief.Metres(a.lat, a.lon, b.lat, b.lon) / 1852;
}
