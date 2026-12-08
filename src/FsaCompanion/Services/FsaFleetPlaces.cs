namespace FsaCompanion.Services;

/// <summary>
/// The Fleet tab's Location choices (pure): only the airports where the aircraft the other filters leave (fleet,
/// type, condition) are now, so choosing "Boeing 737-800 (B738)" leaves just the airports with a 737-800 on the
/// ground. Each airport says how many of them are there ("EGLL, 3 aircraft"); "At my airport" is offered only
/// when one of them is at the pilot's airport.
/// </summary>
public static class FsaFleetPlaces
{
    public const string Anywhere = "Anywhere";
    private const string MineLead = "At my airport (";

    /// <summary>The choices, "Anywhere" first.</summary>
    public static List<string> Choices(IEnumerable<FsaAircraft> aircraft, string? pilotLocation)
    {
        var counts = aircraft.Where(a => a.Location.Length > 0)
            .GroupBy(a => a.Location, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Icao: g.Key.ToUpperInvariant(), Count: g.Count()))
            .ToList();
        var list = new List<string> { Anywhere };
        if (pilotLocation is { Length: > 0 } mine && counts.Any(c => Same(c.Icao, mine)))
            list.Add($"{MineLead}{mine.ToUpperInvariant()})");
        list.AddRange(counts.Select(c => $"{c.Icao}, {c.Count} aircraft"));
        return list;
    }

    /// <summary>The airport a choice stands for, or null for "Anywhere" (or nothing chosen).</summary>
    public static string? AirportOf(string? choice)
    {
        if (string.IsNullOrWhiteSpace(choice) || choice.StartsWith(Anywhere, StringComparison.Ordinal)) return null;
        if (choice.StartsWith(MineLead, StringComparison.Ordinal)) return choice[MineLead.Length..].TrimEnd(')');
        int comma = choice.IndexOf(',');
        return comma > 0 ? choice[..comma] : choice;
    }

    /// <summary>Which of the new choices keeps the pilot's choice: the same airport, said the same way ("At my
    /// airport" stays "At my airport"), else the same airport said the other way; else "Anywhere" (0).</summary>
    public static int KeepIndex(IReadOnlyList<string> choices, string? kept)
    {
        string? airport = AirportOf(kept);
        if (airport == null) return 0;
        bool mine = kept!.StartsWith(MineLead, StringComparison.Ordinal);
        int other = -1;
        for (int i = 1; i < choices.Count; i++)
        {
            if (!Same(AirportOf(choices[i]), airport)) continue;
            if (choices[i].StartsWith(MineLead, StringComparison.Ordinal) == mine) return i;
            if (other < 0) other = i;
        }
        return other > 0 ? other : 0;
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
