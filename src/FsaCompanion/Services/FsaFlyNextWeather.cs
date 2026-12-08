using FsaCompanion.NavData;

namespace FsaCompanion.Services;

/// <summary>What an airport's weather is worth as a reason to fly there.</summary>
public enum WeatherAppeal { Neither, Challenging, Calm }

/// <summary>An airport's present weather judged for Flight suggestions: its appeal and the weather in words
/// ("wind 240 at 22 knots gusting 35, about 14 knots across runway 28L"); the words are empty for Neither.</summary>
public sealed record FlyNextWeather(WeatherAppeal Appeal, string Words);

/// <summary>The wind across the likely landing runway, in whole knots.</summary>
public sealed record RunwayCrosswind(string Runway, int Knots);

/// <summary>
/// Pure: judges a METAR as a reason to fly somewhere, for Flight suggestions. It reads the report with
/// <see cref="FsaWeatherCheck"/> (and the wind's direction with <see cref="FsaRunwayPicker"/>), so there is one METAR
/// reader. The rules, every number a constant here:
/// <list type="bullet">
/// <item>A report that is <b>poor</b> by <see cref="FsaWeatherCheck"/>'s limits is never offered (the pilot would have
/// to divert). Neither is a report without both a wind and a visibility: what is not reported cannot be called
/// flyable, or calm.</item>
/// <item><b>Challenging</b>: not poor, and at least one of: wind of <see cref="StrongWindKts"/> knots or more; gusts
/// of <see cref="GustKts"/> or more; <see cref="CrosswindKts"/> knots or more across the likely landing runway (the
/// one <see cref="FsaRunwayPicker"/> picks for this wind; only with runway data and a wind direction); a ceiling
/// under <see cref="LowCeilingFeet"/> feet; visibility under <see cref="LowVisibilityMetres"/> metres.</item>
/// <item><b>Calm</b>: clearly good by <see cref="FsaDiversionAdvice.ClearlyGood"/> (5 kilometres, no ceiling under
/// 1,000 feet), wind of <see cref="CalmWindKts"/> knots or less, and no gusts reported.</item>
/// </list>
/// </summary>
public static class FsaFlyNextWeather
{
    public const int StrongWindKts = 20, GustKts = 25, CrosswindKts = 12, LowCeilingFeet = 500, LowVisibilityMetres = 2000,
        CalmWindKts = 8;

    /// <summary>The wind's component across a runway, knots, never negative. Both directions true.</summary>
    public static double CrosswindComponent(double windFromDeg, double windKts, double runwayHeadingDeg) =>
        Math.Abs(windKts * Math.Sin((windFromDeg - runwayHeadingDeg) * Math.PI / 180));

    /// <summary>The steady wind across the runway this wind would be landed on; null with no runways, a variable
    /// direction (<paramref name="windDir"/> below 0) or a wind too light to choose a runway by.</summary>
    public static RunwayCrosswind? Crosswind(IReadOnlyList<Runway>? runways, int windDir, int windKts)
    {
        if (runways == null || runways.Count == 0 || windDir < 0 || windKts <= FsaRunwayPicker.CalmKts) return null;
        if (FsaRunwayPicker.Pick(runways, (windDir, windKts)) is not { } pick) return null;
        return new RunwayCrosswind(pick.runway.RunwayID, (int)Math.Round(CrosswindComponent(windDir, windKts, pick.runway.Heading)));
    }

    /// <summary>The report judged; null when there is no readable report. <paramref name="runways"/> is asked only
    /// when the wind could make a crosswind worth naming.</summary>
    public static FlyNextWeather? Judge(string? metar, Func<IReadOnlyList<Runway>?>? runways = null)
    {
        if (FsaWeatherCheck.Assess(metar) is not { } w) return null;
        var none = new FlyNextWeather(WeatherAppeal.Neither, "");
        if (w.Poor || w.WindKts is not int wind || w.VisibilityMetres is not int vis) return none;
        int dir = FsaRunwayPicker.WindFromMetar(Present(metar!))?.dir ?? -1;
        int? gust = w.GustKts;
        string windWords = wind <= 2 ? ""
            : (dir >= 0 ? Inv($"wind {dir:000} at {wind} knots") : Inv($"variable wind at {wind} knots")) + (gust is int g ? Inv($" gusting {g}") : "");

        var cross = wind >= CrosswindKts ? Crosswind(runways?.Invoke(), dir, wind) : null;
        bool crosswind = cross is { } c && c.Knots >= CrosswindKts;
        bool lowCloud = w.CeilingFeet is int ce && ce < LowCeilingFeet;
        bool lowVis = vis < LowVisibilityMetres;
        if (wind >= StrongWindKts || gust >= GustKts || crosswind || lowCloud || lowVis)
        {
            var parts = new List<string>();
            if (windWords.Length > 0) parts.Add(windWords);
            if (crosswind) parts.Add(Inv($"about {cross!.Knots} knots across runway {cross.Runway}"));
            if (w.CeilingFeet is int cloud && cloud < 1000) parts.Add(Inv($"cloud at {cloud:N0} feet"));
            if (vis < 5000) parts.Add("visibility " + FsaWeatherCheck.Visibility(vis));
            return new FlyNextWeather(WeatherAppeal.Challenging, string.Join(", ", parts));
        }
        if (FsaDiversionAdvice.ClearlyGood(w) && wind <= CalmWindKts && gust == null)
            return new FlyNextWeather(WeatherAppeal.Calm,
                (windWords.Length > 0 ? windWords : "no wind to speak of") + ", visibility " + FsaWeatherCheck.Visibility(vis));
        return none;
    }

    /// <summary>The report up to its trend or remarks: the wind looked for is the present one.</summary>
    private static string Present(string metar)
    {
        string up = metar.ToUpperInvariant();
        int cut = new[] { " TEMPO", " BECMG", " RMK", " NOSIG" }.Select(k => up.IndexOf(k, StringComparison.Ordinal)).Where(i => i >= 0).DefaultIfEmpty(-1).Min();
        return cut >= 0 ? up[..cut] : up;
    }

    private static string Inv(FormattableString s) => FormattableString.Invariant(s);
}
