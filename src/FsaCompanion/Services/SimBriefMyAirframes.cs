using System.Globalization;
using System.Text.Json;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>One of the pilot's saved SimBrief airframes: its id ("347385_1734345584724"), type and last change.</summary>
/// <summary>A saved airframe in SimBrief's public list; <see cref="Passengers"/> 0 is a freighter, -1 not given.</summary>
public sealed record SimBriefAirframeRef(string Id, string Icao, DateTime ModifiedUtc, int Passengers = -1);

/// <summary>The weights kept with a type's airframe (kg), and what to call it ("Fenix Simulations (MSFS) - A320 CFM").</summary>
public sealed record SimBriefKeptWeights(string Id, string Label, double OewKg, double MzfwKg, double PaxKg);

/// <summary>One airframe SimBrief lists for a type, offered when booking: its id for the dispatch link, its name
/// ("A320-214"), who made it ("Fenix Simulations (MSFS) - A320 CFM (SL)", or "Default"), seats (0 a freighter, -1
/// not given) and weights (null when the list gives none).</summary>
public sealed record SimBriefAirframeChoice(string Id, string Name, string Comments, int Seats, FsaAirframeWeights? Weights)
{
    public bool IsDefault => SimBriefMyAirframes.PrefixOf(Id).Length == 0;
    public string Label => IsDefault ? $"SimBrief's default {Name}" : Comments.Length > 0 ? Comments : Name;
}

/// <summary>
/// Which listed airframe to start the choice on (pure): the one last chosen for this very aircraft, else the one
/// kept for the type, else an educated guess from the FS Airlines aircraft: the airframe whose name shares the most
/// of the type's own words ("BBJ", "900ER"), then one with exactly the aircraft's seats, then the one whose maximum zero fuel weight is nearest FS Airlines',
/// then the nearest seat count. A passenger booking never starts on a freighter.
/// </summary>
public static class SimBriefAirframeGuess
{
    public static int Index(IReadOnlyList<SimBriefAirframeChoice> choices, string? lastForAircraft, string? keptForType,
        string fsaTypeName, double? fsaMzfwKg, int? fsaSeats, bool freight)
    {
        if (choices.Count == 0) return -1;
        int at = lastForAircraft is { Length: > 0 } a ? IndexOf(choices, a) : -1;
        if (at < 0 && keptForType is { Length: > 0 } k) at = IndexOf(choices, k);
        if (at >= 0) return at;
        var words = fsaTypeName.Split(new[] { ' ', '-', '/', '(', ')' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length >= 2 && w.Any(char.IsLetter) && w.Any(char.IsUpper) && !Makers.Contains(w)).ToList();
        int best = -1;
        (int words, int sameSeats, double mzfw, int seats) bestScore = default;
        for (int i = 0; i < choices.Count; i++)
        {
            var c = choices[i];
            if (!freight && c.Seats == 0) continue;
            string text = c.Name + " " + c.Comments;
            // the airline fits its aircraft with the add-on's own seat count (BVI's 777-300ER has PMDG's 370, its
            // MD-11 TFDi's 282), so an airframe with exactly the aircraft's seats is very likely the one flown
            var score = (words: words.Count(w => text.Contains(w, StringComparison.OrdinalIgnoreCase)) + (freight && c.Seats == 0 ? 1 : 0),
                         sameSeats: fsaSeats is int same && same > 0 && c.Seats == same && !c.IsDefault ? 1 : 0,
                         mzfw: -(fsaMzfwKg is double m && c.Weights is { } w ? Math.Abs(w.MzfwKg - m) : double.MaxValue),
                         seats: -(fsaSeats is int n && c.Seats > 0 ? Math.Abs(c.Seats - n) : int.MaxValue));
            if (best < 0 || score.CompareTo(bestScore) > 0) { best = i; bestScore = score; }
        }
        return best < 0 ? 0 : best;
    }

    /// <summary>For an aircraft with no seats: the airframe kept for it, unless that is a passenger one and SimBrief
    /// lists a freighter for the type. Until 1.46.0 the choice hid the freighters, so a passenger airframe was all a
    /// pilot could pick (737-800BCF, 2026-12-21): it is asked again instead of used without a word.</summary>
    public static string? KeptForFreighter(IReadOnlyList<SimBriefAirframeChoice> choices, string? keptId) =>
        keptId != null && choices.Any(c => c.Seats == 0) && choices.FirstOrDefault(c => c.Id == keptId) is { Seats: > 0 } ? null : keptId;

    private static readonly HashSet<string> Makers = new(StringComparer.OrdinalIgnoreCase) { "Airbus", "Boeing", "Embraer", "Bombardier", "McDonnell", "Douglas", "ATR", "Cessna", "De", "Havilland", "Canada" };

    private static int IndexOf(IReadOnlyList<SimBriefAirframeChoice> choices, string id)
    {
        for (int i = 0; i < choices.Count; i++) if (choices[i].Id == id) return i;
        return -1;
    }
}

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
    /// <summary>The airframe last chosen for one FS Airlines aircraft (by its id): a pilot may fly the airline's
    /// 737-700 with one add-on and its BBJ with another, and both are "B737".</summary>
    public Dictionary<string, string> ByAircraft { get; set; } = new();
    /// <summary>The weights of the airframe kept for a type (same keys as <see cref="ByType"/>): the limit a booking
    /// of that type is checked against, known even when the latest plan is for another type.</summary>
    public Dictionary<string, SimBriefKeptWeights> Weights { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>When the pilot chose a type's airframe themselves: only a plan made after that replaces it.</summary>
    public Dictionary<string, DateTime> ChosenUtc { get; set; } = new(StringComparer.OrdinalIgnoreCase);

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
                _kept.ByType = new Dictionary<string, string>(_kept.ByType ?? new(), StringComparer.OrdinalIgnoreCase);
                _kept.Weights = new Dictionary<string, SimBriefKeptWeights>(_kept.Weights ?? new(), StringComparer.OrdinalIgnoreCase);
                _kept.ChosenUtc = new Dictionary<string, DateTime>(_kept.ChosenUtc ?? new(), StringComparer.OrdinalIgnoreCase);
                _kept.ByAircraft ??= new();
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
            // an airframe the pilot chose when booking stands until a plan made after that choice says otherwise
            if (ChosenUtc.TryGetValue(icao, out var chosen) && (plan.GeneratedUtc is not { } made || made <= chosen)) return changed;
            if (!ByType.TryGetValue(icao, out var had) || had != plan.AirframeId) { ByType[icao] = plan.AirframeId; changed = true; }
            if (plan.MzfwKg > 0)
            {
                var w = new SimBriefKeptWeights(plan.AirframeId, "your SimBrief airframe for the " + plan.AircraftIcao.ToUpperInvariant(), plan.OewKg, plan.MzfwKg, plan.PaxKg);
                if (!Weights.TryGetValue(icao, out var hadW) || hadW != w) { Weights[icao] = w; changed = true; }
            }
        }
        return changed;
    }

    /// <summary>The pilot chose this airframe for a booking of this type (and this FS Airlines aircraft): kept, with
    /// its weights, until a plan made later uses another. Saved; never throws.</summary>
    public static void Choose(string icao, bool freight, int aircraftId, SimBriefAirframeChoice choice, DateTime nowUtc)
    {
        lock (Lock)
        {
            var k = Kept;
            string key = Key(icao, freight && choice.Seats == 0);
            // a freight booking flown with a passenger airframe: the freighter kept before must not win in the link
            if (freight && choice.Seats != 0) { k.ByType.Remove(Key(icao, true)); k.Weights.Remove(Key(icao, true)); }
            k.ByType[key] = choice.Id;
            k.ChosenUtc[key] = nowUtc;
            if (choice.Weights is { } w) k.Weights[key] = new SimBriefKeptWeights(choice.Id, choice.Label, w.OewKg, w.MzfwKg, w.PaxKg);
            else k.Weights.Remove(key);
            if (aircraftId > 0) k.ByAircraft[aircraftId.ToString(CultureInfo.InvariantCulture)] = choice.Id;
            Save(k);
        }
    }

    /// <summary>The weights of the airframe kept for a type (a freight booking: its freighter first), or null.</summary>
    public FsaAirframeWeights? WeightsFor(string icao, bool freight = false)
    {
        if (string.IsNullOrWhiteSpace(icao)) return null;
        // only the weights of the airframe the link will name: a later plan with another airframe (and no weights
        // read) must not leave the old airframe's limit standing
        SimBriefKeptWeights? Of(string key) => Weights.TryGetValue(key, out var kept) && ByType.TryGetValue(key, out var id) && id == kept.Id ? kept : null;
        SimBriefKeptWeights? w = freight ? Of(Key(icao, true)) : null;
        w ??= Of(Key(icao, false));
        return w == null || w.MzfwKg <= 0 ? null : new FsaAirframeWeights(icao.Trim().ToUpperInvariant(), w.OewKg, w.MzfwKg, w.PaxKg, w.Label);
    }

    private static void Save(SimBriefMyAirframes k)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataFolder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(k));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("simbrief", $"my airframes save: {ex.Message}"); }
    }

    /// <summary>Learns from a plan and saves when anything changed; never throws.</summary>
    public static void Remember(SimBriefPlan plan)
    {
        lock (Lock)
        {
            var k = Kept;
            if (k.Learn(plan)) Save(k);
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
