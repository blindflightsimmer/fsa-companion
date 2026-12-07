using System.Globalization;
using System.Text.RegularExpressions;

namespace FsaCompanion.Services;

/// <summary>What a METAR says about landing there now.</summary>
/// <param name="Poor">Below what a diversion is worth thinking about (<see cref="FsaWeatherCheck"/>'s limits).</param>
/// <param name="Summary">"visibility 300 metres, cloud at 100 feet, wind 240 at 12 knots gusting 25": for speech and lists.</param>
/// <param name="Reasons">Why it is poor, in the order a pilot cares; empty when it is not.</param>
public sealed record WeatherVerdict(bool Poor, string Summary, IReadOnlyList<string> Reasons,
    int? VisibilityMetres, int? CeilingFeet, int? WindKts, int? GustKts);

/// <summary>
/// Reads the present weather out of a METAR (not its TEMPO/BECMG forecast part, not its remarks) and judges it
/// for landing: visibility, the cloud ceiling (the lowest broken or overcast layer, or the vertical visibility of
/// an obscured sky), the wind and its gusts, and the few phenomena that close a runway to most pilots. The limits
/// are the ordinary Category I ones (550 m RVR / 200 ft sits below them): poor means under 800 metres, or a
/// ceiling under 200 feet, or 35 knots of wind, or gusts of 45, or a thunderstorm, freezing rain, funnel cloud,
/// volcanic ash or a sand/dust storm AT the airport. Pure; null when the text has nothing readable.
/// </summary>
public static class FsaWeatherCheck
{
    public const int PoorVisibilityMetres = 800, PoorCeilingFeet = 200, PoorWindKts = 35, PoorGustKts = 45;

    public static WeatherVerdict? Assess(string? metar)
    {
        if (string.IsNullOrWhiteSpace(metar)) return null;
        var tokens = metar.ToUpperInvariant().Split(new[] { ' ', '\n', '\r', '\t', '=' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        // the present weather only: a trend (TEMPO, BECMG) and the remarks describe something else
        int cut = tokens.FindIndex(t => t is "TEMPO" or "BECMG" or "RMK" or "NOSIG");
        if (cut >= 0) tokens = tokens.Take(cut).ToList();

        int? vis = null, ceiling = null, wind = null, gust = null;
        int windDir = -1;
        bool cavok = false, sawWind = false;
        var phenomena = new List<string>();
        for (int i = 0; i < tokens.Count; i++)
        {
            string t = tokens[i];
            var w = Regex.Match(t, @"^(\d{3}|VRB)(\d{2,3})(?:G(\d{2,3}))?(KT|MPS)$");
            if (w.Success)
            {
                double k = w.Groups[4].Value == "MPS" ? 1.94384 : 1;
                wind = (int)Math.Round(int.Parse(w.Groups[2].Value, CultureInfo.InvariantCulture) * k);
                if (w.Groups[3].Success) gust = (int)Math.Round(int.Parse(w.Groups[3].Value, CultureInfo.InvariantCulture) * k);
                windDir = w.Groups[1].Value == "VRB" ? -1 : int.Parse(w.Groups[1].Value, CultureInfo.InvariantCulture);
                sawWind = true;
                continue;
            }
            // a wind that could not be measured ("/////KT"): still the wind group, so the visibility after it is read
            if (Regex.IsMatch(t, @"^/{3,}(KT|MPS)$")) { sawWind = true; continue; }
            if (t == "CAVOK") { cavok = true; continue; }
            // visibility in metres: four digits on their own (9999 = 10 km or more), after the wind
            if (vis == null && sawWind && Regex.IsMatch(t, @"^\d{4}(NDV)?$")) { vis = int.Parse(t[..4], CultureInfo.InvariantCulture); continue; }
            // visibility in statute miles: 10SM, 1/2SM, M1/4SM, and "1 1/2SM" (a whole number then a fraction)
            var sm = Regex.Match(t, @"^[MP]?(\d+)(?:/(\d+))?SM$");
            if (vis == null && sm.Success)
            {
                double miles = sm.Groups[2].Success
                    ? double.Parse(sm.Groups[1].Value, CultureInfo.InvariantCulture) / Math.Max(1, double.Parse(sm.Groups[2].Value, CultureInfo.InvariantCulture))
                    : double.Parse(sm.Groups[1].Value, CultureInfo.InvariantCulture);
                if (sm.Groups[2].Success && i > 0 && Regex.IsMatch(tokens[i - 1], @"^\d$")) miles += int.Parse(tokens[i - 1], CultureInfo.InvariantCulture);
                vis = (int)Math.Round(miles * 1609.344);
                continue;
            }
            var cloud = Regex.Match(t, @"^(BKN|OVC|VV)(\d{3})");
            if (cloud.Success)
            {
                int feet = int.Parse(cloud.Groups[2].Value, CultureInfo.InvariantCulture) * 100;
                ceiling = ceiling is int c ? Math.Min(c, feet) : feet;
                continue;
            }
            // present weather: an optional intensity, then two-letter codes; "VC" (in the vicinity) is not at the airport
            var wx = Regex.Match(t, @"^([+-])?((?:[A-Z]{2})+)$");
            if (wx.Success && sawWind && !t.StartsWith("VC", StringComparison.Ordinal) && !Regex.IsMatch(t, @"^(FEW|SCT|BKN|OVC|NSC|NCD|SKC|CLR|AUTO|COR|NIL)"))
            {
                string codes = wx.Groups[2].Value;
                var pairs = Enumerable.Range(0, codes.Length / 2).Select(n => codes.Substring(n * 2, 2)).ToList();
                if (pairs.Contains("TS")) phenomena.Add("a thunderstorm");
                if (pairs.Contains("FZ") && (pairs.Contains("RA") || pairs.Contains("DZ"))) phenomena.Add("freezing rain");
                if (pairs.Contains("FC")) phenomena.Add("a funnel cloud");
                if (pairs.Contains("VA")) phenomena.Add("volcanic ash");
                if (pairs.Contains("SS") || pairs.Contains("DS")) phenomena.Add("a sand or dust storm");
            }
        }
        if (cavok) vis ??= 9999;
        if (vis == null && ceiling == null && wind == null) return null;

        var reasons = new List<string>();
        if (vis is int v && v < PoorVisibilityMetres) reasons.Add("visibility " + Visibility(v));
        if (ceiling is int ce && ce < PoorCeilingFeet) reasons.Add(Inv($"cloud at {ce:N0} feet"));
        if (gust is int g && g >= PoorGustKts) reasons.Add(Inv($"gusts of {g} knots"));
        else if (wind is int wk && wk >= PoorWindKts) reasons.Add(Inv($"{wk} knots of wind"));
        reasons.AddRange(phenomena.Distinct());

        var parts = new List<string>();
        if (vis is int vv) parts.Add("visibility " + Visibility(vv));
        parts.Add(ceiling is int cc && cc < 5000 ? Inv($"cloud at {cc:N0} feet") : "no low cloud");
        if (wind is int ww)
            parts.Add(ww <= 2 ? "calm" : (windDir >= 0 ? Inv($"wind {windDir:000} at {ww} knots") : Inv($"variable wind at {ww} knots")) + (gust is int gg ? Inv($" gusting {gg}") : ""));
        parts.AddRange(phenomena.Distinct());
        return new WeatherVerdict(reasons.Count > 0, string.Join(", ", parts), reasons, vis, ceiling, wind, gust);
    }

    /// <summary>"10 kilometres or more", "6 kilometres", "1,200 metres".</summary>
    public static string Visibility(int metres) =>
        metres >= 9999 ? "10 kilometres or more"
        : metres >= 5000 ? Inv($"{Math.Round(metres / 1000.0)} kilometres")
        : Inv($"{metres:N0} metres");

    private static string Inv(FormattableString s) => FormattableString.Invariant(s);
}

/// <summary>An airport to divert to instead: its weather is not poor and its runway is long enough. With the fuel
/// known, about how much would be left on landing there after a missed approach at the destination.</summary>
public sealed record FsaAlternate(string Icao, string Name, double DistanceNm, double LongestRunwayFt, WeatherVerdict Weather, double? LandingFuelKg = null)
{
    public string Line => FormattableString.Invariant($"{Icao} {Name}, {DistanceNm:N0} nautical miles from the destination, longest runway {LongestRunwayFt:N0} feet, {Weather.Summary}");
}

/// <summary>The words of the destination weather warning. Pure.</summary>
public static class FsaDiversionAdvice
{
    /// <summary>How far from the destination alternates are looked for, and how many are named.</summary>
    public const double AlternateRadiusNm = 150;
    public const int AlternatesNamed = 2, CandidatesChecked = 12;

    /// <summary>Weather with room to spare: 5 kilometres or more, no ceiling under 1,000 feet, under 25 knots and no gusts of 35.</summary>
    public static bool ClearlyGood(WeatherVerdict w) =>
        !w.Poor && (w.VisibilityMetres ?? 0) >= 5000 && (w.CeilingFeet ?? int.MaxValue) >= 1000 && (w.WindKts ?? 0) < 25 && (w.GustKts ?? 0) < 35;

    /// <summary>
    /// The runway an alternate must have: four fifths of the shorter of the two longest runways this flight was
    /// planned between (an aircraft that left one and was going to the other can use something close to the
    /// shorter), and never under 4,000 feet. With neither known, 6,000 feet.
    /// </summary>
    public static double RunwayNeededFt(double? longestAtDeparture, double? longestAtDestination)
    {
        var known = new[] { longestAtDeparture, longestAtDestination }.Where(x => x is > 0).Select(x => x!.Value).ToList();
        return known.Count == 0 ? 6000 : Math.Max(4000, known.Min() * 0.8);
    }

    /// <param name="typeName">The aircraft's name when the runways were judged for its type ("A320"), else null.</param>
    /// <param name="outOfFuel">Airports with better weather left out because the fuel would not reach them with the final
    /// reserve intact.</param>
    public static string Spoken(string destName, WeatherVerdict weather, IReadOnlyList<FsaAlternate> alternates,
        string? typeName = null, IReadOnlyList<string>? outOfFuel = null)
    {
        string s = $"Weather warning for {destName}: {string.Join(", ", weather.Reasons)}. You may need to divert.";
        string beyond = outOfFuel is { Count: > 0 } o ? $" Better weather at {FsaCompetition.Names(o.ToList())} too, but beyond your fuel after a missed approach, keeping the final reserve." : "";
        if (alternates.Count == 0)
            return s + (beyond.Length > 0 ? beyond + " No nearer airport with better weather was found."
                                          : " No airport with better weather and a long enough runway was found nearby.");
        s += " Better weather nearby: " + string.Join("; ", alternates.Select(a =>
            FormattableString.Invariant($"{a.Name}, {a.Icao}, {a.DistanceNm:N0} miles from it, {a.Weather.Summary}")
            + (a.LandingFuelKg is double kg ? $", landing there with about {FsaWeight.Text(Math.Round(kg / 100) * 100)} after a missed approach" : ""))) + ".";
        if (typeName is { Length: > 0 }) s += $" {(alternates.Count == 1 ? "Its runway is" : "Each has a runway")} long enough for your {typeName}.";
        return s + beyond + " To divert, press Divert on the Flight tab.";
    }

    /// <summary>
    /// The fuel left on landing at an alternate after flying on to the destination, a missed approach there (15 miles
    /// at the diversion's rate) and the flight across; null when the burn is not known. The cruise rate is the plan's
    /// trip fuel over its distance; the diversion's is its alternate fuel over the first alternate's distance (lower
    /// and slower, so more per mile), else the cruise rate and a third.
    /// </summary>
    public static double? LandingFuelKg(double fuelOnBoardKg, double toDestinationNm, double destinationToAlternateNm,
        double tripKg, double tripNm, double alternateKg, double alternateNm)
    {
        if (fuelOnBoardKg <= 0 || tripKg <= 0 || tripNm <= 0) return null;
        double cruise = tripKg / tripNm;
        double low = alternateKg > 0 && alternateNm >= 20 ? alternateKg / alternateNm : cruise * 1.33;
        low = Math.Max(low, cruise);
        return fuelOnBoardKg - toDestinationNm * cruise - (15 + destinationToAlternateNm) * low;
    }

    public static string ListLine(string destName, WeatherVerdict weather) =>
        $"Weather at {destName}: {weather.Summary}" + (weather.Poor ? ". Poor: you may need to divert" : "");
}
