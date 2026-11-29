namespace FsaCompanion.Services;

/// <summary>
/// Where the pilot is once their report is filed. FS Airlines moves the pilot to the airport the flight ended at when
/// the report goes up, but the pilot record (pilotLogin) is read once a session, so after a flight it still named the
/// departure: the SimBrief trip line said "You are at EIDW; booking offers to move you to EKCH first" to a pilot
/// standing at EKCH (2026-11-29), and Book would have offered a paid move to where they already were. The new place is
/// known without asking: the flight's destination (a diversion's, when the client showed its Divert page), else the
/// airport the sim has the aircraft on the ground at.
/// </summary>
public static class FsaPilotLocation
{
    /// <summary>The pilot's location after a filed report, or null to keep the one known.</summary>
    public static string? AfterReport(string? flownTo, string? simGroundAirport, string current)
    {
        string? at = !string.IsNullOrWhiteSpace(flownTo) ? flownTo.Trim().ToUpperInvariant()
            : !string.IsNullOrWhiteSpace(simGroundAirport) ? simGroundAirport.Trim().ToUpperInvariant()
            : null;
        return at == null || string.Equals(at, current, StringComparison.OrdinalIgnoreCase) ? null : at;
    }
}
