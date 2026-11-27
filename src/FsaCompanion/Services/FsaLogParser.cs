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
    ReportUploadFailed,
    Penalty,
    FlightAborted,
    SimConnectionLost,
    InflightRefuel,
    ServerProblem,
    FuelSet,
}

public sealed record FsaLogEvent(FsaLogEventKind Kind, string Text = "", int? Value = null);

/// <summary>
/// Turns one line of <c>%APPDATA%\FSAirlines\fsairlines_debug.v*.txt</c> into an event. Lines are
/// "<c>2026-11-23 - 20:09:03 Debug: [CReport] Upload Tracker Data! (Cruise)</c>". The phrasings come from
/// the client's own message templates (FSAirlines.exe v2.6.2) and from 35 logged sessions; a line that is
/// not one of them is <see cref="FsaLogEventKind.None"/>, never guessed at.
/// </summary>
public static class FsaLogParser
{
    private static readonly Regex Prefix = new(@"^\d{4}-\d{2}-\d{2} - \d{2}:\d{2}:\d{2} ", RegexOptions.Compiled | RegexOptions.CultureInvariant);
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
        if (body.Contains("Unable to upload Report", StringComparison.Ordinal) || body.Contains("The report was not uploaded", StringComparison.Ordinal))
            return new(FsaLogEventKind.ReportUploadFailed);

        m = Penalty.Match(body);
        if (m.Success) return new(FsaLogEventKind.Penalty, PenaltyName(m.Groups["n"].Value));

        if (body.Contains("simrate has been exceeded too many times", StringComparison.OrdinalIgnoreCase))
            return new(FsaLogEventKind.FlightAborted, "the sim rate went over the route's limit too many times");
        if (body.Contains("Lost Connection to Flight Simulator", StringComparison.Ordinal))
            return new(FsaLogEventKind.FlightAborted, "the client lost the simulator");
        if (body.Contains("Flight is overweight", StringComparison.Ordinal))
            return new(FsaLogEventKind.FlightAborted, "the aircraft is overweight");
        if (body.Contains("ABORT ABORTED More than", StringComparison.Ordinal))
            return new(FsaLogEventKind.FlightAborted, "the fuel does not match what the client loaded");
        if (body.Contains("Aborting flight in progress", StringComparison.Ordinal) || body.Contains("Flight Aborted", StringComparison.Ordinal))
            return new(FsaLogEventKind.FlightAborted, "");

        if (body.Contains("Disconnected from FS!", StringComparison.Ordinal)) return new(FsaLogEventKind.SimConnectionLost);
        if (body.Contains("Inflight refueling recongnized", StringComparison.Ordinal) || body.Contains("Inflight refueling #", StringComparison.Ordinal))
            return new(FsaLogEventKind.InflightRefuel);
        if (body.Contains("Position uploads deactivated", StringComparison.Ordinal) || body.Contains("Failed to upload tracker data", StringComparison.Ordinal))
            return new(FsaLogEventKind.ServerProblem);

        m = FuelSet.Match(body);
        if (m.Success) return new(FsaLogEventKind.FuelSet, "", int.Parse(m.Groups["kg"].Value, CultureInfo.InvariantCulture));

        return new(FsaLogEventKind.None);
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
