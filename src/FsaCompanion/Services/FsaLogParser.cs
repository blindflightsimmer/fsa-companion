using System.Globalization;
using System.Text.RegularExpressions;

namespace FsaCompanion.Services;

/// <summary>What one line of the FSAirlines client's debug log means to a pilot.</summary>
public enum FsaLogEventKind
{
    None,
    FlightStarted,
    Phase,
    Touchdown,
    ReportUploaded,
    /// <summary>End flight was pressed ("Button clicked: End flight (ID=9)"): opens the report's page, then sends it from there.</summary>
    EndFlightPressed,
    /// <summary>The client is working out the report to send it ("FlightTimer.dArriveSeconds = 5068"), whichever button did it.</summary>
    ReportSending,
    ReportUploadFailed,
    Penalty,
    FlightAborted,
    SimConnectionLost,
    InflightRefuel,
    ServerProblem,
    FuelSet,
    OverweightLanding,
    /// <summary>The pilot pressed High Speed Approved (the client logs every press: "Button clicked: High Speed Approved (ID=28)").</summary>
    HighSpeedApproved,
    /// <summary>
    /// The client was stuck and has just caught up: "FlightTimer raised too fast: InitValue += 1360.77" (Value: the
    /// seconds it missed). Seen 2026-11-29 (a pilot's log): stuck 23 minutes on the descent while the sim flew on, then
    /// its cheat detector logged a 28,161-foot "Inflight Altitude change" and FS Airlines dropped the flight.
    /// </summary>
    TrackingCaughtUp,
    /// <summary>
    /// "FlightTimer reset": the client is back at its start. After a normal flight it follows "Report uploaded
    /// successfully"; with a flight still under way and no report, the flight is no longer being tracked (2026-11-29
    /// and 2026-11-24 in a pilot's logs: no "Aborting flight" line at all, so nothing else says so).
    /// </summary>
    ClientReset,
    /// <summary>The pilot pressed Continue Flight on the client's aborted-flight page ("Button clicked: Continue Flight").</summary>
    FlightContinued,
    /// <summary>The pilot pressed Delete Flight on the client's aborted-flight page.</summary>
    FlightDeleted,
}

public sealed record FsaLogEvent(FsaLogEventKind Kind, string Text = "", int? Value = null);

/// <summary>What the log says about a flight still under way (see <see cref="FsaLogParser.FlightSoFar"/>).</summary>
public sealed record FsaFlightSoFar(string? Phase, int? TouchdownFpm, List<string> Penalties, bool OverweightLanding = false);

/// <summary>
/// Turns one line of <c>%APPDATA%\FSAirlines\fsairlines_debug.v*.txt</c> into an event. Lines are
/// "<c>2026-11-23 - 20:09:03 Debug: [CReport] Upload Tracker Data! (Cruise)</c>". The phrasings come from
/// the client's own message templates (FSAirlines.exe v2.6.2) and from 35 logged sessions; a line that is
/// not one of them is <see cref="FsaLogEventKind.None"/>, never guessed at.
/// </summary>
public static class FsaLogParser
{
    private static readonly Regex Prefix = new(@"^\d{4}-\d{2}-\d{2} - \d{2}:\d{2}:\d{2} ", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex TimerJump = new(@"FlightTimer raised too fast: InitValue \+= (?<s>[0-9.]+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Upload = new(@"Upload Tracker Data! \((?<p>[^)]+)\)", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Touch = new(@"Touchdown VS:(?<v>(\s+-?\d+)+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Penalty = new(@"Penalty - (?<n>.+?)\s*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex FuelSet = new(@"Set fuel tanks to: (?<kg>\d+)kg", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static FsaLogEvent Parse(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return new(FsaLogEventKind.None);
        string body = Prefix.Replace(line, "", 1).Trim();

        if (body.Contains("Flight started!", StringComparison.Ordinal)) return new(FsaLogEventKind.FlightStarted);

        var m = Upload.Match(body);
        if (m.Success) return new(FsaLogEventKind.Phase, PhaseName(m.Groups["p"].Value.Trim()));

        m = Touch.Match(body);
        if (m.Success)
        {
            var values = m.Groups["v"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToList();
            // The report's landing rate is the average of the samples: logged "Touchdown VS: -549 -501 -441",
            // then "VS = -497" in the report (35 sessions, every one).
            int avg = values.Count == 0 ? 0 : (int)Math.Round(values.Average(), MidpointRounding.AwayFromZero);
            return new(FsaLogEventKind.Touchdown, "", avg);
        }

        if (body.Contains("Report uploaded successfully", StringComparison.Ordinal)) return new(FsaLogEventKind.ReportUploaded);
        // the client's landing-weight event (FSAirlines.exe: "Exceeded maximum landing weight"); not a "Penalty - " line
        if (body.Contains("Exceeded maximum landing weight", StringComparison.OrdinalIgnoreCase)) return new(FsaLogEventKind.OverweightLanding);
        if (body.Contains("Unable to upload Report", StringComparison.Ordinal) || body.Contains("The report was not uploaded", StringComparison.Ordinal))
            return new(FsaLogEventKind.ReportUploadFailed);

        m = Penalty.Match(body);
        if (m.Success) return new(FsaLogEventKind.Penalty, PenaltyName(m.Groups["n"].Value));

        if (body.Contains("simrate has been exceeded too many times", StringComparison.OrdinalIgnoreCase))
            return new(FsaLogEventKind.FlightAborted, "the sim rate went over the route's limit too many times");
        // the client writes "Lost connection to Flight Simulator, flight aborted!" (2026-10-30): any case
        if (body.Contains("Lost Connection to Flight Simulator", StringComparison.OrdinalIgnoreCase))
            return new(FsaLogEventKind.FlightAborted, "the client lost the simulator");
        if (body.Contains("Flight is overweight", StringComparison.Ordinal))
            return new(FsaLogEventKind.FlightAborted, "the aircraft is overweight");
        if (body.Contains("ABORT ABORTED More than", StringComparison.Ordinal))
            return new(FsaLogEventKind.FlightAborted, "the fuel does not match what the client loaded");
        if (body.Contains("Aborting flight in progress", StringComparison.Ordinal) || body.Contains("Flight Aborted", StringComparison.OrdinalIgnoreCase))
            return new(FsaLogEventKind.FlightAborted, "");

        if (body.Contains("Disconnected from FS!", StringComparison.Ordinal)) return new(FsaLogEventKind.SimConnectionLost);
        if (body.Contains("Inflight refueling recongnized", StringComparison.Ordinal) || body.Contains("Inflight refueling #", StringComparison.Ordinal))
            return new(FsaLogEventKind.InflightRefuel);
        if (body.Contains("Position uploads deactivated", StringComparison.Ordinal) || body.Contains("Failed to upload tracker data", StringComparison.Ordinal))
            return new(FsaLogEventKind.ServerProblem);

        if (body.Contains("Button clicked: End flight", StringComparison.OrdinalIgnoreCase)) return new(FsaLogEventKind.EndFlightPressed);
        if (body.Contains("FlightTimer.dArriveSeconds", StringComparison.Ordinal)) return new(FsaLogEventKind.ReportSending);
        if (body.Contains("Button clicked: High Speed Approved", StringComparison.Ordinal)) return new(FsaLogEventKind.HighSpeedApproved);
        if (body.Contains("Button clicked: Continue Flight", StringComparison.OrdinalIgnoreCase)) return new(FsaLogEventKind.FlightContinued);
        if (body.Contains("Button clicked: Delete Flight", StringComparison.OrdinalIgnoreCase)) return new(FsaLogEventKind.FlightDeleted);

        m = TimerJump.Match(body);
        if (m.Success && double.TryParse(m.Groups["s"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double missed))
            return new(FsaLogEventKind.TrackingCaughtUp, "", (int)Math.Round(missed));
        if (body.Contains("FlightTimer reset", StringComparison.Ordinal)) return new(FsaLogEventKind.ClientReset);

        m = FuelSet.Match(body);
        if (m.Success) return new(FsaLogEventKind.FuelSet, "", int.Parse(m.Groups["kg"].Value, CultureInfo.InvariantCulture));

        return new(FsaLogEventKind.None);
    }

    /// <summary>
    /// The flight the log was in the middle of at its end, or null: from the last "Flight started!" with no report
    /// uploaded and no abort after it — its latest phase, its touchdown rate and its penalties. Used when FSA
    /// Companion starts (or the client is found) mid-flight, so the touchdown FS Airlines recorded is not lost.
    /// </summary>
    public static FsaFlightSoFar? FlightSoFar(IEnumerable<string> lines)
    {
        FsaFlightSoFar? cur = null;
        foreach (var line in lines)
        {
            var e = Parse(line);
            switch (e.Kind)
            {
                case FsaLogEventKind.FlightStarted: cur = new FsaFlightSoFar(null, null, new List<string>()); break;
                // a reset with no report since the flight began ends it too (a normal end resets only after its report)
                case FsaLogEventKind.ReportUploaded or FsaLogEventKind.FlightAborted or FsaLogEventKind.ClientReset: cur = null; break;
                case FsaLogEventKind.Phase when cur != null: cur = cur with { Phase = e.Text }; break;
                case FsaLogEventKind.Touchdown when cur != null && e.Value is int vs: cur = cur with { TouchdownFpm = vs }; break;
                case FsaLogEventKind.OverweightLanding when cur != null: cur = cur with { OverweightLanding = true }; break;
                case FsaLogEventKind.Penalty when cur != null:
                    if (!cur.Penalties.Contains(e.Text, StringComparer.OrdinalIgnoreCase)) cur.Penalties.Add(e.Text);
                    break;
            }
        }
        return cur;
    }

    /// <summary>The client's phase words, said the way a pilot says them.</summary>
    internal static string PhaseName(string raw) => raw switch
    {
        "Take Off" or "Takeoff" => "Take-off",
        "On Block" => "On blocks",
        _ => raw,
    };

    /// <summary>The client's penalty identifiers, made readable (the source has "low altitiude").</summary>
    internal static string PenaltyName(string raw)
    {
        string s = raw.Trim();
        return s.ToLowerInvariant() switch
        {
            "overspeed taxi" => "Taxi speed above 25 knots",
            "overspeed under fl100" => "Above 250 knots below 10,000 feet",
            "low altitiude" or "low altitude" => "Low altitude",
            "parking brakes not enabled" => "Parking brake not set",
            "still rolling when ending flight" => "Still rolling when the flight was ended",
            "refueling during flight" => "Refuelling during the flight",
            _ => s.Length > 0 ? char.ToUpperInvariant(s[0]) + s[1..] : s,
        };
    }
}
