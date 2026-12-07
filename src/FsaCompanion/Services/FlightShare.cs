using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>
/// Pure: the flight as a few lines for a WhatsApp group, with the emoji the release message uses. Built from the
/// report's row in the airline log and the debrief's verdict; the record and competition lines worth bragging about
/// close it.
/// </summary>
public static class FlightShare
{
    public static string Text(FsaAirlineFlight r, FlightDebriefResult? debrief, IEnumerable<string> extras, Func<string, string>? airportName = null)
    {
        string Name(string icao) => airportName?.Invoke(icao) is { Length: > 0 } n && !n.Equals(icao, StringComparison.OrdinalIgnoreCase) ? n : icao;
        var l = new List<string>
        {
            $"✈️ {r.Number}: {Name(r.Dep)} to {Name(r.Arr)} ({r.Dep}-{r.Arr})",
            $"🛩️ {FsaLiveTracker.ShortTypeName(r.AircraftType)}, {r.Distance:N0} nm" +
                // a block time that wrapped past 24 hours (FlightRace.Raceable) is not this flight's length
                (FlightRace.Raceable(r) ? $", {FlightDebrief.Duration(r.BlockMinutes * 60)}" : ""),
        };
        // a debrief that could not judge the landing (not recorded, no rate filed) is not quoted as a score
        bool judged = debrief is { LandingJudged: true };
        if (r.LandingVs != 0)
            l.Add($"🛬 Landed at {Math.Abs(r.LandingVs)} fpm ({FlightDebrief.LandingWord(Math.Abs(r.LandingVs))})" +
                  (judged ? $", debrief {debrief!.Score}/100 {debrief.Verdict.ToLowerInvariant()}" : ""));
        else if (judged) l.Add($"🛬 Debrief {debrief!.Score}/100 {debrief.Verdict.ToLowerInvariant()}");
        if (r.Rating > 0) l.Add($"⭐ Rating {r.Rating.ToString("0.#", CultureInfo.InvariantCulture)}%");
        if (r.Passengers > 0) l.Add($"👥 {r.Passengers} passengers");
        if (r.Earned > 0) l.Add($"💰 {Math.Round(r.Earned):N0} v$ for the airline");
        foreach (var e in extras.Where(x => x.Length > 0).Distinct().Take(3)) l.Add("🏆 " + e);
        l.Add("Flown with FSA Companion");
        return string.Join(Environment.NewLine, l);
    }
}
