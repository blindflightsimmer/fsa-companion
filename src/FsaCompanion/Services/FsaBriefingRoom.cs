using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>Which part of the flight a briefing note belongs to.</summary>
public enum BriefingPart { Departure, Arrival, EnRoute }

/// <summary>How much a note weighs in the verdict: only told, a thing to know, or a reason to think twice.</summary>
public enum BriefingWeight { Info, Know, Serious }

/// <summary>
/// One thing the briefing found that is not airport weather (that comes as <see cref="WeatherAtTime"/>): a VATSIM
/// event, the traffic due at the landing time, a controller online, a SIGMET on the route. <paramref name="Words"/>
/// is the whole sentence for its section; <paramref name="Reason"/> the extra fuel it calls for, if any;
/// <paramref name="Short"/> a few words for the verdict ("a VATSIM event at Heathrow when you land").
/// </summary>
public sealed record BriefingNote(BriefingPart Part, string Words, BriefingWeight Weight = BriefingWeight.Info, FuelReason? Reason = null, string? Short = null);

/// <summary>An alternate the briefing can offer: suitable for the type, with its weather at the landing time.</summary>
public sealed record BriefingAlternate(string Icao, string Name, double DistanceNm, string WeatherWords);

/// <summary>A runway an ATIS has in use now, to be planned in SimBrief: its designator as the airport's data writes
/// it, and why ("in use for departures now, from VATSIM's ATIS, information K").</summary>
public sealed record BriefingRunway(string Id, string Why);

/// <summary>Everything the briefing room found, ready to be composed. Pure data: the gathering is the service's.</summary>
public sealed record BriefingInput(
    string FlightWords, string DepIcao, string DepName, string ArrIcao, string ArrName, string? AircraftIcao,
    DateTime DepartureUtc, DateTime LandingUtc, DateTime NowUtc, double DistanceNm)
{
    public WeatherAtTime? DepartureWeather { get; init; }
    public WeatherAtTime? ArrivalWeather { get; init; }
    public IReadOnlyList<BriefingNote> Notes { get; init; } = Array.Empty<BriefingNote>();
    public IReadOnlyList<string> WindLines { get; init; } = Array.Empty<string>();
    /// <summary>The nearest suitable alternate whose weather at the landing time is good; null when none was found.</summary>
    public BriefingAlternate? Alternate { get; init; }
    /// <summary>Sources that could not be reached ("the weather service", "VATSIM"): said once, in the verdict.</summary>
    public IReadOnlyList<string> Unreachable { get; init; } = Array.Empty<string>();
    public double? FuelPricePerKg { get; init; }
    public string? FuelPriceAirport { get; init; }
    public string? FuelPriceAirportName { get; init; }
    public double? PlanCruiseFlowKgH { get; init; }
    /// <summary>The extra-fuel minutes the destination would call for leaving at another time (weather and events
    /// from what was already read; never a new request). For the "leave later" suggestion; null to leave it out.</summary>
    public Func<DateTime, int?>? DestinationMinutesAt { get; init; }
    public string? Credit { get; init; }
    public BriefingRunway? DepartureRunway { get; init; }
    public BriefingRunway? ArrivalRunway { get; init; }
}

/// <summary>
/// The briefing room's judgement: the findings turned into extra-fuel reasons (<see cref="FsaBriefingMinutes"/>),
/// the verdict, the suggestions and the sections of the window. Visibility and cloud never add fuel and never
/// weigh in the verdict (the airline flies autolands): they are one line of information. Pure.
/// </summary>
public static class FsaBriefingRoom
{
    /// <summary>Later departures tried for the "leave later" suggestion, minutes after the chosen one.</summary>
    public static readonly IReadOnlyList<int> LaterMinutes = new[] { 60, 120, 180, 240 };

    /// <summary>"Leave later" is suggested when the destination calls for this many minutes or more now, and a later
    /// time for this many fewer.</summary>
    public const int LaterWorthFrom = 30, LaterWorthSaving = 20;

    public static BriefingView Compose(BriefingInput i)
    {
        var reasons = new List<FuelReason>();
        var know = new List<string>();      // things to know, a few words each
        var serious = new List<string>();   // reasons to think twice

        // ---- arrival weather ----
        var arrLines = new List<string>();
        if (i.ArrivalWeather is { } aw)
        {
            arrLines.AddRange(aw.Lines);
            foreach (var f in aw.Findings)
            {
                arrLines.Add(f.Words);
                if (f.Kind == WeatherFindingKind.AutolandNeeded) continue;   // told, never weighed
                string what = KindWords(f.Kind) + CertaintyWords(f.Certainty);
                if (WeatherMinutes(f.Kind, f.Certainty) is int min and > 0)
                    reasons.Add(new FuelReason(FuelGroup.Destination, FuelCause.Weather, min, $"{what} at {i.ArrName} around your landing time", Tag(f.Kind)));
                bool firm = f.Certainty is WeatherCertainty.Prevailing or WeatherCertainty.Temporary;
                if (f.Kind == WeatherFindingKind.CrosswindOverLimit && firm) serious.Add($"{what} at {i.ArrName} when you land");
                else if (f.Kind == WeatherFindingKind.Thunderstorm && f.Certainty == WeatherCertainty.Prevailing) serious.Add($"thunderstorms forecast at {i.ArrName} when you land");
                else know.Add($"{what} at {i.ArrName} when you land");
            }
            if (aw.Source == WeatherAtTimeSource.None) know.Add($"no forecast for {i.ArrName} at your landing time");
            // blind pilots land on an ILS: a likely runway without one is a thing to know before going
            if (aw.LikelyRunway is { } rw && !aw.LikelyRunwayHasIls)
                know.Add($"the likely runway at {i.ArrName}, {FsaWeatherAtTime.RunwayWords(rw)}, has no ILS");
        }
        else arrLines.Add($"The weather for {i.ArrName} could not be read.");

        // ---- departure weather ----
        var depLines = new List<string>();
        if (i.DepartureWeather is { } dw)
        {
            depLines.AddRange(dw.Lines);
            foreach (var f in dw.Findings)
            {
                depLines.Add(f.Words);
                bool firm = f.Certainty is WeatherCertainty.Prevailing or WeatherCertainty.Temporary;
                if (firm && f.Kind is WeatherFindingKind.Thunderstorm or WeatherFindingKind.CrosswindOverLimit or WeatherFindingKind.FreezingRain)
                    know.Add($"{KindWords(f.Kind)}{CertaintyWords(f.Certainty)} at {i.DepName} when you leave");
            }
            if (dw.DeIcingLikely)
            {
                depLines.Add("De-icing is likely before departure.");
                reasons.Add(new FuelReason(FuelGroup.Departure, FuelCause.Weather, FsaBriefingMinutes.DeIcing, "de-icing before departure", "DEICE"));
            }
        }
        else depLines.Add($"The weather for {i.DepName} could not be read.");

        // ---- everything else found ----
        var routeLines = new List<string>(i.WindLines);
        foreach (var n in i.Notes)
        {
            (n.Part switch { BriefingPart.Departure => depLines, BriefingPart.Arrival => arrLines, _ => routeLines }).Add(n.Words);
            if (n.Reason != null) reasons.Add(n.Reason);
            if (n.Weight == BriefingWeight.Serious) serious.Add(n.Short ?? n.Words.TrimEnd('.'));
            else if (n.Weight == BriefingWeight.Know) know.Add(n.Short ?? n.Words.TrimEnd('.'));
        }
        if (routeLines.Count == 0) routeLines.Add("Nothing found on the way.");

        // ---- the fuel ----
        var advice = FsaBriefingFuel.Work(reasons);
        double hours = Math.Max(0, (i.LandingUtc - i.DepartureUtc).TotalHours);
        var fuelLines = FsaBriefingFuel.Lines(advice, i.AircraftIcao, hours > 0 ? hours : null, i.PlanCruiseFlowKgH);
        double? kgPerMinute = advice.HoldingMinutes > 0 ? FsaBriefingFuel.HoldingKg(advice.HoldingMinutes, i.AircraftIcao, i.PlanCruiseFlowKgH) / advice.HoldingMinutes
            : FsaBriefingFuel.HoldingKg(60, i.AircraftIcao, i.PlanCruiseFlowKgH) / 60;
        bool priceFromDep = i.FuelPriceAirport != null && i.FuelPriceAirport.Equals(i.DepIcao, StringComparison.OrdinalIgnoreCase);
        fuelLines.AddRange(FsaDispatch.CostLines(advice.HoldingMinutes > 0 && kgPerMinute is > 0 ? advice.HoldingMinutes * kgPerMinute : null,
            hours > 0 ? hours : null, i.FuelPricePerKg, i.FuelPriceAirportName ?? i.FuelPriceAirport, priceFromDep));
        if (advice.Capped) serious.Add("more holding fuel would be needed than is sensible to carry");

        // ---- suggestions ----
        var suggestions = new List<BriefingSuggestion>();
        if (advice.TaxiMinutes > 0)
        {
            double? taxiKg = FsaBriefingFuel.TaxiKg(advice.TaxiMinutes, i.AircraftIcao);
            suggestions.Add(new BriefingSuggestion(BriefingSuggestionKind.TaxiFuel,
                $"Extra taxi fuel: {advice.TaxiMinutes} minutes" + (taxiKg is > 0 ? $", about {FsaWeight.Text(taxiKg.Value)}" : "") +
                (advice.Departure is { } d ? $", for {d.Words}" : "")));
        }
        // the runways an ATIS has in use now: planned in SimBrief so its take-off and landing figures are for them
        if (i.DepartureRunway is { } dr)
            suggestions.Add(new BriefingSuggestion(BriefingSuggestionKind.DepartureRunway,
                $"Plan runway {FsaWeatherAtTime.RunwayWords(dr.Id)} for departure at {i.DepName}: {dr.Why}. Unticked, SimBrief picks the runway itself."));
        if (i.ArrivalRunway is { } ar)
            suggestions.Add(new BriefingSuggestion(BriefingSuggestionKind.ArrivalRunway,
                $"Plan runway {FsaWeatherAtTime.RunwayWords(ar.Id)} for arrival at {i.ArrName}: {ar.Why}. Unticked, SimBrief picks the runway itself."));
        // an alternate is offered only when the destination gives a reason to want one chosen with care
        string? alternate = null;
        bool destinationDoubt = advice.DestinationMinutes > 0 || i.ArrivalWeather is { } a2 && (a2.Source == WeatherAtTimeSource.None
            || a2.Findings.Any(f => f.Kind == WeatherFindingKind.AutolandNeeded) || a2.LikelyRunway != null && !a2.LikelyRunwayHasIls);
        if (destinationDoubt && i.Alternate is { } alt)
        {
            alternate = alt.Icao;
            // why an alternate is being put forward at all, then why this one
            string why = advice.Largest is { } big ? big.Words
                : i.ArrivalWeather is { LikelyRunway: { } r, LikelyRunwayHasIls: false } ? $"the likely runway at {i.ArrName}, {FsaWeatherAtTime.RunwayWords(r)}, having no ILS"
                : i.ArrivalWeather is { Source: WeatherAtTimeSource.None } ? $"there being no forecast for {i.ArrName} at your landing time"
                : $"low visibility forecast at {i.ArrName}";
            suggestions.Add(new BriefingSuggestion(BriefingSuggestionKind.Alternate, FormattableString.Invariant(
                $"Plan {alt.Name}, {alt.Icao}, as your alternate, because of {why}. It is {Math.Round(alt.DistanceNm):0} miles from {i.ArrName} and {alt.WeatherWords} Unticked, SimBrief picks the alternate itself.")));
        }
        else if (destinationDoubt && i.ArrivalWeather != null)
            arrLines.Add("No alternate nearby has clearly good weather at your landing time: check the one SimBrief picks.");
        DateTime? better = null;
        if (advice.DestinationMinutes >= LaterWorthFrom && i.DestinationMinutesAt is { } at)
            foreach (int later in LaterMinutes)
            {
                var t = i.DepartureUtc.AddMinutes(later);
                if (at(t) is not int then || advice.DestinationMinutes - then < LaterWorthSaving) continue;
                better = t;
                suggestions.Add(new BriefingSuggestion(BriefingSuggestionKind.DepartureTime, FormattableString.Invariant(
                    $"Leave at {t:HH:mm} UTC instead, {Span(later)} later: {(then == 0 ? "nothing at the destination then calls for extra fuel" : $"the destination then calls for {then} minutes instead of {advice.DestinationMinutes}")}. Choose it in Leaving to see that briefing.")));
                break;
            }

        // ---- the verdict ----
        var verdict = new List<string>();
        var points = serious.Concat(know).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        verdict.Add(serious.Count > 0 ? "Think twice."
            : points.Count == 0 ? "Good to go."
            : $"Go, with {Count(points.Count)} thing{(points.Count == 1 ? "" : "s")} to know.");
        verdict.AddRange(points.Select(p => char.ToUpperInvariant(p[0]) + p[1..] + "."));
        verdict.Add(FormattableString.Invariant($"{i.FlightWords}: leaving {i.DepartureUtc:HH:mm} UTC, landing about {i.LandingUtc:HH:mm} UTC{(i.LandingUtc.Date != i.DepartureUtc.Date ? " the next day" : "")}."));
        verdict.Add(advice.HoldingMinutes > 0
            ? $"Dispatch suggests {advice.HoldingMinutes} minutes of extra fuel{(advice.TaxiMinutes > 0 ? $" and {advice.TaxiMinutes} minutes of extra taxi fuel" : "")}."
            : advice.TaxiMinutes > 0 ? $"Dispatch suggests {advice.TaxiMinutes} minutes of extra taxi fuel, and no extra holding fuel."
            : "Dispatch suggests no extra fuel.");
        if (i.Unreachable.Count > 0)
            verdict.Add($"Not checked, because {string.Join(" and ", i.Unreachable)} could not be reached: Refresh tries again.");

        var sections = new List<DebriefSection>
        {
            new($"Departure, {i.DepName}", depLines),
            new(FormattableString.Invariant($"Arrival, {i.ArrName}, about {i.LandingUtc:HH:mm} UTC"), arrLines),
            new("En route", routeLines),
            new("How the fuel was worked out", fuelLines),
        };
        string remark = FsaBriefingFuel.Remark(advice);
        return new BriefingView(verdict, suggestions, sections, i.DepartureUtc, advice.HoldingMinutes, advice.TaxiMinutes, alternate, better,
            remark.Length > 0 ? remark : null, i.Credit)
        {
            HoldingKgPerMinute = kgPerMinute,
            FuelPricePerKg = i.FuelPricePerKg,
            FuelReason = advice.Largest?.Words,
            DepartureRunway = i.DepartureRunway?.Id,
            ArrivalRunway = i.ArrivalRunway?.Id,
        };
    }

    /// <summary>The extra-fuel minutes an arrival weather finding calls for; null for one that calls for none.</summary>
    public static int? WeatherMinutes(WeatherFindingKind kind, WeatherCertainty c)
    {
        bool probable = c is WeatherCertainty.Probable40 or WeatherCertainty.Probable30 or WeatherCertainty.Probable30Temporary;
        return kind switch
        {
            WeatherFindingKind.Thunderstorm => c switch
            {
                WeatherCertainty.Prevailing => FsaBriefingMinutes.ThunderstormPrevailing,
                WeatherCertainty.Temporary => FsaBriefingMinutes.ThunderstormTemporary,
                WeatherCertainty.Probable40 => FsaBriefingMinutes.ThunderstormProbable40,
                WeatherCertainty.Probable30 => FsaBriefingMinutes.ThunderstormProbable30,
                _ => FsaBriefingMinutes.ThunderstormProbable30Temporary,
            },
            WeatherFindingKind.Snow => probable ? FsaBriefingMinutes.SnowProbable
                : c == WeatherCertainty.Temporary ? FsaBriefingMinutes.SnowTemporary : FsaBriefingMinutes.SnowPrevailing,
            WeatherFindingKind.FreezingRain => probable ? FsaBriefingMinutes.FreezingRainProbable
                : c == WeatherCertainty.Temporary ? FsaBriefingMinutes.FreezingRainTemporary : FsaBriefingMinutes.FreezingRainPrevailing,
            WeatherFindingKind.CrosswindNearLimit or WeatherFindingKind.CrosswindOverLimit =>
                c == WeatherCertainty.Prevailing ? FsaBriefingMinutes.CrosswindNearLimit : FsaBriefingMinutes.CrosswindNearLimitTemporary,
            WeatherFindingKind.Windshear => probable ? 10 : FsaBriefingMinutes.Windshear,
            WeatherFindingKind.StrongWind => probable ? 10 : FsaBriefingMinutes.StrongWind,
            _ => null,   // visibility and cloud: never fuel
        };
    }

    /// <summary>The destination's weather reasons alone at a time, in minutes (the largest, as the fuel rules count
    /// one weather reason): for trying later departures against the forecast already read.</summary>
    public static int WeatherMinutes(WeatherAtTime? weather) =>
        weather == null ? 0 : weather.Findings.Select(f => WeatherMinutes(f.Kind, f.Certainty) ?? 0).DefaultIfEmpty(0).Max();

    private static string KindWords(WeatherFindingKind k) => k switch
    {
        WeatherFindingKind.Thunderstorm => "thunderstorms",
        WeatherFindingKind.Snow => "snow",
        WeatherFindingKind.FreezingRain => "freezing rain",
        WeatherFindingKind.CrosswindNearLimit => "a crosswind near the limit",
        WeatherFindingKind.CrosswindOverLimit => "a crosswind over the limit",
        WeatherFindingKind.Windshear => "wind shear",
        WeatherFindingKind.StrongWind => "strong wind",
        _ => "low visibility",
    };

    private static string CertaintyWords(WeatherCertainty c) => c switch
    {
        WeatherCertainty.Temporary => " at times",
        WeatherCertainty.Probable40 => " possible (40 percent)",
        WeatherCertainty.Probable30 => " possible (30 percent)",
        WeatherCertainty.Probable30Temporary => " possible at times (30 percent)",
        _ => "",
    };

    private static string Tag(WeatherFindingKind k) => k switch
    {
        WeatherFindingKind.Thunderstorm => "TS",
        WeatherFindingKind.Snow => "SNOW",
        WeatherFindingKind.FreezingRain => "FZRA",
        WeatherFindingKind.CrosswindNearLimit or WeatherFindingKind.CrosswindOverLimit => "XWIND",
        WeatherFindingKind.Windshear => "WINDSHEAR",
        _ => "WIND",
    };

    private static string Count(int n) => n switch
    {
        1 => "one", 2 => "two", 3 => "three", 4 => "four", 5 => "five", 6 => "six", 7 => "seven", 8 => "eight", 9 => "nine",
        _ => n.ToString(CultureInfo.InvariantCulture),
    };

    private static string Span(int minutes) => minutes % 60 == 0 ? (minutes == 60 ? "1 hour" : $"{minutes / 60} hours") : $"{minutes} minutes";
}
