using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>
/// The FS Airlines client paints its pilot box (name, rank, location, budget) once, when it signs in, and never
/// again: a transfer or a cancelling fine made since (on the website or in FSA Companion) leaves it showing the old
/// airport and the old budget. The Pilot list mirrors that box, so its Location and Budget lines are replaced with
/// what FS Airlines says now, naming the client's figure when it differs so the two windows do not contradict each
/// other unexplained.
/// </summary>
public static class FsaPilotBox
{
    public static List<string> Correct(IReadOnlyList<string> clientLines, string? location, double? budget)
    {
        var lines = new List<string>(clientLines.Count);
        foreach (var line in clientLines)
        {
            if (location is { Length: > 0 } loc && Value(line, "Location") is { } shown)
            {
                bool same = shown.StartsWith(loc, StringComparison.OrdinalIgnoreCase);
                lines.Add(same ? line : $"Location: {loc} (the client still shows {shown}, from when it signed in)");
            }
            else if (budget is { } b && Value(line, "Budget") is { } shownBudget)
            {
                string now = string.Format(CultureInfo.InvariantCulture, "{0:N0} v$", b);
                bool same = Digits(shownBudget) == Digits(now);
                lines.Add(same ? line : $"Budget: {now} (the client still shows {shownBudget}, from when it signed in)");
            }
            else lines.Add(line);
        }
        return lines;
    }

    /// <summary>After a filed flight the website can still have the departure airport for a moment, while the app
    /// already knows the destination (<see cref="FsaPilotLocation"/>): the website is not followed for this long.</summary>
    public static readonly TimeSpan AfterReportQuiet = TimeSpan.FromMinutes(2);

    /// <summary>The airport the app should move the pilot to because the website has them there (a transfer made on the
    /// website), else null.</summary>
    public static string? AdoptLocation(string? appLocation, string? websiteLocation, TimeSpan sinceReport)
    {
        if (appLocation == null || websiteLocation is not { Length: 4 } web) return null;
        if (sinceReport < AfterReportQuiet) return null;
        return string.Equals(appLocation, web, StringComparison.OrdinalIgnoreCase) ? null : web.ToUpperInvariant();
    }

    /// <summary>
    /// The budget to show: the newer of the last getPilotData answer and this session's fresh sign-in, and only
    /// when it is newer than the last thing that changed the budget (a booking, a cancelling fine, a move, a filed
    /// flight); null otherwise, and the client's line is left as it is.
    /// </summary>
    public static double? ChooseBudget((double budget, DateTime at)? kept, (double budget, DateTime at)? signIn, DateTime changedAt)
    {
        var newest = kept is { } k && (signIn is not { } s0 || k.at >= s0.at) ? kept : signIn;
        return newest is { } n && n.at >= changedAt ? n.budget : null;
    }

    /// <summary>The text after "Label:" on a line that starts with that label, else null.</summary>
    private static string? Value(string line, string label) =>
        line.StartsWith(label + ":", StringComparison.OrdinalIgnoreCase) ? line[(label.Length + 1)..].Trim() : null;

    private static string Digits(string s) => new(s.TakeWhile(c => c != '.').Where(char.IsDigit).ToArray());
}
