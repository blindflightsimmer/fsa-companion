namespace FsaCompanion.Services;

/// <summary>A signed-in FSAirlines pilot (<c>pilotLogin</c>).</summary>
public sealed record FsaPilot(string Token, int PilotId, string Name, string Surname, string Rank, string Location,
    double Budget, int VaId, string WeightUnit);

/// <summary>A route of the airline (<c>getRouteList</c> / <c>getBookableRoutes</c>).</summary>
public sealed record FsaRoute(int Id, string Number, string Dep, string DepCountry, string Arr, string ArrCountry,
    int DepTime, int ArrTime, double SimRate, string Days, double Price, int FlightType, int AircraftId, string AircraftTypes)
{
    /// <summary>The route list's "state": 0 is free for booking (the website's green dot); otherwise someone has it.</summary>
    public int State { get; init; }

    /// <summary>The schedule's times could not be right and these are estimated from the distance (FsaScheduleTimes).</summary>
    public bool TimesEstimated { get; init; }

    /// <summary>The arrival the schedule itself gives, when <see cref="TimesEstimated"/> replaced it.</summary>
    public int ScheduledArrTime { get; init; } = -1;

    /// <summary>Block time in minutes from the HHMM times (wrapping midnight); 0 when unknown.</summary>
    public int DurationMinutes
    {
        get
        {
            if (DepTime < 0 || ArrTime < 0) return 0;
            int d = DepTime / 100 * 60 + DepTime % 100, a = ArrTime / 100 * 60 + ArrTime % 100;
            int m = a - d;
            if (m <= 0) m += 24 * 60;
            return m;
        }
    }
}

/// <summary>
/// getBookableRoutes answers with less than getRouteList: no countries, no operating days and no aircraft types
/// (measured 2026-11-28: number, dep, arr, deptime, arrtime, id, state, simrate, flighttype, training, price, list,
/// ac_id). Without them the Destination country list was empty and "Operating today" let every flight through.
/// </summary>
public static class FsaRouteDetails
{
    /// <summary>Each bookable route with the details the full route list carries for it (matched by route id),
    /// keeping its own values where it has them. A route the full list lacks is kept as it is.</summary>
    public static List<FsaRoute> FillFrom(IEnumerable<FsaRoute> bookable, IEnumerable<FsaRoute>? all)
    {
        var byId = all?.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First()) ?? new Dictionary<int, FsaRoute>();
        return bookable.Select(b => byId.TryGetValue(b.Id, out var full)
            ? b with
            {
                DepCountry = b.DepCountry.Length > 0 ? b.DepCountry : full.DepCountry,
                ArrCountry = b.ArrCountry.Length > 0 ? b.ArrCountry : full.ArrCountry,
                Days = b.Days.Length > 0 ? b.Days : full.Days,
                AircraftTypes = b.AircraftTypes.Length > 0 ? b.AircraftTypes : full.AircraftTypes,
            }
            : b).ToList();
    }
}

/// <summary>An aircraft of the airline (<c>getAircraftList</c> / <c>getBookableAircraft</c>).</summary>
public sealed record FsaAircraft(int Id, string Icao, string Registration, string Name, string Location,
    double Condition, int FleetId, double FuelKg, int Status, DateTime? LastMaintenance, int TypeId = 0)
{
    // from the website's aircraft export (FsaAircraftCsv), which says more than the API's list
    /// <summary>The fleet's name ("training fleet"); empty when not known.</summary>
    public string FleetName { get; init; } = "";
    /// <summary>"Free For Booking", "Booked", "Mothballed", "Being Sold", "Transfer In Progress"; empty when not known.</summary>
    public string StatusText { get; init; } = "";
    /// <summary>When it last flew (UTC); null when never or not known.</summary>
    public DateTime? LastFlightUtc { get; init; }
    public string Manufacturer { get; init; } = "";
    public string TypeName { get; init; } = "";
    /// <summary>The export's "total flights" and "total hours" for the aircraft; 0 when not known (the API's list has neither).</summary>
    public int TotalFlights { get; init; }
    public double TotalHours { get; init; }
    /// <summary>The export's "leased from"; empty when owned or not known.</summary>
    public string LeasedFrom { get; init; } = "";

    /// <summary>Free to book: the export's words where they are known, else the API's status number (0 is free).</summary>
    public bool FreeForBooking => StatusText.Length > 0 ? StatusText.Equals("Free For Booking", StringComparison.OrdinalIgnoreCase) : Status == 0;

    /// <summary>
    /// The API's "status" number in the export's words. Measured 2026-11-29 by matching one getAircraftList against the
    /// website export, aircraft by aircraft (274 of 274 agreed): 0 Free For Booking, 2 Being Sold, 3 Booked,
    /// 6 Transfer In Progress, 8 Mothballed. Any other number is said as it is.
    /// </summary>
    public static string StatusWords(int status) => status switch
    {
        0 => "Free For Booking",
        2 => "Being Sold",
        3 => "Booked",
        6 => "Transfer In Progress",
        8 => "Mothballed",
        _ => $"status {status}",
    };
}

/// <summary>An FS Airlines aircraft TYPE (its "acdb" database entry): the exact variant, e.g. "A350-900ULR" for
/// the A359s BVI flies — the ICAO code alone cannot tell a 747-400 from a 747-400F.</summary>
public sealed record FsaAircraftType(int Id, string Manufacturer, string Type, int Passengers);

public sealed record FsaFleet(int Id, string Name);

/// <summary>The pilot's booked flight, with its route when it could be found.</summary>
public sealed record FsaBookedFlight(string Number, string Dep, string Arr, int Passengers, int PaxEconomy, int PaxBusiness,
    int PaxFirst, double CargoKg, int AircraftId, FsaRoute? Route, FsaAircraft? Aircraft, string? InProgressState = null)
{
    /// <summary>A charter has the literal number "CHARTER" and no route.</summary>
    public bool IsCharter => Number.Equals("CHARTER", StringComparison.OrdinalIgnoreCase);
    public string Title => IsCharter ? "Charter flight" : $"Flight {Number}";
}

/// <summary>One line of <c>getFlightReports</c>.</summary>
public sealed record FsaReportSummary(int Id, string Number, string Dep, string Arr, string PlannedArr, DateTime? When,
    string AircraftType, double Rating, double Hours, int Passengers, double Distance);

/// <summary><c>getReportDetail</c>, the fields a pilot reads.</summary>
public sealed record FsaReportDetail(int Id, string Number, string Dep, string Arr, string PlannedArr, double Rating,
    IReadOnlyList<string> RatingReasons, double Hours, double Distance, int Passengers, double CargoKg, double FuelUsed,
    double Salary, double Profit, double SimRate, int? LandingVs, string Comment, bool Cheat,
    IReadOnlyList<(string label, string value)> Extra);

/// <summary>The outcome of one API call: the server's status word plus the data when it succeeded.</summary>
public sealed record FsaResult<T>(string Status, T? Data, string? Error = null)
{
    public bool Ok => Status == "SUCCESS" && Error == null;

    /// <summary>What to tell the pilot when it failed, in their words.</summary>
    public string Explain() => Error ?? Status switch
    {
        "INVALID" or "INVALID API KEY" => "FS Airlines refused the airline's key",
        "NOT FOUND" => "FS Airlines found nothing",
        "FLIGHT BOOKED" => "You already have a flight booked",
        "GROUNDED" => "That aircraft is grounded",
        "SUSPENDED" => "Your FS Airlines account is suspended",
        "VA INACTIVE" => "The airline is inactive",
        "INSUFFICIENT FUNDS" => "You do not have enough money",
        _ when Status.Contains("LIMIT", StringComparison.OrdinalIgnoreCase) =>
            "FSA Companion's shared FS Airlines allowance is used up for now; it tries again by itself later",
        "LOGIN" or "NO TOKEN" or "INVALID TOKEN" => "Your FS Airlines sign-in has expired",
        // a missing ("?") or unknown status word is not read out raw: the log has it (FsaApiClient logs every status)
        _ => "FS Airlines gave an answer FSA Companion did not understand",
    };
}
