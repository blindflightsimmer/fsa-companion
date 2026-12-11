using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>What the airline's dispatchers make of the extra fuel the pilot chose in the briefing room.</summary>
public enum DispatchAnswer { SignedOff, TooMuch, TooLittle }

/// <summary>
/// The airline's dispatchers and the extra fuel: what it costs the airline, and whether they sign the pilot's
/// figure off. They agree with what the briefing suggests and with a little more (the captain's own allowance, as a
/// real airline lets a few minutes go without a reason); they ask "are you sure?" for more than that, which is the
/// airline's money, and for less than suggested, which is the margin the forecast calls for. Pure.
/// </summary>
public static class FsaDispatch
{
    public const string Name = "BVI dispatch";

    /// <summary>Minutes above the suggestion that are signed off without a question: the captain's own allowance.
    /// (Ryanair's published figure is 300 kg on a 737, about 8 minutes of holding, without a written reason.)</summary>
    public const int CaptainAllowanceMinutes = 10;

    /// <summary>The extra-fuel choices of the briefing room, in minutes.</summary>
    public const int StepMinutes = 5, MaxMinutes = 120;

    /// <summary>FS Airlines bills fuel as its price times 1.234 per kilogram bought (the report page's own sum).</summary>
    public const double BillFactor = 1.234;

    public static DispatchAnswer Judge(int suggestedMinutes, int chosenMinutes) =>
        chosenMinutes < suggestedMinutes ? DispatchAnswer.TooLittle
        : chosenMinutes > suggestedMinutes + CaptainAllowanceMinutes ? DispatchAnswer.TooMuch
        : DispatchAnswer.SignedOff;

    /// <summary>
    /// What the airline pays per kilogram of fuel: from the newest kept flight out of the departure airport that
    /// bought fuel, else the newest that bought fuel anywhere (<paramref name="from"/> then names that airport).
    /// Null when no kept flight has a price. Never asks FS Airlines: only the log already kept.
    /// </summary>
    public static double? PricePerKg(IEnumerable<FsaAirlineFlight>? flights, string dep, out string? from)
    {
        from = null;
        if (flights == null) return null;
        var priced = flights.Where(f => f.FuelPrice > 0).OrderByDescending(f => f.When ?? DateTime.MinValue).ToList();
        var pick = priced.FirstOrDefault(f => f.Dep.Equals(dep, StringComparison.OrdinalIgnoreCase)) ?? priced.FirstOrDefault();
        if (pick == null) return null;
        from = pick.Dep.ToUpperInvariant();
        return pick.FuelPrice * BillFactor;
    }

    private static string Money(double v) =>
        (v >= 1000 ? Math.Round(v / 10) * 10 : Math.Round(v)).ToString("N0", CultureInfo.InvariantCulture) + " v$";

    private static string Minutes(int m) => m == 1 ? "1 minute" : $"{m} minutes";

    /// <summary>One line of the extra-fuel box: "30 minutes, about 1,140 kg, about 2,400 v$ to buy", with
    /// "dispatch suggests this" on the suggested one; "No extra fuel" for none.</summary>
    public static string ChoiceWords(int minutes, int suggestedMinutes, double? kg, double? pricePerKg)
    {
        string s = minutes == 0 ? "No extra fuel" : Minutes(minutes);
        if (minutes > 0 && kg is > 0)
        {
            s += $", about {FsaWeight.Text(kg.Value)}";
            if (pricePerKg is > 0) s += $", about {Money(kg.Value * pricePerKg.Value)} to buy";
        }
        return minutes == suggestedMinutes ? s + (minutes == 0 ? ": dispatch suggests none" : ": dispatch suggests this") : s;
    }

    /// <summary>The dispatch line under the extra-fuel box.</summary>
    public static string Line(int suggestedMinutes, int chosenMinutes) => Judge(suggestedMinutes, chosenMinutes) switch
    {
        DispatchAnswer.SignedOff when chosenMinutes == suggestedMinutes => $"Signed off by {Name}.",
        DispatchAnswer.SignedOff => $"Signed off by {Name}: {Minutes(chosenMinutes - suggestedMinutes)} more than suggested is within the captain's allowance.",
        DispatchAnswer.TooMuch => $"Not signed off by {Name}: {Minutes(chosenMinutes)} is {chosenMinutes - suggestedMinutes} more than the forecast calls for. They will ask if you are sure.",
        _ => $"Not signed off by {Name}: {(chosenMinutes == 0 ? "no extra fuel" : Minutes(chosenMinutes))} is {suggestedMinutes - chosenMinutes} minutes less than suggested. They will ask if you are sure.",
    };

    /// <summary>
    /// The question dispatch asks before planning with a figure they have not signed off; null when they agree.
    /// <paramref name="reason"/> is the main reason for the suggestion ("thunderstorms at times at Heathrow around
    /// your landing time"); <paramref name="moreCost"/> the extra purchase over the suggested amount, in v$.
    /// </summary>
    public static string? Question(int suggestedMinutes, int chosenMinutes, string? reason, double? moreCost) =>
        Judge(suggestedMinutes, chosenMinutes) switch
        {
            DispatchAnswer.TooMuch =>
                $"{Name}: you are taking {Minutes(chosenMinutes)} of extra fuel where " +
                (suggestedMinutes == 0 ? "nothing on this flight calls for any" : $"{suggestedMinutes} {(suggestedMinutes == 1 ? "covers" : "cover")} what is forecast") + "." +
                (moreCost is > 0 ? $" That is about {Money(moreCost.Value)} more for the airline to buy." : "") + " Are you sure?",
            DispatchAnswer.TooLittle =>
                $"{Name}: you are " + (chosenMinutes == 0 ? "leaving behind all of" : $"taking only {Minutes(chosenMinutes)} of") +
                $" the {Minutes(suggestedMinutes)} suggested" + (string.IsNullOrWhiteSpace(reason) ? "" : $" for {reason}") + ". Are you sure?",
            _ => null,
        };

    /// <summary>
    /// What the extra fuel costs the airline, for the fuel section: buying it (which is not lost: what is not burned
    /// stays in the aircraft), and the part that is gone for good, the fuel burned carrying it.
    /// </summary>
    public static List<string> CostLines(double? extraKg, double? flightHours, double? pricePerKg, string? priceAirportName, bool priceFromDeparture)
    {
        var l = new List<string>();
        if (extraKg is not > 0 || pricePerKg is not > 0) return l;
        string where = string.IsNullOrWhiteSpace(priceAirportName) ? "the airline's last fuel price"
            : priceFromDeparture ? $"the last fuel price at {priceAirportName}"
            : $"the airline's last fuel price, paid at {priceAirportName}";
        l.Add($"Buying it costs the airline about {Money(extraKg.Value * pricePerKg.Value)}, at {where}. What is not burned stays in the aircraft for its next flight.");
        if (flightHours is > 0)
        {
            double carryKg = Math.Round(extraKg.Value * FsaBriefingFuel.CarryCostPerHour * flightHours.Value / 10) * 10;
            if (carryKg >= FsaBriefingFuel.CarryCostWorthSayingKg)
                l.Add($"Burned just by carrying it: about {Money(carryKg * pricePerKg.Value)} that does not come back.");
        }
        return l;
    }

    /// <summary>
    /// The in-flight check of the arrival traffic, about two hours out (when VATSIM's traffic can first be counted
    /// for a long flight): what is due, what holding it calls for, and whether the plan's extra fuel covers it.
    /// Null when nothing calls for holding fuel: a quiet arrival is not a message.
    /// </summary>
    public static List<string>? TrafficCheckLines(string? trafficWords, string? eventWords, int needMinutes, double? holdingKgPerMinute, double? planExtraKg)
    {
        if (needMinutes <= 0) return null;
        var l = new List<string>();
        if (!string.IsNullOrWhiteSpace(eventWords)) l.Add(eventWords);
        if (!string.IsNullOrWhiteSpace(trafficWords)) l.Add(trafficWords);
        double? needKg = holdingKgPerMinute is > 0 ? Math.Round(needMinutes * holdingKgPerMinute.Value / 10) * 10 : null;
        l.Add($"{Name}: that calls for about {Minutes(needMinutes)} of holding fuel" + (needKg != null ? $", about {FsaWeight.Text(needKg.Value)}." : "."));
        if (needKg != null && planExtraKg is { } extra)
            l.Add(extra >= needKg.Value - 50
                ? $"Your plan carries {FsaWeight.Text(extra)} of extra fuel: enough for it."
                : (extra > 0 ? $"Your plan carries {FsaWeight.Text(extra)} of extra fuel" : "Your plan carries no extra fuel") +
                  $", about {FsaWeight.Text(needKg.Value - extra)} short of that. Expect to hold, check the fuel at the top of descent, and decide early whether you would divert.");
        return l;
    }

    /// <summary>The start of the dispatcher remark on the SimBrief plan.</summary>
    public static string RemarkLead(int suggestedMinutes, int chosenMinutes) =>
        Judge(suggestedMinutes, chosenMinutes) == DispatchAnswer.SignedOff ? "DISPATCH SIGNED OFF" : "CAPTAINS DECISION";

    /// <summary>
    /// The ready list's line once the SimBrief plan is read back: the extra fuel actually planned against what the
    /// briefing suggested. Null when the plan carries no extra and none was suggested, or the burn is unknown.
    /// </summary>
    public static string? PlanLine(int suggestedMinutes, double planExtraKg, double? holdingKgPerMinute)
    {
        if (holdingKgPerMinute is not > 0) return null;
        int planned = (int)Math.Round(planExtraKg / holdingKgPerMinute.Value / StepMinutes) * StepMinutes;
        if (planned == 0 && suggestedMinutes == 0) return null;
        string carried = planned == 0 ? "The plan carries no extra fuel" : $"The plan carries about {Minutes(planned)} of extra fuel, {FsaWeight.Text(planExtraKg)}";
        return Judge(suggestedMinutes, planned) switch
        {
            DispatchAnswer.SignedOff => $"{carried}: signed off by {Name}.",
            DispatchAnswer.TooMuch => $"{carried}, {planned - suggestedMinutes} minutes more than the briefing suggested: not signed off by {Name}.",
            _ => $"{carried}, where the briefing suggested {Minutes(suggestedMinutes)}: not signed off by {Name}.",
        };
    }
}
