using System.Text.Json;
using System.Text.RegularExpressions;
using FsaCompanion.NavData;

namespace FsaCompanion.Services;

/// <summary>What SayIntentions has planned for the arrival, read from its flight.json.</summary>
/// <param name="Destination">The flight's destination ICAO, upper case ("" when SI has none).</param>
/// <param name="Gate">SI's assigned gate as it publishes it ("Terminal 3 Gate J1"), or "" before one is assigned.</param>
public sealed record SayIntentionsArrival(string Destination, string Gate, double? GateLatitude, double? GateLongitude);

/// <summary>
/// Reads the arrival gate SayIntentions has assigned (%LOCALAPPDATA%\SayIntentionsAI\flight.json), and finds that
/// stand in the navigation database. SayIntentions only ever assigns an ARRIVAL gate, at its flight's destination.
/// flight.json also holds the pilot's e-mail and API key: only the four fields above are read, and nothing from the
/// file is ever logged.
/// </summary>
public static class SayIntentionsStand
{
    /// <summary>SI rewrites flight.json while it runs; a file older than this is a session that has ended.</summary>
    public static readonly TimeSpan ActiveWithin = TimeSpan.FromMinutes(10);

    /// <summary>A flight.json this fresh counts as SayIntentions running even when its program is not found by name.</summary>
    public static readonly TimeSpan SureWithin = TimeSpan.FromMinutes(2);

    /// <summary>
    /// SayIntentions is running now: its flight.json written within <see cref="ActiveWithin"/>, and its program
    /// (SayIntentionsAI.exe) running, or the file written within <see cref="SureWithin"/>. The program check is what
    /// tells a pilot who has just closed SayIntentions (to fly on VATSIM, say) from one still using it: the file stays
    /// fresh for ten minutes after it closes. Pure, for tests.
    /// </summary>
    public static bool IsRunning(DateTime? lastWriteUtc, bool programRunning, DateTime nowUtc) =>
        lastWriteUtc is { } w && nowUtc - w <= ActiveWithin && (programRunning || nowUtc - w <= SureWithin);

    /// <summary>Reads of flight.json in a row that must fail before a stand SayIntentions assigned is let go while
    /// its program still runs: SI rewrites the file as it goes, so one read can catch it half-written.</summary>
    public const int MissesBeforeGone = 3;

    /// <summary>Whether the last good SayIntentions reading still stands after <paramref name="missesInARow"/> failed
    /// reads: yes while SayIntentions runs and fewer than <see cref="MissesBeforeGone"/> reads have failed. Pure.</summary>
    public static bool StillAssigned(int missesInARow, bool running) => running && missesInARow < MissesBeforeGone;

    private static (DateTime at, bool running) _program = (DateTime.MinValue, false);

    /// <summary>Whether SayIntentions is running now (<see cref="IsRunning(DateTime?, bool, DateTime)"/>); the program
    /// is looked for at most every 10 seconds. Never throws.</summary>
    public static bool Running()
    {
        try
        {
            var file = new FileInfo(FlightJsonPath);
            if (!file.Exists) return false;
            if (DateTime.UtcNow - _program.at > TimeSpan.FromSeconds(10))
            {
                var ps = System.Diagnostics.Process.GetProcessesByName("SayIntentionsAI");
                _program = (DateTime.UtcNow, ps.Length > 0);
                foreach (var p in ps) p.Dispose();
            }
            return IsRunning(file.LastWriteTimeUtc, _program.running, DateTime.UtcNow);
        }
        catch { return false; }
    }

    public static string FlightJsonPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SayIntentionsAI", "flight.json");

    /// <summary>SI's arrival plan when SayIntentions is running (flight.json written within <see cref="ActiveWithin"/>),
    /// else null. Never throws.</summary>
    public static SayIntentionsArrival? ReadActive()
    {
        try
        {
            var file = new FileInfo(FlightJsonPath);
            if (!Running()) return null;
            using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(stream);
            return Parse(doc.RootElement);
        }
        catch { return null; }
    }

    /// <summary>The arrival fields of a flight.json document (pure, for tests).</summary>
    public static SayIntentionsArrival Parse(JsonElement root)
    {
        var details = Obj(root, "flight_details") ?? root;
        var flight = Obj(details, "current_flight");
        if (flight is not { } f) return new("", "", null, null);
        string dest = Str(f, "flight_destination").Trim().ToUpperInvariant();
        string gate = FirstNonEmpty(Str(f, "assigned_gate"), Str(f, "parking"), Str(f, "gate"));
        double? lat = Num(f, "assigned_gate_lat"), lon = Num(f, "assigned_gate_lon");
        if (lat == 0 && lon == 0) lat = lon = null;   // two absent numbers read as zero: null island is no stand
        return new(dest, gate.Trim(), lat, lon);
    }

    /// <summary>
    /// The stand SI means: by name first (SI's "Terminal 3 Gate J1" is stand J1, its "B06" is the database's
    /// "B 6"), else the nearest parkable stand to SI's published position — within twice that stand's radius (the
    /// position is the nose stop, which sits out from the stand's centre by the size of the aircraft) and never
    /// beyond 150 m. Null when neither finds one. <paramref name="byName"/> says which way it was found.
    /// </summary>
    public static NavStand? Resolve(SayIntentionsArrival si, IReadOnlyList<NavStand> stands, out bool byName)
    {
        byName = false;
        string want = Key(si.Gate);
        if (want.Length > 0)
        {
            var named = stands.Where(s => s.IsParkable && Key(s.Identity) == want).ToList();
            if (named.Count == 1) { byName = true; return named[0]; }
        }
        if (si.GateLatitude is double lat && si.GateLongitude is double lon)
        {
            return stands.Where(s => s.IsParkable)
                .Select(s => (s, m: StandPicker.Metres(lat, lon, s.Latitude, s.Longitude)))
                .Where(x => x.m <= Math.Min(150, Math.Max(2 * x.s.RadiusM, 15)))
                .OrderBy(x => x.m).Select(x => x.s).FirstOrDefault();
        }
        return null;
    }

    /// <summary>
    /// A stand name reduced to what identifies it: what follows the last gate/stand/parking/spot word ("Terminal 3
    /// Gate J1" → "J1"), letters and digits only, upper case, padding zeros gone ("B06" → "B6", "100" stays "100").
    /// </summary>
    public static string Key(string? name)
    {
        string n = (name ?? "").Trim();
        var words = Regex.Matches(n, @"\b(?:gate|stand|parking|spot)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (words.Count > 0) n = n[(words[^1].Index + words[^1].Length)..];
        n = Regex.Replace(n.ToUpperInvariant(), "[^A-Z0-9]", "");
        return Regex.Replace(n, "(?<![0-9])0+(?=[0-9])", "");
    }

    private static JsonElement? Obj(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : null;

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) ? v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? "",
            JsonValueKind.Number => v.GetRawText(),
            _ => "",
        } : "";

    private static double? Num(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d)) return d;
        if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out d)) return d;
        return null;
    }

    private static string FirstNonEmpty(params string[] s) => s.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? "";
}
