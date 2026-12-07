using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>One place that can do the work: another airline's (or this airline's) maintenance centre at the
/// aircraft's airport, or FS Airlines' own service (<see cref="Id"/> 0, always offered, at the standard cost).</summary>
public sealed record FsaRepairCentre(int Id, string Airline, string Description, long Cost, int Working, int Waiting)
{
    public bool IsFsa => Id == 0;
    public string Line => FormattableString.Invariant($"{(IsFsa ? "FS Airlines' own maintenance service" : $"{Description}, {Airline}")}: {Cost:N0} v$")
                          + (Working + Waiting > 0 ? FormattableString.Invariant($", {Working} being worked on, {Waiting} waiting") : "");
}

/// <summary>What the website's Repair aircraft page says about one aircraft.</summary>
/// <param name="Needs">"B-Check (3 Days)": the work and how long the aircraft is out of service.</param>
public sealed record FsaRepairQuote(string Aircraft, string Location, double ConditionPercent, string Needs, long StandardCost, long Balance,
    IReadOnlyList<FsaRepairCentre> Centres)
{
    /// <summary>The cheapest open centre (FS Airlines' own service when nothing is cheaper).</summary>
    public FsaRepairCentre? Cheapest => Centres.Where(c => c.Cost > 0).OrderBy(c => c.Cost).ThenBy(c => c.Working + c.Waiting).FirstOrDefault();
}

/// <summary>
/// Repairing one of the airline's aircraft: the crew centre's Repair aircraft page (status=aircraft_maintenance&amp;id=N,
/// under an aircraft's Management Options). Read 2026-11-30: no form — a summary table (Aircraft, Location, Fleet,
/// Balance, Status "93.8 %", Aircraft needs "B-Check (3 Days)", Standard Cost "424,710 v$") and a table of the
/// maintenance centres at the aircraft's airport, each with its price and a link
/// "...status=aircraft_maintenance&amp;id=N&amp;confirm=CENTRE" (0 = FS Airlines' own service). Following that link is the
/// repair. A pilot whose rank does not manage aircraft gets no such tables, which is how the offer is withheld.
/// </summary>
public sealed partial class FsaWebsite
{
    public async Task<(FsaRepairQuote? quote, string? error)> GetRepairQuoteAsync(int vaId, int pilotId, int aircraftId, Func<Task<bool>> signIn)
    {
        var (page, error) = await GetPageAsync(vaId, pilotId, "status=aircraft_maintenance&id=" + aircraftId.ToString(CultureInfo.InvariantCulture), signIn).ConfigureAwait(false);
        if (page == null) return (null, error);
        if (FsaAircraftRepairParser.Quote(page, aircraftId) is { } q) return (q, null);
        // not the crew centre at all: "could not be reached", which the service never takes for a refusal
        if (!FsaWebsite.IsCrewCentrePage(page)) return (null, FsaWebsite.NotCrewCentre);
        // the page without its tables: what it says instead (an aircraft already in maintenance, or no right to repair)
        string words = FsaAircraftTransferParser.MainText(page);
        return (null, FsaAircraftTransferParser.Problem(page)
                      ?? (words.Length is > 0 and <= 200 ? "FS Airlines did not offer to repair this aircraft. It said: " + words
                          : "FS Airlines did not offer to repair this aircraft (your rank may not allow it, or it is already in maintenance)"));
    }

    /// <summary>The repair itself, at one of the quote's centres. The answer's words are returned; the caller reads
    /// the page again to see what changed.</summary>
    public async Task<(bool sent, string message)> RepairAircraftAsync(int vaId, int pilotId, int aircraftId, int centreId, Func<Task<bool>> signIn)
    {
        string query = FormattableString.Invariant($"status=aircraft_maintenance&id={aircraftId}&confirm={centreId}");
        var (page, error) = await GetPageAsync(vaId, pilotId, query, signIn).ConfigureAwait(false);
        if (page == null)
            return (false, "The FS Airlines website did not answer, so it is not known whether the repair went through. Check the aircraft on the Fleet tab before trying again, so it is not paid for twice"
                           + (error != null ? $" ({error})" : ""));
        string words = FsaAircraftTransferParser.MainText(page);
        Log.Info("fsairlines", $"aircraft repair {aircraftId} at centre {centreId}: {words[..Math.Min(400, words.Length)]}");
        return (true, words);
    }
}

/// <summary>Pure: reading the Repair aircraft page.</summary>
public static class FsaAircraftRepairParser
{
    public static FsaRepairQuote? Quote(string html, int aircraftId)
    {
        string? Cell(string label)
        {
            // the page's cells are not closed ("<tr><td>Status<td>93.8 %</td></tr>"): a value ends at the next tag
            var m = Regex.Match(html, $@"<td>\s*{Regex.Escape(label)}\s*(?:</td>\s*)?<td[^>]*>(.*?)(?=</td>|</tr>|<tr|<td)", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            return m.Success ? Clean(m.Groups[1].Value) : null;
        }
        string? needs = Cell("Aircraft needs");
        long standard = FsaAircraftTransferParser.Money(Cell("Standard Cost"));
        if (needs == null || standard <= 0) return null;   // not the repair page (no rights), or nothing to quote
        double condition = double.TryParse(Regex.Match(Cell("Status") ?? "", @"[\d.]+").Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double c) ? c : -1;

        var centres = new List<FsaRepairCentre>();
        string idText = aircraftId.ToString(CultureInfo.InvariantCulture);
        foreach (Match row in Regex.Matches(html, @"<tr>(?:(?!<tr>).)*?confirm=(\d+)(?:(?!<tr>).)*?</tr>", RegexOptions.IgnoreCase | RegexOptions.Singleline))
        {
            if (!row.Value.Contains("status=aircraft_maintenance", StringComparison.OrdinalIgnoreCase) || !row.Value.Contains("id=" + idText, StringComparison.Ordinal)) continue;
            var cells = Regex.Split(row.Value, @"<t[dh][^>]*>", RegexOptions.IgnoreCase).Skip(1).Select(Clean).ToList();
            // Airline | Description | Size | Costs | Working | Waiting | Select
            if (cells.Count < 6) continue;
            long cost = FsaAircraftTransferParser.Money(cells[3]);
            if (cost <= 0) continue;   // a price that could not be read is never offered
            int Num(string t) => int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0;
            centres.Add(new FsaRepairCentre(int.Parse(row.Groups[1].Value, CultureInfo.InvariantCulture), cells[0], cells[1], cost, Num(cells[4]), Num(cells[5])));
        }
        if (centres.Count == 0) return null;
        return new FsaRepairQuote(Cell("Aircraft") ?? "", Cell("Location") ?? "", condition, needs, standard,
            FsaAircraftTransferParser.Money(Cell("Balance")), centres);
    }

    private static string Clean(string html) =>
        Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " ")), @"\s+", " ").Trim();

    /// <summary>"B-Check (3 Days)" as "a B-Check, 3 days out of service".</summary>
    public static string NeedsSpoken(string needs)
    {
        var m = Regex.Match(needs, @"^(.*?)\s*\((\d+)\s*Days?\)\s*$", RegexOptions.IgnoreCase);
        if (!m.Success) return needs;
        int days = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        return $"{m.Groups[1].Value.Trim()}, {days} {(days == 1 ? "day" : "days")} out of service";
    }
}
