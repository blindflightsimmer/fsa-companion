namespace FsaCompanion.Services;

/// <summary>
/// Pure parts of the Flight tab's "Find a flight" page (2026-12-08: Find a flight and Find a flight as one
/// page). From and To are boxes a pilot can type an ICAO code into or pick from: what the text means, and what the
/// status says about the flights found.
/// </summary>
public static class FsaFindFlight
{
    public const string AnyFrom = "Any airport", AnyTo = "Any destination";

    /// <summary>The airport a From or To box means: null for empty or an "Any ..." choice, the pilot's airport for
    /// "My airport (EIDW)", otherwise the text as an upper-case code.</summary>
    public static string? Airport(string? text, string? pilotAt)
    {
        string s = (text ?? "").Trim();
        if (s.Length == 0 || s.StartsWith("Any", StringComparison.OrdinalIgnoreCase)) return null;
        if (s.StartsWith("My airport", StringComparison.OrdinalIgnoreCase)) return string.IsNullOrEmpty(pilotAt) ? null : pilotAt.ToUpperInvariant();
        return s.ToUpperInvariant();
    }

    /// <summary>"from EIDW to KLAX", "from EIDW", "to KLAX" or "" (both open).</summary>
    public static string Where(string? from, string? to) =>
        (from != null ? "from " + from : "") + (from != null && to != null ? " " : "") + (to != null ? "to " + to : "");

    /// <summary>The status line after the list is filled.</summary>
    /// <param name="shown">Flights in the list.</param>
    /// <param name="inSchedule">The airline's schedule has a flight between the two airports (whatever the filters).</param>
    /// <param name="bookableNow">The list is narrowed to what FS Airlines will book now (the pilot's own airport).</param>
    /// <param name="canAdd">The pilot may add routes to the schedule (false only when known not to).</param>
    public static string Status(int shown, string? from, string? to, bool inSchedule, bool bookableNow, bool canAdd)
    {
        string where = Where(from, to);
        string sp = where.Length > 0 ? " " + where : "";
        if (shown > 0)
            return $"{shown} scheduled flight{(shown == 1 ? "" : "s")}{sp}{(bookableNow ? " that you can book now" : "")}. Press Enter on one to book it" +
                   (to != null ? ", or book a charter." : ".");
        if (to == null) return $"No scheduled flight{sp} matches. Change the filters, or type a destination in To for a charter.";
        if (inSchedule)
            return $"The airline flies {where}, but no flight matches the filters" + (bookableNow ? " or can be booked now" : "") + ". Change the filters, or book a charter.";
        return $"The airline has no scheduled flight {where}. Book a charter" + (canAdd ? ", or add it to the airline schedule." : ".");
    }
}
