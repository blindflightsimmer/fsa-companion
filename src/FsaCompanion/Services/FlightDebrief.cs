using System.Globalization;
using FsaCompanion.NavData;

namespace FsaCompanion.Services;

/// <summary>A heading and its lines, as the debrief window lists them.</summary>
public sealed record DebriefSection(string Title, List<string> Lines);

/// <summary>What the debrief is built from. Everything but the recording is optional.</summary>
public sealed record FlightDebriefInput(
    IReadOnlyList<FlightSample> Samples,
    string Arrival,
    IReadOnlyList<Runway> Runways,
    Airport? ArrivalAirport,
    int? TouchdownFpm,
    IReadOnlyList<string> Penalties,
    FsaAirlineFlight? Report,
    IReadOnlyList<FsaAirlineFlight> AirlineLog,
    Func<string, string>? AirportName = null,
    IReadOnlyList<string>? OnTime = null,
    int? LateMinutes = null);

/// <summary>The judged flight: a verdict out of 100, the sections, and the lines Share my flight copies.</summary>
public sealed record FlightDebriefResult(int Score, string Verdict, List<DebriefSection> Sections, List<string> Highlights)
{
    /// <summary>The landing's conditions for the pilot's own record (FsaLandingRecord); null when no landing was recorded.</summary>
    public LandingFacts? Landing { get; init; }

    /// <summary>False when the landing could not be judged at all: FSA Companion did not record it and FS Airlines
    /// filed no landing rate. The score then says nothing about the landing (Share my flight leaves it out).</summary>
    public bool LandingJudged { get; init; } = true;
}

/// <summary>
/// Pure: the after-flight debrief. Judged from FSA Companion's own once-a-second recording of the flight
/// (<see cref="FlightRecorder"/>) against the runway landed on (navigation database), with the money, fuel and block
/// times from the report's row in the airline log the app already keeps (no extra FS Airlines calls). The approach is
/// judged by the usual airline stabilised-approach gates at 1,000 and 500 feet above the touchdown point (sink rate no
/// more than 1,000 feet per minute, gear down, landing flaps, wings within 10 degrees, speed within 20 knots fast or
/// 10 knots slow of the final approach speed), the glidepath against the runway's glideslope (3 degrees when not
/// known) aiming 1,000 feet past the threshold, and the landing by sink rate, where on the runway and how far off the
/// centreline the wheels met it, a bounce, and how much runway was left at taxi speed. Heights are measured from the
/// aircraft's own altitude at touchdown, so a wrong altimeter setting does not move them.
/// </summary>
public static class FlightDebrief
{
    private const double FtPerM = 3.28084;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static FlightDebriefResult Build(FlightDebriefInput input)
    {
        var s = input.Samples;
        var sections = new List<DebriefSection>();
        var highlights = new List<string>();
        int score = 100;
        var reasons = new List<string>();

        int t = FindTouchdown(s);
        bool bounced = false;
        double? tdAlong = null;
        TouchdownWind? wind = null;
        Runway? rwy = null;
        RunwayFrame? frame = null;
        if (t > 0)
        {
            (rwy, frame) = PickRunway(s[t], input.Runways);
        }

        // ---------------- landing ----------------
        var landing = new List<string>();
        // the rate FS Airlines filed (the client's own, else the report's row in the airline log). 0 is FS Airlines'
        // "not recorded", never a landing rate: the recording's own figure is used then, and a 0 there is "not
        // measured" too. The filed rate is judged even when FSA Companion did not record the landing itself.
        int filedFpm = input.TouchdownFpm is int v && v != 0 ? Math.Abs(v) : Math.Abs(input.Report?.LandingVs ?? 0);
        int? fpm = filedFpm != 0 ? filedFpm : t > 0 ? OwnTouchdownFpm(s, t) : null;
        if (fpm is int rate)
        {
            string word = LandingWord(rate);
            // said plainly when the figure is not FS Airlines' own (its tracker recorded none: frozen over the landing)
            landing.Add(filedFpm == 0
                ? $"Touchdown at {rate:N0} feet per minute: {word}. FS Airlines recorded no landing rate for this flight, so this is FSA Companion's own measurement."
                : $"Touchdown at {rate:N0} feet per minute: {word}.");
            int lost = rate switch { <= 300 => 0, <= 450 => 10, <= 600 => 25, _ => 40 };
            score -= lost;
            if (lost > 0) reasons.Add(word + " landing");
        }
        else if (t > 0) landing.Add("The landing rate was not recorded: FS Airlines filed none, and FSA Companion's recording shows no sink at touchdown.");
        if (t > 0)
        {
            landing.Add($"Speed at touchdown {Kts(s[t - 1].IasKts)}" + (Math.Abs(s[t - 1].BankDeg) > 5 ? $", banked {Math.Abs(s[t - 1].BankDeg):0} degrees {(s[t - 1].BankDeg > 0 ? "left" : "right")}." : ", wings level."));
            if (rwy != null && frame != null)
            {
                // the wheels met the runway between the last airborne second and the first on the ground
                var (a0, c0) = frame.Value.Project(s[t - 1]);
                var (a1, c1) = frame.Value.Project(s[t]);
                double alongFt = (a0 + a1) / 2 * FtPerM, crossFt = (c0 + c1) / 2 * FtPerM;
                tdAlong = alongFt;
                string where = alongFt < 0 ? $"about {Ft(-alongFt)} before the threshold"
                    : $"about {Ft(alongFt)} past the threshold";
                string zone = alongFt < 0 ? "short of the runway"
                    : alongFt <= 2500 ? "in the touchdown zone"
                    : alongFt <= 3000 ? "a little long"
                    : "long";
                landing.Add($"Landed on runway {rwy.RunwayID}, {where}: {zone}.");
                if (alongFt < 0) { score -= 40; reasons.Add("touched down before the runway"); }
                else if (alongFt > 3000) { score -= 15; reasons.Add("landed long"); }
                double off = Math.Abs(crossFt);
                string side = crossFt > 0 ? "right" : "left";
                landing.Add(off < 1 ? "Exactly on the centreline."
                    : $"{Ft(off)} {side} of the centreline" + (off <= 10 ? ", as good as on it." : off > 25 ? "." : ", close enough."));
                if (off > 50) { score -= 15; reasons.Add("well off the centreline"); }
                else if (off > 25) score -= 5;

                // bounce, rollout, runway left
                // every time the wheels left the runway again in the 20 seconds after the first contact, and how high
                // (against the height read on the ground, which is the aircraft's own datum height, not 0)
                int bounces = 0;
                double highest = 0;
                for (int i = t + 1; i < s.Count && (s[i].Utc - s[t].Utc).TotalSeconds <= 20; i++)
                {
                    if (s[i].OnGround) continue;
                    double top = 0;
                    bool real = false;
                    for (; i < s.Count && !s[i].OnGround; i++)
                    {
                        if (s[i].AglFt > 2) real = true;
                        top = Math.Max(top, s[i].AglFt - s[t].AglFt);
                    }
                    if (!real) continue;
                    bounces++;
                    highest = Math.Max(highest, top);
                }
                if (bounces > 0)
                {
                    string count = bounces == 1 ? "once" : bounces == 2 ? "twice" : $"{bounces} times";
                    landing.Add(highest < 1 ? $"You bounced {count}."
                        : bounces == 1 ? $"You bounced once, about {Ft(highest)} high."
                        : $"You bounced {count}, the highest about {Ft(highest)}.");
                    bounced = true;
                    score -= 15;
                    reasons.Add(bounces == 1 ? "a bounce" : $"{bounces} bounces");
                }
                // how well the centreline was held on the runway, from the touchdown down to 60 knots (after that the
                // pilot is turning off, which is not drifting)
                var roll = new List<double>();
                for (int i = t; i < s.Count; i++)
                {
                    if (!s[i].OnGround) continue;
                    if (s[i].GsKts < 60) break;
                    roll.Add(frame.Value.Project(s[i]).cross * FtPerM);
                }
                if (roll.Count >= 3)
                {
                    double avg = roll.Average(Math.Abs);
                    double far = roll.MaxBy(Math.Abs);
                    string word = avg <= 10 && Math.Abs(far) <= 20 ? "well held" : avg <= 25 ? "fair" : "it wandered";
                    landing.Add($"Centreline from touchdown down to 60 knots: on average {Ft(avg)} from it, at most {Ft(Math.Abs(far))} {(far > 0 ? "right" : "left")}: {word}.");
                }
                int slow = Enumerable.Range(t, s.Count - t).FirstOrDefault(i => s[i].OnGround && s[i].GsKts < 30, -1);
                if (slow > 0)
                {
                    double alongStartFt = frame.Value.Project(s[slow]).along * FtPerM + rwy.ThresholdOffset;
                    double leftFt = rwy.Length - alongStartFt;
                    if (rwy.Length > 0)
                        landing.Add(leftFt < 0 ? "You were still above taxi speed at the end of the runway."
                            : $"Down to taxi speed with {Ft(leftFt)} of runway left" + (leftFt < 1000 ? ", close to the end." : "."));
                }

                // the wind on this runway as the wheels touched (the simulator's own, kept in the recording): nothing
                // is said when the recording has none, and praise only for a good landing in a real crosswind
                wind = LandingConditions.Wind(s, t, frame.Value.HeadingDeg);
                if (wind != null)
                {
                    landing.Add(LandingConditions.WindLine(wind));
                    if (LandingConditions.Praise(wind, fpm, off, alongFt, bounced) is { } praise)
                    {
                        landing.Add(praise);
                        highlights.Add(praise);
                    }
                }
            }
            else if (input.Runways.Count > 0)
                landing.Add($"The touchdown was not on a runway the navigation database has at {input.Arrival}.");
        }
        else landing.Add("FSA Companion did not record this landing (it records only while FSA Companion is running)."
                         + (fpm != null ? " Only the landing rate FS Airlines filed is judged." : ""));
        sections.Add(new DebriefSection("Landing", landing));

        // ---------------- approach ----------------
        if (t > 0)
        {
            double tdAlt = s[t].AltFt;
            double H(int i) => s[i].AltFt - tdAlt;
            int a = t - 1;
            while (a > 0 && !s[a - 1].OnGround && H(a - 1) <= 3000 && (s[t].Utc - s[a - 1].Utc).TotalMinutes < 20) a--;
            var approach = new List<string>();
            if (LandingConditions.GoAroundLine(LandingConditions.GoArounds(s, t)) is { } again) approach.Add(again);
            var (vapp, gates) = Gates(s, a, t);
            if (vapp > 0) approach.Add($"Final approach speed about {Kts(vapp)}.");
            foreach (var (gate, g, issues) in gates)
            {
                string config = $"{Fpm(-s[g].VsFpm)} down, {Kts(s[g].IasKts)}, " +
                                (s[g].GearDown ? "gear down" : "gear up") + $", flaps {s[g].FlapsPercent:0} percent";
                approach.Add(issues.Count == 0
                    ? $"At {gate:N0} feet: {config}. Stable."
                    : $"At {gate:N0} feet: {config}. Not stable: {string.Join(", ", issues)}.");
                if (issues.Count > 0)
                {
                    score -= gate == 500 ? 15 : Math.Min(20, 10 * issues.Count);
                    reasons.Add($"unstable at {gate:N0} feet");
                }
            }
            var low = Enumerable.Range(a, t - a).Where(i => H(i) is <= 500 and >= 50).Select(i => s[i].IasKts).ToList();
            if (low.Count > 3 && low.Max() - low.Min() > 15)
                approach.Add($"Below 500 feet your speed varied by {low.Max() - low.Min():0} knots.");

            if (rwy != null && frame != null)
            {
                double angle = rwy.GlideslopeAngleDeg > 0 ? rwy.GlideslopeAngleDeg : 3.0;
                var f = frame.Value;
                double Out(int i) => -f.Project(s[i]).along / 1852;
                // lined up on final: before the threshold, within a mile of the extended centreline, heading within 30
                // degrees of the runway's (a downwind leg abeam the field, or a pass to join, is not final)
                bool OnFinal(int i) => Out(i) > 0 && Math.Abs(f.Project(s[i]).cross) <= 1852
                    && Math.Abs(((s[i].HeadingTrue - f.HeadingDeg) % 360 + 540) % 360 - 180) <= 30;
                foreach (double nm in new[] { 3.0, 1.0 })
                {
                    // the last time in through the distance, lined up: after a go-around or a circuit, the final that landed
                    int g = Enumerable.Range(a + 1, Math.Max(0, t - a - 1)).LastOrDefault(i => Out(i) <= nm && Out(i - 1) > nm && OnFinal(i), -1);
                    if (g <= a) continue;
                    var (along, cross) = frame.Value.Project(s[g]);
                    double ideal = Math.Tan(angle * Math.PI / 180) * (1000 - along * FtPerM);
                    double dev = H(g) - ideal;
                    double tol = nm >= 3 ? 120 : 60;
                    string path = Math.Abs(dev) <= tol ? "on the glidepath"
                        : $"{(Math.Abs(dev) <= tol * 2.5 ? "slightly " : "")}{(dev > 0 ? "high" : "low")}, about {Ft(Math.Abs(dev))} {(dev > 0 ? "above" : "below")} it";
                    double crossFt = cross * FtPerM;
                    double ctol = nm >= 3 ? 300 : 100;
                    string line = Math.Abs(crossFt) <= ctol ? "lined up with the runway"
                        : $"{Ft(Math.Abs(crossFt))} {(crossFt > 0 ? "right" : "left")} of the centreline";
                    approach.Add($"At {nm:0} {(nm == 1 ? "mile" : "miles")}: {path}, {line}.");
                    if (nm < 2 && Math.Abs(dev) > tol * 2.5) { score -= 10; reasons.Add("off the glidepath on short final"); }
                }
                approach.Add(ProfileInWords(s, a, t, H, frame.Value));
            }
            else approach.Add(ProfileInWords(s, a, t, H, null));
            sections.Add(new DebriefSection("Approach", approach.Where(l => l.Length > 0).ToList()));
        }

        // ---------------- the flight ----------------
        var flight = FlightLines(s, t, input, ref score, reasons);
        if (flight.Count > 0) sections.Add(new DebriefSection("The flight", flight));

        // ---------------- on time (against the SimBrief plan; FsaOnTime) ----------------
        if (input.OnTime is { Count: > 0 } onTime)
        {
            sections.Add(new DebriefSection("On time", onTime.ToList()));
            if (onTime[0].StartsWith("On-time arrival", StringComparison.Ordinal)) highlights.Add(onTime[0]);
        }

        // ---------------- penalties ----------------
        if (input.Penalties.Count > 0)
        {
            sections.Add(new DebriefSection("Penalties", input.Penalties.Select(p => $"FS Airlines penalty: {p}.").ToList()));
            score -= 10 * input.Penalties.Count;
            reasons.Add(input.Penalties.Count == 1 ? "a penalty" : $"{input.Penalties.Count} penalties");
        }

        // ---------------- race the clock ----------------
        if (input.Report is { } me && FlightRace.Lines(me, input.AirlineLog) is { Count: > 0 } race)
        {
            sections.Add(new DebriefSection("Race the clock", race));
            // only a record that is the pilot's: never the "Route record: ... by someone else. You were behind" line
            highlights.AddRange(race.Where(FlightRace.IsMyRecord));
        }

        // ---------------- money and fuel ----------------
        if (input.Report is { } r && MoneyLines(r) is { Count: > 0 } money)
            sections.Add(new DebriefSection("Money and fuel", money));

        score = Math.Clamp(score, 0, 100);

        // ---------------- the cabin's verdict (made up, from the figures above) ----------------
        if (s.Count >= 60 || input.Report != null)
        {
            var air = s.Where(x => !x.OnGround).ToList();
            double bumps = air.Where(x => x.AglFt > 2000 && Math.Abs(x.BankDeg) < 15).Select(x => Math.Abs(x.G - 1)).DefaultIfEmpty(0).Max();
            double bank = air.Select(x => Math.Abs(x.BankDeg)).DefaultIfEmpty(0).Max();
            int? pax = input.Report is { } pr ? pr.PaxEconomy + pr.PaxBusiness + pr.PaxFirst : null;
            // a ferry flight (no passengers, cargo or packages) has nobody to ask
            bool ferry = pax == 0 && input.Report is { CargoIncome: <= 0, PackagesIncome: <= 0 };
            if (!ferry)
            {
                long seed = input.Report?.Id ?? (t > 0 ? s[t].Utc.Ticks : s.Count > 0 ? s[0].Utc.Ticks : 0);
                var said = FlightPassengers.Comments(new PassengerFacts(fpm, tdAlong, bounced, score, bumps, bank, input.LateMinutes, pax, seed));
                if (said.Count > 0) sections.Add(new DebriefSection(pax == 0 ? "What the cargo said" : "What the passengers said", said));
            }
        }
        string verdict = score >= 90 ? "Excellent" : score >= 75 ? "Good" : score >= 60 ? "Fair" : "Needs work";
        bool landingJudged = t > 0 || fpm != null;
        string why = reasons.Count == 0 ? (t > 0 ? "A stable approach and a good landing." : fpm != null ? "A good landing, by the rate FS Airlines filed." : "")
            : "Points off for " + FsaCompetition.Names(reasons.Distinct().ToList()) + ".";
        // no recording and no filed rate: the score makes no claim about a landing nobody measured
        if (!landingJudged) why = (why + " The landing was not recorded, so it is not part of this score.").Trim();
        var summary = new List<string> { $"{verdict} flight: {score} out of 100. {why}".Trim() };
        if (input.Report is { Rating: > 0 } rr) summary.Add($"FS Airlines rating: {rr.Rating:0.#} percent.");
        sections.Insert(0, new DebriefSection("Verdict", summary));
        return new FlightDebriefResult(score, verdict, sections, highlights)
        {
            Landing = t > 0 ? new LandingFacts(s[t].Utc, wind?.CrosswindKts, LandingConditions.IsNight(s[t]), LandingConditions.GoArounds(s, t)) : null,
            LandingJudged = landingJudged,
        };
    }

    // ---------------- pieces ----------------

    /// <summary>The last landing in the recording: the first second on the ground after at least half a minute airborne.</summary>
    public static int FindTouchdown(IReadOnlyList<FlightSample> s)
    {
        for (int i = s.Count - 1; i > 30; i--)
        {
            if (!s[i].OnGround || s[i - 1].OnGround) continue;
            int airborne = 0;
            for (int j = i - 1; j >= Math.Max(0, i - 60); j--) if (!s[j].OnGround) airborne++;
            if (airborne < 30) continue;
            // after a bounce this is the second contact: the landing is the first touch of the sequence
            for (int j = i - 1; j > 0 && (s[i].Utc - s[j].Utc).TotalSeconds <= 20; j--)
                if (s[j].OnGround && !s[j - 1].OnGround) i = j;
            return i;
        }
        return -1;
    }

    /// <summary>
    /// FSA Companion's own landing rate for touchdown <paramref name="t"/>, used when FS Airlines filed none: the
    /// largest sink in the last two airborne seconds (one once-a-second sample alone can catch the instant of the
    /// flare and read far too gentle). Null when that is 0: nothing was measured, never a perfect landing.
    /// </summary>
    public static int? OwnTouchdownFpm(IReadOnlyList<FlightSample> s, int t)
    {
        double sink = 0;
        for (int i = t - 1, n = 0; i >= 0 && n < 2 && !s[i].OnGround; i--, n++) sink = Math.Max(sink, -s[i].VsFpm);
        int rate = (int)Math.Round(sink);
        return rate > 0 ? rate : null;
    }

    /// <summary>The landing in a word. "hard" and "very hard" are FS Airlines' own lines (a developer on its forum,
    /// March 2025: over 600 fpm is its hard landing penalty, over 1,500 its very hard one), so the debrief never calls a
    /// landing hard that FS Airlines did not penalise, nor very hard one it only called hard.</summary>
    public static string LandingWord(int fpm) => fpm switch
    {
        <= 60 => "butter",
        <= 150 => "smooth",
        <= 300 => "good",
        <= 600 => "firm",
        <= 1500 => "hard",
        _ => "very hard",
    };

    /// <summary>The start of the approach before touchdown <paramref name="t"/>: back to 3,000 feet above the
    /// touchdown, at most 20 minutes.</summary>
    private static int ApproachStart(IReadOnlyList<FlightSample> s, int t)
    {
        double tdAlt = s[t].AltFt;
        int a = t - 1;
        while (a > 0 && !s[a - 1].OnGround && s[a - 1].AltFt - tdAlt <= 3000 && (s[t].Utc - s[a - 1].Utc).TotalMinutes < 20) a--;
        return a;
    }

    /// <summary>The final approach speed (median from 300 to 100 feet) and the stabilised-approach gates at 1,000 and
    /// 500 feet above the touchdown, each with the sample and what was not stable there. A gate the recording starts
    /// below is left out.</summary>
    private static (double vapp, List<(int gate, int sample, List<string> issues)> gates) Gates(IReadOnlyList<FlightSample> s, int a, int t)
    {
        double tdAlt = s[t].AltFt;
        double H(int i) => s[i].AltFt - tdAlt;
        double vapp = Median(Enumerable.Range(a, t - a).Where(i => H(i) is >= 100 and <= 300).Select(i => s[i].IasKts));
        var gates = new List<(int, int, List<string>)>();
        foreach (int gate in new[] { 1000, 500 })
        {
            // the LAST time down through the gate: after a go-around, the approach that landed
            int g = Enumerable.Range(a + 1, Math.Max(0, t - a - 1)).LastOrDefault(i => H(i) <= gate && H(i - 1) > gate, -1);
            if (g < 0) continue;
            gates.Add((gate, g, GateIssues(s[g], vapp)));
        }
        return (vapp, gates);
    }

    /// <summary>
    /// The approach in one line for the landing report, sent as the wheels touch: stable at both gates, or which gate
    /// was not and why, judged exactly as the debrief does. The touchdown is the newest landing in the last 20 seconds
    /// of the recording after at least half a minute airborne; null without one, or when the recording starts below
    /// 1,000 feet.
    /// </summary>
    public static string? GatesLine(IReadOnlyList<FlightSample> s)
    {
        int t = -1;
        for (int i = s.Count - 1; i >= Math.Max(31, s.Count - 20); i--)
            if (s[i].OnGround && !s[i - 1].OnGround && Enumerable.Range(i - 30, 30).All(j => !s[j].OnGround)) { t = i; break; }
        if (t < 0) return null;
        var (_, gates) = Gates(s, ApproachStart(s, t), t);
        if (gates.Count == 0 || gates[0].gate != 1000) return null;
        if (gates.All(g => g.issues.Count == 0)) return gates.Count == 2 ? "Approach: stable at 1,000 and 500 feet." : "Approach: stable at 1,000 feet.";
        return "Approach: " + string.Join("; ", gates.Select(g => g.issues.Count == 0 ? $"stable at {g.gate:N0} feet" : $"not stable at {g.gate:N0} feet, {string.Join(", ", g.issues)}")) + ".";
    }

    private static List<string> GateIssues(FlightSample g, double vapp)
    {
        var issues = new List<string>();
        if (g.VsFpm < -1000) issues.Add($"sinking at {Fpm(-g.VsFpm)}");
        if (!g.GearDown) issues.Add("gear up");
        if (g.FlapsPercent < 40) issues.Add("flaps not set for landing");
        if (Math.Abs(g.BankDeg) > 10) issues.Add($"banked {Math.Abs(g.BankDeg):0} degrees");
        if (vapp > 0 && g.IasKts - vapp > 20) issues.Add($"{g.IasKts - vapp:0} knots fast");
        if (vapp > 0 && vapp - g.IasKts > 10) issues.Add($"{vapp - g.IasKts:0} knots slow");
        return issues;
    }

    /// <summary>
    /// The approach's vertical profile as a sentence: the seconds from 3,000 feet to touchdown grouped into
    /// descending, level and climbing stretches (vertical speed smoothed over 5 seconds; a stretch under 15 seconds
    /// joins its neighbour), each with its height, rate and how far out it began.
    /// </summary>
    public static string ProfileInWords(IReadOnlyList<FlightSample> s, int a, int t, Func<int, double> h, RunwayFrame? frame)
    {
        if (t - a < 20) return "";
        var kinds = new List<(int start, int end, int kind)>();
        for (int i = a; i < t; i++)
        {
            double vs = Enumerable.Range(Math.Max(a, i - 2), Math.Min(t, i + 3) - Math.Max(a, i - 2)).Average(j => s[j].VsFpm);
            int kind = vs <= -300 ? -1 : vs >= 300 ? 1 : 0;
            if (kinds.Count > 0 && kinds[^1].kind == kind) kinds[^1] = (kinds[^1].start, i, kind);
            else kinds.Add((i, i, kind));
        }
        // fold short stretches into the one before (or after, for the first)
        for (int k = 0; k < kinds.Count && kinds.Count > 1;)
        {
            var (st, en, _) = kinds[k];
            if ((s[en].Utc - s[st].Utc).TotalSeconds >= 15) { k++; continue; }
            if (k > 0) kinds[k - 1] = (kinds[k - 1].start, en, kinds[k - 1].kind);
            else kinds[1] = (st, kinds[1].end, kinds[1].kind);
            kinds.RemoveAt(k);
            // two neighbours of one kind may now touch
            for (int m = 1; m < kinds.Count; m++)
                if (kinds[m].kind == kinds[m - 1].kind) { kinds[m - 1] = (kinds[m - 1].start, kinds[m].end, kinds[m].kind); kinds.RemoveAt(m); m--; }
            k = Math.Max(0, k - 1);
        }
        var parts = new List<string>();
        for (int k = 0; k < kinds.Count; k++)
        {
            var (st, en, kind) = kinds[k];
            bool last = k == kinds.Count - 1;
            string outAt = frame is { } f ? $" {Miles(-f.Project(s[st]).along / 1852)} out" : "";
            int secs = (int)Math.Round((s[en].Utc - s[st].Utc).TotalSeconds);
            double rate = Math.Abs(Enumerable.Range(st, en - st + 1).Average(j => s[j].VsFpm));
            string to = last ? "to touchdown" : $"to {Ft100(h(en))}";
            string from = $"from {Ft100(h(st))}" + (outAt.Length > 0 ? $",{outAt}," : "");
            string text = kind switch
            {
                -1 => $"descended at about {Round50(rate):N0} feet per minute {from} {to}",
                1 => $"climbed at about {Round50(rate):N0} feet per minute {from} {to}",
                _ => $"flew level at {Ft100(h(st))} for {Duration(secs)}" + (outAt.Length > 0 ? $",{outAt}" : "") + (last ? ", until touchdown" : ""),
            };
            parts.Add(text);
        }
        if (parts.Count == 0) return "";
        return "You " + string.Join("; then ", parts) + ".";
    }

    private static List<string> FlightLines(IReadOnlyList<FlightSample> s, int t, FlightDebriefInput input, ref int score, List<string> reasons)
    {
        var lines = new List<string>();
        if (s.Count < 60) return lines;
        // the take-off: the last liftoff BEFORE the touchdown (a bounce lifts off after it, and a recording resumed in
        // the air may hold no take-off at all), else the first liftoff
        bool Lifts(int i) => !s[i].OnGround && s[i - 1].OnGround;
        int lift = t > 1 ? Enumerable.Range(1, t - 1).LastOrDefault(Lifts, -1) : Enumerable.Range(1, s.Count - 1).FirstOrDefault(Lifts, -1);
        // a touch-and-go is not a new take-off: while the ground run before the liftoff was short and never slowed
        // to taxi speed, the flight began at the liftoff before it
        while (lift > 1)
        {
            int g = lift - 1;
            while (g > 0 && s[g].OnGround) g--;
            if (s[g].OnGround || (s[lift].Utc - s[g].Utc).TotalSeconds > 120
                || Enumerable.Range(g + 1, lift - g - 1).Any(i => s[i].GsKts < 40)) break;
            int earlier = Enumerable.Range(1, g).LastOrDefault(Lifts, -1);
            if (earlier < 1) break;
            lift = earlier;
        }
        int last = t > 0 ? t : s.Count - 1;
        if (lift > 0 && last > lift)
        {
            var air = Enumerable.Range(lift, last - lift).ToList();
            // the climb ends at the first cruise level, not the highest: LFPG-CYVR on 2026-12-24 went to flight level
            // 340 and stepped to 360, 380 and 400, and read "climbed to flight level 400 in 8 hours 3 minutes"
            var levels = CruiseLevels(s, lift, last);
            double first = levels.Count > 0 ? levels[0].Ft : air.Max(i => s[i].AltFt);
            double top = levels.Count > 0 ? levels[^1].Ft : first;   // the level the descent starts from
            int toc = levels.Count > 0 ? levels[0].From : air.FirstOrDefault(i => s[i].AltFt >= top - 300, lift);
            lines.Add($"Climbed to {Level(first)} in {Duration((int)(s[toc].Utc - s[lift].Utc).TotalSeconds)}.");
            int tod = air.LastOrDefault(i => s[i].AltFt >= top - 500, toc);
            if (tod > toc + 60) lines.Add($"Cruised for {Duration((int)(s[tod].Utc - s[toc].Utc).TotalSeconds)}.");
            if (LevelChanges(levels, i => (int)(s[i].Utc - s[toc].Utc).TotalSeconds) is { } changes) lines.Add(changes);
            if (input.ArrivalAirport is { } ap && t > tod)
            {
                double nm = Metres(s[tod].Lat, s[tod].Lon, ap.Latitude, ap.Longitude) / 1852;
                lines.Add($"Started down {Miles(nm)} from {input.Arrival}, {Duration((int)(s[t].Utc - s[tod].Utc).TotalSeconds)} before touchdown.");
                int ten = Enumerable.Range(tod, t - tod).FirstOrDefault(i => s[i].AltFt <= 10000, -1);
                if (ten > tod && top > 12000)
                {
                    double mins = (s[ten].Utc - s[tod].Utc).TotalMinutes;
                    if (mins > 1) lines.Add($"Average descent rate to 10,000 feet: {Fpm((top - 10000) / mins)}.");
                }
            }
            // 250 knots below 10,000 feet: the penalty guard warns live; here it is counted
            int fast = air.Count(i => s[i].AltFt < 10000 && s[i].IasKts > 260);
            if (fast >= 10) { lines.Add($"Faster than 250 knots below 10,000 feet for {Duration(fast)}."); score -= 10; reasons.Add("speed below 10,000 feet"); }
            double bank = air.Max(i => Math.Abs(s[i].BankDeg));
            if (bank > 35) { lines.Add($"Banked up to {bank:0} degrees."); score -= 5; reasons.Add("steep bank"); }
            double gHi = air.Max(i => s[i].G), gLo = air.Min(i => s[i].G);
            if (gHi > 2.0) lines.Add($"Peak load {gHi:0.0} g.");
            if (gLo < 0.2) lines.Add($"Load fell to {gLo:0.0} g.");
        }
        int sped = s.Count(x => x.SimRate > 1.01);
        if (sped >= 10) { lines.Add($"Sim rate above 1 for {Duration(sped)}."); score -= 10; reasons.Add("sim rate"); }
        // taxi: on the ground, outside the take-off roll and the landing rollout
        double taxi = Enumerable.Range(0, s.Count).Where(i => s[i].OnGround && s[i].GsKts < 60
                && !(lift > 0 && i <= lift && i >= lift - 60)
                && !(t > 0 && i >= t && i <= t + 60)).Select(i => s[i].GsKts).DefaultIfEmpty(0).Max();
        if (taxi > 30) { lines.Add($"Taxied at up to {taxi:0} knots."); score -= 5; reasons.Add("taxi speed"); }
        return lines;
    }

    /// <summary>A level held in the cruise: its altitude, and the samples it was reached and left at.</summary>
    internal readonly record struct CruiseLevel(double Ft, int From, int To);

    /// <summary>
    /// The levels held in the cruise, in order. A level is 8 minutes within a 500 foot band (FsaCruiseDetector's own
    /// "level with no plan" time), above 10,000 feet or, on a flight that never climbs that high, above 3,000. The
    /// same level left for a moment and held again is one level. A hold-down in the climb, or a level-off in the
    /// descent, is not cruise: more than 4,000 feet below its neighbour and either under 20 minutes long or more
    /// than 10,000 feet below. Empty when nothing was held that long (a short hop). Pure.
    /// </summary>
    internal static List<CruiseLevel> CruiseLevels(IReadOnlyList<FlightSample> s, int lift, int last)
    {
        var levels = new List<CruiseLevel>();
        double max = 0;
        for (int i = lift; i < last; i++) max = Math.Max(max, s[i].AltFt);
        double floor = max >= 10_000 ? 10_000 : 3_000;
        for (int i = lift; i < last; i++)
        {
            if (s[i].AltFt < floor) continue;
            double lo = s[i].AltFt, hi = lo;
            int j = i;
            while (j + 1 < last)
            {
                double a = s[j + 1].AltFt;
                if (Math.Max(hi, a) - Math.Min(lo, a) > 500) break;
                lo = Math.Min(lo, a);
                hi = Math.Max(hi, a);
                j++;
            }
            if (s[j].Utc - s[i].Utc < FsaCruiseDetector.LevelElsewhere) continue;
            var sorted = Enumerable.Range(i, j - i + 1).Select(k => s[k].AltFt).OrderBy(x => x).ToList();
            double ft = sorted[sorted.Count / 2];
            if (levels.Count > 0 && Math.Abs(levels[^1].Ft - ft) <= 500) levels[^1] = levels[^1] with { To = j };
            else levels.Add(new CruiseLevel(ft, i, j));
            i = j;
        }
        bool NotCruise(CruiseLevel l, double beside) => beside - l.Ft > 4000
            && (beside - l.Ft > 10_000 || s[l.To].Utc - s[l.From].Utc < TimeSpan.FromMinutes(20));
        while (levels.Count > 1 && NotCruise(levels[0], levels[1].Ft)) levels.RemoveAt(0);
        while (levels.Count > 1 && NotCruise(levels[^1], levels[^2].Ft)) levels.RemoveAt(levels.Count - 1);
        // a band catches the last few hundred feet of the climb: the level is reached within 300 feet of it
        for (int n = 0; n < levels.Count; n++)
        {
            var l = levels[n];
            int from = l.From;
            while (from < l.To && Math.Abs(s[from].AltFt - l.Ft) > 300) from++;
            levels[n] = l with { From = from };
        }
        return levels;
    }

    /// <summary>"Step climbs: to flight level 360 after 43 minutes of cruise, then 380 after ...", each time counted
    /// from the first cruise level; "Level changes" when any of them went down. Null with one level. Pure.</summary>
    private static string? LevelChanges(IReadOnlyList<CruiseLevel> levels, Func<int, int> secondsIntoCruise)
    {
        if (levels.Count < 2) return null;
        bool allUp = Enumerable.Range(1, levels.Count - 1).All(n => levels[n].Ft > levels[n - 1].Ft);
        var parts = Enumerable.Range(1, levels.Count - 1).Select(n =>
            (allUp ? "to " : levels[n].Ft > levels[n - 1].Ft ? "up to " : "down to ")
            + $"{Level(levels[n].Ft)} after {Duration(secondsIntoCruise(levels[n].From))}" + (n == 1 ? " of cruise" : "")).ToList();
        string title = !allUp ? "Level changes" : parts.Count == 1 ? "Step climb" : "Step climbs";
        return $"{title}: {string.Join(", ", parts)}.";
    }

    private static List<string> MoneyLines(FsaAirlineFlight r)
    {
        var l = new List<string>();
        if (r.PaxIncome > 0)
            l.Add($"Tickets {V(r.PaxIncome)} ({r.PaxEconomy} economy, {r.PaxBusiness} business, {r.PaxFirst} first).");
        if (r.CargoIncome > 0) l.Add($"Cargo {V(r.CargoIncome)}.");
        if (r.PackagesIncome > 0) l.Add($"Packages {V(r.PackagesIncome)}.");
        double fuelCost = r.FuelPrice * 1.234 * r.FuelBoughtKg;   // the report page's own formula
        if (fuelCost > 0) l.Add($"Fuel minus {V(fuelCost)} for {FsaWeight.Text(r.FuelBoughtKg)} bought.");
        if (r.CrewCost > 0) l.Add($"Crew and catering minus {V(r.CrewCost)}.");
        if (r.Salary > 0) l.Add($"Your pay {V(r.Salary)}.");
        if (r.Multiplier > 0 && r.Earned > 0)
        {
            double gross = r.Earned / r.Multiplier;
            // the report page also lists the landing fee and a bonus; their net is what is left of the gross profit
            double rest = gross - (r.PaxIncome + r.CargoIncome + r.PackagesIncome - fuelCost - r.CrewCost - r.Salary);
            if (Math.Abs(rest) >= 1) l.Add($"Bonus and landing fee together {(rest >= 0 ? "plus" : "minus")} {V(Math.Abs(rest))}.");
            l.Add($"Profit {V(gross)}, times {r.Multiplier:0.##}: {V(r.Earned)} for the airline.");
        }
        if (r.FuelUsedKg > 0)
            l.Add($"Burned {FsaWeight.Text(r.FuelUsedKg)}" + (r.FuelTakeoffKg > 0 && r.FuelLandKg > 0
                ? $": took off with {FsaWeight.Text(r.FuelTakeoffKg)} and landed with {FsaWeight.Text(r.FuelLandKg)}." : "."));
        return l;
    }

    // ---------------- runway geometry ----------------

    /// <summary>A runway end's threshold and heading, for along-track (metres past the threshold, negative before it)
    /// and cross-track (metres right of the centreline, looking down the runway) positions.</summary>
    public readonly record struct RunwayFrame(double Lat, double Lon, double HeadingDeg)
    {
        public (double along, double cross) Project(FlightSample p) => Project(p.Lat, p.Lon);

        public (double along, double cross) Project(double lat, double lon)
        {
            double dy = (lat - Lat) * 110540.0;
            double dx = (lon - Lon) * 111320.0 * Math.Cos(Lat * Math.PI / 180);
            double h = HeadingDeg * Math.PI / 180;
            return (dx * Math.Sin(h) + dy * Math.Cos(h), dx * Math.Cos(h) - dy * Math.Sin(h));
        }

        /// <summary>The threshold of a runway end: its start moved down the runway by the displaced threshold.</summary>
        public static RunwayFrame Of(Runway r)
        {
            double m = r.ThresholdOffset / FtPerM, h = r.Heading * Math.PI / 180;
            double lat = r.StartLat + m * Math.Cos(h) / 110540.0;
            double lon = r.StartLon + m * Math.Sin(h) / (111320.0 * Math.Cos(r.StartLat * Math.PI / 180));
            return new RunwayFrame(lat, lon, r.Heading);
        }
    }

    /// <summary>The runway end the aircraft touched down on: the point within the runway's width (plus a margin)
    /// and length, the aircraft's heading within 30 degrees of the runway's; the one nearest its centreline wins.</summary>
    public static (Runway? runway, RunwayFrame? frame) PickRunway(FlightSample td, IReadOnlyList<Runway> runways)
    {
        Runway? best = null;
        RunwayFrame? bestFrame = null;
        double bestCross = double.MaxValue;
        foreach (var r in runways)
        {
            if (r.StartLat == 0 && r.StartLon == 0) continue;
            double diff = Math.Abs(((td.HeadingTrue - r.Heading) % 360 + 540) % 360 - 180);
            if (diff > 30) continue;
            var start = new RunwayFrame(r.StartLat, r.StartLon, r.Heading);
            var (along, cross) = start.Project(td);
            double halfWidth = (r.Width > 0 ? r.Width : 150) / 2 / FtPerM + 10;
            double length = r.Length > 0 ? r.Length / FtPerM : 4000;
            if (Math.Abs(cross) > halfWidth || along < -100 || along > length + 100) continue;
            if (Math.Abs(cross) < bestCross) { bestCross = Math.Abs(cross); best = r; bestFrame = RunwayFrame.Of(r); }
        }
        return (best, bestFrame);
    }

    public static double Metres(double lat1, double lon1, double lat2, double lon2)
    {
        double r = 6371000, p1 = lat1 * Math.PI / 180, p2 = lat2 * Math.PI / 180;
        double dp = p2 - p1, dl = (lon2 - lon1) * Math.PI / 180;
        double a = Math.Sin(dp / 2) * Math.Sin(dp / 2) + Math.Cos(p1) * Math.Cos(p2) * Math.Sin(dl / 2) * Math.Sin(dl / 2);
        return 2 * r * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    // ---------------- words ----------------

    private static double Median(IEnumerable<double> values)
    {
        var v = values.OrderBy(x => x).ToList();
        return v.Count == 0 ? 0 : v[v.Count / 2];
    }

    private static string Ft(double ft) => ft >= 100 ? $"{Math.Round(ft / 10) * 10:N0} feet" : $"{ft:0} feet";
    private static string Ft100(double ft) => $"{Math.Max(0, Math.Round(ft / 100) * 100):N0} feet";
    private static string Kts(double k) => $"{k:0} knots";
    private static string Fpm(double f) => $"{Round50(Math.Abs(f)):N0} feet per minute";
    private static double Round50(double x) => Math.Round(x / 50) * 50;
    private static string Miles(double nm) => nm >= 10 ? $"{nm:0} miles" : nm.ToString("0.0", Inv) + " miles";
    private static string V(double x) => $"{Math.Round(x):N0} v$";

    public static string Level(double ft) => ft >= 18000 ? $"flight level {Math.Round(ft / 1000) * 10:0}" : $"{Math.Round(ft / 100) * 100:N0} feet";

    public static string Duration(int seconds)
    {
        if (seconds < 90) return $"{seconds} seconds";
        int m = (int)Math.Round(seconds / 60.0);
        if (m < 60) return $"{m} minutes";
        int h = m / 60, mm = m % 60;
        return $"{h} {(h == 1 ? "hour" : "hours")}" + (mm > 0 ? $" {mm} {(mm == 1 ? "minute" : "minutes")}" : "");
    }
}

/// <summary>
/// Pure: race the clock. Block time (the report's block-out to block-in, HHMM UTC) against every flight on the same
/// two airports in the airline log FSA Companion keeps (about the last 2,000 flights of the whole airline). The record
/// is told for any aircraft and, when it differs, for the same type.
/// </summary>
public static class FlightRace
{
    /// <summary>
    /// Whether a flight's block time can be raced. The block time comes from two clock times (HHMM), so it wraps
    /// every 24 hours: a flight paused overnight, or one longer than a day, reads hours shorter than it was. Any
    /// flight whose block time is under 60 percent of its logged time in the air (block time is normally the longer
    /// of the two) is left out of the race.
    /// </summary>
    public static bool Raceable(FsaAirlineFlight f) => f.BlockMinutes > 0 && f.BlockMinutes >= f.Hours * 60 * 0.6;

    /// <summary>Whether a race line says the record is the pilot's own (worth sharing): the winning line, or the
    /// first flight on the route. Never the line naming somebody else's record.</summary>
    public static bool IsMyRecord(string line) =>
        line.StartsWith("Route record!", StringComparison.Ordinal) || line.StartsWith("Route record: nobody else", StringComparison.Ordinal);

    public static List<string> Lines(FsaAirlineFlight me, IReadOnlyList<FsaAirlineFlight> log)
    {
        var l = new List<string>();
        int mine = me.BlockMinutes;
        if (mine <= 0 || !Raceable(me)) return l;
        var same = log.Where(f => f.Id != me.Id && Raceable(f)
                                  && f.Dep.Equals(me.Dep, StringComparison.OrdinalIgnoreCase)
                                  && f.Arr.Equals(me.Arr, StringComparison.OrdinalIgnoreCase)).ToList();
        l.Add($"Block time {FlightDebrief.Duration(mine * 60)}.");
        if (same.Count == 0)
        {
            l.Add("Route record: nobody else has flown this route in the airline's recent log, so the record is yours.");
            return l;
        }
        var best = same.MinBy(f => f.BlockMinutes)!;
        if (mine < best.BlockMinutes)
            l.Add($"Route record! Fastest of {same.Count + 1} flights on this route, {Diff(best.BlockMinutes - mine)} quicker than {best.Pilot}'s {FlightDebrief.Duration(best.BlockMinutes * 60)}.");
        else if (mine == best.BlockMinutes)
            l.Add($"Equal to the route record, {best.Pilot}'s {FlightDebrief.Duration(best.BlockMinutes * 60)}.");
        else
            l.Add($"Route record: {FlightDebrief.Duration(best.BlockMinutes * 60)} by {best.Pilot} in {AOrAn(TypeName(best.AircraftType))}. You were {Diff(mine - best.BlockMinutes)} behind.");
        var sameType = same.Where(f => f.AircraftType.Equals(me.AircraftType, StringComparison.OrdinalIgnoreCase)).ToList();
        if (sameType.Count > 0 && !best.AircraftType.Equals(me.AircraftType, StringComparison.OrdinalIgnoreCase))
        {
            var bt = sameType.MinBy(f => f.BlockMinutes)!;
            l.Add(mine <= bt.BlockMinutes
                ? $"Fastest {TypeName(me.AircraftType)} on this route."
                : $"Fastest {TypeName(me.AircraftType)}: {FlightDebrief.Duration(bt.BlockMinutes * 60)} by {bt.Pilot}, {Diff(mine - bt.BlockMinutes)} quicker than you.");
        }
        return l;
    }

    /// <summary>The route's record before departure, for the booked flight: null when nobody has flown it.</summary>
    public static string? RecordLine(string dep, string arr, IReadOnlyList<FsaAirlineFlight> log)
    {
        var best = log.Where(f => Raceable(f) && f.Dep.Equals(dep, StringComparison.OrdinalIgnoreCase)
                                  && f.Arr.Equals(arr, StringComparison.OrdinalIgnoreCase)).MinBy(f => f.BlockMinutes);
        return best == null ? null : $"Route record: {FlightDebrief.Duration(best.BlockMinutes * 60)} by {best.Pilot} in {AOrAn(TypeName(best.AircraftType))}.";
    }

    /// <summary>"a 757-200", "an A350-900", "an MD-11": the article as the name is spoken (letters named with a vowel
    /// sound, and an 8 or 11, take "an").</summary>
    public static string AOrAn(string name)
    {
        if (name.Length == 0) return name;
        bool an = "AEFHILMNORSX".Contains(char.ToUpperInvariant(name[0])) || name.StartsWith('8') || name.StartsWith("11", StringComparison.Ordinal);
        return (an ? "an " : "a ") + name;
    }

    private static string Diff(int minutes) => minutes == 1 ? "1 minute" : $"{minutes} minutes";

    private static string TypeName(string icao) => FsaLiveTracker.ShortTypeName(icao);
}
