using System.Globalization;
using System.Text.RegularExpressions;

namespace FsaCompanion.Services;

/// <summary>
/// Pure: the Airline tab's Pilots list, from the airline page's pilot list (FsaBookedPilots.ParsePilotList), with
/// what the Live flights tracker already knows: the flight a pilot is flying, and the hangar flight they booked with
/// its aircraft. Flying first, then booked, then by when they were last active.
/// </summary>
public static class FsaPilotList
{
    private static readonly Regex AccountTail = new(@"\s+[A-Z]+\s+Account$", RegexOptions.CultureInvariant);

    /// <summary>The state in words: "flying", "flight booked", "on the ground", or the site's own words.</summary>
    public static string StateWords(string state)
    {
        string s = AccountTail.Replace(state.Trim(), "");
        return s.ToLowerInvariant() switch
        {
            "enroute" => "flying",
            "flight booked" => "flight booked",
            "hanging around" => "on the ground",
            "" => "",
            var other => other,
        };
    }

    /// <summary>When the site says they were last active ("Dec 03, 07:10" this year, or "08 Jul 2026"); a date
    /// with no year that would be in the future is last year's.</summary>
    public static DateTime? LastActive(string text, DateTime nowUtc)
    {
        var inv = CultureInfo.InvariantCulture;
        if (DateTime.TryParseExact(text.Trim(), "dd MMM yyyy", inv, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var full)) return full;
        if (DateTime.TryParseExact($"{text.Trim()} {nowUtc.Year}", "MMM dd, HH:mm yyyy", inv, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d))
            return d > nowUtc.AddDays(1) ? d.AddYears(-1) : d;
        return null;
    }

    /// <param name="flying">What a pilot is flying now, or null.</param>
    /// <param name="booked">The hangar flight a pilot booked, with its aircraft, or null.</param>
    public static List<string> Lines(IReadOnlyList<FsaPilotState> pilots, int ownPilotId, DateTime nowUtc,
        Func<FsaPilotState, string?> flying, Func<FsaPilotState, string?> booked)
    {
        int Order(FsaPilotState p) => p.Flying || flying(p) != null ? 0 : p.HasBooked ? 1 : 2;
        return pilots
            .OrderBy(Order)
            .ThenByDescending(p => LastActive(p.LastActive, nowUtc) ?? DateTime.MinValue)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(p =>
            {
                var parts = new List<string> { p.PilotId == ownPilotId ? $"{p.Name} (you)" : p.Name };
                if (p.Rank.Length > 0) parts.Add(p.Rank);
                string state = StateWords(p.State);
                if (flying(p) is { } f) parts.Add("flying " + f);
                else if (p.HasBooked && booked(p) is { } b) parts.Add("booked " + b + (p.Location.Length > 0 ? $", at {p.Location}" : ""));
                else
                {
                    if (state.Length > 0) parts.Add(state);
                    if (p.Location.Length > 0 && !p.Flying) parts.Add("at " + p.Location);
                }
                if (p.LastActive.Length > 0) parts.Add("last active " + p.LastActive);
                return string.Join(", ", parts);
            })
            .ToList();
    }
}
