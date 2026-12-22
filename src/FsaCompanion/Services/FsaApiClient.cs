using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>
/// FSAirlines' official "XML-Interface v2" (https://wiki.fsairlines.net/index.php/XML-Interface-v2), JSON mode:
/// <c>va_interface2.php?function=X&amp;va_id=..&amp;apikey=..&amp;format=json</c> answering
/// <c>{"status": "...", "data": [...]}</c>. A key works ONLY for the airline that created it (measured: BVI's key
/// against va_id 7 answers "INVALID API KEY"). <c>pilotLogin</c> is a POST of user + password and returns the token
/// every pilot action (book, cancel, transfer, bookable routes/aircraft) takes. Booking calls do not count against
/// the airline's rate limit; everything else does, so lists are cached (<see cref="FsAirlinesService"/>).
/// The key and password are never logged.
/// </summary>
public sealed class FsaApiClient
{
    private const string Endpoint = "https://www.fsairlines.net/va_interface2.php";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };

    /// <summary>The status an HTTP 429 is reported as: a rate limit to <see cref="FsaCallGate.IsRateLimit"/>.</summary>
    public const string Http429Status = "HTTP 429 RATE LIMIT";

    private readonly Func<(int vaId, string key)> _credentials;

    /// <summary>What a filed flight changes: the booking, the profile, where the aircraft is, its packages (delivered)
    /// and what is waiting at the airports. Smaller actions forget only their part (the sets below).</summary>
    public static readonly string[] FlightState =
    {
        "getBookedFlights", "getActiveFlights", "getPilotStatus", "getPilotData", "getAircraftList", "getAircraftPackages", "getAirportPackageSummary",
    };

    /// <summary>What pressing Fly! changes: the booking moves to the active flights.</summary>
    public static readonly string[] BookingState = { "getBookedFlights", "getActiveFlights", "getPilotStatus" };

    /// <summary>What booking or cancelling changes: the booking, and the pilot's budget (a cancelling fine).</summary>
    public static readonly string[] BookingAndBudget = { "getBookedFlights", "getActiveFlights", "getPilotStatus", "getPilotData" };

    /// <summary>
    /// A booking was made or cancelled (or may have been: no answer): the booking answers are forgotten, and so is
    /// the kept fleet list, where the aircraft's "Booked" state changes too. A pilot's own booking never shows on the
    /// Flight Monitor, so nothing else would tell the Fleet tab. No call is made here; the list is read again only
    /// when next needed. <see cref="BookingChanged"/> lets the service mark the fleet changed.
    /// </summary>
    public void ForgetAfterBooking()
    {
        Gate.Forget(BookingAndBudget);
        Gate.Forget("getAircraftList");
        BookingChanged?.Invoke();
    }

    public event Action? BookingChanged;

    /// <summary>What loading packages changes: what the aircraft carries, what is left here, the booked load.</summary>
    public static readonly string[] PackageState = { "getAircraftPackages", "getAirportPackageSummary", "getBookedFlights", "getActiveFlights" };

    /// <summary>
    /// After a flight is filed: the pilot's flights at the top of the airline's log that the kept history does not
    /// have yet are added to it, so the whole history is not fetched again (5,000 flights) for one new flight.
    /// Needs both lists kept; does nothing otherwise (the history is then fetched when next needed).
    /// </summary>
    public void MergeNewPilotFlights(int pilotId)
    {
        var mine = new Dictionary<string, string> { ["pilot_id"] = Num(pilotId) };
        string? hist = Gate.Peek("getFlightReports", mine), log = Gate.Peek("getFlightReports", new Dictionary<string, string>());
        if (hist == null || log == null) return;
        // a pilot with no flights yet is kept as NOT FOUND (no list at all): their first flight starts the list
        if (hist.Trim() == "null") hist = "[]";
        try
        {
            using var h = JsonDocument.Parse(hist);
            using var l = JsonDocument.Parse(log);
            if (h.RootElement.ValueKind != JsonValueKind.Array || l.RootElement.ValueKind != JsonValueKind.Array) return;
            var known = h.RootElement.EnumerateArray().Select(r => I(r, "id")).ToHashSet();
            var added = new List<string>();
            foreach (var r in l.RootElement.EnumerateArray().Where(r => I(r, "pilot_id") == pilotId))
            {
                if (known.Contains(I(r, "id"))) break;   // newest first: everything after this is already there
                added.Add(r.GetRawText());
            }
            if (added.Count == 0) return;
            string merged = "[" + string.Join(",", added.Concat(h.RootElement.EnumerateArray().Select(r => r.GetRawText()))) + "]";
            Gate.ReplaceKept("getFlightReports", mine, merged, PilotHistoryCount);
            Log.Info("fsairlines", $"added {added.Count} filed flight(s) to the kept history");
        }
        catch (JsonException) { }
    }

    /// <summary>The pilot's own history kept on disk from its last answer, without asking FS Airlines; null when none is kept.</summary>
    public List<FsaAirlineFlight>? ParseKeptPilotFlights(int pilotId)
    {
        if (Gate.Peek("getFlightReports", new Dictionary<string, string> { ["pilot_id"] = Num(pilotId) }) is not { } json || json.Trim() == "null") return null;
        try
        {
            using var d = JsonDocument.Parse(json);
            return Rows(d.RootElement.Clone()).Select(AirlineFlight).ToList();
        }
        catch (JsonException) { return null; }
    }

    /// <summary>The id of the newest report kept for this pilot, without asking FS Airlines (0 when none is kept).</summary>
    public int KeptNewestReportId(int pilotId)
    {
        // the pilot's own history, or failing that their newest flight in the kept airline log
        int Newest(string? json, bool filter)
        {
            if (json == null) return 0;
            try
            {
                using var d = JsonDocument.Parse(json);
                return Rows(d.RootElement).Where(r => !filter || I(r, "pilot_id") == pilotId).Select(r => I(r, "id")).FirstOrDefault();
            }
            catch (JsonException) { return 0; }
        }
        return Math.Max(Newest(Gate.Peek("getFlightReports", new Dictionary<string, string> { ["pilot_id"] = Num(pilotId) }), false),
                        Newest(Gate.Peek("getFlightReports", new Dictionary<string, string>()), true));
    }

    /// <summary>The airline's flight log as kept (no pilot id): forgetting it alone keeps the pilot's history.</summary>
    public static readonly Dictionary<string, string> AirlineLogArgs = new();

    /// <summary>Keeps, shares and holds back calls: the developer key's daily allowance is shared by every copy.</summary>
    public FsaCallGate Gate { get; }

    /// <param name="cacheFolder">Where kept answers survive a restart; null keeps them in memory only.</param>
    public FsaApiClient(Func<(int vaId, string key)> credentials, string? cacheFolder = null)
    {
        _credentials = credentials;
        Gate = new FsaCallGate(async (f, a) =>
        {
            var (st, data, err) = await SendAsync(f, a).ConfigureAwait(false);
            return new FsaCallGate.Answer(st, data.ValueKind == JsonValueKind.Undefined ? null : data.GetRawText(), err);
        }, folder: cacheFolder);
    }

    // ---------------- transport ----------------

    /// <summary>A call through the gate (<see cref="FsaCallGate"/>); a POST (the sign-in) always goes straight out.</summary>
    private async Task<(string status, JsonElement data, string? error)> CallAsync(string function,
        IDictionary<string, string>? args = null, IDictionary<string, string>? post = null, CancellationToken ct = default)
    {
        if (post != null) return await SendAsync(function, args, post, ct).ConfigureAwait(false);
        int before = Gate.NetworkCalls;
        var a = await Gate.CallAsync(function, args ?? new Dictionary<string, string>()).ConfigureAwait(false);
        if (Gate.NetworkCalls == before) Log.Info("fsairlines", $"{function}: {a.Status} (kept)");
        JsonElement data = default;
        if (a.DataJson != null)
            try { using var d = JsonDocument.Parse(a.DataJson); data = d.RootElement.Clone(); }
            catch (JsonException) { }
        return (a.Status, data, a.Error);
    }

    private async Task<(string status, JsonElement data, string? error)> SendAsync(string function,
        IDictionary<string, string>? args = null, IDictionary<string, string>? post = null, CancellationToken ct = default)
    {
        var (vaId, key) = _credentials();
        var q = new List<string>
        {
            "function=" + Uri.EscapeDataString(function),
            "va_id=" + vaId.ToString(CultureInfo.InvariantCulture),
            "apikey=" + Uri.EscapeDataString(key),
            "format=json",
        };
        if (args != null) q.AddRange(args.Select(kv => kv.Key + "=" + Uri.EscapeDataString(kv.Value)));
        string url = Endpoint + "?" + string.Join("&", q);
        try
        {
            using var resp = post == null
                ? await Http.GetAsync(url, ct).ConfigureAwait(false)
                : await Http.PostAsync(url, new FormUrlEncodedContent(post), ct).ConfigureAwait(false);
            string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                Log.Warn("fsairlines", $"{function}: HTTP {(int)resp.StatusCode}");
                // 429 Too Many Requests is the key refused: a status the gate holds every call back on (no error
                // text, so it is explained as the JSON refusal is)
                if ((int)resp.StatusCode == 429) return (Http429Status, default, null);
                return ("HTTP", default, $"FS Airlines could not be reached (HTTP {(int)resp.StatusCode})");
            }
            using var doc = JsonDocument.Parse(body);
            string status = doc.RootElement.TryGetProperty("status", out var st) ? st.ToString() : "?";
            JsonElement data = doc.RootElement.TryGetProperty("data", out var d) ? d.Clone() : default;
            // the arguments (never the key or a pilot token) so a day's calls can be counted by what asked for them
            string shown = args == null ? "" : string.Join(" ", args.Where(kv => kv.Key != "token").Select(kv => kv.Key + "=" + kv.Value));
            Log.Info("fsairlines", $"{function}: {status}" + (shown.Length > 0 ? $" ({shown})" : ""));
            return (status, data, null);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            Log.Warn("fsairlines", $"{function}: timed out");
            return ("TIMEOUT", default, "FS Airlines did not answer in time");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            Log.Warn("fsairlines", $"{function}: {ex.GetType().Name} {ex.Message}");
            return ("ERROR", default, "FS Airlines could not be reached");
        }
    }

    private static IEnumerable<JsonElement> Rows(JsonElement data)
    {
        if (data.ValueKind == JsonValueKind.Array) foreach (var e in data.EnumerateArray()) yield return e;
        else if (data.ValueKind == JsonValueKind.Object) yield return data;
    }

    internal static string S(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return "";
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? "",
            JsonValueKind.Null or JsonValueKind.Undefined => "",
            _ => v.ToString(),
        };
    }

    internal static double D(JsonElement e, string name) =>
        double.TryParse(S(e, name), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;

    internal static int I(JsonElement e, string name) => (int)Math.Round(D(e, name));

    private static DateTime? Unix(JsonElement e, string name)
    {
        double v = D(e, name);
        return v > 100000 ? DateTimeOffset.FromUnixTimeSeconds((long)v).UtcDateTime : null;
    }

    // ---------------- parsing (internal for tests) ----------------

    internal static FsaRoute ParseRoute(JsonElement r) => new(
        I(r, "id"), S(r, "number"), S(r, "dep"), S(r, "dep_country"), S(r, "arr"), S(r, "arr_country"),
        I(r, "deptime"), I(r, "arrtime"), D(r, "simrate"), S(r, "days"), D(r, "price"), I(r, "flighttype"),
        I(r, "ac_id"), S(r, "acdb_list")) { State = I(r, "state") };

    internal static FsaAircraft ParseAircraft(JsonElement a) => new(
        I(a, "id"), S(a, "icao") is { Length: > 0 } icao ? icao : S(a, "type"), S(a, "registration"),
        S(a, "ac_name") is { Length: > 0 } n ? n : S(a, "name"), S(a, "location"), D(a, "state"), I(a, "fleet_id"),
        D(a, "fuel"), I(a, "status"), Unix(a, "last_maintenance"), I(a, "acdb_id"));

    internal static FsaReportDetail ParseReport(JsonElement r)
    {
        var reasons = SplitReasons(S(r, "ratingreasons"));
        int? vs = int.TryParse(S(r, "vs"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : null;
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "id", "number", "dep", "arr", "pln_arr", "rating", "ratingreasons", "hours", "distance", "pax", "cargo_kg",
            "fuel_used", "salary", "profit", "simrate", "vs", "comment", "cheat", "pic", "pid", "va", "va_id", "pilot_id",
            "ac_id", "route_id", "os", "interface", "simversion", "location_lat", "location_lon", "location_heading",
            "location_altitude", "comment64",
            // read below with their units and meaning, or left out: in getReportDetail "cargo" and "packages" are
            // INCOME in v$ (report 4729787: cargo 1003 = the reports list's cargo_income), the fuel_* figures are kg
            // (fuel_dep - fuel_finish = fuel_used), and ts, versions and factors mean nothing read out
            "cargo", "packages", "packages_kg", "ticket", "ticket_business", "ticket_first", "crew", "landing_fee", "bonus",
            "fuel_bought", "fuel_start", "fuel_dep", "fuel_takeoff", "fuel_land", "fuel_finish", "fuelprice",
            "pax_economy", "pax_business", "pax_first", "ts", "version", "multiplier", "ticket_factor", "flightstate",
            "deptime", "arrtime", "loc_deptime", "loc_arrtime", "flighttype", "ac_type",
        };
        var extra = new List<(string, string)>();
        bool Has(string k) => r.ValueKind == JsonValueKind.Object && r.TryGetProperty(k, out var x) && x.ValueKind is JsonValueKind.Number or JsonValueKind.String && x.ToString().Length > 0;
        string Money(string k) => D(r, k).ToString("N0", CultureInfo.InvariantCulture) + " v$";
        if (Has("ac_type")) extra.Add(("Aircraft type", S(r, "ac_type")));
        if (Has("pax_economy") && I(r, "pax_business") + I(r, "pax_first") > 0)
            extra.Add(("Passengers by class", $"economy {I(r, "pax_economy")}, business {I(r, "pax_business")}, first {I(r, "pax_first")}"));
        if (D(r, "packages_kg") > 0) extra.Add(("Packages", FsaWeight.Text(D(r, "packages_kg"))));
        var income = new List<string>();
        if (D(r, "cargo") > 0) income.Add("cargo " + Money("cargo"));
        if (D(r, "packages") > 0) income.Add("packages " + Money("packages"));
        if (D(r, "bonus") > 0) income.Add("bonus " + Money("bonus"));
        if (income.Count > 0) extra.Add(("Income", string.Join(", ", income)));
        if (Has("ticket"))
            extra.Add(("Ticket prices", "economy " + Money("ticket") + (D(r, "ticket_business") > 0 ? ", business " + Money("ticket_business") : "")
                + (D(r, "ticket_first") > 0 ? ", first " + Money("ticket_first") : "")));
        var costs = new List<string>();
        if (D(r, "crew") > 0) costs.Add("crew " + Money("crew"));
        if (D(r, "landing_fee") > 0) costs.Add("landing fee " + Money("landing_fee"));
        if (costs.Count > 0) extra.Add(("Costs", string.Join(", ", costs)));
        var fuel = new List<string>();
        foreach (var (k, w) in new[] { ("fuel_start", "at the start"), ("fuel_dep", "off blocks"), ("fuel_takeoff", "take-off"), ("fuel_land", "landing"), ("fuel_finish", "on blocks") })
            if (Has(k)) fuel.Add($"{w} {FsaWeight.Text(D(r, k))}");
        if (fuel.Count > 0) extra.Add(("Fuel on board", string.Join(", ", fuel)));
        if (D(r, "fuel_bought") > 0) extra.Add(("Fuel bought", FsaWeight.Text(D(r, "fuel_bought"))));
        if (r.ValueKind == JsonValueKind.Object)
            foreach (var p in r.EnumerateObject())
                if (!known.Contains(p.Name) && p.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number && p.Value.ToString().Length > 0)
                    extra.Add((Humanise(p.Name), p.Value.ToString()));
        string cheat = S(r, "cheat");
        return new FsaReportDetail(I(r, "id"), S(r, "number"), S(r, "dep"), S(r, "arr"), S(r, "pln_arr"), D(r, "rating"),
            reasons, D(r, "hours"), D(r, "distance"), I(r, "pax"), D(r, "cargo_kg"), D(r, "fuel_used"), D(r, "salary"),
            D(r, "profit"), D(r, "simrate"), vs, S(r, "comment"), cheat.Length > 0 && cheat != "0", extra);
    }

    /// <summary>The report's rating reasons, one per penalty/event. The server joins them with line breaks,
    /// semicolons or "|" depending on age; any of those split.</summary>
    internal static IReadOnlyList<string> SplitReasons(string raw) =>
        raw.Replace("<br>", "\n", StringComparison.OrdinalIgnoreCase).Replace("<br/>", "\n", StringComparison.OrdinalIgnoreCase)
            .Split(new[] { '\n', '\r', ';', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

    private static string Humanise(string field)
    {
        string s = field.Replace('_', ' ');
        return s.Length > 0 ? char.ToUpperInvariant(s[0]) + s[1..] : s;
    }

    // ---------------- functions ----------------

    public async Task<FsaResult<FsaPilot>> LoginAsync(string user, string password, CancellationToken ct = default)
    {
        var (st, data, err) = await CallAsync("pilotLogin", post: new Dictionary<string, string> { ["user"] = user, ["password"] = password }, ct: ct);
        var row = Rows(data).FirstOrDefault();
        if (err != null || st != "SUCCESS" || row.ValueKind != JsonValueKind.Object) return new(st, null, err);
        return new(st, new FsaPilot(S(row, "token"), I(row, "pilot_id"), S(row, "name"), S(row, "surname"), S(row, "rank"),
            S(row, "location"), D(row, "budget"), I(row, "va_id"), S(row, "weightunit")));
    }

    public async Task<FsaResult<(string location, double budget, string rank)>> GetPilotDataAsync(int pilotId, CancellationToken ct = default)
    {
        var (st, data, err) = await CallAsync("getPilotData", new Dictionary<string, string> { ["pilot_id"] = Num(pilotId) }, ct: ct);
        var row = Rows(data).FirstOrDefault();
        if (err != null || st != "SUCCESS" || row.ValueKind != JsonValueKind.Object) return new(st, default, err);
        return new(st, (S(row, "location"), D(row, "budget"), S(row, "rank")));
    }

    /// <summary>The pilot's location and budget as last read for anything else (the Logbook's career, say), and when:
    /// never asks FS Airlines. Null when nothing is kept.</summary>
    public (string location, double budget, DateTime at)? KeptPilotData(int pilotId)
    {
        var args = new Dictionary<string, string> { ["pilot_id"] = Num(pilotId) };
        if (Gate.Peek("getPilotData", args) is not { } json || Gate.KeptAt("getPilotData", args) is not { } at) return null;
        try
        {
            using var d = JsonDocument.Parse(json);
            var row = Rows(d.RootElement).FirstOrDefault();
            return row.ValueKind == JsonValueKind.Object ? (S(row, "location"), D(row, "budget"), at) : null;
        }
        catch (JsonException) { return null; }
    }

    public async Task<FsaResult<List<FsaRoute>>> GetRouteListAsync(CancellationToken ct = default)
    {
        var (st, data, err) = await CallAsync("getRouteList", ct: ct);
        return new(st, err == null ? Rows(data).Select(ParseRoute).ToList() : null, err);
    }

    public async Task<FsaResult<List<FsaAircraft>>> GetAircraftListAsync(CancellationToken ct = default)
    {
        var (st, data, err) = await CallAsync("getAircraftList", ct: ct);
        return new(st, err == null ? Rows(data).Select(ParseAircraft).ToList() : null, err);
    }

    /// <summary>The fleet list kept on disk from an earlier answer, however old, without asking FS Airlines; null when
    /// none is kept. For what cannot have changed since (an aircraft the pilot has booked).</summary>
    public List<FsaAircraft>? ParseKeptAircraftList()
    {
        if (Gate.Peek("getAircraftList", new Dictionary<string, string>()) is not { } json) return null;
        using var d = JsonDocument.Parse(json);
        return Rows(d.RootElement.Clone()).Select(ParseAircraft).ToList();
    }

    /// <summary>The schedule kept on disk from its last answer, without asking FS Airlines; null when none is kept.</summary>
    public List<FsaRoute>? ParseKeptRouteList()
    {
        if (Gate.Peek("getRouteList", new Dictionary<string, string>()) is not { } json) return null;
        using var d = JsonDocument.Parse(json);
        return Rows(d.RootElement.Clone()).Select(ParseRoute).ToList();
    }

    /// <summary>The airline's log kept on disk from its last answer, without asking FS Airlines; null when none is kept.</summary>
    public List<FsaAirlineFlight>? ParseKeptAirlineLog()
    {
        if (Gate.Peek("getFlightReports", AirlineLogArgs) is not { } json) return null;
        using var d = JsonDocument.Parse(json);
        return Rows(d.RootElement.Clone()).Select(AirlineFlight).ToList();
    }

    /// <summary>One aircraft in full (<c>getAircraftData</c>): cabin layout and the engine/gear/hull condition, as lines.</summary>
    public async Task<FsaResult<List<string>>> GetAircraftDetailAsync(int aircraftId, CancellationToken ct = default)
    {
        var (st, data, err) = await CallAsync("getAircraftData", new Dictionary<string, string> { ["ac_id"] = Num(aircraftId) }, ct: ct);
        var a = Rows(data).FirstOrDefault();
        if (err != null || st != "SUCCESS" || a.ValueKind != JsonValueKind.Object) return new(st, null, err);
        var lines = new List<string>();
        if (S(a, "config_name") is { Length: > 0 } cfg) lines.Add($"Cabin layout: {cfg}");
        int eco = I(a, "pax_economy"), bus = I(a, "pax_business"), first = I(a, "pax_first");
        if (eco + bus + first > 0) lines.Add($"Seats: economy {eco}, business {bus}, first {first}");
        lines.Add(FormattableString.Invariant($"Condition: overall {D(a, "state"):0} percent, engines {D(a, "stateeng1"):0}, gear {D(a, "stategear"):0}, hull {D(a, "statehull"):0}"));
        lines.Add(FormattableString.Invariant($"Fuel on board: {FsaWeight.Text(D(a, "fuel"))}"));
        if (D(a, "value") > 0) lines.Add(FormattableString.Invariant($"Value: {D(a, "value"):N0} v$"));
        return new(st, lines);
    }

    /// <summary>Packages waiting at an airport, by destination (<c>getAirportPackageSummary</c>: data.arr is an object
    /// keyed by ICAO, each with a count per size bucket, bearing, city, distance and total_kg).</summary>
    public async Task<FsaResult<List<FsaPackageDestination>>> GetAirportPackageSummaryAsync(string icao, CancellationToken ct = default)
    {
        var (st, data, err) = await CallAsync("getAirportPackageSummary", new Dictionary<string, string> { ["icao"] = icao }, ct: ct);
        if (err != null || st != "SUCCESS") return new(st, null, err);
        var list = new List<FsaPackageDestination>();
        var root = Rows(data).FirstOrDefault();
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("arr", out var arr) && arr.ValueKind == JsonValueKind.Object)
            foreach (var dest in arr.EnumerateObject())
            {
                var v = dest.Value;
                var sizes = new Dictionary<int, int>();
                int count = 0;
                foreach (var p in v.EnumerateObject())
                    if (int.TryParse(p.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int size))
                    {
                        int n = (int)D(v, p.Name);
                        sizes[size] = n;
                        count += n;
                    }
                list.Add(new FsaPackageDestination(dest.Name, S(v, "city"), D(v, "distance"), D(v, "bearing"), count, D(v, "total_kg"), sizes));
            }
        return new(st, list);
    }

    /// <summary>The packages loaded on one aircraft (<c>getAircraftPackages</c>).</summary>
    public async Task<FsaResult<List<FsaLoadedPackage>>> GetAircraftPackagesAsync(int aircraftId, CancellationToken ct = default)
    {
        var (st, data, err) = await CallAsync("getAircraftPackages", new Dictionary<string, string> { ["ac_id"] = Num(aircraftId) }, ct: ct);
        return new(st, err == null && st == "SUCCESS"
            ? Rows(data).Where(r => S(r, "delivered") is not ("true" or "1" or "True"))
                .Select(r => new FsaLoadedPackage((long)D(r, "id"), S(r, "arr"), I(r, "size_kg"), D(r, "payment"))).ToList()
            : null, err);
    }

    /// <summary>The pilot's profile and totals (<c>getPilotData</c>) as raw fields.</summary>
    public async Task<FsaResult<JsonElement>> GetPilotProfileAsync(int pilotId, CancellationToken ct = default)
    {
        var (st, data, err) = await CallAsync("getPilotData", new Dictionary<string, string> { ["pilot_id"] = Num(pilotId) }, ct: ct);
        var row = Rows(data).FirstOrDefault();
        return new(st, row, err);
    }

    /// <summary>The airline's ranks (<c>getRankList</c>): id → full name.</summary>
    public async Task<FsaResult<Dictionary<int, string>>> GetRankNamesAsync(CancellationToken ct = default)
    {
        var (st, data, err) = await CallAsync("getRankList", ct: ct);
        return new(st, err == null ? Rows(data).GroupBy(r => I(r, "id")).ToDictionary(g => g.Key, g => S(g.First(), "name")) : null, err);
    }

    public async Task<FsaResult<List<FsaFleet>>> GetFleetListAsync(CancellationToken ct = default)
    {
        var (st, data, err) = await CallAsync("getFleetList", ct: ct);
        return new(st, err == null ? Rows(data).Select(r => new FsaFleet(I(r, "id"), S(r, "name").Trim())).ToList() : null, err);
    }

    /// <summary>The airline's booked flights; the caller picks the pilot's own by <c>user_id</c>.</summary>
    public async Task<FsaResult<List<(int userId, string number, string dep, string arr, int pax, int eco, int bus, int first, double cargo, int acId)>>>
        GetBookedFlightsAsync(CancellationToken ct = default)
    {
        var (st, data, err) = await CallAsync("getBookedFlights", ct: ct);
        return new(st, err == null
            ? Rows(data).Select(r => (I(r, "user_id"), S(r, "number"), S(r, "departure"), S(r, "arrival"), I(r, "passengers"),
                I(r, "pax_economy"), I(r, "pax_business"), I(r, "pax_first"), D(r, "cargo"), I(r, "ac_id"))).ToList()
            : null, err);
    }

    /// <summary>The airline's flights IN PROGRESS. Pressing Fly! in the client moves a booking here from
    /// <see cref="GetBookedFlightsAsync"/> (measured 2026-11-27: an EIDW-EGKK charter listed here, "Boarding").</summary>
    public async Task<FsaResult<List<(int userId, string number, string dep, string arr, int pax, int eco, int bus, int first, double cargo, int acId, string state)>>>
        GetActiveFlightsAsync(CancellationToken ct = default)
    {
        var (st, data, err) = await CallAsync("getActiveFlights", ct: ct);
        return new(st, err == null
            ? Rows(data).Select(r => (I(r, "user_id"), S(r, "number"), S(r, "departure"), S(r, "arrival"), I(r, "passengers"),
                I(r, "pax_economy"), I(r, "pax_business"), I(r, "pax_first"), D(r, "cargo"), I(r, "ac_id"), S(r, "flightstate"))).ToList()
            : null, err);
    }

    public async Task<FsaResult<(int routeId, int acId, string dep, string arr, string status, int flightState)>> GetPilotStatusAsync(int pilotId, CancellationToken ct = default)
    {
        var (st, data, err) = await CallAsync("getPilotStatus", new Dictionary<string, string> { ["pilot_id"] = Num(pilotId) }, ct: ct);
        var row = Rows(data).FirstOrDefault();
        if (err != null || st != "SUCCESS" || row.ValueKind != JsonValueKind.Object) return new(st, default, err);
        return new(st, (I(row, "route_id"), I(row, "ac_id"), S(row, "departure"), S(row, "arrival"), S(row, "status"), I(row, "flightstate")));
    }

    public async Task<FsaResult<List<FsaRoute>>> GetBookableRoutesAsync(FsaPilot p, CancellationToken ct = default)
    {
        var (st, data, err) = await CallAsync("getBookableRoutes", PilotArgs(p), ct: ct);
        return new(st, err == null && st == "SUCCESS" ? Rows(data).Select(ParseRoute).ToList() : null, err);
    }

    public async Task<FsaResult<List<FsaAircraft>>> GetBookableAircraftAsync(FsaPilot p, int routeId, CancellationToken ct = default)
    {
        var args = PilotArgs(p);
        args["route_id"] = Num(routeId);
        var (st, data, err) = await CallAsync("getBookableAircraft", args, ct: ct);
        return new(st, err == null && st == "SUCCESS" ? Rows(data).Select(ParseAircraft).ToList() : null, err);
    }

    public async Task<FsaResult<string>> BookFlightAsync(FsaPilot p, int routeId, int aircraftId, CancellationToken ct = default)
    {
        var args = PilotArgs(p);
        args["route_id"] = Num(routeId);
        args["ac_id"] = Num(aircraftId);
        var (st, data, err) = await CallAsync("bookFlight", args, ct: ct);
        // (no answer at all — a timeout — may still have booked: what is kept is not trusted either way)
        if (st == "SUCCESS" || err != null) ForgetAfterBooking();
        var row = Rows(data).FirstOrDefault();
        string msg = row.ValueKind == JsonValueKind.Object ? S(row, "message") : "";
        return new(st, msg, err);
    }

    public async Task<FsaResult<double>> CancelFlightAsync(FsaPilot p, CancellationToken ct = default)
    {
        var (st, data, err) = await CallAsync("cancelFlight", PilotArgs(p), ct: ct);
        if (st == "SUCCESS" || err != null) ForgetAfterBooking();
        var row = Rows(data).FirstOrDefault();
        return new(st, row.ValueKind == JsonValueKind.Object ? D(row, "loss") : 0, err);
    }

    public async Task<FsaResult<double>> GetTransferCostAsync(string from, string to, CancellationToken ct = default)
    {
        var (st, data, err) = await CallAsync("getTransferCost", new Dictionary<string, string> { ["dep"] = from, ["arr"] = to }, ct: ct);
        var row = Rows(data).FirstOrDefault();
        return new(st, row.ValueKind == JsonValueKind.Object ? D(row, "cost") : 0, err);
    }

    public async Task<FsaResult<double>> TransferPilotAsync(FsaPilot p, string icao, CancellationToken ct = default)
    {
        var args = PilotArgs(p);
        args["icao"] = icao;
        var (st, data, err) = await CallAsync("transferPilot", args, ct: ct);
        if (st == "SUCCESS" || err != null) Gate.Forget("getPilotData");   // the cost; where the pilot is comes from the next sign-in
        var row = Rows(data).FirstOrDefault();
        return new(st, row.ValueKind == JsonValueKind.Object ? D(row, "cost") : 0, err);
    }

    /// <summary>The most flights any screen asks for: one pilot's whole history, and the airline's last ~18 months.
    /// Every list is asked for at this size, so the gate keeps ONE answer of each and serves every shorter list from
    /// it (FsaCallGate) instead of fetching the newest 1, 10, 500 and 2,000 separately.</summary>
    public const int PilotHistoryCount = 5000, AirlineLogCount = 2000;

    public async Task<FsaResult<List<FsaReportSummary>>> GetFlightReportsAsync(int pilotId, int count, CancellationToken ct = default)
    {
        var (st, data, err) = await CallAsync("getFlightReports", new Dictionary<string, string> { ["pilot_id"] = Num(pilotId), ["count"] = Num(Math.Max(count, PilotHistoryCount)) }, ct: ct);
        return new(st, err == null && st == "SUCCESS"
            ? Rows(data).Take(count).Select(r => new FsaReportSummary(I(r, "id"), S(r, "number"), S(r, "dep"), S(r, "arr"), S(r, "pln_arr"),
                Unix(r, "ts"), S(r, "ac_type"), D(r, "rating"), D(r, "hours"), I(r, "pax"), D(r, "distance"))).ToList()
            : null, err);
    }

    /// <summary>Given the kept airline log (its JSON), says whether it is still current: true only when another
    /// source (the airline's page on the website) shows no flight filed since. Null: no such check.</summary>
    public Func<string, Task<bool>>? AirlineLogStillCurrent { get; set; }

    /// <summary>Applied to every list of flights read (airline and pilot): the pilot's own block times in place of
    /// FS Airlines' hours (<see cref="FsaFlightTimes"/>). Null: the flights as FS Airlines gave them.</summary>
    public Func<List<FsaAirlineFlight>, List<FsaAirlineFlight>>? AdjustFlights { get; set; }

    private List<FsaAirlineFlight> Adjusted(List<FsaAirlineFlight> flights) => AdjustFlights?.Invoke(flights) ?? flights;

    /// <summary>The whole airline's latest flights, every pilot's (getFlightReports without a pilot id).</summary>
    public async Task<FsaResult<List<FsaAirlineFlight>>> GetAirlineFlightsAsync(int count, CancellationToken ct = default)
    {
        var args = new Dictionary<string, string> { ["count"] = Num(Math.Max(count, AirlineLogCount)) };
        // the kept log is due to be read again: when the airline's own page shows no flight filed since, it is current
        // as it is, and the call is not needed (never inside a Refresh/F5, which always reads)
        if (AirlineLogStillCurrent != null && !FsaCallGate.IsFresh && !Gate.IsCurrent("getFlightReports", args)
            && Gate.Peek("getFlightReports", args) is { } kept)
        {
            bool current = false;
            try { current = await AirlineLogStillCurrent(kept).ConfigureAwait(false); }
            catch (Exception ex) { Log.Info("fsairlines", $"airline log check: {ex.Message}"); }
            if (current) Gate.Confirm("getFlightReports", args);
            Log.Info("fsairlines", $"airline log check on the website: {(current ? "nothing new, kept list used" : "reading FS Airlines")}");
        }
        var (st, data, err) = await CallAsync("getFlightReports", args, ct: ct);
        return new(st, err == null && st == "SUCCESS" ? Adjusted(Rows(data).Take(count).Select(AirlineFlight).ToList()) : null, err);
    }

    /// <summary>
    /// One pilot's flights with this airline, newest first, in the airline list's shape (landing rate included,
    /// which the plain report list leaves out). getFlightReports with a pilot id: measured 2026-11-28, a count of
    /// 5000 returned one pilot's whole history (1,258 flights back to 2020).
    /// </summary>
    public async Task<FsaResult<List<FsaAirlineFlight>>> GetPilotFlightsAsync(int pilotId, int count, CancellationToken ct = default)
    {
        var (st, data, err) = await CallAsync("getFlightReports", new Dictionary<string, string> { ["pilot_id"] = Num(pilotId), ["count"] = Num(Math.Max(count, PilotHistoryCount)) }, ct: ct);
        return new(st, err == null && st == "SUCCESS" ? Adjusted(Rows(data).Take(count).Select(AirlineFlight).ToList()) : null, err);
    }

    internal static FsaAirlineFlight ParseAirlineFlight(JsonElement r) => AirlineFlight(r);

    private static FsaAirlineFlight AirlineFlight(JsonElement r) =>
        new(I(r, "id"), I(r, "pilot_id"), S(r, "pic"), S(r, "number"), S(r, "dep"), S(r, "arr"),
            Unix(r, "ts"), S(r, "ac_type"), D(r, "hours"), D(r, "distance"), I(r, "pax"), D(r, "cargo_kg"), D(r, "packages_kg"),
            D(r, "salary"), D(r, "income"), D(r, "rating"), I(r, "vs"))
        {
            PlannedArr = S(r, "pln_arr"),
            DepTime = Has(r, "deptime") ? I(r, "deptime") : -1, ArrTime = Has(r, "arrtime") ? I(r, "arrtime") : -1,
            AircraftId = I(r, "ac_id"), RouteId = I(r, "route_id"),
            PaxEconomy = I(r, "pax_economy"), PaxBusiness = I(r, "pax_business"), PaxFirst = I(r, "pax_first"),
            PaxIncome = D(r, "pax_income"), CargoIncome = D(r, "cargo_income"), PackagesIncome = D(r, "packages"),
            CrewCost = D(r, "crew"), FuelUsedKg = D(r, "fuel_used"), FuelBoughtKg = D(r, "fuel_bought"), FuelPrice = D(r, "fuelprice"),
            FuelStartKg = D(r, "fuel_start"), FuelTakeoffKg = D(r, "fuel_takeoff"), FuelLandKg = D(r, "fuel_land"),
            Multiplier = D(r, "multiplier"),
        };

    private static bool Has(JsonElement r, string name) => r.TryGetProperty(name, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);

    public async Task<FsaResult<FsaReportDetail>> GetReportDetailAsync(int reportId, CancellationToken ct = default)
    {
        var (st, data, err) = await CallAsync("getReportDetail", new Dictionary<string, string> { ["report_id"] = Num(reportId) }, ct: ct);
        var row = Rows(data).FirstOrDefault();
        if (err != null || st != "SUCCESS" || row.ValueKind != JsonValueKind.Object) return new(st, null, err);
        return new(st, ParseReport(row));
    }

    public async Task<FsaResult<string>> GetMetarAsync(string icao, CancellationToken ct = default)
    {
        var (st, data, err) = await CallAsync("getMetar", new Dictionary<string, string> { ["icao"] = icao }, ct: ct);
        var row = Rows(data).FirstOrDefault();
        return new(st, row.ValueKind == JsonValueKind.Object ? S(row, "metar") : "", err);
    }

    /// <summary>The airline itself, used by the settings Test button.</summary>
    public async Task<FsaResult<string>> GetAirlineNameAsync(CancellationToken ct = default)
    {
        var (st, data, err) = await CallAsync("getAirlineData", ct: ct);
        var row = Rows(data).FirstOrDefault();
        return new(st, row.ValueKind == JsonValueKind.Object ? S(row, "name") : "", err);
    }

    private static Dictionary<string, string> PilotArgs(FsaPilot p) =>
        new() { ["pilot_id"] = Num(p.PilotId), ["token"] = p.Token };

    private static string Num(int v) => v.ToString(CultureInfo.InvariantCulture);
}
