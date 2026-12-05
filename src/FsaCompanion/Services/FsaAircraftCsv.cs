using System.Globalization;
using System.Net.Http;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>
/// The airline's aircraft from the website's own export (the Fleets page's "Export Aircraft CSV",
/// /api/va/{va}/aircraft_csv, read with the pilot's website sign-in — not the API key, so it costs none of the
/// shared allowance). Read 2026-11-29: 274 aircraft with id, manufacturer, type, acdb_id, icao, registration, name,
/// fleet (its name), location, value, status ("Free For Booking", "Mothballed", "Being Sold",
/// "Transfer In Progress", "Booked"), fuel, state (the condition), last flight ("2025-04-22 19:33:47", the website's
/// Central European time),
/// total flights, total hours, last maintenance, leased from, lease expire. It is built when asked for: two downloads
/// an hour apart matched, and one taken after a flight already showed the aircraft at its arrival with the flight's
/// wear on its condition.
/// </summary>
public sealed partial class FsaWebsite
{
    /// <summary>The export was refused even right after signing in: this pilot may not download it (it sits under the
    /// Fleets page's Management Options). Remembered for the session, so it is not asked for again and again.</summary>
    public bool AircraftCsvRefused { get; private set; }

    public async Task<(List<FsaAircraft>? aircraft, string? error)> GetAircraftCsvAsync(int vaId, Func<Task<bool>> signIn)
    {
        if (AircraftCsvRefused) return (null, "this account may not download the aircraft export");
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (!_signedIn && !await signIn().ConfigureAwait(false)) return (null, "FS Airlines did not accept the username or password");
            try
            {
                string text = await _http.GetStringAsync($"{Base}/api/va/{vaId.ToString(CultureInfo.InvariantCulture)}/aircraft_csv").ConfigureAwait(false);
                if (!text.StartsWith("id,", StringComparison.Ordinal) && !text.TrimStart('\uFEFF').StartsWith("id,", StringComparison.Ordinal))
                {
                    // a page instead of the export: sign in once more; if that does not help, it is not this account's to have
                    if (attempt == 1) { AircraftCsvRefused = true; return (null, "this account may not download the aircraft export"); }
                    _signedIn = false;
                    continue;
                }
                return (FsaAircraftCsv.Parse(text), null);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                Log.Warn("fsairlines", $"aircraft export: {ex.Message}");
                return (null, "The FS Airlines website could not be reached");
            }
        }
        return (null, "The FS Airlines website kept asking to sign in");
    }
}

/// <summary>Pure: the export's rows as aircraft.</summary>
public static class FsaAircraftCsv
{
    public static List<FsaAircraft> Parse(string text)
    {
        var lines = text.TrimStart('\uFEFF').Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();
        if (lines.Count == 0) return new List<FsaAircraft>();
        var head = Split(lines[0]);
        int Col(string name) => head.FindIndex(h => h.Trim().Equals(name, StringComparison.OrdinalIgnoreCase));
        int id = Col("id"), man = Col("manufacturer"), type = Col("type"), acdb = Col("acdb_id"), icao = Col("icao"), reg = Col("registration"),
            name = Col("name"), fleet = Col("fleet"), loc = Col("location"), status = Col("status"), fuel = Col("fuel"), state = Col("state"),
            last = Col("last flight"), maint = Col("last maintenance"), flights = Col("total flights"), hours = Col("total hours"),
            leased = Col("leased from");
        var list = new List<FsaAircraft>();
        foreach (var line in lines.Skip(1))
        {
            var c = Split(line);
            string S(int i) => i >= 0 && i < c.Count ? c[i].Trim() : "";
            double D(int i) => double.TryParse(S(i), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;
            int I(int i) => int.TryParse(S(i), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;
            DateTime? T(int i) => DateTime.TryParse(S(i), CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? FromWebsiteTime(t) : null;
            if (I(id) == 0) continue;
            list.Add(new FsaAircraft(I(id), S(icao), S(reg), S(name), S(loc).ToUpperInvariant(), D(state), 0, D(fuel),
                S(status).Equals("Free For Booking", StringComparison.OrdinalIgnoreCase) ? 0 : 1, T(maint), I(acdb))
            {
                FleetName = S(fleet), StatusText = S(status), LastFlightUtc = T(last), Manufacturer = S(man), TypeName = S(type),
                TotalFlights = I(flights), TotalHours = TotalHours(S(hours)), LeasedFrom = S(leased),
            });
        }
        return list;
    }

    /// <summary>The export's "total hours": a plain number of hours, or "1230:30" should it ever be written as hours
    /// and minutes; 0 when it does not read.</summary>
    public static double TotalHours(string cell)
    {
        cell = cell.Trim();
        if (double.TryParse(cell, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) return Math.Max(0, v);
        var parts = cell.Split(':');
        return parts.Length >= 2 && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int h)
               && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int m) && h >= 0 && m is >= 0 and < 60
            ? h + m / 60.0 : 0;
    }

    /// <summary>
    /// The export's times are the website's own clock, Central European time, not UTC: measured 2026-11-29, a flight
    /// that blocked in at 19:10 UTC read "2026-11-29 20:10:40" as its last flight. Converted to UTC here.
    /// </summary>
    public static DateTime FromWebsiteTime(DateTime local)
    {
        var unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        foreach (string id in new[] { "Central European Standard Time", "Europe/Berlin" })
            try { return TimeZoneInfo.ConvertTimeToUtc(unspecified, TimeZoneInfo.FindSystemTimeZoneById(id)); }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException) { }
        return DateTime.SpecifyKind(local.AddHours(-1), DateTimeKind.Utc);   // no zone data: winter offset
    }

    /// <summary>One CSV line, honouring double quotes (a name or fleet may hold a comma).</summary>
    private static List<string> Split(string line)
    {
        var cells = new List<string>();
        var cur = new System.Text.StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char ch = line[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < line.Length && line[i + 1] == '"') { cur.Append('"'); i++; }
                else if (ch == '"') quoted = false;
                else cur.Append(ch);
            }
            else if (ch == '"') quoted = true;
            else if (ch == ',') { cells.Add(cur.ToString()); cur.Clear(); }
            else cur.Append(ch);
        }
        cells.Add(cur.ToString());
        return cells;
    }
}
