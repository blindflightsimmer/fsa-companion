using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>A controller's booking on VATSIM: the position's callsign and the hours booked. <see cref="Type"/> is
/// "booking", "event", "exam" or "training".</summary>
public sealed record VatsimBooking(int Id, string Callsign, string Type, DateTime StartUtc, DateTime EndUtc, string Division, string Subdivision)
{
    /// <summary>Booked for an examination or a training session: the controller is a trainee.</summary>
    public bool IsTrainee => IsExam || IsTraining;
    public bool IsExam => Type.Equals("exam", StringComparison.OrdinalIgnoreCase);
    public bool IsTraining => Type.Equals("training", StringComparison.OrdinalIgnoreCase);
    /// <summary>Booked as part of an event (how many such bookings an event has says how big it is).</summary>
    public bool IsEvent => Type.Equals("event", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// VATSIM's controller bookings (atc-bookings.vatsim.net, public, no key; read 2026-12-11: one flat list, times in UTC
/// with no zone marker), with none of the FS Airlines allowance. Kept 10 minutes; after a failed read the last good
/// answer stands for up to 30 minutes and the service is not asked again for two.
/// Bookings only mean something in Europe (measured: about 40 percent of the European controllers online had booked,
/// almost none elsewhere), so an airport with none is worded "No controller bookings listed." and never as no ATC
/// being expected.
/// </summary>
public static class VatsimBookings
{
    public const string Url = "https://atc-bookings.vatsim.net/api/booking";
    public const string NoneListed = "No controller bookings listed.";
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(10), KeepAfterFailure = TimeSpan.FromMinutes(30), BackOff = TimeSpan.FromMinutes(2);

    private static readonly HttpClient Http = CreateClient();
    private static (DateTime at, List<VatsimBooking>? list) _kept;
    private static DateTime _downUntil = DateTime.MinValue;

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd($"FSACompanion/{AppPaths.Version}");
        return c;
    }

    /// <summary>Every booking listed, or null when the service could not be read and nothing recent is kept.</summary>
    public static async Task<List<VatsimBooking>?> GetAsync(bool refresh = false)
    {
        var kept = _kept;
        if (!refresh && kept.list != null && DateTime.UtcNow - kept.at < Ttl) return kept.list;
        if (DateTime.UtcNow < _downUntil) return StillUsable(kept.at, DateTime.UtcNow) ? kept.list : null;
        try
        {
            // download and parse away from the window's thread
            var list = await Task.Run(async () => Parse(await Http.GetStringAsync(Url).ConfigureAwait(false)));
            _kept = (DateTime.UtcNow, list);
            return list;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            Log.Info("vatsim", $"bookings: {ex.Message}");
            _downUntil = DateTime.UtcNow + BackOff;
            return StillUsable(kept.at, DateTime.UtcNow) ? kept.list : null;
        }
    }

    /// <summary>Whether the last good answer may still stand in after a failed read. Pure.</summary>
    internal static bool StillUsable(DateTime readAtUtc, DateTime nowUtc) => nowUtc - readAtUtc <= KeepAfterFailure;

    /// <summary>The list as the service gives it, earliest first. An entry with no callsign, or a time that cannot be
    /// read, or that ends before it starts, is left out.</summary>
    public static List<VatsimBooking> Parse(string json)
    {
        var list = new List<VatsimBooking>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var b in doc.RootElement.EnumerateArray())
        {
            if (b.ValueKind != JsonValueKind.Object || Str(b, "callsign") is not { Length: > 0 } callsign) continue;
            if (!TryTime(Str(b, "start"), out var start) || !TryTime(Str(b, "end"), out var end) || end <= start) continue;
            list.Add(new VatsimBooking(b.TryGetProperty("id", out var id) && id.TryGetInt32(out int n) ? n : 0,
                callsign.Trim().ToUpperInvariant(), (Str(b, "type") ?? "booking").Trim().ToLowerInvariant(), start, end,
                Str(b, "division") ?? "", Str(b, "subdivision") ?? ""));
        }
        return list.OrderBy(b => b.StartUtc).ThenBy(b => b.Callsign, StringComparer.Ordinal).ToList();
    }

    /// <summary>"2026-12-10 23:00:00" is UTC, though it carries no zone marker.</summary>
    internal static bool TryTime(string? s, out DateTime utc)
    {
        utc = default;
        return s != null && DateTime.TryParseExact(s.Trim(), new[] { "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss'Z'" },
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out utc);
    }

    /// <summary>Whether a callsign is one of an airport's own positions (delivery to approach): "EGLL_N_TWR" for EGLL,
    /// and the three-letter "JFK_TWR" for KJFK, as the US, Canada and the Pacific use. With <paramref name="isAirport"/>
    /// the three letters are looked up as <see cref="VatsimAtc.AirportOf"/> does (K, then C, then P); without it, a
    /// K, C or P airport simply claims its own last three letters.</summary>
    public static bool IsAt(string callsign, string icao, Func<string, bool>? isAirport = null)
    {
        if (VatsimAtc.Position(callsign) == null) return false;
        icao = icao.Trim().ToUpperInvariant();
        if (VatsimAtc.AirportOf(callsign, isAirport) is { } named) return named == icao;
        if (isAirport != null) return false;
        int us = callsign.IndexOf('_');
        return us == 3 && icao.Length == 4 && "KCP".Contains(icao[0]) && callsign.AsSpan(0, 3).Equals(icao.AsSpan(1), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The bookings of an airport's own positions that overlap a time window, earliest first.</summary>
    public static List<VatsimBooking> ForAirport(IEnumerable<VatsimBooking> bookings, string icao, DateTime fromUtc, DateTime toUtc, Func<string, bool>? isAirport = null) =>
        bookings.Where(b => b.StartUtc < toUtc && b.EndUtc > fromUtc && IsAt(b.Callsign, icao, isAirport))
            .OrderBy(b => b.StartUtc).ThenBy(b => b.Callsign, StringComparer.Ordinal).ToList();

    /// <summary>"Booked for your arrival: Tower from 18:00 to 21:00 UTC, Approach from 18:00 to 22:00 UTC." — the
    /// positions from the ground up; two bookings of one position that meet or overlap read as one. A trainee's reads
    /// "Approach, a trainee under examination, from 18:00 to 22:00 UTC". None: "No controller bookings listed."</summary>
    public static string Words(IEnumerable<VatsimBooking> forAirport, string forWhat = "your arrival")
    {
        var parts = new List<(int kind, DateTime start, string text)>();
        foreach (var group in forAirport.Where(b => VatsimAtc.Position(b.Callsign) != null)
                     .GroupBy(b => (kind: VatsimAtc.Position(b.Callsign)!.Value, trainee: Trainee(b))))
        {
            DateTime? start = null, end = null;
            void Flush()
            {
                if (start is { } s && end is { } e) parts.Add((group.Key.kind, s, $"{VatsimAtc.KindName(group.Key.kind)}{group.Key.trainee} {Span(s, e)}"));
            }
            foreach (var b in group.OrderBy(b => b.StartUtc))
            {
                if (end is { } until && b.StartUtc <= until) { if (b.EndUtc > until) end = b.EndUtc; continue; }
                Flush();
                (start, end) = (b.StartUtc, b.EndUtc);
            }
            Flush();
        }
        if (parts.Count == 0) return NoneListed;
        return $"Booked for {forWhat}: {string.Join(", ", parts.OrderBy(p => p.kind).ThenBy(p => p.start).Select(p => p.text))}.";
    }

    /// <summary>", a trainee under examination," or ", a trainee in training," — empty for an ordinary booking.</summary>
    public static string Trainee(VatsimBooking b) =>
        b.IsExam ? ", a trainee under examination," : b.IsTraining ? ", a trainee in training," : "";

    /// <summary>"from 18:00 to 21:00 UTC".</summary>
    public static string Span(DateTime startUtc, DateTime endUtc) => $"from {Clock(startUtc)} to {Clock(endUtc)} UTC";

    internal static string Clock(DateTime t) => t.ToString("HH:mm", CultureInfo.InvariantCulture);

    private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
