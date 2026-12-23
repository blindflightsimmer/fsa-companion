using System.Globalization;
using System.Text.Json;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>One aircraft type's weights as SimBrief has them (kg): empty, maximum zero fuel, and per passenger with a
/// bag. <see cref="Source"/> says where they came from, for the pilot ("the A20N in your latest SimBrief plan").</summary>
public sealed record FsaAirframeWeights(string Icao, double OewKg, double MzfwKg, double PaxKg, string Source);

/// <summary>
/// How many more kilograms of packages the booked aircraft can take before its zero fuel weight passes the maximum.
/// FS Airlines' own "free payload" on the Packages page knows nothing of a maximum zero fuel weight, so loading to it
/// could leave a booking the simulator aircraft cannot be loaded to (2026-12-02). The pilot loads the aircraft to the
/// booking's zero fuel weight (the briefing's ZFW, packages included), so the room is the type's MZFW less that, less a
/// small margin; with no briefing, SimBrief's own sum (empty + passengers with bags + the booking's cargo). Pure.
/// </summary>
public static class FsaPayloadRoom
{
    /// <summary>Kept under the maximum, so rounding on either side never tips the load over it.</summary>
    public const double MarginKg = 50;

    /// <summary>The room in kg (negative: already over by that much), or null when it cannot be worked out.</summary>
    public static double? Room(FsaAirframeWeights? w, double? bookingZfwKg, int passengers, double cargoKg)
    {
        if (w == null || w.MzfwKg <= 0) return null;
        double zfw;
        if (bookingZfwKg is double z && z > 0) zfw = z;
        else if (w.OewKg > 0 && (w.PaxKg > 0 || passengers <= 0)) zfw = w.OewKg + Math.Max(0, passengers) * w.PaxKg + Math.Max(0, cargoKg);
        else return null;
        return Math.Floor(w.MzfwKg - zfw - MarginKg);
    }

    /// <summary>The Ready list's warning when the booking's zero fuel weight (the briefing's) is over the type's
    /// maximum, so the simulator aircraft cannot be loaded to it; null when within it or not known. It says how much of
    /// the excess is packages (<paramref name="packagesKg"/>, the briefing's Packages line): unloading is offered only
    /// as far as it helps, because the rest is FS Airlines' own load for the booking, which the pilot cannot change
    /// (a B752 booking 1,814 kg over with one 181 kg package was told to unload it, 2026-12-02).</summary>
    public static string? OverLine(FsaAirframeWeights? w, double? bookingZfwKg, double? packagesKg = null)
    {
        if (w == null || w.MzfwKg <= 0 || bookingZfwKg is not double z || z <= w.MzfwKg) return null;
        double over = z - w.MzfwKg;
        string head = FormattableString.Invariant(
            $"The booking's zero fuel weight, {FsaWeight.Text(z)}, is {FsaWeight.Text(over)} over the maximum zero fuel weight of {FsaWeight.Text(w.MzfwKg)} ({w.Source}), so the aircraft cannot be loaded to it.");
        const string own = "FS Airlines' own passengers, bags, cargo and empty weight for this aircraft";
        if (packagesKg is not double pk) return head + " Unload my packages takes off any packages you loaded.";
        if (pk < 1) return head + $" None of it is packages: it is {own}, which you cannot change. Load the aircraft to its maximum instead.";
        if (pk >= over) return head + FormattableString.Invariant($" Your packages weigh {FsaWeight.Text(pk)}: Unload my packages brings it within the maximum.");
        return head + FormattableString.Invariant(
            $" Your packages are only {FsaWeight.Text(pk)} of that, so unloading them would still leave it {FsaWeight.Text(over - pk)} over; the rest is {own}, which you cannot change. Load the aircraft to its maximum instead.");
    }

    /// <summary>
    /// What is said when no package fits in the room left under the maximum zero fuel weight: how little is left,
    /// why (the booking's own load), and for a charter what to do about it. It used to end with the sentence meant
    /// for a load that goes ahead ("That keeps the aircraft within the maximum"), which made no sense (2026-12-05).
    /// </summary>
    public static string NoneFitWords(string destIcao, double roomKg, double? mzfwKg, string source, double? bookingZfwKg, bool charter)
    {
        string max = mzfwKg is double m && m > 0
            ? FormattableString.Invariant($"the maximum zero fuel weight of {FsaWeight.Text(m)}") + (source.Length > 0 ? $" ({source})" : "")
            : "the maximum zero fuel weight";
        string why = bookingZfwKg is double z && z > 0
            ? FormattableString.Invariant($", because the booking's own passengers and cargo already come to {FsaWeight.Text(z)}")
            : "";
        return FormattableString.Invariant($"No packages to {destIcao} fit: only {FsaWeight.Text(Math.Max(0, roomKg))} is left under {max}{why}.") +
               (charter ? " To carry packages on a charter, book it with less cargo." : "");
    }

    /// <summary>FS Airlines' weight for a passenger with a bag (77 + 25 kg) and for a cabin crew member, and one
    /// crew member per this many seats (9 on 450 seats, 3 on 121), as its briefings show.</summary>
    public const double FsaPaxKg = 102, FsaCrewKg = 85;
    public const int SeatsPerCrew = 50;
    /// <summary>Kept under the maximum before a booking, where the passengers are an estimate.</summary>
    public const double PreBookingMarginKg = 250;

    /// <summary>
    /// The room for packages on an aircraft BEFORE it is booked, kg: what the lower maximum zero fuel weight (FS
    /// Airlines' and SimBrief's) leaves after FS Airlines' empty weight, a full cabin and its crew, less a margin; and
    /// never more than the plan's cargo when the pilot flies a SimBrief plan (<paramref name="planCargoKg"/>). FS
    /// Airlines fills what is left with its own cargo when the flight is booked, so packages loaded first take the
    /// room that cargo would have had (they pay several times more per kg). Null when it cannot be worked out. Pure.
    /// </summary>
    public static double? PreBookingRoom(double? fsaMzfwKg, double? simMzfwKg, double? fsaDowKg, int? seats, double? planCargoKg, double? airframeCargoKg = null)
    {
        double? mzfw = (fsaMzfwKg, simMzfwKg) switch
        {
            (double a and > 0, double b and > 0) => Math.Min(a, b),
            (double a and > 0, _) => a,
            (_, double b and > 0) => b,
            _ => null,
        };
        double? room = null;
        if (mzfw is double m && fsaDowKg is double dow && dow > 0 && seats is int n && n >= 0)
            room = Math.Floor(m - dow - n * FsaPaxKg - Math.Ceiling(n / (double)SeatsPerCrew) * FsaCrewKg - PreBookingMarginKg);
        if (planCargoKg is double pc && pc >= 0) room = room is double r ? Math.Min(r, Math.Floor(pc)) : Math.Floor(pc);
        // what the pilot's own SimBrief airframe can carry beside a full cabin: never more packages than that
        if (airframeCargoKg is double af) room = room is double r2 ? Math.Min(r2, Math.Max(0, af)) : Math.Max(0, af);
        return room;
    }

    /// <summary>
    /// The most cargo (FS Airlines' own and packages together) the pilot's SimBrief airframe can carry beside this
    /// many passengers, kg: its maximum zero fuel weight less its empty weight and the passengers at ITS weight each,
    /// less the margin. That is the sum SimBrief makes, so a plan at this load is within the airframe's maximum and
    /// its fuel figures are for the aircraft as loaded. Negative: the passengers alone are over by that much. Null
    /// when the airframe's weights are not all known.
    /// </summary>
    public static double? AirframeCargoRoom(FsaAirframeWeights? w, int passengers)
    {
        // a freighter's airframe may give no passenger weight, and none is needed for it
        if (w == null || w.MzfwKg <= 0 || w.OewKg <= 0 || (w.PaxKg <= 0 && passengers > 0)) return null;
        return Math.Floor(w.MzfwKg - w.OewKg - Math.Max(0, passengers) * w.PaxKg - MarginKg);
    }

    /// <summary>
    /// Said before a scheduled flight is booked, when FS Airlines will load more than the pilot's airframe can carry:
    /// FS Airlines fills its own generic aircraft (its maximum zero fuel weight less its empty weight, a full cabin
    /// and the crew, up to the type's cargo space), and nobody can limit a scheduled flight's load. Null when it
    /// fits (within 100 kg) or a figure is missing. <paramref name="packedKg"/>: packages already loaded, which
    /// take that room first on both sides. Pure.
    /// </summary>
    public static string? ScheduledOverWords(FsaAirframeWeights? w, double? fsaMzfwKg, double? fsaDowKg, double? fsaCargoSpaceKg, int? seats)
    {
        if (seats is not int n || fsaMzfwKg is not double mz || fsaDowKg is not double dow || AirframeCargoRoom(w, n) is not double room) return null;
        double fsaCargo = mz - dow - n * FsaPaxKg - Math.Ceiling(n / (double)SeatsPerCrew) * FsaCrewKg;
        if (fsaCargoSpaceKg is double space && space > 0) fsaCargo = Math.Min(fsaCargo, space);
        double over = Math.Max(0, fsaCargo) - (room - CrewKg(n));
        if (over < 100) return null;
        return FormattableString.Invariant($"{(n > 0 ? "With a full cabin, FS Airlines" : "FS Airlines")} can load about {FsaWeight.Text(over)} more than {w!.Source} can carry (its maximum zero fuel weight is {FsaWeight.Text(w.MzfwKg)}). A scheduled flight's load cannot be limited: Plan in SimBrief will leave off what does not fit, and you load the aircraft to the plan. ");
    }

    /// <summary>The cabin crew FS Airlines adds for this many seats, kg. Its SimBrief link carries them in the
    /// freight (BVI0090: 75 kg cargo + 5,400 kg packages + 340 kg crew = "cargo=5.815"), so the cargo and packages
    /// an airframe has room for are less by this.</summary>
    public static double CrewKg(int seats) => Math.Ceiling(Math.Max(0, seats) / (double)SeatsPerCrew) * FsaCrewKg;

    /// <summary>The most passengers the airframe can carry with no cargo at all (the crew still on board); null when not known.</summary>
    public static int? AirframeMaxPassengers(FsaAirframeWeights? w, int seats)
    {
        if (w == null || w.MzfwKg <= 0 || w.OewKg <= 0 || w.PaxKg <= 0) return null;
        return (int)Math.Max(0, Math.Floor((w.MzfwKg - w.OewKg - CrewKg(seats) - MarginKg) / w.PaxKg));
    }

    /// <summary>What Plan in SimBrief says when the booked cargo does not fit the airframe; null when it fits or is not known.</summary>
    public static string? TrimmedCargoWords(FsaAirframeWeights? w, int passengers, double cargoKg, out double sendKg)
    {
        sendKg = cargoKg;
        if (AirframeCargoRoom(w, passengers) is not double room || cargoKg <= room) return null;
        sendKg = Math.Max(0, room);
        string max = FormattableString.Invariant($"{w!.Source} has a maximum zero fuel weight of {FsaWeight.Text(w.MzfwKg)}");
        return room < 0
            ? FormattableString.Invariant($"{max}, and the {passengers} booked passengers alone are {FsaWeight.Text(-room)} over it, so the plan is made with no freight and SimBrief may still call it overweight. Load the aircraft to its maximum.")
            : FormattableString.Invariant($"{max}, so the plan carries {FsaWeight.Text(sendKg)} of the booked {FsaWeight.Text(cargoKg)} of freight; {FsaWeight.Text(cargoKg - sendKg)} is left off. Load the aircraft to the plan.");
    }

    /// <summary>The weights in the pilot's SimBrief plan when it is for this type; null otherwise.</summary>
    public static FsaAirframeWeights? FromPlan(SimBriefPlan? plan, string icao)
    {
        if (plan == null || plan.MzfwKg <= 0 || icao.Length == 0 || !plan.AircraftIcao.Equals(icao, StringComparison.OrdinalIgnoreCase)) return null;
        return new FsaAirframeWeights(icao.ToUpperInvariant(), plan.OewKg, plan.MzfwKg, plan.PaxKg, $"the {icao.ToUpperInvariant()} in your latest SimBrief plan");
    }
}

/// <summary>
/// SimBrief's public aircraft list (<c>simbrief.com/api/inputs.airframes.json</c>, about 1 MB, no sign-in): each type's
/// default airframe carries its empty weight, maximum zero fuel weight and passenger and bag weights. Kept on disk for
/// a day; a stale copy is used while a new one downloads and when SimBrief cannot be reached, and nothing at all is better than a guess.
/// </summary>
public static class SimBriefAirframes
{
    public const string Url = "https://www.simbrief.com/api/inputs.airframes.json";
    /// <summary>Older than this, the copy is replaced in the background (a new add-on airframe was missing for up to a week, 2026-12-23).</summary>
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(1);
    /// <summary>A copy this new is not downloaded again, even when the pilot asks for the list.</summary>
    private static readonly TimeSpan JustRead = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(10);
    /// <summary>The longest the SimBrief airframe button waits for a new list before it uses the copy.</summary>
    private static readonly TimeSpan FreshWait = TimeSpan.FromSeconds(3);
    private static readonly HttpClient Http = MakeHttp();
    private static Dictionary<string, FsaAirframeWeights>? _types;
    private static DateTime _typesFileUtc;
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private static HttpClient MakeHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd($"FSACompanion/{AppPaths.Version}");
        return h;
    }

    private static string CacheFile => Path.Combine(AppPaths.DataFolder, "simbrief-airframes.json");

    /// <summary>The type's default SimBrief weights, or null when SimBrief has none (or cannot be read, with no copy).</summary>
    public static async Task<FsaAirframeWeights?> GetAsync(string icao)
    {
        if (string.IsNullOrWhiteSpace(icao)) return null;
        var types = await TypesAsync();
        return types != null && types.TryGetValue(icao.Trim(), out var w) ? w : null;
    }

    /// <summary>Every airframe SimBrief lists for a type, the default first, then by name; empty when the list cannot be read.
    /// <paramref name="fresh"/>: the pilot asked for the list, so a new one is waited for, a few seconds at most.</summary>
    public static async Task<List<SimBriefAirframeChoice>> ChoicesAsync(string icao, bool fresh = false)
    {
        if (string.IsNullOrWhiteSpace(icao) || await TypesAsync(fresh) == null) return new();
        try
        {
            if (await ReadCopyAsync() is not { } text) return new();
            return await Task.Run(() => { using var doc = JsonDocument.Parse(text); return ParseChoices(doc.RootElement, icao); });
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Info("simbrief", $"SimBrief aircraft list for the airframe choice: {ex.Message}");
            return new();
        }
    }

    /// <summary>The airframes of one ICAO type in the list (pure): SimBrief's default first, then the others by name.</summary>
    public static List<SimBriefAirframeChoice> ParseChoices(JsonElement root, string icao)
    {
        var found = new List<SimBriefAirframeChoice>();
        if (root.ValueKind != JsonValueKind.Object) return found;
        icao = icao.Trim().ToUpperInvariant();
        foreach (var type in root.EnumerateObject())
        {
            if (type.Value.ValueKind != JsonValueKind.Object || !type.Value.TryGetProperty("airframes", out var list) || list.ValueKind != JsonValueKind.Array) continue;
            foreach (var a in list.EnumerateArray())
            {
                if (a.ValueKind != JsonValueKind.Object || !Str(a, "airframe_icao").Equals(icao, StringComparison.OrdinalIgnoreCase)) continue;
                string id = Str(a, "airframe_internal_id");
                if (id.Length == 0 || found.Any(f => f.Id == id)) continue;
                FsaAirframeWeights? w = null;
                if (a.TryGetProperty("airframe_options", out var o) && o.ValueKind == JsonValueKind.Object)
                {
                    double oew = Num(o, "oew"), mzfw = Num(o, "mzfw");
                    double k = Str(o, "wgtunits").Equals("LBS", StringComparison.OrdinalIgnoreCase) ? 0.45359237 : 1;
                    if (oew > 0 && mzfw > oew) w = new FsaAirframeWeights(icao, Math.Round(oew * k), Math.Round(mzfw * k), Math.Round((Num(o, "paxwgt") + Num(o, "bagwgt")) * k), "");
                }
                int seats = int.TryParse(Str(a, "airframe_passengers"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : -1;
                var c = new SimBriefAirframeChoice(id, Str(a, "airframe_name"), Str(a, "airframe_comments"), seats, null);
                found.Add(c with { Weights = w == null ? null : w with { Source = c.IsDefault ? $"SimBrief's default {icao}" : "the " + c.Label + " airframe" } });
            }
        }
        return found.OrderBy(c => c.IsDefault ? 0 : 1).ThenBy(c => c.Label, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The saved airframes in the list made by these accounts; empty when the list cannot be read.</summary>
    public static async Task<List<SimBriefAirframeRef>> PilotAirframesAsync(IReadOnlyCollection<string> accounts)
    {
        if (await TypesAsync() == null) return new();
        try
        {
            if (await ReadCopyAsync() is not { } text) return new();
            return await Task.Run(() => { using var doc = JsonDocument.Parse(text); return SimBriefMyAirframes.ParseListed(doc.RootElement, accounts); });
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Info("simbrief", $"SimBrief aircraft list for my airframes: {ex.Message}");
            return new();
        }
    }

    /// <summary>What reading the list has to do first.</summary>
    internal enum ListRead { UseCopy, UseCopyAndRefresh, WaitThenCopy, WaitForList }

    /// <summary>A copy at hand is never waited on: past a day it is used as it is while a new one downloads behind it.
    /// Only the pilot asking for the list (<paramref name="fresh"/>) waits, briefly; with no copy there is nothing else to do. Pure.</summary>
    internal static ListRead HowToRead(bool have, TimeSpan age, bool fresh) =>
        !have ? ListRead.WaitForList
        : fresh ? (age > JustRead ? ListRead.WaitThenCopy : ListRead.UseCopy)
        : age > KeepFor ? ListRead.UseCopyAndRefresh : ListRead.UseCopy;

    /// <summary>At start-up: downloads the list in the background when the copy is over a day old.</summary>
    public static void RefreshInBackground()
    {
        var (have, age) = Copy();
        if (HowToRead(have, age, false) != ListRead.UseCopy) StartDownload(asked: false);
    }

    private static (bool Have, TimeSpan Age) Copy()
    {
        bool have = File.Exists(CacheFile);
        return (have, have ? DateTime.UtcNow - File.GetLastWriteTimeUtc(CacheFile) : TimeSpan.MaxValue);
    }

    private static readonly object DownloadLock = new();
    private static Task? _download;
    private static DateTime _triedUtc;

    /// <summary>One download at a time, off the UI thread; after a failure the background ones wait <see cref="RetryAfter"/>.</summary>
    private static Task StartDownload(bool asked)
    {
        lock (DownloadLock)
        {
            if (_download is { IsCompleted: false }) return _download;
            if (!asked && DateTime.UtcNow - _triedUtc < RetryAfter) return Task.CompletedTask;
            _triedUtc = DateTime.UtcNow;
            return _download = Task.Run(DownloadAsync);
        }
    }

    private static async Task DownloadAsync()
    {
        try
        {
            string body = await Http.GetStringAsync(Url);
            using (var doc = JsonDocument.Parse(body))
                if (Parse(doc.RootElement).Count == 0) return;
            await Gate.WaitAsync();   // only for the write: nobody waits on the download itself
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(CacheFile)!);
                await File.WriteAllTextAsync(CacheFile + ".new", body);
                File.Move(CacheFile + ".new", CacheFile, overwrite: true);
            }
            finally { Gate.Release(); }
            Log.Info("simbrief", "SimBrief aircraft list downloaded");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Info("simbrief", $"SimBrief aircraft list: {ex.Message}");
        }
    }

    /// <summary>The list's text, or null when there is no copy and it cannot be downloaded.</summary>
    private static async Task<string?> ReadCopyAsync()
    {
        await Gate.WaitAsync();
        try { return File.Exists(CacheFile) ? await File.ReadAllTextAsync(CacheFile) : null; }
        finally { Gate.Release(); }
    }

    private static async Task<Dictionary<string, FsaAirframeWeights>?> TypesAsync(bool fresh = false)
    {
        var (have, age) = Copy();
        switch (HowToRead(have, age, fresh))
        {
            case ListRead.WaitForList: await StartDownload(asked: true); break;
            case ListRead.WaitThenCopy: await Task.WhenAny(StartDownload(asked: true), Task.Delay(FreshWait)); break;
            case ListRead.UseCopyAndRefresh: _ = StartDownload(asked: false); break;
        }
        try
        {
            if (!File.Exists(CacheFile)) return null;
            DateTime stamp = File.GetLastWriteTimeUtc(CacheFile);
            if (_types is { } kept && _typesFileUtc == stamp) return kept;
            if (await ReadCopyAsync() is not { } text) return null;
            var types = await Task.Run(() => { using var doc = JsonDocument.Parse(text); return Parse(doc.RootElement); });
            _types = types;
            _typesFileUtc = stamp;
            return types;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Info("packages", $"SimBrief aircraft list copy unreadable: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Every type with usable weights, by ICAO code (pure, for tests). A type listed under its own code wins over a
    /// variant listed under another id with the same ICAO code; within a type, its first airframe whose empty and
    /// maximum zero fuel weights are both given, in its own unit (LBS or KGS).
    /// </summary>
    public static Dictionary<string, FsaAirframeWeights> Parse(JsonElement root)
    {
        var map = new Dictionary<string, FsaAirframeWeights>(StringComparer.OrdinalIgnoreCase);
        var exact = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (root.ValueKind != JsonValueKind.Object) return map;
        foreach (var type in root.EnumerateObject())
        {
            var t = type.Value;
            if (t.ValueKind != JsonValueKind.Object) continue;
            string icao = Str(t, "aircraft_icao");
            if (icao.Length == 0) continue;
            bool isExact = type.Name.Equals(icao, StringComparison.OrdinalIgnoreCase);
            if (map.ContainsKey(icao) && (exact.Contains(icao) || !isExact)) continue;
            if (!t.TryGetProperty("airframes", out var frames) || frames.ValueKind != JsonValueKind.Array) continue;
            foreach (var f in frames.EnumerateArray())
            {
                if (f.ValueKind != JsonValueKind.Object || !f.TryGetProperty("airframe_options", out var o) || o.ValueKind != JsonValueKind.Object) continue;
                double oew = Num(o, "oew"), mzfw = Num(o, "mzfw");
                if (oew <= 0 || mzfw <= oew) continue;
                double k = Str(o, "wgtunits").Equals("LBS", StringComparison.OrdinalIgnoreCase) ? 0.45359237 : 1;
                double pax = (Num(o, "paxwgt") + Num(o, "bagwgt")) * k;
                map[icao] = new FsaAirframeWeights(icao.ToUpperInvariant(), Math.Round(oew * k), Math.Round(mzfw * k), Math.Round(pax), $"SimBrief's {icao.ToUpperInvariant()}");
                if (isExact) exact.Add(icao);
                break;
            }
        }
        return map;
    }

    private static string Str(JsonElement e, string n) =>
        e.TryGetProperty(n, out var v) ? v.ValueKind switch
        {
            JsonValueKind.String => v.GetString()?.Trim() ?? "",
            JsonValueKind.Number => v.GetRawText(),
            _ => "",
        } : "";

    private static double Num(JsonElement e, string n) =>
        double.TryParse(Str(e, n), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : 0;
}
