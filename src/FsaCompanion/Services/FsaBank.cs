using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace FsaCompanion.Services;

/// <summary>One line of the airline's bank: Finances, Transactions (UTC, like the flight reports).</summary>
public sealed record FsaTransaction(DateTime WhenUtc, string Fleet, string Use, double Amount);

/// <summary>
/// The airline's bank, read from the crew centre's Finances, Transactions page (status=finances_tran, 30 rows a page,
/// newest first, "continue" adds first=30, 60…). Measured 2026-11-28: its times are UTC (the 00:10 Nov 23 flight
/// revenue is the report stamped 00:10 UTC), amounts use a full stop for thousands ("1.222.250v$"), and this week's
/// "Flight revenue" rows add up to exactly the flight reports' income (64,893,900 v$ both). Probably a manager's
/// page: a pilot who cannot open it is told so in the bank section.
/// </summary>
public sealed partial class FsaWebsite
{
    /// <summary>The page opened but has no transactions: FS Airlines does not show this pilot the finances.</summary>
    public const string FinancesClosed = "FS Airlines does not show the airline's finances to your account. Your rank in the airline may not allow it; a manager can check";

    /// <summary>Every transaction back to <paramref name="sinceUtc"/>, or null when the page cannot be read (or
    /// this pilot may not see the airline's finances).</summary>
    public async Task<(List<FsaTransaction>? transactions, string? error)> GetTransactionsAsync(int vaId, int pilotId, DateTime sinceUtc, Func<Task<bool>> signIn)
    {
        var all = new List<FsaTransaction>();
        DateTime? last = null;
        for (int page = 0; page < 40; page++)
        {
            string query = "status=finances_tran" + (page > 0 ? $"&first={(page * 30).ToString(CultureInfo.InvariantCulture)}&fleet_id=0" : "");
            var (html, error) = await GetPageAsync(vaId, pilotId, query, signIn).ConfigureAwait(false);
            if (html == null) return (null, error);
            var (rows, more) = FsaBankParser.ParsePage(html);
            if (page == 0 && rows == null) return (null, IsCrewCentrePage(html) ? FinancesClosed : NotCrewCentre);
            if (rows == null || rows.Count == 0) break;
            foreach (var r in rows)
            {
                var when = FsaBankParser.WithYear(r.month, r.day, r.hour, r.minute, last ?? DateTime.UtcNow.AddDays(1));
                last = when;
                all.Add(new FsaTransaction(when, r.fleet, r.use, r.amount));
            }
            if (!more || last < sinceUtc) break;
        }
        return (all, null);
    }
}

/// <summary>Pure: the Transactions page, and what it adds up to over a period.</summary>
public static class FsaBankParser
{
    /// <summary>The page's rows (null when the page has no transactions table at all) and whether "continue" offers more.</summary>
    public static (List<(int month, int day, int hour, int minute, string fleet, string use, double amount)>? rows, bool more) ParsePage(string html)
    {
        if (!Regex.IsMatch(html, @"<th[^>]*>\s*Use\s*<th[^>]*>\s*Amount", RegexOptions.IgnoreCase)
            && !html.Contains("Flight revenue", StringComparison.Ordinal)
            && !Regex.IsMatch(html, @"Date\s*</?t[hd][^>]*>\s*<t[hd][^>]*>\s*Fleet", RegexOptions.IgnoreCase))
            return (null, false);
        var rows = new List<(int, int, int, int, string, string, double)>();
        foreach (Match row in Regex.Matches(html, @"<tr[^>]*>(.*?)</tr>", RegexOptions.Singleline))
        {
            // <td class="td2" >Nov 28, 03:59<td ...>Canada domestics<td ...>Flight revenue<td ... align="right">631.425v$<td ...><a …receipt…>
            var cells = Regex.Split(row.Groups[1].Value, @"<td[^>]*>").Skip(1).Select(Clean).ToList();
            if (cells.Count < 4) continue;
            var date = Regex.Match(cells[0], @"^([A-Z][a-z]{2}) (\d{1,2}), (\d{1,2}):(\d{2})$");
            if (!date.Success || !TryAmount(cells[3], out double amount)) continue;
            int month = DateTime.ParseExact(date.Groups[1].Value, "MMM", CultureInfo.InvariantCulture).Month;
            rows.Add((month, int.Parse(date.Groups[2].Value, CultureInfo.InvariantCulture), int.Parse(date.Groups[3].Value, CultureInfo.InvariantCulture),
                int.Parse(date.Groups[4].Value, CultureInfo.InvariantCulture), cells[1], cells[2], amount));
        }
        bool more = Regex.IsMatch(html, @"status=finances_tran&(?:amp;)?first=\d+[^>]*>[^<]*continue", RegexOptions.IgnoreCase);
        return (rows, more);
    }

    /// <summary>"631.425v$", "-10.760v$", "1.222.250 v$" → the amount.</summary>
    public static bool TryAmount(string text, out double amount)
    {
        string t = text.Replace("v$", "").Replace(" ", "").Replace("−", "-").Replace(".", "").Replace(",", "");
        return double.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out amount) && Regex.IsMatch(text, @"\d");
    }

    /// <summary>The page gives no year: the newest date not after <paramref name="notAfter"/> (the row above it,
    /// or tomorrow for the first row), so a list running back past New Year steps into the year before.</summary>
    public static DateTime WithYear(int month, int day, int hour, int minute, DateTime notAfter)
    {
        for (int year = notAfter.Year; year > notAfter.Year - 3; year--)
        {
            if (day > DateTime.DaysInMonth(year, month)) continue;   // Feb 29
            var d = new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Utc);
            if (d <= notAfter) return d;
        }
        return new DateTime(notAfter.Year - 1, month, Math.Min(day, 28), hour, minute, 0, DateTimeKind.Utc);
    }

    /// <summary>The bank over a period: the net change first (gained or lost), money in and out, then each kind of
    /// transaction, biggest first.</summary>
    public static List<string> Summary(IReadOnlyList<FsaTransaction> all, DateTime from, DateTime to, string airline, string periodName)
    {
        var tx = all.Where(t => t.WhenUtc >= from && t.WhenUtc < to).ToList();
        if (tx.Count == 0) return new List<string> { $"No money in or out of the bank {periodName}." };
        double net = tx.Sum(t => t.Amount);
        var lines = new List<string>
        {
            net > 0 ? Inv($"{airline} gained {net:N0} v$ {periodName}.")
            : net < 0 ? Inv($"{airline} lost {-net:N0} v$ {periodName}.")
            : $"{airline} broke even {periodName}.",
            Inv($"Money in: {tx.Where(t => t.Amount > 0).Sum(t => t.Amount):N0} v$"),
            Inv($"Money out: {-tx.Where(t => t.Amount < 0).Sum(t => t.Amount):N0} v$"),
        };
        foreach (var g in tx.GroupBy(t => Kind(t.Use)).OrderByDescending(g => Math.Abs(g.Sum(t => t.Amount))))
        {
            double sum = g.Sum(t => t.Amount);
            lines.Add(Inv($"{g.Key}: {(sum >= 0 ? "plus" : "minus")} {Math.Abs(sum):N0} v$") + (g.Count() > 1 ? $", {g.Count()} times" : ""));
        }
        return lines;
    }

    /// <summary>
    /// What kind of transaction a line is, so one kind adds up on one row: a parking charge names its airport,
    /// aircraft and dates ("Aircraft Parking RJTT Tokyo - EP-GCF (2026-10-05/2026-10-06)" is "Aircraft Parking"),
    /// and the website spells undelivered packages two ways.
    /// </summary>
    public static string Kind(string use)
    {
        string k = Regex.Replace(use, @"\s*\(.*$", "");          // (dates)
        k = Regex.Replace(k, @"\s+-\s+.*$", "");                  // - registration
        var words = k.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        int code = words.Count < 2 ? -1 : words.FindIndex(1, w => Regex.IsMatch(w, @"^[A-Z0-9]{3,4}$") && w.Any(char.IsLetter));
        if (code > 0) words = words.Take(code).ToList();          // RJTT Tokyo
        k = string.Join(' ', words);
        if (k.StartsWith("Packages not delivered", StringComparison.OrdinalIgnoreCase)) k = "Package not delivered";
        return k.Length > 0 ? k : use;
    }

    private static string Clean(string html) =>
        Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(html, @"</t[dr]>", ""), "<[^>]+>", " ")), @"\s+", " ").Trim();

    private static string Inv(FormattableString s) => FormattableString.Invariant(s);
}
