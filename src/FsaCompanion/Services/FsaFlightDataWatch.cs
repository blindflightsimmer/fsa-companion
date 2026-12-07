using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>One flight data exceedance, as a real airline's flight data monitoring (FDM / FOQA) would flag it: what
/// (its kind), the worst value of the episode, where (feet above the ground) and when (UTC).</summary>
public sealed record FsaFlightDataEvent(string Kind, double Value, double AglFt, DateTime Utc)
{
    /// <summary>"bank angle 41 degrees at 2,300 feet" (the words the message and the report comment use).</summary>
    public string Words => Kind switch
    {
        FsaFlightDataWatch.Bank => $"bank angle {Value:0} degrees at {Height(AglFt)}",
        FsaFlightDataWatch.PitchUp => $"pitch {Value:0} degrees nose up at {Height(AglFt)}",
        FsaFlightDataWatch.PitchDown => $"pitch {Value:0} degrees nose down at {Height(AglFt)}",
        FsaFlightDataWatch.HighG => $"{Value.ToString("0.0", CultureInfo.InvariantCulture)} g at {Height(AglFt)}",
        FsaFlightDataWatch.LowG => $"{Value.ToString("0.0", CultureInfo.InvariantCulture)} g at {Height(AglFt)}",
        FsaFlightDataWatch.Sink => $"descent rate {Value:N0} feet per minute below 1,000 feet on the approach",
        FsaFlightDataWatch.GearUp => $"landing gear still up at {Height(AglFt)} on the approach",
        FsaFlightDataWatch.TaxiFast => $"taxi speed {Value:0} knots",
        FsaFlightDataWatch.TaxiTurn => $"taxi speed {Value:0} knots in a turn",
        _ => Kind,
    };

    /// <summary>What to watch, for the message: "your bank angle".</summary>
    public string WatchWhat => Kind switch
    {
        FsaFlightDataWatch.Bank => "your bank angle",
        FsaFlightDataWatch.PitchUp or FsaFlightDataWatch.PitchDown => "your pitch attitude",
        FsaFlightDataWatch.HighG or FsaFlightDataWatch.LowG => "how hard you manoeuvre",
        FsaFlightDataWatch.Sink => "your descent rate: a stable approach is below 1,000 feet per minute",
        FsaFlightDataWatch.GearUp => "your landing configuration: gear down by 1,000 feet",
        FsaFlightDataWatch.TaxiFast => "your taxi speed: 30 knots at most on a straight taxiway",
        FsaFlightDataWatch.TaxiTurn => "your speed in turns: slow to 10 to 15 knots before turning",
        _ => "your flying",
    };

    private static string Height(double agl) =>
        agl < 1000 ? $"{Math.Round(agl / 10) * 10:N0} feet" : $"{Math.Round(agl / 100) * 100:N0} feet";
}

/// <summary>
/// The app's flight data monitoring, from the once-a-second simulator frame (pure apart from its own state). The
/// events and their kinds follow what airlines' FDM programmes flag (EASA GM1/GM2 ORO.AOC.130, UK CAA CAP 739):
/// excessive bank, excessive pitch, high or low normal acceleration, a high descent rate on the approach and an
/// approach not configured. The limits are typical airline values (each airline sets its own):
/// <list type="bullet">
/// <item>bank over 35 degrees above 1,000 feet, over 30 from 100 to 1,000 feet, over 10 below 100 feet;</item>
/// <item>pitch over 20 degrees nose up, or over 10 nose down;</item>
/// <item>over 1.8 g or under 0.5 g (above 50 feet: the landing's own g is the landing rate's business);</item>
/// <item>below 1,000 feet with the gear down, descending faster than 1,000 feet a minute;</item>
/// <item>below 500 feet descending with the gear up;</item>
/// <item>taxiing faster than 30 knots for 20 seconds, or faster than 20 knots in a turn (heading changing more than
/// 8 degrees a second) for 3 seconds. FS Airlines' own rule is only 25 knots for a whole minute. A take-off or landing
/// roll (45 knots or more) is not taxiing: the taxi checks wait 20 seconds after one.</item>
/// </list>
/// Each must HOLD (3 seconds; 5 for the descent rate; g 2 seconds, or once past 2.2 / 0.2), so one sample's bump
/// never counts. An episode is one event, its worst value kept; it ends once back inside the limit for 10 seconds.
/// Nothing airborne is checked on the ground or below 10 feet.
/// </summary>
public sealed class FsaFlightDataWatch
{
    public const string Bank = "bank", PitchUp = "pitch-up", PitchDown = "pitch-down", HighG = "high-g", LowG = "low-g",
        Sink = "sink", GearUp = "gear-up", TaxiFast = "taxi-fast", TaxiTurn = "taxi-turn";
    public const double RollKts = 45;
    /// <summary>Taxi limits, set where airline FDM programmes typically flag (taxi speed high above 30 knots; turn
    /// speed high around 20 knots), not at the SOP figures pilots aim for (30 straight, 10 in a turn): a first
    /// release flagged turns from 15 knots at 5 degrees a second and pilots got messages on ordinary taxis
    /// (2026-12-07). The turn rate keeps gentle curves out: a 90-degree turn at taxi speed is 8 degrees a second or
    /// more.</summary>
    public const double TaxiFastKts = 30, TaxiTurnKts = 20, TaxiTurnRateDegPerSec = 8;
    public const int ClearSeconds = 10;

    private sealed class Track
    {
        public int Over, Clear;
        public FsaFlightDataEvent? Episode;
    }

    private readonly Dictionary<string, Track> _tracks = new();
    private double? _lastHeading;
    private DateTime _lastStepUtc = DateTime.MinValue, _lastRollUtc = DateTime.MinValue;

    /// <summary>One frame: the events that START now (reported once each), after their hold.</summary>
    /// <param name="pitchDeg">The simulator's PLANE PITCH DEGREES: NEGATIVE is nose up.</param>
    public List<FsaFlightDataEvent> Step(DateTime utc, bool onGround, double aglFt, double bankDeg, double pitchDeg,
        double g, double vsFpm, bool gearDown, double groundSpeedKts = 0, double headingTrueDeg = double.NaN)
    {
        // the heading's rate of change, degrees a second, from the last sample (wrapped across north)
        double turnRate = 0;
        double secs = (utc - _lastStepUtc).TotalSeconds;
        if (_lastHeading is double h0 && !double.IsNaN(headingTrueDeg) && secs is > 0 and <= 3)
            turnRate = Math.Abs((headingTrueDeg - h0 + 540) % 360 - 180) / secs;
        _lastHeading = double.IsNaN(headingTrueDeg) ? null : headingTrueDeg;
        _lastStepUtc = utc;
        if (!onGround || groundSpeedKts >= RollKts) _lastRollUtc = utc;
        bool taxiing = onGround && (utc - _lastRollUtc).TotalSeconds >= 20;
        var started = new List<FsaFlightDataEvent>();
        bool air = !onGround && aglFt >= 10;
        double bank = Math.Abs(bankDeg), up = -pitchDeg;
        double bankLimit = aglFt < 100 ? 10 : aglFt < 1000 ? 30 : 35;
        Check(Bank, air && bank > bankLimit, bank, 3, false);
        Check(PitchUp, air && aglFt >= 50 && up > 20, up, 3, false);
        Check(PitchDown, air && aglFt >= 50 && up < -10, -up, 3, false);
        Check(HighG, air && aglFt >= 50 && g > 1.8, g, g > 2.2 ? 1 : 2, false);
        Check(LowG, air && aglFt >= 50 && g < 0.5, g, g < 0.2 ? 1 : 2, true);
        Check(Sink, air && aglFt is >= 50 and < 1000 && gearDown && vsFpm < -1000, -vsFpm, 5, false);
        Check(GearUp, air && aglFt is >= 50 and < 500 && !gearDown && vsFpm < -300, aglFt, 3, true);
        Check(TaxiFast, taxiing && groundSpeedKts > TaxiFastKts, groundSpeedKts, 20, false);
        Check(TaxiTurn, taxiing && groundSpeedKts > TaxiTurnKts && turnRate > TaxiTurnRateDegPerSec, groundSpeedKts, 3, false);
        return started;

        void Check(string kind, bool over, double value, int hold, bool lowerIsWorse)
        {
            if (!_tracks.TryGetValue(kind, out var t)) _tracks[kind] = t = new Track();
            if (over)
            {
                t.Clear = 0;
                if (t.Episode is { } e)
                {
                    // the worst value of the episode is kept (the height with it)
                    if (lowerIsWorse ? value < e.Value : value > e.Value) t.Episode = e with { Value = value, AglFt = aglFt };
                    return;
                }
                if (++t.Over < hold) return;
                t.Episode = new FsaFlightDataEvent(kind, value, aglFt, utc);
                started.Add(t.Episode);
            }
            else
            {
                t.Over = 0;
                if (t.Episode != null && ++t.Clear >= ClearSeconds) { Ended.Add(t.Episode); t.Episode = null; t.Clear = 0; }
            }
        }
    }

    /// <summary>Episodes that have ended, with their worst values, for the caller to take (<see cref="TakeEnded"/>).</summary>
    private List<FsaFlightDataEvent> Ended { get; } = new();

    /// <summary>The episodes ended since the last call, worst values final; and with <paramref name="all"/> the
    /// ones still running too (the flight is ending).</summary>
    public List<FsaFlightDataEvent> TakeEnded(bool all = false)
    {
        var l = new List<FsaFlightDataEvent>(Ended);
        Ended.Clear();
        if (all)
            foreach (var t in _tracks.Values.Where(t => t.Episode != null))
            {
                l.Add(t.Episode!);
                t.Episode = null;
            }
        return l;
    }

    public void Reset()
    {
        _tracks.Clear();
        _lastHeading = null;
        _lastStepUtc = _lastRollUtc = DateTime.MinValue;
        Ended.Clear();
    }

    public const string CommentMarker = "Flight data (FSA Companion):";
    public const string DelayMarker = "Delay (FSA Companion):";
    public const int MaxListed = 6;

    /// <summary>"Delay (FSA Companion): about 25 minutes late. Reason: Weather." — the pilot's answer to the delay
    /// question, for the report comment; null without a reason.</summary>
    public static string? DelayLine(string? reason, int? lateMinutes)
    {
        if (string.IsNullOrWhiteSpace(reason)) return null;
        string late = lateMinutes is int m && m > 0 ? $" about {FsaOnTime.Span(m)} late." : "";
        return $"{DelayMarker}{late} Reason: {reason.Trim()}.";
    }

    /// <summary>
    /// The report comment: the pilot's own text with any earlier FSA Companion blocks (and the client's "Write your
    /// comment here..." prompt) taken out, then the delay line (when the pilot gave a reason), then the flight data
    /// block, oldest first: "Flight data (FSA Companion): bank angle 41 degrees at 2,300 feet, 14:02 UTC; ...". At most
    /// <see cref="MaxListed"/> events named, then how many more. With neither, the pilot's text alone.
    /// </summary>
    public static string Comment(string current, IReadOnlyList<FsaFlightDataEvent> events, string? delayLine = null)
    {
        // only FSA Companion's own lines go (each from its marker to the end of that line): what the pilot typed
        // before them AND after them is kept (typing at the end of the box is the natural place with a screen reader)
        var kept = new List<string>();
        foreach (string raw in (current ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            string line = raw;
            foreach (string marker in new[] { DelayMarker, CommentMarker })
            {
                int at = line.IndexOf(marker, StringComparison.Ordinal);
                if (at >= 0) line = line[..at];
            }
            kept.Add(line.TrimEnd());
        }
        string own = string.Join("\r\n", kept.Where(x => x.Trim().Length > 0))
            .Replace("Write your comment here...", "", StringComparison.OrdinalIgnoreCase).Trim();
        var parts = new List<string>();
        if (own.Length > 0) parts.Add(own);
        if (!string.IsNullOrWhiteSpace(delayLine)) parts.Add(delayLine.Trim());
        if (events.Count > 0)
        {
            var named = events.OrderBy(e => e.Utc).Take(MaxListed)
                .Select(e => $"{e.Words}, {e.Utc.ToString("HH:mm", CultureInfo.InvariantCulture)} UTC").ToList();
            parts.Add(CommentMarker + " " + string.Join("; ", named)
                      + (events.Count > MaxListed ? $"; and {events.Count - MaxListed} more" : "") + ".");
        }
        return string.Join("\r\n", parts);
    }
}
