using System.Globalization;
using System.Text.Json;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>One of the pilot's saved SimBrief airframes: its id ("347385_1734345584724"), type and last change.</summary>
/// <summary>A saved airframe in SimBrief's public list; <see cref="Passengers"/> 0 is a freighter, -1 not given.</summary>
public sealed record SimBriefAirframeRef(string Id, string Icao, DateTime ModifiedUtc, int Passengers = -1);

/// <summary>
/// The pilot's own SimBrief airframes, so Plan in SimBrief can name the right one for any booked type. SimBrief keeps
/// a dispatch link's passengers and freight only when "type=" names the pilot's saved airframe; a bare type such as
/// "type=A35K" leaves both on Auto (measured 2026-12-07). Two sources, the first that knows the type wins:
/// <list type="number">
/// <item>the airframe of every plan read, remembered per type on this computer (my-simbrief-airframes.json);</item>
/// <item>SimBrief's public aircraft list (already kept for a week, <see cref="SimBriefAirframes"/>): a saved
/// airframe's id starts with the number of the account that made it ("347385_" is iniBuilds, which publishes one per
/// aircraft; G-KXWB is theirs), so the list gives the airframes of every account the pilot has planned with. Used
/// ONLY when exactly one of them is of the booked type: iniBuilds lists four A330-300s (GE, RR and two freighters),
/// and picking one would plan a passenger flight on a freighter.</item>
/// </list>
/// Otherwise the link keeps its bare type: SimBrief then plans on its own default airframe.
/// </summary>
public sealed class SimBriefMyAirframes
{
    /// <summary>The accounts whose airframes the pilot has planned with ("347385" in "347385_1734345584724").</summary>
    public List<string> Accounts { get; set; } = new();
    public bool? PlansInPounds { get; set; }
    public Dictionary<string, string> ByType { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    private static string FilePath => Path.Combine(AppPaths.DataFolder, "my-simbrief-airframes.json");
    private static readonly object Lock = new();
    private static SimBriefMyAirframes? _kept;

    public static SimBriefMyAirframes Kept
    {
        get
        {
            lock (Lock)
            {
                if (_kept != null) return _kept;
                try
                {
                    _kept = File.Exists(FilePath) ? JsonSerializer.Deserialize<SimBriefMyAirframes>(File.ReadAllText(FilePath)) : null;
                }
                catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
                {
                    Log.Warn("simbrief", $"my airframes: {ex.Message}");
                }
                _kept ??= new();
                _kept.ByType = new Dictionary<string, string>(_kept.ByType, StringComparer.OrdinalIgnoreCase);
                return _kept;
            }
        }
    }

    /// <summary>The account number in a saved airframe's id ("347385" in "347385_1734345584724"), or empty for a
    /// SimBrief default airframe, whose id is its type ("A35K").</summary>
    public static string PrefixOf(string airframeId)
    {
        int u = airframeId.IndexOf('_');
        return u > 0 && airframeId[..u].All(char.IsDigit) ? airframeId[..u] : "";
    }

    /// <summary>Learns from a plan just read: its airframe for its type, the pilot's number and units. True when
    /// anything changed.</summary>
    public bool Learn(SimBriefPlan plan)
    {
        bool changed = false;
        if (PlansInPounds != plan.PlansInPounds) { PlansInPounds = plan.PlansInPounds; changed = true; }
        string prefix = PrefixOf(plan.AirframeId);
        if (prefix.Length > 0 && plan.AircraftIcao.Length > 0)
        {
            if (!Accounts.Contains(prefix)) { Accounts.Add(prefix); changed = true; }
            // a freighter is kept apart from the type's passenger airframe: SimBrief files the A330-300F under A333,
            // and a passenger booking must never be planned on it (no seats: SimBrief would drop the passengers)
            string icao = Key(plan.AircraftIcao, freighter: plan.AirframePassengers == 0);
            if (!ByType.TryGetValue(icao, out var had) || had != plan.AirframeId) { ByType[icao] = plan.AirframeId; changed = true; }
        }
        return changed;
    }

    /// <summary>Learns from a plan and saves when anything changed; never throws.</summary>
    public static void Remember(SimBriefPlan plan)
    {
        lock (Lock)
        {
            var k = Kept;
            if (!k.Learn(plan)) return;
            try
            {
                Directory.CreateDirectory(AppPaths.DataFolder);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(k));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("simbrief", $"my airframes save: {ex.Message}"); }
        }
    }

    /// <summary>
    /// The airframe to name for a booked type (pure): the one remembered for it, else the ONE listed airframe of that
    /// type from an account the pilot has planned with, else null (none, or several to choose between).
    /// </summary>
    public static string? Pick(string icao, SimBriefMyAirframes mine, IEnumerable<SimBriefAirframeRef> listed, bool freight = false)
    {
        if (string.IsNullOrWhiteSpace(icao)) return null;
        // a freight booking takes a remembered freighter first, then the passenger airframe (it carries cargo too);
        // a passenger booking only ever the passenger one
        if (freight && mine.ByType.TryGetValue(Key(icao, true), out var f) && f.Length > 0) return f;
        if (mine.ByType.TryGetValue(Key(icao, false), out var id) && id.Length > 0) return id;
        var candidates = listed.Where(a => mine.Accounts.Contains(PrefixOf(a.Id)) && a.Icao.Equals(icao.Trim(), StringComparison.OrdinalIgnoreCase)
                                           && (freight ? a.Passengers <= 0 : a.Passengers != 0))
                               .Select(a => a.Id).Distinct().ToList();
        return candidates.Count == 1 ? candidates[0] : null;
    }

    /// <summary>The memory's key for a type: "A333", or "A333/F" for its freighter.</summary>
    public static string Key(string icao, bool freighter) => icao.Trim().ToUpperInvariant() + (freighter ? "/F" : "");

    /// <summary>The airframe to name for a booked type, learning from <paramref name="latest"/> first.</summary>
    public static async Task<string?> ForAsync(string icao, SimBriefPlan? latest, bool freight = false)
    {
        if (latest != null) Remember(latest);
        var mine = Kept;
        if (string.IsNullOrWhiteSpace(icao)) return null;
        string? known = Pick(icao, mine, Array.Empty<SimBriefAirframeRef>(), freight);
        if (known != null || mine.Accounts.Count == 0) return known;
        return Pick(icao, mine, await SimBriefAirframes.PilotAirframesAsync(mine.Accounts), freight);
    }

    /// <summary>Every saved airframe in SimBrief's public aircraft list made by one of these accounts (pure).</summary>
    public static List<SimBriefAirframeRef> ParseListed(JsonElement root, IReadOnlyCollection<string> accounts)
    {
        var found = new List<SimBriefAirframeRef>();
        if (root.ValueKind != JsonValueKind.Object || accounts.Count == 0) return found;
        foreach (var type in root.EnumerateObject())
        {
            if (type.Value.ValueKind != JsonValueKind.Object || !type.Value.TryGetProperty("airframes", out var list) || list.ValueKind != JsonValueKind.Array) continue;
            foreach (var a in list.EnumerateArray())
            {
                string id = a.TryGetProperty("airframe_internal_id", out var i) && i.ValueKind == JsonValueKind.String ? i.GetString() ?? "" : "";
                if (!accounts.Contains(PrefixOf(id))) continue;
                string icao = a.TryGetProperty("airframe_icao", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() ?? "" : "";
                DateTime modified = a.TryGetProperty("modified_time", out var m) && m.ValueKind == JsonValueKind.String
                    && DateTime.TryParse(m.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) ? t : DateTime.MinValue;
                int seats = a.TryGetProperty("airframe_passengers", out var sp) && sp.ValueKind == JsonValueKind.Number && sp.TryGetInt32(out int n) ? n : -1;
                if (icao.Length > 0) found.Add(new SimBriefAirframeRef(id, icao.Trim().ToUpperInvariant(), modified, seats));
            }
        }
        return found;
    }
}
