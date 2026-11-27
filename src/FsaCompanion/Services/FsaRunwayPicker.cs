using System.Globalization;
using System.Text.RegularExpressions;
using FsaCompanion.NavData;

namespace FsaCompanion.Services;

/// <summary>
/// Picks the landing runway at the booked destination without asking: the most HEADWIND from the METAR's wind
/// (true, like runway headings), ties (within 3 kt) going to an ILS with a glideslope, then the longest; with a
/// calm, variable or unknown wind, the ILS-with-glideslope runway, then the longest. Pure.
/// </summary>
public static class FsaRunwayPicker
{
    public const double CalmKts = 3, TieKts = 3;

    public static (int dir, int speed)? WindFromMetar(string? metar)
    {
        if (string.IsNullOrEmpty(metar)) return null;
        var m = Regex.Match(metar, @"\b(\d{3}|VRB)(\d{2,3})(?:G\d{2,3})?(KT|MPS)\b");
        if (!m.Success) return null;
        int speed = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        if (m.Groups[3].Value == "MPS") speed = (int)Math.Round(speed * 1.94384);
        if (m.Groups[1].Value == "VRB") return (-1, speed);
        return (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), speed);
    }

    public static (Runway runway, string reason)? Pick(IReadOnlyList<Runway> runways, (int dir, int speed)? wind)
    {
        if (runways.Count == 0) return null;
        bool Ils(Runway r) => r.ILSFreq > 0 && r.ILSHasGlideslope;
        if (wind is { } w && w.dir >= 0 && w.speed > CalmKts)
        {
            double Head(Runway r) => w.speed * Math.Cos((w.dir - r.Heading) * Math.PI / 180);
            double best = runways.Max(Head);
            var pick = runways.Where(r => Head(r) >= best - TieKts).OrderByDescending(Ils).ThenByDescending(r => r.Length).ThenByDescending(Head).First();
            double head = Head(pick);
            string reason = head >= 0
                ? FormattableString.Invariant($"wind {w.dir:000} at {w.speed} knots, {head:0} knots of headwind")
                : FormattableString.Invariant($"wind {w.dir:000} at {w.speed} knots, {Math.Abs(head):0} knots of tailwind on every runway");
            return (pick, reason + (Ils(pick) ? ", ILS" : ""));
        }
        var calm = runways.OrderByDescending(Ils).ThenByDescending(r => r.Length).First();
        string why = wind is { } v && v.dir < 0 ? "variable wind" : wind is null ? "no wind report" : "calm wind";
        return (calm, $"{why}, {(Ils(calm) ? "the ILS runway" : "the longest runway")}");
    }
}
