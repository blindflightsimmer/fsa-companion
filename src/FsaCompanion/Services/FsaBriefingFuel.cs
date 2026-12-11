using System.Globalization;
using System.Text;

namespace FsaCompanion.Services;

/// <summary>Where on the flight a reason for extra fuel applies.</summary>
public enum FuelGroup { Destination, EnRoute, Departure }

/// <summary>What kind of reason it is. Weather and traffic are unrelated causes, so one of each can add up.</summary>
public enum FuelCause { Weather, Traffic }

/// <summary>
/// One reason to carry extra fuel. <paramref name="Minutes"/> is holding minutes (destination, en route) or taxi
/// minutes (departure). <paramref name="Words"/> is the reason as shown, for example "thunderstorms at times at
/// Heathrow around your landing time". <paramref name="Tag"/> is its short form for the dispatcher remark, for
/// example "TS TEMPO EGLL"; a reason with no tag is left out of the remark.
/// </summary>
public record FuelReason(FuelGroup Group, FuelCause Cause, int Minutes, string Words, string? Tag = null);

/// <summary>The minutes each reason is worth. Holding minutes unless it says taxi.</summary>
public static class FsaBriefingMinutes
{
    // DESTINATION weather, holding minutes
    /// <summary>Thunderstorms forecast as the main weather at the landing time: between Australia's 30 and 60 minute rules.</summary>
    public const int ThunderstormPrevailing = 45;
    /// <summary>Thunderstorms at times: Australia's published rule is 30 minutes for intermittent, 60 for temporary deteriorations.</summary>
    public const int ThunderstormTemporary = 30;
    /// <summary>A 40 percent chance of thunderstorms: two thirds of the "at times" figure.</summary>
    public const int ThunderstormProbable40 = 20;
    /// <summary>A 30 percent chance of thunderstorms: half of the "at times" figure.</summary>
    public const int ThunderstormProbable30 = 15;
    /// <summary>A 30 percent chance of thunderstorms at times: the smallest thunderstorm allowance.</summary>
    public const int ThunderstormProbable30Temporary = 10;
    /// <summary>Snow as the main weather: runway clearing closes a runway for about half an hour.</summary>
    public const int SnowPrevailing = 30;
    /// <summary>Snow at times: one runway sweep or a slower arrival rate.</summary>
    public const int SnowTemporary = 20;
    /// <summary>A chance of snow: a small allowance.</summary>
    public const int SnowProbable = 10;
    /// <summary>Freezing rain as the main weather: treated like snow, arrivals stop while the runway is treated.</summary>
    public const int FreezingRainPrevailing = 30;
    /// <summary>Freezing rain at times: treated like snow at times.</summary>
    public const int FreezingRainTemporary = 20;
    /// <summary>A chance of freezing rain: a small allowance.</summary>
    public const int FreezingRainProbable = 10;
    /// <summary>Crosswind near the aircraft's limit: a real 787 crew added 15 minutes for forecast gusts (AAIB, G-TUIB).</summary>
    public const int CrosswindNearLimit = 15;
    /// <summary>Crosswind near the limit only at times: less than the steady case.</summary>
    public const int CrosswindNearLimitTemporary = 10;
    /// <summary>Windshear reported or forecast: fuel for one go-around and a second approach.</summary>
    public const int Windshear = 15;
    /// <summary>Strong wind: fuel for one go-around and a second approach.</summary>
    public const int StrongWind = 15;
    /// <summary>Volcanic ash near the destination: time to route around it or wait for it to move.</summary>
    public const int VolcanicAshNearDestination = 30;
    /// <summary>A tropical cyclone near the destination: as much as prevailing thunderstorms.</summary>
    public const int CycloneNearDestination = 45;

    // DESTINATION traffic on VATSIM at the landing time, holding minutes
    /// <summary>Moderate VATSIM traffic at the landing time: one turn in the hold or extra vectors.</summary>
    public const int TrafficModerate = 10;
    /// <summary>Busy VATSIM traffic at the landing time: about two turns in the hold.</summary>
    public const int TrafficBusy = 20;
    /// <summary>Very busy VATSIM traffic at the landing time: holding is likely.</summary>
    public const int TrafficVeryBusy = 30;
    /// <summary>More VATSIM arrivals than the airport can take: as much as a network event.</summary>
    public const int TrafficSaturated = 45;

    // DESTINATION VATSIM events at the arrival airport, holding minutes
    /// <summary>A small VATSIM event at the arrival airport: as much as busy traffic.</summary>
    public const int EventSmall = 20;
    /// <summary>A regional VATSIM event at the arrival airport: as much as very busy traffic.</summary>
    public const int EventRegional = 30;
    /// <summary>A regional event flown without a booked slot: slot holders land first.</summary>
    public const int EventRegionalNoSlot = 45;
    /// <summary>A network-wide event: WorldFlight's own pilot briefing asks for 45 minutes of holding fuel.</summary>
    public const int EventNetwork = 45;
    /// <summary>A network-wide event flown without a booked slot: the cap, slot holders land first.</summary>
    public const int EventNetworkNoSlot = 60;
    /// <summary>A VATSIM event near the arrival airport (within 60 miles): its traffic shares the same airspace.</summary>
    public const int EventNearArrival = 10;

    // EN ROUTE, holding minutes
    /// <summary>Thunderstorms across the route: fuel to fly around them.</summary>
    public const int StormsAcrossRoute = 10;
    /// <summary>A regional or network VATSIM event on the route: fuel for a slower or longer routing through it.</summary>
    public const int EventOnRoute = 5;

    // DEPARTURE, taxi minutes
    /// <summary>An event or a queue at the departure airport: taxi minutes waiting for take-off.</summary>
    public const int DepartureEventOrQueue = 15;
    /// <summary>A network-wide event at the departure airport: WorldFlight asks for 20 minutes of taxi fuel.</summary>
    public const int DepartureNetworkEvent = 20;
    /// <summary>De-icing before departure: taxi minutes with the engines running at the de-icing pad.</summary>
    public const int DeIcing = 20;

    // There is deliberately no visibility or fog item: visibility does not matter to these pilots, who fly ILS
    // autolands (the owner's ruling). Do not add one.
}

/// <summary>
/// The extra fuel worked out from the reasons. <paramref name="HoldingMinutes"/> is the extra fuel in minutes of
/// holding (<paramref name="DestinationMinutes"/> plus <paramref name="EnRouteMinutes"/>); <paramref name="TaxiMinutes"/>
/// the extra taxi minutes. <paramref name="Capped"/>: the destination needed more than 60 minutes and was held to 60.
/// <paramref name="Largest"/> is the largest destination reason, <paramref name="HalfCounted"/> the largest of the other
/// cause (half of its minutes are added), <paramref name="EnRoute"/> the en-route reasons (all added, to 20 minutes),
/// <paramref name="Departure"/> the largest departure reason, and <paramref name="NotCounted"/> the destination and
/// departure reasons that added nothing.
/// </summary>
public record FuelAdvice(int HoldingMinutes, int TaxiMinutes, bool Capped, int DestinationMinutes, int EnRouteMinutes,
    FuelReason? Largest, FuelReason? HalfCounted, IReadOnlyList<FuelReason> EnRoute, FuelReason? Departure,
    IReadOnlyList<FuelReason> NotCounted)
{
    /// <summary>Nothing on the flight calls for extra fuel.</summary>
    public bool Nothing => HoldingMinutes == 0 && TaxiMinutes == 0;
}

/// <summary>
/// Pure: the briefing room's extra-fuel rules. Reasons found by the weather, traffic and event checks go in; minutes
/// of holding and taxi fuel come out, with every step said in plain lines.
/// </summary>
public static class FsaBriefingFuel
{
    /// <summary>The most holding fuel the destination can ask for, minutes: past it, more fuel is the wrong answer.</summary>
    public const int DestinationCap = 60;
    /// <summary>The most the en-route reasons can add together, minutes.</summary>
    public const int EnRouteCap = 20;
    /// <summary>SimBrief's own taxi-out time, minutes; the extra taxi minutes are added to it.</summary>
    public const int NormalTaxiOutMinutes = 15;
    /// <summary>Carrying fuel burns about this share of it for each hour of flight.</summary>
    public const double CarryCostPerHour = 0.035;
    /// <summary>A carrying cost under this many kilograms is not worth a line.</summary>
    public const double CarryCostWorthSayingKg = 50;
    /// <summary>With no figure for the type, holding burns about this share of the plan's cruise flow.</summary>
    public const double HoldingShareOfCruise = 0.6;
    public const string NothingLine = "No extra fuel suggested: nothing on this flight calls for it.";
    public const string CappedLine = "More than 60 minutes would be needed. A second alternate or a later departure is the better answer than more fuel.";
    public const int MaxRemark = 100;

    /// <summary>
    /// The rules. Destination: the largest reason, plus half of the largest reason of the other cause (weather and
    /// traffic are unrelated; two weather reasons are not added, as in the Australian rule that holding requirements
    /// are not cumulative), rounded up to the next 5 minutes, at most 60. En route: the sum, at most 20. Departure:
    /// the largest, as taxi minutes. Reasons of no minutes are ignored; of two equal reasons the first given wins.
    /// </summary>
    public static FuelAdvice Work(IEnumerable<FuelReason> reasons)
    {
        var all = reasons.Where(r => r.Minutes > 0).ToList();
        var destination = all.Where(r => r.Group == FuelGroup.Destination).ToList();
        var enRoute = all.Where(r => r.Group == FuelGroup.EnRoute).ToList();
        var departure = all.Where(r => r.Group == FuelGroup.Departure).ToList();

        FuelReason? largest = First(destination);
        FuelReason? half = largest == null ? null : First(destination.Where(r => r.Cause != largest.Cause));
        int destMinutes = 0;
        bool capped = false;
        if (largest != null)
        {
            destMinutes = RoundUp5(largest.Minutes + (half?.Minutes ?? 0) / 2.0);
            if (destMinutes > DestinationCap) { destMinutes = DestinationCap; capped = true; }
        }
        int enRouteMinutes = Math.Min(enRoute.Sum(r => r.Minutes), EnRouteCap);
        FuelReason? taxi = First(departure);

        var notCounted = destination.Where(r => !ReferenceEquals(r, largest) && !ReferenceEquals(r, half))
            .Concat(departure.Where(r => !ReferenceEquals(r, taxi))).ToList();
        return new FuelAdvice(destMinutes + enRouteMinutes, taxi?.Minutes ?? 0, capped, destMinutes, enRouteMinutes,
            largest, half, enRoute, taxi, notCounted);
    }

    /// <summary>The largest; of equals, the first given.</summary>
    private static FuelReason? First(IEnumerable<FuelReason> reasons)
    {
        FuelReason? best = null;
        foreach (var r in reasons) if (best == null || r.Minutes > best.Minutes) best = r;
        return best;
    }

    private static int RoundUp5(double minutes) => (int)Math.Ceiling(minutes / 5 - 1e-9) * 5;

    /// <summary>
    /// The holding fuel in kilograms: the minutes at the type's holding burn (<see cref="FsaHoldingBurn"/>); for a
    /// type not in the table, at 60 percent of the plan's cruise flow; null when neither is known.
    /// </summary>
    public static double? HoldingKg(int minutes, string? aircraftIcao, double? planCruiseFlowKgH = null)
    {
        if (minutes <= 0) return null;
        if (FsaHoldingBurn.KgPerMinute(aircraftIcao) is double perMinute) return minutes * perMinute;
        return planCruiseFlowKgH is double flow && flow > 0 ? minutes * flow * HoldingShareOfCruise / 60 : null;
    }

    /// <summary>The extra taxi fuel in kilograms; null for a type not in the table.</summary>
    public static double? TaxiKg(int minutes, string? aircraftIcao) =>
        minutes > 0 && FsaHoldingBurn.TaxiKgPerMinute(aircraftIcao) is double perMinute ? minutes * perMinute : null;

    /// <summary>The "How the fuel was worked out" section, one fact a line, weights in the pilot's unit.</summary>
    public static List<string> Lines(FuelAdvice advice, string? aircraftIcao, double? flightHours, double? planCruiseFlowKgH = null,
        double? estLandingKg = null, double? maxLandingKg = null) =>
        Lines(advice, aircraftIcao, flightHours, planCruiseFlowKgH, estLandingKg, maxLandingKg, FsaWeight.Pounds);

    internal static List<string> Lines(FuelAdvice advice, string? aircraftIcao, double? flightHours, double? planCruiseFlowKgH,
        double? estLandingKg, double? maxLandingKg, bool pounds)
    {
        var lines = new List<string>();
        if (advice.Nothing) { lines.Add(NothingLine); return lines; }
        string W(double kg) => FsaWeight.Text(kg, pounds);
        string type = (aircraftIcao ?? "").Trim().ToUpperInvariant();
        bool typeKnown = FsaHoldingBurn.KgPerMinute(type) != null;
        double? holdingKg = HoldingKg(advice.HoldingMinutes, type, planCruiseFlowKgH) is double h ? Round10(h) : null;

        if (advice.HoldingMinutes > 0)
        {
            string head = $"Extra fuel suggested: {Minutes(advice.HoldingMinutes)} of holding";
            lines.Add(holdingKg is double kg
                ? typeKnown ? $"{head}, about {W(kg)} on the {type}."
                            : $"{head}, about {W(kg)}, worked from your plan's cruise fuel flow."
                : head + ".");
            if (advice.Largest is { } largest)
            {
                lines.Add($"{Minutes(largest.Minutes)} for {largest.Words}.");
                double raw = largest.Minutes;
                if (advice.HalfCounted is { } half)
                {
                    lines.Add($"Plus {Minutes(half.Minutes / 2.0)}, half of {half.Minutes}, for {half.Words}.");
                    raw += half.Minutes / 2.0;
                }
                if (advice.Capped) lines.Add(CappedLine);
                else if (Math.Abs(raw - advice.DestinationMinutes) > 1e-9)
                    lines.Add($"Rounded up to {Minutes(advice.DestinationMinutes)}.");
            }
            foreach (var r in advice.EnRoute) lines.Add($"Plus {Minutes(r.Minutes)} en route for {r.Words}.");
            if (advice.EnRoute.Sum(r => r.Minutes) > advice.EnRouteMinutes)
                lines.Add($"The en-route reasons are limited to {Minutes(advice.EnRouteMinutes)} in all.");
            var spare = advice.NotCounted.Where(r => r.Group == FuelGroup.Destination).ToList();
            if (spare.Count > 0)
            {
                bool weather = spare.Any(r => r.Cause == FuelCause.Weather), traffic = spare.Any(r => r.Cause == FuelCause.Traffic);
                string covered = weather && traffic ? "The largest weather and traffic reasons already cover them."
                    : $"The largest {(weather ? "weather" : "traffic")} reason already covers {(spare.Count == 1 ? "it" : "them")}.";
                lines.Add($"Also noted, not added: {Listed(spare)}. {covered}");
            }
        }

        if (advice.TaxiMinutes > 0 && advice.Departure is { } dep)
        {
            lines.Add(TaxiKg(advice.TaxiMinutes, type) is double taxiKg
                ? $"Extra taxi fuel: {Minutes(advice.TaxiMinutes)}, about {W(Round10(taxiKg))}, for {dep.Words}."
                : $"Extra taxi fuel: {Minutes(advice.TaxiMinutes)}, for {dep.Words}.");
            var spare = advice.NotCounted.Where(r => r.Group == FuelGroup.Departure).ToList();
            if (spare.Count > 0)
                lines.Add($"Also noted, not added: {Listed(spare)}. Only the largest departure reason is counted.");
        }

        if (holdingKg is double extra)
        {
            if (flightHours is double hours && hours > 0 && Round10(extra * CarryCostPerHour * hours) is double cost && cost >= CarryCostWorthSayingKg)
                lines.Add($"Carrying it costs about {W(cost)} over this {Duration(hours)} flight.");
            if (estLandingKg is double est && maxLandingKg is double max && est > 0 && max > 0)
            {
                double landing = est + extra;
                lines.Add(landing > max
                    ? $"That would put the landing weight {W(landing - max)} over the limit: take less, or plan a lighter load."
                    : landing == max ? $"That takes the planned landing weight to {W(landing)}, exactly at the limit."
                    : $"That takes the planned landing weight to {W(landing)}, {W(max - landing)} under the limit.");
            }
        }
        return lines;
    }

    /// <summary>
    /// A short dispatcher remark for the SimBrief plan from the reasons' tags: upper case, ASCII only, at most 100
    /// characters, for example "EXTRA 40 MIN: TS TEMPO EGLL, VATSIM BUSY; TAXI +15 MIN: EVENT EGCC". Tags that do not
    /// fit are dropped from the end. Empty when no extra fuel is suggested.
    /// </summary>
    public static string Remark(FuelAdvice advice)
    {
        if (advice.Nothing) return "";
        var holdTags = new[] { advice.Largest, advice.HalfCounted }.Concat(advice.EnRoute).Select(r => Clean(r?.Tag)).Where(t => t.Length > 0).ToList();
        var taxiTags = new[] { Clean(advice.Departure?.Tag) }.Where(t => t.Length > 0).ToList();
        while (true)
        {
            var parts = new List<string>();
            if (advice.HoldingMinutes > 0) parts.Add(Part($"EXTRA {advice.HoldingMinutes} MIN", holdTags));
            if (advice.TaxiMinutes > 0) parts.Add(Part($"TAXI +{advice.TaxiMinutes} MIN", taxiTags));
            string remark = string.Join("; ", parts);
            if (remark.Length <= MaxRemark) return remark;
            if (taxiTags.Count > 0 && holdTags.Count <= 1) taxiTags.RemoveAt(taxiTags.Count - 1);
            else if (holdTags.Count > 0) holdTags.RemoveAt(holdTags.Count - 1);
            else return remark[..MaxRemark];
        }
    }

    private static string Part(string head, List<string> tags) => tags.Count == 0 ? head : head + ": " + string.Join(", ", tags);

    /// <summary>Upper case, letters, digits, spaces and "/ + - ." only, single spaces.</summary>
    private static string Clean(string? tag)
    {
        var sb = new StringBuilder();
        foreach (char c in (tag ?? "").ToUpperInvariant())
        {
            bool keep = c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '/' or '+' or '-' or '.';
            if (keep) sb.Append(c);
            else if (sb.Length > 0 && sb[^1] != ' ') sb.Append(' ');
        }
        return sb.ToString().Trim();
    }

    private static string Listed(IEnumerable<FuelReason> reasons) =>
        string.Join("; ", reasons.Select(r => $"{r.Words} ({Minutes(r.Minutes)})"));

    /// <summary>"1 minute", "40 minutes", "7.5 minutes".</summary>
    private static string Minutes(double minutes) =>
        minutes.ToString("0.#", CultureInfo.InvariantCulture) + (minutes == 1 ? " minute" : " minutes");

    /// <summary>"3 hour 30 minute", "2 hour", "45 minute": the flight's length before the word "flight".</summary>
    private static string Duration(double hours)
    {
        int total = (int)Math.Round(hours * 60), h = total / 60, m = total % 60;
        return h > 0 && m > 0 ? $"{h} hour {m} minute" : h > 0 ? $"{h} hour" : $"{m} minute";
    }

    private static double Round10(double kg) => Math.Round(kg / 10, MidpointRounding.AwayFromZero) * 10;
}
