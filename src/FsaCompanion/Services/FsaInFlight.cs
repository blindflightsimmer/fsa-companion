using System.Globalization;
using System.Text.RegularExpressions;

namespace FsaCompanion.Services;

/// <summary>Everything the Flight tab's "In flight" view says, gathered by <see cref="FsAirlinesService.InFlight"/>.</summary>
/// <param name="Flight">The flight number, or "charter".</param>
/// <param name="Phase">The client's flight phase: its log first, then its Flying page, then the website.</param>
/// <param name="Penalties">The penalties and events the client has recorded so far, cleaned for speech.</param>
/// <param name="Warnings">The penalty guard's warnings this flight, oldest first.</param>
/// <param name="DestIcao">Where the client is flying to: its Flying page's destination (a diversion), else the booking's.</param>
/// <param name="DistanceNm">From the simulator; null without a fresh sim frame or the destination in the nav database.</param>
/// <param name="ScreenProblem">Why the client's window could not be read, or null.</param>
/// <param name="RuleNote">What the airline's never-submit rule is doing about this flight, or null.</param>
/// <param name="PolicyCheck">The after-landing policy check (<see cref="FsaPolicy.Check"/>), or null before there is anything to judge.</param>
/// <param name="Stand">The arrival stand (<see cref="StandAdvisor.ArrivalLine"/>), or "At stand X." once parked.</param>
/// <param name="Booking">The booking's facts (route, scheduled arrival, aircraft, load): the Booked flight list's
/// useful lines, which the In flight view replaces in the air. Listed after the live figures.</param>
public sealed record FsaInFlightInput(
    string Flight,
    string Dep,
    string Arr,
    string? Phase,
    IReadOnlyList<string> Penalties,
    IReadOnlyList<(DateTime Utc, string Text)> Warnings,
    string DestIcao,
    string DestName,
    double? DistanceNm,
    double? BearingTrue,
    double? FuelKg,
    double? SimRate,
    double? MaxSimRate,
    int? TouchdownFpm,
    bool EndFlightAvailable,
    string? ScreenProblem,
    DateTime NowUtc,
    string? RuleNote = null,
    string? PolicyCheck = null,
    string? LiveMap = null,
    IReadOnlyList<string>? OthersFlying = null,
    string? Stand = null,
    IReadOnlyList<string>? Booking = null,
    string? Weather = null,
    string? Schedule = null,
    string? ScheduleBrief = null,
    string? LandingWeight = null);

/// <summary>
/// The Flight tab while flying: a one-line status and a short list that answers "how is my flight going?" — the
/// phase, what the client has recorded against you, what FSA Companion has warned you about, how far to go, fuel,
/// and the sim rate when it is raised. The client's own Flying page (speeds, altitudes, gear: its debug read-out) is
/// not repeated; its buttons are on the tab as Flight actions. Pure, so it is tested without a client.
/// </summary>
public static class FsaInFlight
{
    /// <summary>How many guard warnings the list keeps, newest first.</summary>
    public const int MaxWarningsShown = 3;

    /// <summary>The hard-landing line the client uses (and the touchdown call-out already says).</summary>
    public const int HardLandingFpm = 600;

    /// <summary>
    /// "In progress: Cruise." for the Brief command while a flight is under way. The phase is the live one (the
    /// client's log, else its Flying page), never the website's state read at Fly!: that is "Boarding" and is not
    /// read again during the flight, so it would still say Boarding in the cruise.
    /// </summary>
    public static string BriefProgress(string? livePhase) =>
        string.IsNullOrWhiteSpace(livePhase) || livePhase.Equals("in progress", StringComparison.OrdinalIgnoreCase)
            ? " In progress."
            : $" In progress: {livePhase}.";

    /// <summary>
    /// One line. Once FS Airlines has recorded the touchdown it leads, in FS Airlines' own figure: it is what the
    /// report will rate, the client's window can drop it after the parking brake is set, and this line stays up
    /// until the report is uploaded (then Last flight has it).
    /// </summary>
    public static string Status(FsaInFlightInput i)
    {
        string phase = string.IsNullOrWhiteSpace(i.Phase) ? "under way" : i.Phase;
        // what the policy says leads once there is something to say: the rule's progress, else the policy check
        string? policy = i.RuleNote ?? i.PolicyCheck;
        string lead = (i.TouchdownFpm is int ? Touchdown(i) + ". " : "") + (policy != null ? policy + " " : "");
        string s = lead.Length > 0
            ? $"{lead}{i.Flight}, {i.Dep} to {i.Arr}: {phase}. {PenaltyCount(i.Penalties.Count)}"
            : $"Flying {i.Flight}, {i.Dep} to {i.Arr}: {phase}. {PenaltyCount(i.Penalties.Count)}";
        if (i.ScheduleBrief is { Length: > 0 } sb) s += " " + char.ToUpperInvariant(sb[0]) + sb[1..] + ".";   // against the SimBrief plan
        if (!SameIcao(i.DestIcao, i.Arr)) s += $" Diverting to {i.DestIcao}.";
        if (i.EndFlightAvailable) s += " End flight is available.";
        return s;
    }

    private static string PenaltyCount(int n) => n switch
    {
        0 => "No penalties or events so far.",
        1 => "1 penalty or event so far.",
        _ => $"{n} penalties or events so far.",
    };

    /// <summary>
    /// The In flight list, in the order a pilot wants it. In the air: the arrival stand once picked, the phase,
    /// where the flight is going and how far, fuel, a raised sim rate, what has been recorded against the flight, the booking's
    /// facts, then the airline (the live map, other pilots). Once landed, what the landing settled leads (the
    /// policy check, the touchdown, the rule's note) with the stand and End flight straight after, because those
    /// are what the pilot does next. The never-submit rule's note leads in the air too: it is an alert.
    /// </summary>
    public static List<string> Lines(FsaInFlightInput i)
    {
        var lines = new List<string>();
        bool landed = i.TouchdownFpm is int;
        if (!landed && i.Stand != null) lines.Add(i.Stand);              // in the air the arrival stand leads (the pilot's ask)
        if (i.PolicyCheck != null) lines.Add(i.PolicyCheck);
        if (landed) lines.Add(Touchdown(i, recorded: true));
        if (i.RuleNote != null) lines.Add(i.RuleNote);
        if (landed)
        {
            if (i.Stand != null) lines.Add(i.Stand);
            if (i.EndFlightAvailable) lines.Add(EndFlightLine);
        }

        lines.Add("Phase: " + (string.IsNullOrWhiteSpace(i.Phase) ? "not reported by the client yet" : i.Phase));

        string where = (SameIcao(i.DestIcao, i.Arr) ? "Destination " : "Diverting to ") + i.DestName;
        if (i.DistanceNm is double d)
        {
            where += string.Create(CultureInfo.InvariantCulture, $": {d:N0} nautical miles");
            if (i.BearingTrue is double b) where += string.Create(CultureInfo.InvariantCulture, $", bearing {Math.Round(b) % 360:000} degrees true");
        }
        lines.Add(where);
        if (!landed && i.Weather != null) lines.Add(i.Weather);   // the destination's weather, once checked (200 miles out)
        if (i.Schedule != null) lines.Add(i.Schedule);            // against the SimBrief plan (FsaOnTime)

        if (i.FuelKg is double f) lines.Add(string.Create(CultureInfo.InvariantCulture, $"Fuel on board: {FsaWeight.Text(f)}"));
        if (!landed && i.LandingWeight != null) lines.Add(i.LandingWeight);

        if (i.SimRate is double r && r > 1.01)
        {
            string rate = string.Create(CultureInfo.InvariantCulture, $"Sim rate: {r:0.##} times");
            if (i.MaxSimRate is double max && max > 0)
                rate += string.Create(CultureInfo.InvariantCulture, $"; this route allows {max:0.##}") + (r > max + 0.01 ? ". Slow down the sim rate." : "");
            lines.Add(rate);
        }

        if (i.Penalties.Count == 0) lines.Add("Penalties and events: none so far");
        else
        {
            lines.Add($"Penalties and events so far: {i.Penalties.Count}");
            for (int n = 0; n < i.Penalties.Count; n++) lines.Add($"Penalty or event {n + 1}: {i.Penalties[n]}");
        }

        foreach (var (utc, text) in i.Warnings.Reverse().Take(MaxWarningsShown))
            lines.Add($"Warning {Ago(i.NowUtc - utc)}: {text}");

        if (i.Booking != null) lines.AddRange(i.Booking);

        // where FS Airlines' public map shows the flight, and who else from the airline is up (the Live flights tab)
        if (i.LiveMap != null) lines.Add(i.LiveMap);
        if (i.OthersFlying != null) lines.AddRange(i.OthersFlying);

        if (!landed && i.EndFlightAvailable) lines.Add(EndFlightLine);

        if (i.ScreenProblem != null)
            lines.Add($"The client's screen could not be read ({i.ScreenProblem.TrimEnd('.')}), so penalties come from its log only.");
        return lines;
    }

    private const string EndFlightLine = "End flight is available: once parked with the parking brake set, press End flight in Flight actions.";

    /// <summary>
    /// The penalties and events listed under "Penalties/Events:" on the client's Flying page, made speakable: the
    /// "(in red)" marker dropped, blank or "None" lines dropped, a line that is one of the page's own figures
    /// ("Landing Gear: Down", should the OCR run a figure into the list) dropped, and repeats dropped.
    /// </summary>
    public static List<string> PenaltiesFromPage(FsaPage page)
    {
        int start = page.Lines.ToList().FindIndex(l => l.Text.StartsWith("Penalties", StringComparison.OrdinalIgnoreCase));
        var result = new List<string>();
        if (start < 0) return result;
        foreach (var line in page.Lines.Skip(start + 1))
        {
            if (line.Text.Contains(':') && FsaPageBuilder.KnownLabels.Contains(line.Label, StringComparer.OrdinalIgnoreCase)) continue;
            string text = CleanPenalty(line.Text);
            if (text.Length == 0 || text.Equals("none", StringComparison.OrdinalIgnoreCase) || IsRecordedEvent(text)) continue;
            if (!result.Contains(text, StringComparer.OrdinalIgnoreCase)) result.Add(text);
        }
        return result;
    }

    /// <summary>
    /// A line the client lists under "Penalties/Events" that is a record, not a penalty: "Landing VS: -300" is put
    /// there on every landing. It costs nothing: in 2,900 of BVI's flight reports it never once appears among the
    /// reasons the rating went down, where the penalty is "Hard landing" (listed apart, above 600 feet per minute).
    /// Calling it a penalty told pilots a gentle landing had been marked down; its figure is the touchdown line's.
    /// </summary>
    internal static bool IsRecordedEvent(string text) => LandingRecord(text).record;

    /// <summary>A figure that ends the line, after a space or a mark: its sign as the screen read gives it (a minus
    /// comes out as a dash, "~", "=" or "_"), then digits with the letters a digit is misread as, then at most a unit.</summary>
    private static readonly Regex EndFigure = new(
        @"(?:^|[\s:;.,!|])(?<sign>[-–—−~=_+]?)\s*(?<num>[\dOoIlQqgSsB][\dOoIlQqgSsB ]{0,5})\s*(?:fpm|ft\s*/?\s*min|feet\s+per\s+minute)?\W*$",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// Whether a line is the client's landing-rate record, and its rate, however the screen read spelt it ("Landing V5:
    /// -309", "Landmg VS: ~309", "· Landing VS: -3O9 fpm"). A pilot heard "FS Airlines penalty: Landing … -309" on a
    /// 309 feet per minute landing because only the exact spelling was dropped (2026-12-05). The words before the
    /// figure, letters and digits only, must begin with L (or the I or 1 it is misread as) and be within three
    /// changes of "landingvs"; the figure must hold a real digit. So "Hard landing", "Landing lights off below FL100",
    /// "Landing roll" and "Banking 30" are not it. With no figure at all, only "Landing VS" itself (one change) is.
    /// </summary>
    internal static (bool record, int? rate) LandingRecord(string text)
    {
        var m = EndFigure.Match(text);
        bool figure = m.Success && m.Groups["num"].Value.Any(char.IsDigit);
        string head = figure ? text[..m.Index] : text;
        string h = new string(head.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        if (h.Length == 0 || h.Length > 14 || !"li1".Contains(h[0])) return (false, null);
        int changes = FsaPageBuilder.Levenshtein(h, "landingvs");
        if (!figure) return (changes <= 1, null);
        if (changes > 3) return (false, null);
        string digits = m.Groups["num"].Value.Replace(" ", "").Replace('O', '0').Replace('o', '0').Replace('Q', '0').Replace('q', '9')
            .Replace('I', '1').Replace('l', '1').Replace('g', '9').Replace('S', '5').Replace('s', '5').Replace('B', '8');
        if (!int.TryParse(digits, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int n)) return (true, null);
        // a landing rate is a descent: the client writes it negative, and a sign the screen read lost is still one
        return (true, m.Groups["sign"].Value == "+" ? n : -n);
    }

    /// <summary>The touchdown rate the client's Flying page lists ("Landing VS: -300"), or null.</summary>
    public static int? LandingVsFromPage(FsaPage page)
    {
        foreach (var line in page.Lines)
            if (LandingRecord(CleanPenalty(line.Text)) is { record: true, rate: int vs }) return vs;
        return null;
    }

    internal static string CleanPenalty(string text) => Regex.Replace(text.Replace("(in red)", ""), @"\s{2,}", " ").Trim().TrimEnd('.');

    /// <summary>The destination the client's Flying page shows ("Destination: LFPG"), or null.</summary>
    public static string? DestinationFromPage(FsaPage page) =>
        page.Lines.Select(l => Regex.Match(l.Text, @"^Destination:\s*([A-Z0-9]{3,4})\b")).FirstOrDefault(m => m.Success)?.Groups[1].Value;

    /// <summary>The "Flight State:" value on the client's Flying page, or null.</summary>
    public static string? PhaseFromPage(FsaPage page)
    {
        var line = page.Lines.FirstOrDefault(l => l.Label == "Flight State");
        if (line == null) return null;
        int colon = line.Text.IndexOf(':');
        string v = colon >= 0 ? line.Text[(colon + 1)..].Trim() : "";
        return v.Length > 0 ? v : null;
    }

    /// <summary>"Touchdown 497 feet per minute", saying a hard landing above the client's 600.</summary>
    private static string Touchdown(FsaInFlightInput i, bool recorded = false)
    {
        int rate = Math.Abs(i.TouchdownFpm ?? 0);
        bool hard = rate > HardLandingFpm;
        return recorded
            ? $"Touchdown {rate} feet per minute, as FS Airlines recorded it" + (hard ? ". A hard landing" : "")
            : $"Touchdown {rate} feet per minute" + (hard ? ", a hard landing" : "");
    }

    private static bool SameIcao(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    internal static string Ago(TimeSpan t) => t.TotalSeconds < 60 ? "just now"
        : t.TotalMinutes < 2 ? "1 minute ago"
        : t.TotalHours < 1 ? $"{(int)t.TotalMinutes} minutes ago"
        : $"{(int)t.TotalHours} hour{((int)t.TotalHours == 1 ? "" : "s")} ago";
}
