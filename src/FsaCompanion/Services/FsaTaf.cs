using System.Globalization;
using System.Text.Json;

namespace FsaCompanion.Services;

/// <summary>What a TAF period is: the opening conditions, a change from a time (FM), a gradual change (BECMG), a
/// temporary change (TEMPO, also "PROB30 TEMPO" with <see cref="FsaTafPeriod.Probability"/> set) or a probability on
/// its own (PROB30, PROB40).</summary>
public enum FsaTafPeriodKind { Base, From, Becoming, Temporary, Probable }

/// <summary>
/// One period of a decoded TAF. Base, From and Becoming periods carry the whole resulting conditions; Temporary and
/// Probable ones carry ONLY what changes (the rest null or empty).
/// </summary>
/// <param name="BecomesUtc">Becoming only: when the gradual change is complete (it starts at <paramref name="FromUtc"/>).</param>
/// <param name="Probability">30 or 40; null when the forecast gives none.</param>
/// <param name="WindDir">Degrees true; -1 variable; null when not given.</param>
/// <param name="VisibilityMetres">9999 = 10 kilometres or more.</param>
/// <param name="Weather">The weather groups as coded ("-RA -DZ", "TSRA"); empty when none or "no significant weather".</param>
/// <param name="CeilingFt">The lowest broken or overcast layer, or the vertical visibility of an obscured sky, feet above the ground.</param>
/// <param name="HasCb">A cumulonimbus (thunderstorm) cloud layer is forecast.</param>
/// <param name="CeilingCover">What <paramref name="CeilingFt"/> is: "BKN", "OVC" or "VV"; empty when unknown or no ceiling.</param>
/// <param name="WindshearFt">Low-level wind shear is forecast, at this height in feet (0 = height not given); null when none.</param>
public sealed record FsaTafPeriod(DateTime FromUtc, DateTime ToUtc, DateTime? BecomesUtc, FsaTafPeriodKind Kind, int? Probability,
    int? WindDir, int? WindKts, int? GustKts, int? VisibilityMetres, string Weather, int? CeilingFt, bool HasCb,
    string CeilingCover = "", int? WindshearFt = null);

/// <summary>
/// A TAF decoded into periods, from the US Aviation Weather Center's JSON (see <see cref="PublicMetar.GetTafsDecodedAsync"/>),
/// or a one-period stand-in made from a model forecast (<see cref="FromForecast"/>) for an airport that issues no TAF.
/// Pure.
/// </summary>
public sealed record FsaTaf(string Icao, string Raw, DateTime IssuedUtc, DateTime FromUtc, DateTime ToUtc, IReadOnlyList<FsaTafPeriod> Periods)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>
    /// One item of the service's answer (read 2026-12-11): icaoId, rawTAF, issueTime (ISO text), validTimeFrom and
    /// validTimeTo (epoch seconds), fcsts[] each with timeFrom, timeTo, timeBec, fcstChange (null, "FM", "BECMG",
    /// "TEMPO", "PROB"), probability, wdir (a number or "VRB"), wspd and wgst (knots, whatever the TAF's own unit),
    /// visib (statute miles: a number, or text such as "6+" or ""), wxString, clouds[{cover, base, type}] (an obscured
    /// sky is cover "OVX" with the height in vertVis, feet), wshearHgt (feet). Null when the item is not a TAF with
    /// at least one period.
    /// </summary>
    public static FsaTaf? Parse(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object || Text(item, "icaoId") is not { Length: > 0 } icao) return null;
        if (!item.TryGetProperty("fcsts", out var fcsts) || fcsts.ValueKind != JsonValueKind.Array) return null;
        var periods = new List<FsaTafPeriod>();
        foreach (var f in fcsts.EnumerateArray())
        {
            if (f.ValueKind != JsonValueKind.Object || Epoch(f, "timeFrom") is not { } from || Epoch(f, "timeTo") is not { } to) continue;
            FsaTafPeriodKind kind;
            switch (Text(f, "fcstChange")?.ToUpperInvariant())
            {
                case null or "": kind = FsaTafPeriodKind.Base; break;
                case "FM": kind = FsaTafPeriodKind.From; break;
                case "BECMG": kind = FsaTafPeriodKind.Becoming; break;
                case "TEMPO": kind = FsaTafPeriodKind.Temporary; break;
                case "PROB": kind = FsaTafPeriodKind.Probable; break;
                default: continue;   // a change word not known here: left out rather than guessed
            }
            int? windDir = null;
            if (f.TryGetProperty("wdir", out var wd))
            {
                if (wd.ValueKind == JsonValueKind.Number) windDir = (int)Math.Round(wd.GetDouble());
                else if (wd.ValueKind == JsonValueKind.String && wd.GetString()!.Trim().Equals("VRB", StringComparison.OrdinalIgnoreCase)) windDir = -1;
            }
            int? ceiling = null;
            string cover = "";
            bool cb = false;
            if (f.TryGetProperty("clouds", out var clouds) && clouds.ValueKind == JsonValueKind.Array)
                foreach (var c in clouds.EnumerateArray())
                {
                    if (c.ValueKind != JsonValueKind.Object) continue;
                    string cov = Text(c, "cover")?.ToUpperInvariant() ?? "";
                    if (string.Equals(Text(c, "type"), "CB", StringComparison.OrdinalIgnoreCase)) cb = true;
                    int? feet = cov is "BKN" or "OVC" ? Whole(c, "base") : cov is "OVX" or "VV" ? Whole(f, "vertVis") ?? Whole(c, "base") : null;
                    if (feet is int h && (ceiling is not int low || h < low)) { ceiling = h; cover = cov is "OVX" ? "VV" : cov; }
                }
            // a vertical visibility given without an obscured-sky layer
            if (Whole(f, "vertVis") is int vv && (ceiling is not int lowest || vv < lowest)) { ceiling = vv; cover = "VV"; }
            string weather = string.Join(" ", (Text(f, "wxString") ?? "").ToUpperInvariant()
                .Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(t => t != "NSW"));
            periods.Add(new FsaTafPeriod(from, to, kind == FsaTafPeriodKind.Becoming ? Epoch(f, "timeBec") : null, kind, Whole(f, "probability"),
                windDir, Whole(f, "wspd"), Whole(f, "wgst"), Visibility(f), weather, ceiling, cb, cover, Whole(f, "wshearHgt")));
        }
        if (periods.Count == 0) return null;
        DateTime issued = DateTime.TryParse(Text(item, "issueTime"), Inv, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var i)
            ? i : periods.Min(p => p.FromUtc);
        return new FsaTaf(icao.ToUpperInvariant(), Text(item, "rawTAF") ?? "", issued,
            Epoch(item, "validTimeFrom") ?? periods.Min(p => p.FromUtc), Epoch(item, "validTimeTo") ?? periods.Max(p => p.ToUtc), periods);
    }

    /// <summary>
    /// A one-period TAF for one hour, from a weather model's forecast, for an airport with no TAF of its own: valid
    /// from <paramref name="hourUtc"/> for one hour. Thunder becomes "TS", snow "SN", freezing rain "FZRA"; no cloud
    /// is known.
    /// </summary>
    public static FsaTaf FromForecast(string icao, DateTime hourUtc, int? windDir, int? windKts, int? gustKts,
        bool thunder, bool snow, bool freezingRain, int? visibilityMetres)
    {
        var weather = new List<string>();
        if (thunder) weather.Add("TS");
        if (snow) weather.Add("SN");
        if (freezingRain) weather.Add("FZRA");
        hourUtc = DateTime.SpecifyKind(hourUtc, DateTimeKind.Utc);
        var end = hourUtc.AddHours(1);
        var period = new FsaTafPeriod(hourUtc, end, null, FsaTafPeriodKind.Base, null, windDir, windKts,
            gustKts is int g && g > (windKts ?? 0) ? g : null, visibilityMetres, string.Join(" ", weather), null, false);
        return new FsaTaf(icao.Trim().ToUpperInvariant(), "", hourUtc, hourUtc, end, new[] { period });
    }

    /// <summary>Statute miles as the service gives them, in metres as a TAF states them: "6+" is 10 kilometres or
    /// more (9999); under 800 metres to the nearest 50, else to the nearest 100 (4.97 miles is 8,000 metres).</summary>
    private static int? Visibility(JsonElement f)
    {
        if (!f.TryGetProperty("visib", out var v)) return null;
        double miles;
        if (v.ValueKind == JsonValueKind.Number) miles = v.GetDouble();
        else if (v.ValueKind == JsonValueKind.String)
        {
            string s = v.GetString()!.Trim();
            if (s.Length == 0) return null;
            if (s.EndsWith('+')) return 9999;
            if (!double.TryParse(s, NumberStyles.Float, Inv, out miles)) return null;
        }
        else return null;
        double metres = miles * 1609.344;
        if (metres >= 9950) return 9999;
        return metres < 800 ? (int)(Math.Round(metres / 50) * 50) : (int)(Math.Round(metres / 100) * 100);
    }

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int? Whole(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? (int)Math.Round(v.GetDouble()) : null;

    private static DateTime? Epoch(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? DateTimeOffset.FromUnixTimeSeconds(v.GetInt64()).UtcDateTime : null;
}
