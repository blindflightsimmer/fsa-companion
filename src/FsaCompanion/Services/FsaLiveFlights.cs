using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using FsaCompanion.NavData;

namespace FsaCompanion.Services;

/// <summary>One flight in the air on FS Airlines' public Flight Monitor (no sign-in, no API key).</summary>
/// <param name="Phase">From the monitor's table ("Cruise"); null when the table was not read or did not list it.</param>
/// <param name="DepTime">Scheduled departure "HHMM" from the table, as FS Airlines lists it (UTC); null when unknown.</param>
public sealed record FsaLiveFlight(
    string Number, string From, string To, string AircraftType, string Airline, string Pilot,
    double Lat, double Lon, int Heading,
    double? DepLat = null, double? DepLon = null, double? ArrLat = null, double? ArrLon = null,
    string? Phase = null, string? DepTime = null, string? ArrTime = null)
{
    /// <summary>What identifies the flight from one read to the next.</summary>
    public string Key => $"{Pilot}|{Number}|{From}|{To}".ToUpperInvariant();
}

/// <summary>A booked flight that has not started yet ("In Hangar" on the Flight Monitor).</summary>
public sealed record FsaBookedLive(string Number, string From, string To, string DepTime, string ArrTime);

/// <summary>One of the airline's last flights (crew-centre airline page): ICAO codes, "Nov 29, 00:08", "752nm", "100%".</summary>
public sealed record FsaRecentFlight(string Dep, string Arr, string Arrival, string AircraftType, string Distance, string Pilot, string Rating);

/// <summary>A row of the Flight Monitor's table: every airline's flights, with the phase and scheduled times.</summary>
public sealed record FsaLiveRow(string Number, string From, string To, string DepTime, string ArrTime, string Phase);

/// <summary>
/// Reads FS Airlines' public Flight Monitor. The map page for one airline
/// (<c>plotmap4.php?show=curfli&amp;va=N</c>) carries a <c>markerList</c> JSON array — per flight a description
/// ("BVI3480 / Boston - Hong Kong / A359 / BVI virtual / Robin Kipp"), its position and heading — and a
/// <c>flightPlanCoordinates</c> array with each flight's departure and arrival points, in the same order. The
/// monitor's table page lists every airline's flights (it ignores the airline filter) with the phase and the
/// scheduled times, so its rows are matched by flight number and both cities. Pure, so it is tested without the site.
/// </summary>
public static class FsaLiveFlights
{
    public const string Base = "https://www.fsairlines.net";
    public static string MapUrl(int vaId) =>
        $"{Base}/plotmap4.php?show=curfli&va={vaId.ToString(CultureInfo.InvariantCulture)}&map=world&mapType=road&width=100%25&height=400";
    public static string TableUrl(int vaId) =>
        $"{Base}/index.php?status=flightmonitor&show=curfli&va={vaId.ToString(CultureInfo.InvariantCulture)}&map=world";

    private static readonly Regex MarkerList = new(@"var\s+markerList\s*=\s*(\[.*?\]);\s*\n", RegexOptions.Singleline | RegexOptions.CultureInvariant);
    private static readonly Regex PathList = new(@"var\s+flightPlanCoordinates\s*=\s*(\[.*?\]);\s*\n", RegexOptions.Singleline | RegexOptions.CultureInvariant);
    private static readonly Regex Tag = new("<[^>]+>", RegexOptions.CultureInvariant);

    /// <summary>The flights on the map page; null when the page is not a Flight Monitor map (the site changed or
    /// answered with an error page) — never an empty list for that, which would read as "nobody is flying".</summary>
    public static List<FsaLiveFlight>? ParseMap(string html)
    {
        var m = MarkerList.Match(html ?? "");
        if (!m.Success) return null;
        List<JsonElement> markers;
        try { markers = JsonSerializer.Deserialize<List<JsonElement>>(m.Groups[1].Value) ?? new(); }
        catch (JsonException) { return null; }
        List<List<JsonElement>>? paths = null;
        var p = PathList.Match(html!);
        if (p.Success)
        {
            try { paths = JsonSerializer.Deserialize<List<List<JsonElement>>>(p.Groups[1].Value); }
            catch (JsonException) { paths = null; }
        }
        // the two arrays are written in the same loop; only trust the pairing when they are the same length
        if (paths != null && paths.Count != markers.Count) paths = null;

        var list = new List<FsaLiveFlight>();
        for (int i = 0; i < markers.Count; i++)
        {
            var mk = markers[i];
            if (!mk.TryGetProperty("desc", out var d) || !mk.TryGetProperty("point", out var pt)) continue;
            if (!TryLatLng(pt, out double lat, out double lon)) continue;
            int heading = 0;
            if (mk.TryGetProperty("other", out var o) && o.TryGetProperty("heading", out var h) && h.TryGetDouble(out double hd))
                heading = (int)Math.Round(hd) % 360;
            var lines = SplitDesc(d.GetString() ?? "");
            if (lines.Count < 2) continue;
            string number = lines[0];
            var (from, to, type) = SplitRoute(lines[1]);
            string airline = lines.Count > 2 ? lines[2] : "";
            string pilot = lines.Count > 3 ? lines[3] : "";
            double? depLat = null, depLon = null, arrLat = null, arrLon = null;
            if (paths != null && paths[i].Count >= 2 && TryLatLng(paths[i][0], out double a1, out double o1) && TryLatLng(paths[i][^1], out double a2, out double o2))
            { depLat = a1; depLon = o1; arrLat = a2; arrLon = o2; }
            list.Add(new FsaLiveFlight(number, from, to, type, airline, pilot, lat, lon, heading, depLat, depLon, arrLat, arrLon));
        }
        return list;
    }

    private static bool TryLatLng(JsonElement e, out double lat, out double lon)
    {
        lat = lon = 0;
        return e.ValueKind == JsonValueKind.Object
            && e.TryGetProperty("lat", out var a) && a.TryGetDouble(out lat)
            && e.TryGetProperty("lng", out var b) && b.TryGetDouble(out lon)
            && Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180;
    }

    /// <summary>"&lt;b&gt;BVI3480&lt;/b&gt;&lt;br&gt;Boston - Hong Kong / A359&lt;br&gt;BVI virtual" to its lines, tags and entities gone.</summary>
    internal static List<string> SplitDesc(string desc) =>
        Regex.Split(desc, @"<br\s*/?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Select(Clean).Where(s => s.Length > 0).ToList();

    internal static string Clean(string s) => Regex.Replace(WebUtility.HtmlDecode(Tag.Replace(s, " ")), @"\s+", " ").Trim();

    /// <summary>"Boston - Hong Kong / A359": the type after the last " / ", the cities either side of " - "
    /// (a city's own hyphen, "Dallas-Ft Worth", has no spaces round it).</summary>
    internal static (string from, string to, string type) SplitRoute(string route)
    {
        string type = "";
        int slash = route.LastIndexOf(" / ", StringComparison.Ordinal);
        if (slash >= 0) { type = route[(slash + 3)..].Trim(); route = route[..slash]; }
        int dash = route.IndexOf(" - ", StringComparison.Ordinal);
        return dash >= 0 ? (route[..dash].Trim(), route[(dash + 3)..].Trim(), type) : (route.Trim(), "", type);
    }

    private static readonly Regex TableBlock = new(@"<table[^>]*>(.*?)</table>", RegexOptions.Singleline | RegexOptions.CultureInvariant);
    private static readonly Regex RowBlock = new(@"<tr[^>]*>(.*?)</tr>", RegexOptions.Singleline | RegexOptions.CultureInvariant);

    /// <summary>The rows of the "current flights" table (the first table with a Status column); null when there is none.</summary>
    public static List<FsaLiveRow>? ParseTable(string html)
    {
        foreach (Match t in TableBlock.Matches(html ?? ""))
        {
            var rows = RowBlock.Matches(t.Groups[1].Value);
            if (rows.Count == 0 || !Clean(rows[0].Groups[1].Value).Contains("Status", StringComparison.OrdinalIgnoreCase)) continue;
            var list = new List<FsaLiveRow>();
            foreach (Match r in rows.Cast<Match>().Skip(1))
            {
                // cells are written without closing tags: split on each opening <td>
                var cells = Regex.Split(r.Groups[1].Value, @"<td[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                    .Skip(1).Select(Clean).ToList();
                if (cells.Count < 7) continue;   // logo, flight, from, to, dep, arr, status
                list.Add(new FsaLiveRow(cells[1], cells[2], cells[3], cells[4], cells[5], cells[6]));
            }
            return list;
        }
        return null;
    }

    /// <summary>The map's flights with the table's phase and times added where a row names the same flight
    /// number and both cities (a CHARTER number alone is shared by many flights).</summary>
    public static List<FsaLiveFlight> WithTable(IReadOnlyList<FsaLiveFlight> flights, IReadOnlyList<FsaLiveRow>? rows)
    {
        if (rows == null || rows.Count == 0) return flights.ToList();
        return flights.Select(f =>
        {
            var row = rows.FirstOrDefault(r => Same(r.Number, f.Number) && Same(r.From, f.From) && Same(r.To, f.To));
            return row == null ? f : f with { Phase = row.Phase, DepTime = row.DepTime, ArrTime = row.ArrTime };
        }).ToList();
    }

    /// <summary>The pilot's own flight with the phase their FS Airlines client is reporting right now. The website's
    /// table lags (and is only read while the Live flights tab is shown), so it can still say "Taxi" in the climb;
    /// the client's own log is the live answer. Unchanged when there is no live phase or no own flight.</summary>
    public static List<FsaLiveFlight> WithOwnPhase(IReadOnlyList<FsaLiveFlight> flights, string? pilotName, string? bookedNumber, string? livePhase)
    {
        if (string.IsNullOrWhiteSpace(livePhase)) return flights.ToList();
        var mine = Mine(flights, pilotName, bookedNumber);
        return mine == null ? flights.ToList() : flights.Select(f => ReferenceEquals(f, mine) ? f with { Phase = livePhase.Trim() } : f).ToList();
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>The pilot's own flight on the map: by their name, else by the booked flight number and route.</summary>
    public static FsaLiveFlight? Mine(IReadOnlyList<FsaLiveFlight> flights, string? pilotName, string? bookedNumber)
    {
        if (!string.IsNullOrWhiteSpace(pilotName))
        {
            var byName = flights.FirstOrDefault(f => Same(f.Pilot, pilotName!));
            if (byName != null) return byName;
        }
        return string.IsNullOrWhiteSpace(bookedNumber) ? null
            : flights.FirstOrDefault(f => Same(f.Number, bookedNumber!) && !f.Number.Equals("CHARTER", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The pilot's own placed flight: <see cref="Mine"/> over the flights the placed list carries.</summary>
    public static Placed? MinePlaced(IReadOnlyList<Placed> placed, string? pilotName, string? bookedNumber)
    {
        var mine = Mine(placed.Select(p => p.Flight).ToList(), pilotName, bookedNumber);
        return mine == null ? null : placed.FirstOrDefault(p => ReferenceEquals(p.Flight, mine));
    }

    // ---------------- booked flights, the last flights, the pilots ----------------

    private static List<string> Cells(string rowHtml, string cellTag = "td") =>
        Regex.Split(rowHtml, $@"<{cellTag}[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Skip(1)
            .Select(c => Clean(Regex.Replace(c, "<!--.*?(-->|$)", " ", RegexOptions.Singleline))).ToList();

    /// <summary>
    /// The airline's booked flights that have not started (FS Airlines lists them "In Hangar"): the Flight Monitor
    /// page's booked table, where — unlike the current-flights table — each row links its airline
    /// (<c>status=va&amp;va=N</c>), so only rows linking <paramref name="vaId"/> are taken. Null when the page has no
    /// booked table (the site changed), never an empty list for that.
    /// </summary>
    public static List<FsaBookedLive>? ParseBooked(string html, int vaId)
    {
        string link = $"status=va&va={vaId.ToString(CultureInfo.InvariantCulture)}";
        var tables = TableBlock.Matches(html ?? "");
        foreach (Match t in tables)
        {
            var rows = RowBlock.Matches(t.Groups[1].Value);
            if (rows.Count == 0) continue;
            string head = Clean(rows[0].Groups[1].Value);
            // the booked table: a Flight column, and rows that link their airline
            if (!head.Contains("Flight", StringComparison.OrdinalIgnoreCase) || !t.Groups[1].Value.Contains("status=va&va=", StringComparison.Ordinal)) continue;
            var list = new List<FsaBookedLive>();
            foreach (Match r in rows.Cast<Match>().Skip(1))
            {
                string raw = r.Groups[1].Value;
                if (!raw.Contains(link + "'", StringComparison.Ordinal) && !raw.Contains(link + "\"", StringComparison.Ordinal)) continue;
                var c = Cells(raw);
                if (c.Count < 6) continue;   // logo, flight, from, to, dep, arr
                list.Add(new FsaBookedLive(c[1], c[2], c[3], c[4], c[5]));
            }
            return list;
        }
        return null;
    }

    /// <summary>The flight booked again after it stopped: same number and both cities in the booked list.</summary>
    public static bool IsBookedAgain(FsaLiveFlight f, IReadOnlyList<FsaBookedLive>? booked) =>
        booked != null && booked.Any(b => Same(b.Number, f.Number) && Same(b.From, f.From) && Same(b.To, f.To));

    /// <summary>"BVI virtual" from the airline page's heading "BVI virtual [47011]"; null when not found.</summary>
    public static string? ParseAirlineName(string html, int vaId)
    {
        var m = Regex.Match(html ?? "", $@"<h\d[^>]*>\s*([^<\[]+?)\s*\[{vaId.ToString(CultureInfo.InvariantCulture)}\]\s*</h\d>", RegexOptions.CultureInvariant);
        return m.Success ? Clean(m.Groups[1].Value) : null;
    }

    /// <summary>The "Last 5 flights" table of the airline's crew-centre page (signed in); null when there is none.</summary>
    public static List<FsaRecentFlight>? ParseRecent(string html)
    {
        foreach (Match t in TableBlock.Matches(html ?? ""))
        {
            var rows = RowBlock.Matches(t.Groups[1].Value);
            if (rows.Count == 0) continue;
            var head = Cells(rows[0].Groups[1].Value, "t[dh]");
            int Col(string name) => head.FindIndex(h => h.Equals(name, StringComparison.OrdinalIgnoreCase));
            int from = Col("From"), to = Col("To"), arrival = Col("Arrival"), ac = Col("A/C"), dist = Col("Dist."), pic = Col("PIC"), rating = Col("Rating");
            if (from < 0 || to < 0 || pic < 0) continue;
            var list = new List<FsaRecentFlight>();
            foreach (Match r in rows.Cast<Match>().Skip(1))
            {
                var c = Cells(r.Groups[1].Value);
                string At(int i) => i >= 0 && i < c.Count ? c[i] : "";
                if (At(from).Length == 0) continue;
                list.Add(new FsaRecentFlight(At(from), At(to), At(arrival), At(ac), At(dist), At(pic), At(rating)));
            }
            return list;
        }
        return null;
    }

    /// <summary>
    /// Whether the airline's page shows no flight filed since the kept airline log (getFlightReports JSON) was read:
    /// its last flights (newest first, normally five) must be the log's newest, IN THE SAME ORDER, each the same
    /// pilot, the same two airports and the same arrival minute ("Nov 29, 00:08" is the report's ts in UTC, measured
    /// 2026-11-29 on five flights). A flight filed since puts itself first on the page and shifts every row, so it
    /// cannot match. Anything unexpected — fewer than three rows, an unreadable time, a row that differs — answers
    /// false, and the log is read from FS Airlines as before.
    /// </summary>
    public static bool RecentMatchesLog(IReadOnlyList<FsaRecentFlight>? recent, string? keptLogJson)
    {
        if (recent == null || recent.Count < 3 || string.IsNullOrEmpty(keptLogJson)) return false;
        try
        {
            using var doc = JsonDocument.Parse(keptLogJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() < recent.Count) return false;
            for (int i = 0; i < recent.Count; i++)
            {
                var row = root[i];
                var page = recent[i];
                string S(string name) => row.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";
                if (!row.TryGetProperty("ts", out var ts) || UnixSeconds(ts) is not long unix) return false;
                var when = DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime;
                if (!string.Equals(S("pic"), page.Pilot.Trim(), StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(S("dep"), page.Dep.Trim(), StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(S("arr"), page.Arr.Trim(), StringComparison.OrdinalIgnoreCase)
                    || ParsePageTime(page.Arrival) is not { } at
                    || at != (when.Month, when.Day, when.Hour, when.Minute))
                    return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException) { return false; }
    }

    /// <summary>A report's "ts" (Unix seconds) whether FS Airlines writes it as a number or as a string; null otherwise.</summary>
    internal static long? UnixSeconds(JsonElement ts)
    {
        if (ts.ValueKind == JsonValueKind.Number)
            return ts.TryGetInt64(out long n) ? n : ts.TryGetDouble(out double d) && Math.Abs(d) < 1e12 ? (long)Math.Floor(d) : null;
        if (ts.ValueKind == JsonValueKind.String)
        {
            string s = ts.GetString()!.Trim();
            if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long n)) return n;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && Math.Abs(d) < 1e12) return (long)Math.Floor(d);
        }
        return null;
    }

    private static readonly string[] MonthAbbreviations = { "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec" };

    /// <summary>The airline page's arrival time ("Nov 29, 00:08", also "Nov 09, 00:08" or "Dec 7, 9:05") as month,
    /// day, hour and minute; null when it does not read as one.</summary>
    internal static (int Month, int Day, int Hour, int Minute)? ParsePageTime(string? text)
    {
        var m = Regex.Match(text ?? "", @"^\s*([A-Za-z]{3})[A-Za-z]*\.?\s+(\d{1,2})\s*,?\s+(\d{1,2}):(\d{2})\s*$", RegexOptions.CultureInvariant);
        if (!m.Success) return null;
        int month = Array.IndexOf(MonthAbbreviations, m.Groups[1].Value.ToLowerInvariant()) + 1;
        int day = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), hour = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture),
            minute = int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture);
        return month >= 1 && day is >= 1 and <= 31 && hour <= 23 && minute <= 59 ? (month, day, hour, minute) : null;
    }

    /// <summary>"BVI0805, Memphis to Toronto, scheduled 09:30 UTC, booked by marshall fairbrother, 757-200 N123AB, in the
    /// hangar (not started yet)". Who booked comes from <see cref="FsaBookedPilots"/> (the pilot list's "Flight booked"
    /// mark and that pilot's profile); without it no pilot is named, since where pilots happen to be says nothing.
    /// <paramref name="typeName"/> names an ICAO type ("757-200").</summary>
    public static string BookedLine(FsaBookedLive b, FsaBookedBy? by = null, Func<string, string>? typeName = null)
    {
        string when = Clock(b.DepTime) is { } dep ? $", scheduled {dep} UTC" : "";
        string who = "";
        if (by != null)
        {
            string type = by.AircraftType.Length > 0 ? (typeName?.Invoke(by.AircraftType) ?? by.AircraftType) : "";
            string aircraft = string.Join(" ", new[] { type, by.Registration }.Where(x => x.Length > 0));
            who = (by.Mine ? ", booked by you" : $", booked by {by.Pilot}") + (aircraft.Length > 0 ? $", {aircraft}" : "");
        }
        return $"{b.Number}, {b.From} to {b.To}{when}{who}, in the hangar (not started yet)";
    }

    /// <summary>"Declan Webster, Logan Intl (KBOS) to Chicago O'Hare International (KORD), 737-900 (B739), arrived Nov
    /// 29, 00:08 UTC, rating 100%, 752 nm". <paramref name="place"/> names an ICAO code (it may return the code).</summary>
    public static string RecentLine(FsaRecentFlight f, Func<string, string> place, Func<string, string> typeName)
    {
        var parts = new List<string> { f.Pilot.Length > 0 ? f.Pilot : "Unnamed pilot", $"{place(f.Dep)} to {place(f.Arr)}" };
        if (f.AircraftType.Length > 0) parts.Add(typeName(f.AircraftType));
        if (f.Arrival.Length > 0) parts.Add($"arrived {f.Arrival} UTC");
        if (f.Rating.Length > 0) parts.Add($"rating {f.Rating.Replace("%", " percent")}");
        if (Regex.Match(f.Distance, @"^\s*([\d.,]+)\s*nm", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) is { Success: true } d)
            parts.Add($"{d.Groups[1].Value} nautical miles");
        return string.Join(", ", parts);
    }

    // ---------------- distances and directions ----------------

    public static double DistanceNm(double lat1, double lon1, double lat2, double lon2)
    {
        double r1 = lat1 * Math.PI / 180, r2 = lat2 * Math.PI / 180, dl = (lon2 - lon1) * Math.PI / 180;
        double c = Math.Sin(r1) * Math.Sin(r2) + Math.Cos(r1) * Math.Cos(r2) * Math.Cos(dl);
        return 3440.065 * Math.Acos(Math.Clamp(c, -1, 1));
    }

    public static double BearingDeg(double lat1, double lon1, double lat2, double lon2)
    {
        double r1 = lat1 * Math.PI / 180, r2 = lat2 * Math.PI / 180, dl = (lon2 - lon1) * Math.PI / 180;
        double y = Math.Sin(dl) * Math.Cos(r2), x = Math.Cos(r1) * Math.Sin(r2) - Math.Sin(r1) * Math.Cos(r2) * Math.Cos(dl);
        return (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
    }

    private static readonly string[] Compass = { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" };
    public static string CompassWord(double deg) => Compass[(int)Math.Round(((deg % 360) + 360) % 360 / 45.0) % 8];

    /// <summary>"Irkutsk (UIII)" from the navigation database's name, "Intl" spelled out for speech.</summary>
    public static string PlaceName(Airport a)
    {
        string name = string.IsNullOrWhiteSpace(a.Name) ? a.ICAO : Speakable(a.Name.Trim());
        return $"{name} ({a.ICAO})";
    }

    /// <summary>"Chicago-O'Hare Intl" → "Chicago-O'Hare International": the database's abbreviation spelled out for speech.</summary>
    public static string Speakable(string airportName) =>
        Regex.Replace(airportName, @"\bIntl\b\.?", "International", RegexOptions.CultureInvariant);

    /// <summary>
    /// Where the flight is, for a listener: "46 nautical miles north of Irkutsk (UIII), Russia", "at Logan
    /// International (KBOS), United States" within 5 miles, or "1,240 nautical miles from the nearest airport" over
    /// open ocean. <paramref name="nearest"/> is the nearest sizeable airport (null when none was found).
    /// </summary>
    public static string Where(double lat, double lon, Airport? nearest, double? searchedNm = null)
    {
        if (nearest == null)
            return searchedNm is double s
                ? string.Create(CultureInfo.InvariantCulture, $"more than {s:N0} nautical miles from any airport")
                : string.Create(CultureInfo.InvariantCulture, $"at {Coordinates(lat, lon)}");
        double d = DistanceNm(nearest.Latitude, nearest.Longitude, lat, lon);
        // after a comma a place reads "Boston, United States", without the article
        string country = IcaoCountries.CountryOf(nearest.ICAO) is { } c ? ", " + (c.StartsWith("the ", StringComparison.Ordinal) ? c[4..] : c) : "";
        if (d < 5) return $"at {PlaceName(nearest)}{country}";
        string dir = CompassWord(BearingDeg(nearest.Latitude, nearest.Longitude, lat, lon));
        return string.Create(CultureInfo.InvariantCulture, $"{d:N0} nautical miles {dir} of {PlaceName(nearest)}{country}");
    }

    public static string Coordinates(double lat, double lon) => string.Create(CultureInfo.InvariantCulture,
        $"{Math.Abs(lat):0.00} {(lat >= 0 ? "north" : "south")}, {Math.Abs(lon):0.00} {(lon >= 0 ? "east" : "west")}");

    /// <summary>"Cruise" → "cruise" for the middle of a sentence; blank stays blank.</summary>
    public static string PhaseWord(string? phase) => string.IsNullOrWhiteSpace(phase) ? "" : phase.Trim().ToLowerInvariant();

    /// <summary>"1630" → "16:30"; anything else as it came, or null.</summary>
    public static string? Clock(string? hhmm)
    {
        if (string.IsNullOrWhiteSpace(hhmm)) return null;
        string t = hhmm.Trim();
        return t.Length == 4 && t.All(char.IsDigit) ? $"{t[..2]}:{t[2..]}" : t;
    }

    /// <summary>"in 4 hours 50 minutes" / "35 minutes ago" from a scheduled UTC "HHMM", taken as the nearest such
    /// time to now within 12 hours either way (the table carries no date); null when unknown.</summary>
    public static string? Until(string? hhmm, DateTime nowUtc)
    {
        if (string.IsNullOrWhiteSpace(hhmm) || hhmm.Trim().Length != 4 || !int.TryParse(hhmm.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int v)) return null;
        int hh = v / 100, mm = v % 100;
        if (hh > 23 || mm > 59) return null;
        var at = nowUtc.Date.AddHours(hh).AddMinutes(mm);
        var diff = at - nowUtc;
        if (diff.TotalHours > 12) diff -= TimeSpan.FromDays(1);
        else if (diff.TotalHours < -12) diff += TimeSpan.FromDays(1);
        int total = (int)Math.Round(Math.Abs(diff.TotalMinutes));
        string span = total < 1 ? "now" : HoursMinutes(total);
        return total < 1 ? "now" : diff.TotalMinutes >= 0 ? $"in {span}" : $"{span} ago";
    }

    private static string HoursMinutes(int minutes)
    {
        int h = minutes / 60, m = minutes % 60;
        string hs = h == 1 ? "1 hour" : $"{h} hours", ms = m == 1 ? "1 minute" : $"{m} minutes";
        return h == 0 ? ms : m == 0 ? hs : $"{hs} {ms}";
    }

    // ---------------- what is shown and spoken ----------------

    /// <summary>A flight with where it is worked out: what the list, the details and the notices read from.</summary>
    public sealed record Placed(FsaLiveFlight Flight, string Where, Airport? DepAirport, Airport? ArrAirport, double? ToGoNm, double? FlownNm);

    /// <summary>
    /// Works out where each flight is. <paramref name="where"/> says where a point is (the built-in world map,
    /// <see cref="WorldPlaces"/>, else the nearest airport); null tells it by its coordinates. <paramref name="airportAt"/>
    /// finds the airport at a departure or arrival point (any size, within a few miles), or null.
    /// </summary>
    public static Placed Place(FsaLiveFlight f, Func<double, double, string>? where, Func<double, double, Airport?> airportAt)
    {
        string w = where?.Invoke(f.Lat, f.Lon) ?? $"at {Coordinates(f.Lat, f.Lon)}";
        Airport? dep = f.DepLat is double a && f.DepLon is double b ? airportAt(a, b) : null;
        Airport? arr = f.ArrLat is double c && f.ArrLon is double d ? airportAt(c, d) : null;
        double? toGo = f.ArrLat is double e && f.ArrLon is double g ? DistanceNm(f.Lat, f.Lon, e, g) : null;
        double? flown = f.DepLat is double h && f.DepLon is double k ? DistanceNm(h, k, f.Lat, f.Lon) : null;
        return new Placed(f, w, dep, arr, toGo, flown);
    }

    /// <summary>The fallback when the world map cannot be read: told from the nearest airport with a runway long
    /// enough to be a landmark, searched 80, 250 then 800 miles out.</summary>
    public static string WhereFromAirports(double lat, double lon, Func<double, double, double, Airport?> nearestSizeable)
    {
        foreach (double radius in new[] { 80.0, 250.0, 800.0 })
            if (nearestSizeable(lat, lon, radius) is { } near) return Where(lat, lon, near);
        return Where(lat, lon, null, 800);
    }

    private static string City(string city, Airport? a) => a == null ? city : $"{city} ({a.ICAO})";

    /// <summary>"Robin Kipp, BVI3480, Boston to Hong Kong, A350-900, cruise, 46 nautical miles north of Irkutsk
    /// (UIII), Russia, 1,897 nautical miles to go" — one line of the Live flights list.</summary>
    public static string ListLine(Placed p, bool mine, Func<string, string> typeName, (double lat, double lon)? me = null, string? schedule = null)
    {
        var f = p.Flight;
        var parts = new List<string> { mine ? "You" : (string.IsNullOrWhiteSpace(f.Pilot) ? "Unnamed pilot" : f.Pilot) };
        parts.Add(f.Number);
        parts.Add($"{f.From} to {f.To}");
        if (f.AircraftType.Length > 0) parts.Add(typeName(f.AircraftType));
        if (PhaseWord(f.Phase) is { Length: > 0 } ph) parts.Add(ph);
        parts.Add(p.Where);
        if (p.ToGoNm is double t && t >= 5) parts.Add(string.Create(CultureInfo.InvariantCulture, $"{t:N0} nautical miles to go"));
        if (!mine && me is { } m) parts.Add(FromYou(p.Flight, m.lat, m.lon));
        if (mine && schedule is { Length: > 0 }) parts.Add(schedule);   // the pilot's own flight against the SimBrief plan
        return string.Join(", ", parts);
    }

    /// <summary>"1,240 nautical miles north-east of you": another flight from the pilot's aircraft in the sim.</summary>
    public static string FromYou(FsaLiveFlight f, double myLat, double myLon)
    {
        double nm = DistanceNm(myLat, myLon, f.Lat, f.Lon);
        if (nm < 1) return "right beside you";
        return string.Create(CultureInfo.InvariantCulture, $"{nm:N0} nautical miles {CompassWord(BearingDeg(myLat, myLon, f.Lat, f.Lon))} of you");
    }

    /// <summary>How many other pilots the In flight list names before pointing to the Live flights tab.</summary>
    public const int OthersInFlightList = 5;

    /// <summary>
    /// The In flight list's lines about the airline's other pilots in the air, nearest first: "Also flying: Robin
    /// Kipp, BVI3480, Boston to Hong Kong, 1,240 nautical miles north-east of you" — from the pilot's aircraft in
    /// the sim when its position is known, else where the flight is. At most five, then how many more.
    /// </summary>
    public static List<string> OthersLines(IReadOnlyList<Placed> others, (double lat, double lon)? me)
    {
        var ordered = me is { } m ? others.OrderBy(p => DistanceNm(m.lat, m.lon, p.Flight.Lat, p.Flight.Lon)).ToList() : others.ToList();
        var lines = ordered.Take(OthersInFlightList).Select(p =>
        {
            var f = p.Flight;
            string who = string.IsNullOrWhiteSpace(f.Pilot) ? f.Number : $"{f.Pilot}, {f.Number}";
            string where = me is { } at ? FromYou(f, at.lat, at.lon) : p.Where;
            return $"Also flying: {who}, {f.From} to {f.To}, {where}";
        }).ToList();
        int more = ordered.Count - lines.Count;
        if (more > 0) lines.Add(more == 1 ? "Also flying: 1 more pilot (Live flights tab)" : $"Also flying: {more} more pilots (Live flights tab)");
        return lines;
    }

    /// <summary>The details shown when a flight in the list is opened.</summary>
    public static List<string> Details(Placed p, DateTime nowUtc, Func<string, string> typeName)
    {
        var f = p.Flight;
        var lines = new List<string>();
        if (f.Pilot.Length > 0) lines.Add($"Pilot: {f.Pilot}");
        lines.Add(f.Airline.Length > 0 ? $"Flight: {f.Number}, {f.Airline}" : $"Flight: {f.Number}");
        lines.Add($"Route: {City(f.From, p.DepAirport)} to {City(f.To, p.ArrAirport)}");
        if (f.AircraftType.Length > 0) lines.Add($"Aircraft: {typeName(f.AircraftType)}");
        lines.Add("Phase: " + (string.IsNullOrWhiteSpace(f.Phase) ? "not listed yet" : f.Phase!.Trim()));
        lines.Add($"Position: {p.Where}");
        lines.Add(string.Create(CultureInfo.InvariantCulture, $"Heading: {f.Heading:000} degrees, {CompassWord(f.Heading)}"));
        if (p.ToGoNm is double t && p.FlownNm is double fl)
        {
            double total = t + fl;
            int pct = total > 0 ? (int)Math.Round(fl / total * 100) : 0;
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"Progress: {fl:N0} nautical miles flown, {t:N0} to go, {pct} percent of the way"));
        }
        if (Clock(f.DepTime) is { } dep) lines.Add($"Scheduled departure: {dep} UTC");
        if (Clock(f.ArrTime) is { } arr)
            lines.Add(Until(f.ArrTime, nowUtc) is { } when ? $"Scheduled arrival: {arr} UTC, {when}" : $"Scheduled arrival: {arr} UTC");
        lines.Add($"Coordinates: {Coordinates(f.Lat, f.Lon)}");
        return lines;
    }

    /// <summary>The In flight list's line about the pilot's own flight on the live map.</summary>
    public static string MineLine(Placed p) => $"Live map: FS Airlines shows you {p.Where}";

    // ---------------- notices ----------------

    /// <summary>How close to its destination a flight must have last been seen to have landed there.</summary>
    public const double LandedWithinNm = 30;

    /// <summary>
    /// What to say about other pilots between two reads. A flight that appeared: "Robin Kipp has started BVI3480,
    /// Boston to Hong Kong, A350-900." A flight gone in <paramref name="current"/> AND in <paramref name="previous"/>'s
    /// own absence check is decided by the caller (it must be missing twice running, so one missed read is not a
    /// landing): gone near its destination, "Robin Kipp has landed in Hong Kong."; gone elsewhere, "Robin Kipp's flight
    /// BVI3480 to Hong Kong has ended." The pilot's own flight is never announced. With <paramref name="reportFollows"/>
    /// true, a landing is left out: its report is read out a minute later and says it ("…'s flight to Hong Kong is
    /// in: …"), so it was heard twice.
    /// </summary>
    public static List<string> Notices(IReadOnlyList<FsaLiveFlight> started, IReadOnlyList<FsaLiveFlight> ended, Func<FsaLiveFlight, bool> isMine, Func<string, string> typeName,
        Func<FsaLiveFlight, bool>? backInHangar = null, bool reportFollows = false)
    {
        var said = new List<string>();
        foreach (var f in started.Where(f => !isMine(f)))
        {
            string type = f.AircraftType.Length > 0 ? ", " + typeName(f.AircraftType) : "";
            said.Add($"{Who(f)} has started {f.Number}, {f.From} to {f.To}{type}.");
        }
        foreach (var f in ended.Where(f => !isMine(f)))
        {
            bool landed = Landed(f);
            if (landed && reportFollows) continue;
            // gone far from its destination and booked again: FS Airlines kept the booking (the client exited or crashed)
            said.Add(landed ? $"{Who(f)} has landed in {f.To}."
                : backInHangar?.Invoke(f) == true ? $"{Who(f)}'s flight {f.Number} to {f.To} stopped before landing and is back in the hangar."
                : $"{Who(f)}'s flight {f.Number} to {f.To} has ended.");
        }
        return said;
    }

    /// <summary>Gone from the map within <see cref="LandedWithinNm"/> of its destination: landed.</summary>
    public static bool Landed(FsaLiveFlight f) =>
        f.ArrLat is double a && f.ArrLon is double b && DistanceNm(f.Lat, f.Lon, a, b) <= LandedWithinNm;

    private static string Who(FsaLiveFlight f) =>
        !string.IsNullOrWhiteSpace(f.Pilot) ? f.Pilot : string.IsNullOrWhiteSpace(f.Airline) ? "A pilot" : $"A {f.Airline} pilot";
}

/// <summary>
/// Remembers the flights between reads and decides what started and what ended. The first read only sets the
/// baseline (nobody already flying is announced when FSA Companion starts), a failed read changes nothing, and a
/// flight must be missing from two reads running before it counts as ended (one dropped read is not a landing).
/// </summary>
public sealed class FsaLiveChanges
{
    private Dictionary<string, FsaLiveFlight>? _known;
    private readonly Dictionary<string, FsaLiveFlight> _missingOnce = new();

    public (List<FsaLiveFlight> started, List<FsaLiveFlight> ended) Step(IReadOnlyList<FsaLiveFlight>? now)
    {
        var started = new List<FsaLiveFlight>();
        var ended = new List<FsaLiveFlight>();
        if (now == null) return (started, ended);
        var current = new Dictionary<string, FsaLiveFlight>();
        foreach (var f in now) current[f.Key] = f;
        if (_known == null) { _known = current; return (started, ended); }

        foreach (var (key, f) in current)
            if (!_known.ContainsKey(key) && !_missingOnce.Remove(key)) started.Add(f);
            else _missingOnce.Remove(key);

        foreach (var (key, f) in _known)
        {
            if (current.ContainsKey(key)) continue;
            if (_missingOnce.Remove(key)) ended.Add(f);   // missing twice running: it ended (last seen where it was)
            else { _missingOnce[key] = f; current[key] = f; }   // missing once: kept, with its last position, one more read
        }
        // a flight missing once stays "known" (above) so the second miss is noticed; anything still in
        // _missingOnce that reappeared was removed in the first loop
        _known = current;
        return (started, ended);
    }
}

/// <summary>
/// Which flights have had their "has started" said. A flight that leaves the map and returns without having landed
/// (its tracker froze and FS Airlines dropped it, or a read missed it) is the same flight and is not announced
/// again; once it has landed, the same pilot flying the same route again is a new flight.
/// </summary>
public sealed class FsaStartsSaid
{
    /// <summary>How long a start stays said without a landing (longer than any gap seen; a long-haul can drop late).</summary>
    public static readonly TimeSpan Window = TimeSpan.FromHours(6);

    private readonly Dictionary<string, DateTime> _said = new();

    /// <summary>True the first time (the start is to be announced, and is now remembered); false for a return.</summary>
    public bool FirstSaid(FsaLiveFlight f, DateTime nowUtc)
    {
        foreach (var old in _said.Where(kv => nowUtc - kv.Value > Window).Select(kv => kv.Key).ToList()) _said.Remove(old);
        if (_said.ContainsKey(f.Key)) return false;
        _said[f.Key] = nowUtc;
        return true;
    }

    /// <summary>The flight landed: its next start is a new flight.</summary>
    public void Landed(FsaLiveFlight f) => _said.Remove(f.Key);
}
