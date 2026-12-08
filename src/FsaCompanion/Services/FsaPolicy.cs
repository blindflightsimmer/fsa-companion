using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>
/// The airline's policy (docs/bvi-virtual-policy.md, Help, BVI virtual policy) as FSA Companion applies it: which
/// penalties mean a flight must never be submitted, the after-landing policy check, and the 3-month activity rule.
/// The penalty names are the FSAirlines client's own (its "Penalty - …" identifiers, FSAirlines.exe v2.6.2), matched
/// on the client's log text and on its Flying page list alike. Pure.
/// </summary>
public static class FsaPolicy
{
    /// <summary>The client's penalties that mean a flight must not be submitted, as the policy names them.</summary>
    public static readonly IReadOnlyList<string> NeverSubmit = new[]
    {
        "wrong airport", "very hard landing", "crash", "gear up landing", "water landing", "serious ground accident", "exhausted fuel supply",
    };

    /// <summary>The airline whose policy this is: for BVI virtual the two never-submit rules are not the pilot's to
    /// switch off or loosen.</summary>
    public const int BviVaId = 47011;
    /// <summary>BVI virtual's hard-landing limit, feet per minute (docs/bvi-virtual-policy.md).</summary>
    public const int BviHardLandingLimitFpm = 800;

    public static bool RulesLocked(int vaId) => vaId == BviVaId;

    /// <summary>The hard-landing limit in force: BVI virtual's own for a BVI pilot, whatever the settings file says;
    /// for another airline, the pilot's setting (0 = off).</summary>
    public static int HardLandingLimit(int settingFpm, int vaId) => RulesLocked(vaId) ? BviHardLandingLimitFpm : settingFpm;

    /// <summary>Whether a never-submit penalty exits the client: always for a BVI pilot, else the pilot's setting.</summary>
    public static bool ExitOnPenalty(bool setting, int vaId) => RulesLocked(vaId) || setting;

    /// <summary>The never-submit penalty this penalty or event line is (lower case, as listed), or null.</summary>
    public static string? NeverSubmitPenalty(string penalty)
    {
        string p = penalty.ToLowerInvariant();
        return NeverSubmit.FirstOrDefault(n => p.Contains(n, StringComparison.Ordinal));
    }

    /// <summary>Every never-submit penalty exits the client at once, like a landing over the limit: the client has
    /// been known to submit a report by itself, so nothing waits for the aircraft to slow (2026-12-08; before that,
    /// only a crash did).</summary>
    public static bool ExitsAtOnce(string neverSubmitPenalty) => true;

    /// <summary>The client's "Exceeded maximum landing weight" event.</summary>
    public static bool IsOverweightLanding(string penalty) => penalty.Contains("maximum landing weight", StringComparison.OrdinalIgnoreCase);

    /// <summary>The client's plain hard landing penalty (not its very hard landing).</summary>
    public static bool IsHardLandingPenalty(string penalty) =>
        penalty.Contains("hard landing", StringComparison.OrdinalIgnoreCase) && !penalty.Contains("very hard landing", StringComparison.OrdinalIgnoreCase);

    /// <summary>Why a landing breaks the hard-landing rule, as a clause ("the touchdown of 850 feet per minute was harder …").</summary>
    public static string HardLandingReason(int touchdownFpm, int limitFpm) =>
        $"the touchdown of {Math.Abs(touchdownFpm)} feet per minute was harder than the airline's limit of {limitFpm}";

    /// <summary>Why a penalty breaks the rule, as a clause ("FS Airlines gave a wrong airport penalty").</summary>
    public static string PenaltyReason(string neverSubmitPenalty) => $"FS Airlines gave a {neverSubmitPenalty} penalty";

    /// <summary>
    /// The policy check, or null while there is nothing to judge yet (no touchdown and nothing against the
    /// policy). <paramref name="submitted"/> words it for a report already uploaded (the Logbook, Last flight).
    /// </summary>
    public static string? Check(int? touchdownFpm, int limitFpm, IReadOnlyList<string> penalties, bool overweight, bool submitted = false)
    {
        var breaches = new List<string>();
        if (touchdownFpm is int td && FsaPolicyExit.OverLimit(td, limitFpm))
            breaches.Add($"touchdown {Math.Abs(td)} feet per minute, harder than the airline's limit of {limitFpm}");
        foreach (var p in penalties)
            if (NeverSubmitPenalty(p) is { } name && !breaches.Contains(name)) breaches.Add(name);
        if (breaches.Count > 0)
            return submitted
                ? $"Policy check: this flight broke the airline's policy: {string.Join(", ", breaches)}."
                : $"Policy check: do not submit this flight: {string.Join(", ", breaches)}.";
        if (touchdownFpm == null && !submitted) return null;

        var notes = new List<string>();
        if (penalties.Any(IsHardLandingPenalty))
            notes.Add("FS Airlines penalised a hard landing, which the policy accepts only with a good reason, such as no ILS approach");
        if (overweight || penalties.Any(IsOverweightLanding))
            notes.Add("FS Airlines logged a landing over the maximum landing weight, which costs the airline if it is by more than a couple of hundred pounds");
        if (notes.Count > 0)
            return (submitted ? "Policy check: within the policy, but " : "Policy check: fine to submit, but ") + string.Join("; and ", notes) + ".";
        return submitted
            ? "Policy check: nothing against the airline's policy."
            : "Policy check: nothing against the airline's policy. End the flight once parked with the parking brake set.";
    }

    /// <summary>Days before the 3-month deadline at which the reminder starts.</summary>
    public const int ActivityReminderDays = 30;

    /// <summary>
    /// The 3-month activity rule, said at start: nothing until the deadline is <see cref="ActivityReminderDays"/>
    /// away, then when to fly by, and once it has passed, what the policy does. Null with no flight on record (a
    /// new pilot is in training anyway).
    /// </summary>
    public static string? ActivityReminder(DateTime? lastFlightUtc, DateTime nowUtc)
    {
        if (lastFlightUtc is not { } last) return null;
        DateTime deadline = last.AddMonths(3);
        int ago = (int)(nowUtc.Date - last.Date).TotalDays;
        string agoText = ago == 1 ? "1 day ago" : $"{ago} days ago";
        if (nowUtc >= deadline)
            return $"Your last FS Airlines flight was {agoText}, more than 3 months. Under the airline's policy you go back to training and fly the training flights again.";
        if ((deadline - nowUtc).TotalDays > ActivityReminderDays) return null;
        return $"Your last FS Airlines flight was {agoText}. Fly before {deadline.ToString("d MMMM", CultureInfo.InvariantCulture)} to stay active: " +
               "after 3 months without a flight, the airline puts you back in training.";
    }
}
