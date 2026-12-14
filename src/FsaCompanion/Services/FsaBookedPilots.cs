using System.Globalization;
using System.Text.RegularExpressions;

namespace FsaCompanion.Services;

/// <summary>A pilot in the airline page's pilot list (crew centre, signed in), with the state FS Airlines marks
/// beside them: "Flight booked", "Enroute", "Hanging around".</summary>
public sealed record FsaPilotState(int PilotId, string VaId, string Name, string Location, string State)
{
    public bool HasBooked => State.StartsWith("Flight booked", StringComparison.OrdinalIgnoreCase);
    public bool Flying => State.StartsWith("Enroute", StringComparison.OrdinalIgnoreCase);
    /// <summary>The airline rank ("Manager", "Trainee"); empty when not known.</summary>
    public string Rank { get; init; } = "";
    /// <summary>"Dec 03, 07:10" or "08 Jul 2026" as the site writes it; empty when not known.</summary>
    public string LastActive { get; init; } = "";
}

/// <summary>A pilot's booked flight as their profile page shows it (the "Booked flight" box): number ("BVI0805" or
/// "CHARTER"), the aircraft TYPE ("B752", never the registration), both cities, and the airport the pilot is at.</summary>
public sealed record FsaProfileBooking(int PilotId, string Number, string AircraftType, string From, string To, string LocationIcao)
{
    /// <summary>Scheduled departure, UTC, "1904"; empty when the box shows none.</summary>
    public string DepTime { get; init; } = "";
}

/// <summary>Who booked one of the hangar list's flights and with what. <see cref="Registration"/> is empty when the
/// aircraft could not be told apart from the airline's other aircraft (only its type is known then).</summary>
public sealed record FsaBookedBy(string Pilot, string AircraftType, string Registration, bool Mine = false)
{
    /// <summary>The pilot's FS Airlines id (two pilots can share a name: BVI has two of one name).</summary>
    public int PilotId { get; init; }
}

/// <summary>
/// The airline's booked flights that have not started and who booked them, from its own website pages (never the API).
/// The public list of them went with the old website (2026-12-13). The airline's crew-centre page marks each pilot "Flight booked",
/// and that pilot's profile shows the booked flight (number, type, both cities). Measured 2026-12-03: marshall
/// fairbrother's profile showed "CHARTER, B752, Douala to Entebbe" while the airline page marked him "Flight booked".
/// The registration is not on any of those pages: it is the airline's one booked aircraft of that type parked where the
/// pilot is, when there is exactly one. Pure, so it is tested without the site.
/// </summary>
public static class FsaBookedPilots
{
    private static readonly Regex Row = new(@"<tr[^>]*>(.*?)</tr>", RegexOptions.Singleline | RegexOptions.CultureInvariant);
    private static readonly Regex Cell = new(@"<td([^>]*)>(.*?)(?=<td|$)", RegexOptions.Singleline | RegexOptions.CultureInvariant);
    private static readonly Regex ProfileLink = new(@"status=profile&(?:amp;)?status2=logged&(?:amp;)?va=\d+&(?:amp;)?p=(\d+)", RegexOptions.CultureInvariant);
    private static readonly Regex TitleAttr = new(@"title\s*=\s*['""]([^'""]*)['""]", RegexOptions.CultureInvariant);

    /// <summary>The pilot list of the airline's crew-centre page (<c>tablePilots</c>); null when the page has none
    /// (not signed in, or the site changed) — never an empty list for that.</summary>
    public static List<FsaPilotState>? ParsePilotList(string? html)
    {
        if (string.IsNullOrEmpty(html)) return null;
        int at = html.IndexOf("id=\"tablePilots\"", StringComparison.Ordinal);
        if (at < 0) at = html.IndexOf("id='tablePilots'", StringComparison.Ordinal);
        if (at < 0) return null;
        int end = html.IndexOf("</table>", at, StringComparison.OrdinalIgnoreCase);
        string table = end > at ? html[at..end] : html[at..];
        var list = new List<FsaPilotState>();
        foreach (Match r in Row.Matches(table))
        {
            string raw = r.Groups[1].Value;
            var link = ProfileLink.Match(raw);
            if (!link.Success) continue;   // the heading row
            var cells = Cell.Matches(raw).Cast<Match>().ToList();
            if (cells.Count < 6) continue;
            string state = "";
            // the state cell is the one carrying a title (the coloured circle): "Flight booked PLATINUM Account"
            foreach (var c in cells)
                if (TitleAttr.Match(c.Groups[1].Value) is { Success: true } t && t.Groups[1].Value.Trim().Length > 0) { state = FsaLiveFlights.Clean(t.Groups[1].Value); break; }
            list.Add(new FsaPilotState(int.Parse(link.Groups[1].Value, CultureInfo.InvariantCulture),
                FsaLiveFlights.Clean(cells[0].Groups[2].Value), FsaLiveFlights.Clean(cells[1].Groups[2].Value),
                FsaLiveFlights.Clean(cells[3].Groups[2].Value), state)
            {
                Rank = FsaLiveFlights.Clean(cells[2].Groups[2].Value),
                LastActive = FsaLiveFlights.Clean(cells[4].Groups[2].Value),
            });
        }
        return list;
    }

    private static readonly Regex LocationIcao = new(@"<td>\s*Location\s*</td>\s*<td>.*?/([A-Z0-9]{3,4})\s*</a>", RegexOptions.Singleline | RegexOptions.CultureInvariant);

    /// <summary>The "Booked flight" box of a pilot's profile page; null when the profile shows no booked flight.</summary>
    public static FsaProfileBooking? ParseProfileBooking(int pilotId, string? html)
    {
        if (string.IsNullOrEmpty(html)) return null;
        int head = html.IndexOf(">Booked flight<", StringComparison.OrdinalIgnoreCase);
        if (head < 0) return null;
        int start = html.IndexOf("<table", head, StringComparison.OrdinalIgnoreCase);
        int end = start < 0 ? -1 : html.IndexOf("</table>", start, StringComparison.OrdinalIgnoreCase);
        if (start < 0 || end < 0) return null;
        // rows: the state ("In Hangar"), then number | date | time | type | airline, then from | to
        var rows = Row.Matches(html[start..end]).Cast<Match>()
            .Select(r => Cell.Matches(r.Groups[1].Value).Cast<Match>().Select(c => FsaLiveFlights.Clean(c.Groups[2].Value)).ToList())
            .Where(c => c.Any(x => x.Length > 0)).ToList();
        int flight = rows.FindIndex(c => c.Count >= 4 && c[0].Length > 0 && c[0] != "In Hangar");
        if (flight < 0 || flight + 1 >= rows.Count) return null;
        var f = rows[flight];
        var cities = rows[flight + 1].Where(c => c.Length > 0).ToList();
        if (cities.Count < 2) return null;
        string icao = LocationIcao.Match(html) is { Success: true } m ? m.Groups[1].Value : "";
        // the time is written "19.04"
        string dep = Regex.Match(f[2], @"^(\d{1,2})[.:](\d{2})$", RegexOptions.CultureInvariant) is { Success: true } t ? t.Groups[1].Value.PadLeft(2, '0') + t.Groups[2].Value : "";
        return new FsaProfileBooking(pilotId, f[0], f[3], cities[0], cities[1], icao) { DepTime = dep };
    }

    /// <summary>The hangar list: one row per booking read from a profile, earliest departure first.</summary>
    public static List<FsaBookedLive> Rows(IEnumerable<FsaProfileBooking> bookings) =>
        bookings.Select(b => new FsaBookedLive(b.Number, b.From, b.To, b.DepTime, ""))
            .OrderBy(r => r.DepTime, StringComparer.Ordinal).ThenBy(r => r.Number, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The hangar row a profile's booking is: the same number and both cities.</summary>
    public static bool Matches(FsaBookedLive row, FsaProfileBooking b) =>
        Same(row.Number, b.Number) && Same(row.From, b.From) && Same(row.To, b.To);

    /// <summary>
    /// Who booked each hangar row (by <see cref="Key"/>), from the profiles read. A row two profiles both match (two
    /// charters between the same cities) is left out: naming the wrong pilot is worse than naming none. The registration
    /// is the one aircraft of the booked type, at the pilot's airport, that the fleet list shows as booked and no other
    /// matched booking or <paramref name="ownAircraftId"/> already has; with none or several, only the type is given.
    /// The pilot's own booking (<paramref name="ownPilotId"/>) carries their own aircraft's registration.
    /// </summary>
    public static Dictionary<string, FsaBookedBy> Match(IReadOnlyList<FsaBookedLive> rows, IReadOnlyList<FsaProfileBooking> bookings,
        IReadOnlyDictionary<int, string> pilotNames, IReadOnlyList<FsaAircraft>? fleet,
        int ownPilotId = 0, int ownAircraftId = 0, string ownRegistration = "")
    {
        var result = new Dictionary<string, FsaBookedBy>();
        var matched = new List<(string key, FsaProfileBooking b)>();
        foreach (var row in rows)
        {
            var hits = bookings.Where(b => Matches(row, b)).ToList();
            if (hits.Count == 1) matched.Add((Key(row), hits[0]));
        }
        // a booking two rows claim (the same charter twice) says nothing about either
        matched = matched.GroupBy(m => m.b.PilotId).Where(g => g.Count() == 1).Select(g => g.First()).ToList();
        var bookedHere = (fleet ?? Array.Empty<FsaAircraft>())
            .Where(a => a.Id != ownAircraftId && IsBooked(a)).ToList();
        foreach (var (key, b) in matched)
        {
            if (b.PilotId == ownPilotId && ownPilotId > 0)
            {
                result[key] = new FsaBookedBy(pilotNames.TryGetValue(b.PilotId, out var me) ? me : "", b.AircraftType, ownRegistration, Mine: true) { PilotId = b.PilotId };
                continue;
            }
            var candidates = bookedHere.Where(a => Same(a.Icao, b.AircraftType) && b.LocationIcao.Length > 0 && Same(a.Location, b.LocationIcao)).ToList();
            // two pilots booked the same type at the same airport: which aircraft is whose cannot be told
            int sameTypeHere = matched.Count(m => m.b.PilotId != ownPilotId && Same(m.b.AircraftType, b.AircraftType) && Same(m.b.LocationIcao, b.LocationIcao));
            string reg = candidates.Count == 1 && sameTypeHere == 1 ? candidates[0].Registration : "";
            string name = pilotNames.TryGetValue(b.PilotId, out var n) ? n : "";
            if (name.Length > 0) result[key] = new FsaBookedBy(name, b.AircraftType, reg) { PilotId = b.PilotId };
        }
        return result;
    }

    public static string Key(FsaBookedLive row) => $"{row.Number}|{row.From}|{row.To}".ToUpperInvariant();

    private static bool IsBooked(FsaAircraft a) =>
        a.StatusText.Length > 0 ? a.StatusText.Equals("Booked", StringComparison.OrdinalIgnoreCase) : a.Status == 3;

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
