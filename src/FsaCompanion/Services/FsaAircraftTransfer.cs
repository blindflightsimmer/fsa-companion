using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>What moving an aircraft to an airport would take, as the website quotes it.</summary>
public sealed record FsaAircraftTransferQuote(string Icao, string City, int DistanceNm, double Hours, long StandardCost, long InstantCost)
{
    /// <summary>The page offers a standard transfer, with a price that could be read.</summary>
    public bool StandardOffered { get; init; } = true;
    /// <summary>The page offers an instant transfer right now, with a price that could be read.</summary>
    public bool InstantOffered { get; init; } = true;
}

/// <summary>
/// Moving one of the airline's aircraft: the crew centre's Transfer Aircraft page (status=aircraft_transfer&amp;id=N,
/// an airline admin page most BVI ranks have). Measured live 2026-11-29 on ZS-BVI (HKJK to FACT): step 1 posts the
/// destination ("ap_select" from the airline's airports, or "airport" typed; submit "transfer"); the answer quotes the
/// distance, the transfer time, the standard and the instant cost ("18.816v$" — the dot is a thousands separator) and
/// offers "instant_transfer" 0 (standard) or 2 (instant), with "airport" hidden and submit "confirm". Step 1 changes
/// nothing; step 2 does the transfer.
/// </summary>
public sealed partial class FsaWebsite
{
    public async Task<(FsaAircraftTransferQuote? quote, string? error)> QuoteAircraftTransferAsync(int vaId, int pilotId, int aircraftId, string icao, Func<Task<bool>> signIn)
    {
        string query = "status=aircraft_transfer&id=" + aircraftId.ToString(CultureInfo.InvariantCulture);
        var (page, error) = await GetPageAsync(vaId, pilotId, query, signIn).ConfigureAwait(false);   // also signs in
        if (page == null) return (null, error);
        if (!page.Contains("name=\"transfer\"", StringComparison.Ordinal) && !page.Contains("name='transfer'", StringComparison.Ordinal))
            return (null, FsaAircraftTransferParser.Problem(page) ?? "FS Airlines did not offer to transfer this aircraft (your rank may not allow it)");
        try
        {
            string html = await PostAsync(CrewUrl(vaId, pilotId, query), new Dictionary<string, string>
            {
                ["ap_select"] = "", ["airport"] = icao.ToUpperInvariant(), ["transfer"] = "transfer",
            }).ConfigureAwait(false);
            if (FsaAircraftTransferParser.Quote(html) is { } q) return (q, null);
            string words = FsaAircraftTransferParser.MainText(html);
            Log.Info("fsairlines", $"aircraft transfer {aircraftId} to {icao}: no quote: {words[..Math.Min(1200, words.Length)]}");
            return (null, FsaAircraftTransferParser.Problem(html) ?? "FS Airlines did not quote the transfer");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Log.Warn("fsairlines", $"aircraft transfer quote: {ex.Message}");
            return (null, "The FS Airlines website could not be reached");
        }
    }

    /// <summary>Step 2: the transfer itself, standard or instant. The answer's words are returned; whether the aircraft
    /// moved is checked by the caller against the fleet list.</summary>
    public async Task<(bool sent, string message)> ConfirmAircraftTransferAsync(int vaId, int pilotId, int aircraftId, string icao, bool instant, Func<Task<bool>> signIn)
    {
        string query = "status=aircraft_transfer&id=" + aircraftId.ToString(CultureInfo.InvariantCulture);
        try
        {
            string html = await PostAsync(CrewUrl(vaId, pilotId, query), new Dictionary<string, string>
            {
                ["instant_transfer"] = instant ? "2" : "0", ["airport"] = icao.ToUpperInvariant(), ["confirm"] = "transfer",
            }).ConfigureAwait(false);
            string words = FsaAircraftTransferParser.MainText(html);
            Log.Info("fsairlines", $"aircraft transfer {aircraftId} to {icao} ({(instant ? "instant" : "standard")}): {words[..Math.Min(300, words.Length)]}");
            return (true, words);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Log.Warn("fsairlines", $"aircraft transfer: {ex.Message}");
            // the request may have reached the website before the answer was lost: never invite a second payment
            return (false, "The FS Airlines website did not answer, so it is not known whether the transfer went through. Check the aircraft on the Fleet tab before trying again, so it is not paid for twice");
        }
    }
}

/// <summary>Pure: reading the Transfer Aircraft pages.</summary>
public static class FsaAircraftTransferParser
{
    /// <summary>"2217 nm" and "2.217 nm" (the website writes thousands with a dot in places) are both 2217.</summary>
    internal static int WholeNumber(string? text)
    {
        var m = Regex.Match(text ?? "", @"\d{1,3}(?:[.,]\d{3})+(?!\d)|\d+");
        return m.Success && int.TryParse(m.Value.Replace(".", "").Replace(",", ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;
    }

    public static FsaAircraftTransferQuote? Quote(string html)
    {
        // with no instant transfer on offer the page has no "Transfer type" box at all, only the standard cost and the
        // button (9V-SMS at KSFO, 2026-12-23, hours after its last flight): still a quote, for a standard transfer
        bool typeBox = html.Contains("instant_transfer", StringComparison.Ordinal);
        if (!typeBox && !Regex.IsMatch(html, @"name=['""]confirm['""]", RegexOptions.IgnoreCase)) return null;
        string? Cell(string label)
        {
            var m = Regex.Match(html, $@"<td>\s*{Regex.Escape(label)}\s*</td>\s*<td>(.*?)</(?:td|tr)>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            return m.Success ? WebUtility.HtmlDecode(Regex.Replace(m.Groups[1].Value, "<[^>]+>", "")).Trim() : null;
        }
        string icao = Cell("ICAO") ?? "";
        if (icao.Length < 3) return null;
        int nm = WholeNumber(Cell("Distance"));
        double hours = double.TryParse(Regex.Match(Cell("Transfer time") ?? "", @"[\d.]+").Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double h) ? h : 0;
        long standard = Money(Cell("Standard Cost")), instant = Money(Cell("Instant Transfer"));
        // which kinds the page offers NOW: its "Transfer type" box (0 standard, 2 instant). A kind not offered, or
        // whose price could not be read, is left out (a price that could not be read is never offered as free); the
        // quote stands while at least one is left, so no instant transfer today does not stop a standard one
        var box = Regex.Match(html, @"<select[^>]*name=['""]instant_transfer['""][^>]*>(.*?)</select>", RegexOptions.IgnoreCase | RegexOptions.Singleline).Groups[1].Value;
        bool Offers(string value) => box.Length == 0 || Regex.IsMatch(box, $@"value=['""]{value}['""]", RegexOptions.IgnoreCase);
        bool standardOk = standard > 0 && Offers("0"), instantOk = typeBox && instant > 0 && Offers("2");
        if (!standardOk && !instantOk) return null;
        return new FsaAircraftTransferQuote(icao, Cell("City") ?? "", nm, hours, standard, instant)
        { StandardOffered = standardOk, InstantOffered = instantOk };
    }

    /// <summary>
    /// A standard transfer's wait in words a pilot can plan with: "about 18 hours 24 minutes, around 07:35 UTC tomorrow"
    /// (the page gives decimal hours, "18.4 Hours"; the clock time is when it should be there, from now).
    /// </summary>
    public static string ArrivalWords(double hours, DateTime nowUtc)
    {
        if (hours <= 0) return "a few hours";
        int minutes = (int)Math.Round(hours * 60);
        var at = nowUtc.AddMinutes(minutes);
        int days = (at.Date - nowUtc.Date).Days;
        string day = days == 0 ? "today" : days == 1 ? "tomorrow" : $"on {at.ToString("dddd d MMMM", CultureInfo.InvariantCulture)}";
        return $"about {FsaOnTime.Span(minutes)}, around {at.ToString("HH:mm", CultureInfo.InvariantCulture)} UTC {day}";
    }

    /// <summary>"18.816v$" or "1,234,567 v$" as a whole number: the website separates thousands with dots. A minus
    /// before the number is kept ("-2.000.000v$", an airline in debt; the bank page prints them so): dropped, the
    /// repair dialog told a pilot an airline in debt had money for the repair.</summary>
    public static long Money(string? text)
    {
        var m = Regex.Match((text ?? "").Replace('−', '-'), @"(-\s*)?([\d.,]+)");
        string digits = Regex.Replace(m.Groups[2].Value, @"[.,]", "");
        if (!long.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v)) return 0;
        return m.Groups[1].Success ? -v : v;
    }

    /// <summary>The page's own message when it refuses (an error or notice box), or null.</summary>
    public static string? Problem(string html)
    {
        var m = Regex.Match(html, @"class=['""](?:error|errorMessage|alert|warning|notice)[^'""]*['""][^>]*>(.*?)</(?:div|p|span|td)>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (!m.Success) return null;
        string t = WebUtility.HtmlDecode(Regex.Replace(m.Groups[1].Value, "<[^>]+>", " ")).Trim();
        return t.Length > 0 ? Regex.Replace(t, @"\s+", " ") : null;
    }

    /// <summary>The page's main content as plain text (for the log and for showing a refusal).</summary>
    public static string MainText(string html)
    {
        int i = html.IndexOf("id=\"MainText\"", StringComparison.Ordinal);
        int j = html.IndexOf("<div class='linkarea'", StringComparison.Ordinal);
        if (i >= 0) i = html.IndexOf('>', i) + 1;
        string main = i > 0 ? html[i..(j > i ? j : html.Length)] : html;
        main = Regex.Replace(main, @"<script.*?</script>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        return Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(main, "<[^>]+>", " ")), @"\s+", " ").Trim();
    }
}
