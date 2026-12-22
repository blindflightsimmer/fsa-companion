using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>
/// Pure: the pilot's whole record as a list to browse by year and month (the Logbook's All flights window). Works on
/// the flights already read for the passport and the challenges, so it asks FS Airlines for nothing. Dates are the
/// pilot's local ones, as in the Logbook's recent flights.
/// </summary>
public static class FsaFlightHistory
{
    /// <summary>The years flown in, newest first, each with its number of flights.</summary>
    public static List<(int year, int flights)> Years(IEnumerable<FsaAirlineFlight> history) =>
        Dated(history).GroupBy(x => x.at.Year).OrderByDescending(g => g.Key).Select(g => (g.Key, g.Count())).ToList();

    /// <summary>The months of a year flown in, January first, each with its number of flights.</summary>
    public static List<(int month, int flights)> Months(IEnumerable<FsaAirlineFlight> history, int year) =>
        Dated(history).Where(x => x.at.Year == year).GroupBy(x => x.at.Month).OrderBy(g => g.Key).Select(g => (g.Key, g.Count())).ToList();

    /// <summary>The flights of a year, or of one month of it (null: the whole year), newest first.</summary>
    public static List<FsaAirlineFlight> In(IEnumerable<FsaAirlineFlight> history, int year, int? month) =>
        Dated(history).Where(x => x.at.Year == year && (month == null || x.at.Month == month))
            .OrderByDescending(x => x.at).ThenByDescending(x => x.flight.Id).Select(x => x.flight).ToList();

    /// <summary>"31 December: CHARTER, Cologne (EDDK) to Dublin (EIDW), 737-700, 1.5 hours, touchdown 235 feet per
    /// minute, rating 100 percent". The year is left out: it is the one chosen above the list.</summary>
    public static string Line(FsaAirlineFlight f, Func<string, string> airportName, Func<string, string> typeName)
    {
        string day = f.When is DateTime t ? t.ToLocalTime().ToString("d MMMM", CultureInfo.InvariantCulture) + ": " : "";
        string planned = f.PlannedArr.Length > 0 && !f.PlannedArr.Equals(f.Arr, StringComparison.OrdinalIgnoreCase)
            ? $" (planned {airportName(f.PlannedArr)})" : "";
        string type = f.AircraftType.Length > 0 ? ", " + typeName(f.AircraftType) : "";
        // older reports have no touchdown: FS Airlines gives 0
        string touchdown = f.LandingVs != 0 ? $", touchdown {Math.Abs(f.LandingVs)} feet per minute" : "";
        return FormattableString.Invariant(
            $"{day}{f.Number}, {airportName(f.Dep)} to {airportName(f.Arr)}{planned}{type}, {f.Hours:0.0} hours{touchdown}, rating {f.Rating:0.#} percent");
    }

    public static string Count(int flights) => flights == 1 ? "1 flight" : FormattableString.Invariant($"{flights} flights");

    private static IEnumerable<(FsaAirlineFlight flight, DateTime at)> Dated(IEnumerable<FsaAirlineFlight> history) =>
        history.Where(f => f.When != null).Select(f => (f, f.When!.Value.ToLocalTime()));
}
