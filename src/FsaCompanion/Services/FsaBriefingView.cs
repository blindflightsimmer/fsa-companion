namespace FsaCompanion.Services;

/// <summary>What a briefing-room suggestion changes in the SimBrief link when it is left ticked. (The extra fuel
/// is not a tick box: it is the briefing's own box, with dispatch's sign-off under it.)</summary>
public enum BriefingSuggestionKind { TaxiFuel, Alternate, DepartureTime, DepartureRunway, ArrivalRunway }

/// <summary>One suggestion of the briefing room: a tick box the pilot may untick before planning.</summary>
public sealed record BriefingSuggestion(BriefingSuggestionKind Kind, string Words);

/// <summary>
/// A finished briefing as the window shows it: the verdict lines, the suggestions (each a tick box), and the
/// sections (Departure, Arrival, En route, How the fuel was worked out), each a list of its own. The values the
/// suggestions stand for travel with it, so the window's answer can go straight into the SimBrief link.
/// </summary>
public sealed record BriefingView(
    IReadOnlyList<string> Verdict,
    IReadOnlyList<BriefingSuggestion> Suggestions,
    IReadOnlyList<DebriefSection> Sections,
    DateTime DepartureUtc,
    int ExtraFuelMinutes = 0,
    int ExtraTaxiMinutes = 0,
    string? Alternate = null,
    DateTime? BetterDepartureUtc = null,
    string? Remark = null,
    string? Credit = null)
{
    /// <summary>False when the briefing could not be worked out: no extra-fuel box then.</summary>
    public bool FuelChoice { get; init; } = true;

    /// <summary>Holding burn of the booked type, to give each extra-fuel choice its weight; null when unknown.</summary>
    public double? HoldingKgPerMinute { get; init; }

    /// <summary>What the airline pays per kilogram of fuel (<see cref="FsaDispatch.PricePerKg"/>); null when unknown.</summary>
    public double? FuelPricePerKg { get; init; }

    /// <summary>The main reason for the suggested extra fuel, for dispatch's question when the pilot takes less.</summary>
    public string? FuelReason { get; init; }

    /// <summary>The runways an ATIS has in use now, for the SimBrief plan ("origrwy", "destrwy"); null when none is known.</summary>
    public string? DepartureRunway { get; init; }
    public string? ArrivalRunway { get; init; }

    /// <summary>The first verdict line, for the one spoken sentence after the briefing is worked out again.</summary>
    public string Headline => Verdict.Count > 0 ? Verdict[0] : "Briefing ready.";

    /// <summary>The whole briefing as plain lines (for the log, and for anything that wants it as text).</summary>
    public List<string> Lines()
    {
        var l = new List<string>(Verdict);
        if (Suggestions.Count > 0)
        {
            l.Add("Suggestions:");
            l.AddRange(Suggestions.Select(s => s.Words));
        }
        foreach (var s in Sections.Where(s => s.Lines.Count > 0))
        {
            l.Add(s.Title + ":");
            l.AddRange(s.Lines);
        }
        return l;
    }
}

/// <summary>What the pilot chose when the briefing room closed with Plan in SimBrief.</summary>
public sealed record BriefingChoice(int ExtraFuelMinutes, int ExtraTaxiMinutes, string? Alternate, DateTime DepartureUtc, string? Remark,
    int SuggestedFuelMinutes = 0, string? DepartureRunway = null, string? ArrivalRunway = null)
{
    public bool Any => ExtraFuelMinutes > 0 || ExtraTaxiMinutes > 0 || Alternate != null;

    /// <summary>
    /// The pilot's choices as the values for the SimBrief link. The departure is the better time only while that
    /// suggestion is ticked; otherwise the time the briefing was worked out for. The dispatcher remark says whose
    /// decision the fuel was (<see cref="FsaDispatch.RemarkLead"/>) and, for the suggested figure, why.
    /// </summary>
    public static BriefingChoice From(BriefingView view, IReadOnlySet<BriefingSuggestionKind> ticked, int fuelMinutes)
    {
        bool taxi = ticked.Contains(BriefingSuggestionKind.TaxiFuel) && view.ExtraTaxiMinutes > 0;
        string? remark = null;
        if (fuelMinutes > 0 || view.ExtraFuelMinutes > 0 || taxi)
        {
            string lead = FsaDispatch.RemarkLead(view.ExtraFuelMinutes, fuelMinutes);
            // the briefing's own remark names the suggested minutes: kept only when that is what was taken
            remark = fuelMinutes == view.ExtraFuelMinutes && !string.IsNullOrWhiteSpace(view.Remark) ? $"{lead}. {view.Remark}"
                : fuelMinutes > 0 ? $"{lead}. EXTRA {fuelMinutes} MIN" : $"{lead}. NO EXTRA FUEL";
        }
        return new BriefingChoice(
            fuelMinutes,
            taxi ? view.ExtraTaxiMinutes : 0,
            ticked.Contains(BriefingSuggestionKind.Alternate) ? view.Alternate : null,
            ticked.Contains(BriefingSuggestionKind.DepartureTime) && view.BetterDepartureUtc is { } better ? better : view.DepartureUtc,
            remark,
            view.ExtraFuelMinutes,
            ticked.Contains(BriefingSuggestionKind.DepartureRunway) ? view.DepartureRunway : null,
            ticked.Contains(BriefingSuggestionKind.ArrivalRunway) ? view.ArrivalRunway : null);
    }
}

/// <summary>One choice in the briefing room's Leaving box: the departure it stands for and the words it shows.</summary>
public sealed record LeavingChoice(DateTime At, string Words, bool IsPlan);

/// <summary>The briefing room's "Leaving" choices: when the pilot means to be off the stand.</summary>
public static class BriefingLeaving
{
    /// <summary>Minutes from now for each choice, in the order shown: every quarter of an hour to two hours, then
    /// every hour to a day. It used to jump from 6 to 12 to 24 hours, so a flight planned for this evening could not
    /// be briefed for its own time (Andreas, 2026-12-19: a SimBrief plan for 23:00 offered 12 or 24 hours).</summary>
    public static readonly IReadOnlyList<int> Minutes =
        new[] { 15, 30, 45, 60, 75, 90, 105, 120 }.Concat(Enumerable.Range(3, 22).Select(h => h * 60)).ToArray();

    /// <summary>The choice the box starts on: the time to set up in SimBrief (<see cref="FsaPlanMatch.SetupMinutes"/>).</summary>
    public const int DefaultMinutes = 30;

    /// <summary>The longest wait a SimBrief plan's own departure is offered for, the same day ahead the box reaches.</summary>
    public const int MaxPlanMinutes = 24 * 60;

    /// <summary>"In 30 minutes, at 14:35 UTC" for a choice; times are rounded up to five minutes as the SimBrief
    /// link's are.</summary>
    public static string Words(int minutes, DateTime nowUtc) => WordsAt(minutes, At(minutes, nowUtc), nowUtc);

    private static string WordsAt(int minutes, DateTime at, DateTime nowUtc)
    {
        // under two hours the minutes are said as minutes ("75 minutes"), the way a pilot says them
        string span = minutes == 60 ? "1 hour" : minutes < 120 ? $"{minutes} minutes"
            : minutes % 60 == 0 ? $"{minutes / 60} hours"
            : $"{minutes / 60} hours {minutes % 60} minutes";
        return FormattableString.Invariant($"In {span}, at {at:HH:mm} UTC{(at.Date != nowUtc.Date ? " tomorrow" : "")}");
    }

    public static DateTime At(int minutes, DateTime nowUtc)
    {
        var t = nowUtc.AddMinutes(minutes);
        t = new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0, DateTimeKind.Utc);
        int over = t.Minute % 5;
        return over == 0 ? t : t.AddMinutes(5 - over);
    }

    /// <summary>
    /// The Leaving box's choices in time order. When the pilot's latest SimBrief plan for this flight departs later
    /// than now and within a day, its own off-block time is one of them, at its exact minute: "In 12 hours 55 minutes,
    /// at 23:00 UTC, your SimBrief plan's departure".
    /// </summary>
    public static IReadOnlyList<LeavingChoice> Choices(DateTime nowUtc, DateTime? planOutUtc = null)
    {
        var list = Minutes.Select(m => new LeavingChoice(At(m, nowUtc), Words(m, nowUtc), false)).ToList();
        if (planOutUtc is { } p)
        {
            var at = new DateTime(p.Year, p.Month, p.Day, p.Hour, p.Minute, 0, DateTimeKind.Utc);
            int minutes = (int)Math.Round((at - nowUtc).TotalMinutes, MidpointRounding.AwayFromZero);
            if (minutes >= 1 && minutes <= MaxPlanMinutes)
            {
                list.RemoveAll(c => c.At == at);
                list.Add(new LeavingChoice(at, WordsAt(minutes, at, nowUtc) + ", your SimBrief plan's departure", true));
                list.Sort((a, b) => a.At.CompareTo(b.At));
            }
        }
        return list;
    }

    /// <summary>The choice the box starts on: the SimBrief plan's departure when it is offered, else
    /// <see cref="DefaultMinutes"/> from now.</summary>
    public static int DefaultIndex(IReadOnlyList<LeavingChoice> choices, DateTime nowUtc)
    {
        int plan = choices.ToList().FindIndex(c => c.IsPlan);
        if (plan >= 0) return plan;
        var at = At(DefaultMinutes, nowUtc);
        return Math.Max(0, choices.ToList().FindIndex(c => c.At == at));
    }
}
