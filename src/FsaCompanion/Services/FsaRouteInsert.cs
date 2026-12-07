using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>What the website's Insert Route form offers this pilot: the next flight number it suggests and the
/// aircraft types a route can be limited to (their FS Airlines type ids, the "acdb" ids the fleet carries).</summary>
public sealed record FsaRouteForm(string SuggestedNumber, IReadOnlyList<(int id, string label)> AircraftTypes);

/// <summary>A route to add to the airline's schedule. Times are UTC HHMM. <see cref="AircraftTypeId"/> null means
/// all aircraft (how nearly every BVI route is set up); <see cref="Price"/> null takes the website's standard price.
/// <see cref="PaxLimit"/> and <see cref="CargoLimitKg"/> are the form's Limit passengers and Limit cargo (kg): FS Airlines
/// books no more than that on the route, for every pilot; null is the form's "No limit".</summary>
public sealed record FsaNewRoute(string Number, string Dep, string Arr, int DepTime, int ArrTime, string Days,
    string Route, string Remarks, string TechnicalStops, int? AircraftTypeId, int SimRate, int? Price,
    int? PaxLimit = null, int? CargoLimitKg = null);

/// <summary>
/// Adding a route to the schedule: the crew centre's Insert Route form (status=route_insert), an airline admin page,
/// so a pilot without the right sees no form there and <see cref="GetRouteFormAsync"/> answers null. Measured live
/// 2026-11-28 (BVI3479 KBOS-CYHZ): step 1 posts the route; step 2 asks for a ticket price ("price", with the standard
/// price filled in and every step-1 value carried in hidden fields, submit "valider=Insert"); the answer is
/// "Flight added". The route then appears in the API's getRouteList.
/// </summary>
public sealed partial class FsaWebsite
{
    public async Task<(FsaRouteForm? form, string? error)> GetRouteFormAsync(int vaId, int pilotId, Func<Task<bool>> signIn)
    {
        var (html, error) = await GetPageAsync(vaId, pilotId, "status=route_insert", signIn).ConfigureAwait(false);
        if (html == null) return (null, error);
        // a page that is not the signed-in crew centre (a maintenance page, a login page quoted another way) says
        // nothing about permission: an error, not "cannot add routes", which the service keeps for the session
        if (!FsaWebsite.IsCrewCentrePage(html)) return (null, FsaWebsite.NotCrewCentre);
        return (FsaRouteInsertParser.ParseForm(html), null);
    }

    public async Task<(bool added, string message)> InsertRouteAsync(int vaId, int pilotId, FsaNewRoute r, Func<Task<bool>> signIn)
    {
        var (html, error) = await GetPageAsync(vaId, pilotId, "status=route_insert", signIn).ConfigureAwait(false);
        if (html == null) return (false, error ?? "The FS Airlines website could not be reached");
        if (!FsaWebsite.IsCrewCentrePage(html)) return (false, FsaWebsite.NotCrewCentre);
        if (FsaRouteInsertParser.ParseForm(html) == null) return (false, FsaRouteInsertParser.NoPermission);
        string url = CrewUrl(vaId, pilotId, "status=route_insert");
        bool step2Sent = false;
        try
        {
            string step1 = await PostPairsAsync(url, FsaRouteInsertParser.Step1Fields(r)).ConfigureAwait(false);
            if (FsaRouteInsertParser.Added(step1)) return (true, "Flight added");
            var price = FsaRouteInsertParser.PriceStep(step1);
            if (price == null)
            {
                string why = FsaCharterParser.MainText(step1);
                Log.Info("fsairlines", $"route insert refused at step 1: {why}");
                return (false, why.Length > 0 ? why : "FS Airlines did not add the route");
            }
            var fields = price.Value.fields;
            // step 2 carries every step-1 value back in hidden fields: a figure that did not come back as sent was not
            // taken, and the route would be added without it (measured 2026-12-07: the limits come back as sent)
            if (FsaRouteInsertParser.EchoMismatch(r, fields) is { } lost)
            {
                Log.Warn("fsairlines", $"route insert stopped before step 2: {lost} not taken");
                return (false, $"FS Airlines did not take the {lost}, so the route was not added.");
            }
            fields["price"] = (r.Price ?? price.Value.standardPrice).ToString(CultureInfo.InvariantCulture);
            fields["valider"] = "Insert";
            step2Sent = true;   // from here the route may be in the schedule whatever comes back
            string step2 = await PostPairsAsync(url, fields.ToList()).ConfigureAwait(false);
            if (FsaRouteInsertParser.Added(step2)) return (true, "Flight added");
            string text = FsaCharterParser.MainText(step2);
            Log.Info("fsairlines", $"route insert refused at step 2: {text}");
            return (false, text.Length > 0 ? text : FsaRouteInsertParser.MayHaveBeenAdded);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Log.Warn("fsairlines", $"route insert{(step2Sent ? " (step 2 sent, no answer)" : "")}: {ex.Message}");
            // the adding post went out and no answer came back: FS Airlines may have added the route all the same,
            // and trying again would add it twice
            return (false, step2Sent ? FsaRouteInsertParser.MayHaveBeenAdded : "The FS Airlines website could not be reached");
        }
    }

    /// <summary>A form post that may repeat a name ("aircraft[]"), which a dictionary cannot hold.</summary>
    private async Task<string> PostPairsAsync(string url, IEnumerable<KeyValuePair<string, string>> fields)
    {
        using var resp = await _http.PostAsync(url, new FormUrlEncodedContent(fields)).ConfigureAwait(false);
        return await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
    }
}

/// <summary>Pure: the Insert Route pages.</summary>
public static class FsaRouteInsertParser
{
    /// <summary>What <see cref="FsaWebsite.InsertRouteAsync"/> answers (with added false) when the adding post was sent
    /// and nothing said whether it worked: no answer in time, or an answer with no words. See <see cref="IsUncertain"/>.</summary>
    public const string MayHaveBeenAdded = "FS Airlines did not answer, so the route may have been added; check the schedule before trying again";

    /// <summary>The insert's message says the route MAY be in the schedule: the kept route list is no longer to be
    /// trusted (forget it, as after an added route), and the pilot should look before adding it again.</summary>
    public static bool IsUncertain(string? message) => message == MayHaveBeenAdded;

    public const string NoPermission = "Your FS Airlines account cannot add routes to this airline's schedule. Only the airline's managers can";

    /// <summary>The form, or null when the page has none (the pilot may not add routes).</summary>
    public static FsaRouteForm? ParseForm(string html)
    {
        var form = Regex.Match(html, @"<form[^>]*action=""[^""]*status=route_insert[^""]*""[^>]*>(.*?)</form>", RegexOptions.Singleline);
        if (!form.Success) return null;
        string body = form.Groups[1].Value;
        var number = Regex.Match(body, @"<input[^>]*name=""number""[^>]*>", RegexOptions.Singleline);
        if (!number.Success || !body.Contains("name=\"dep\"", StringComparison.Ordinal)) return null;
        string suggested = Regex.Match(number.Value, @"value=""([^""]*)""").Groups[1].Value;
        var types = new List<(int, string)>();
        // <input type='checkbox' name='aircraft[]' value='851'  > Airbus   A220-100<br>
        foreach (Match m in Regex.Matches(body, @"name='aircraft\[\]'\s+value='(\d+)'[^>]*>\s*([^<]+)"))
        {
            string label = Regex.Replace(WebUtility.HtmlDecode(m.Groups[2].Value), @"\s+", " ").Trim();
            if (label.Length > 0) types.Add((int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), label));
        }
        return new FsaRouteForm(WebUtility.HtmlDecode(suggested).Trim(), types);
    }

    /// <summary>Step 1, as the website's own form sends it (all fleets, no flight-count limit). A passenger or cargo
    /// limit is sent as the form does with its "No limit" box unticked: the value alone, without "limit_pax_ch"
    /// ("limit_cargo_ch"); no limit is the ticked box (read off the live form 2026-12-07).</summary>
    public static List<KeyValuePair<string, string>> Step1Fields(FsaNewRoute r)
    {
        string Hhmm(int t) => t.ToString("0000", CultureInfo.InvariantCulture);
        var f = new List<KeyValuePair<string, string>>
        {
            new("number", r.Number.Trim().ToUpperInvariant()),
            new("dep", r.Dep.Trim().ToUpperInvariant()),
            new("arr", r.Arr.Trim().ToUpperInvariant()),
            new("deptime", Hhmm(r.DepTime)),
            new("arrtime", Hhmm(r.ArrTime)),
        };
        string[] dayNames = { "days_mo", "days_tu", "days_we", "days_th", "days_fr", "days_sa", "days_su" };
        for (int d = 0; d < 7; d++)
            if (r.Days.Contains((char)('1' + d))) f.Add(new(dayNames[d], (d + 1).ToString(CultureInfo.InvariantCulture)));
        f.Add(new("route", r.Route.Trim()));
        f.Add(new("remarks", r.Remarks.Trim()));
        f.Add(new("technical_stop", r.TechnicalStops.Trim().ToUpperInvariant()));
        f.Add(new("aircraft[]", r.AircraftTypeId is int t ? t.ToString(CultureInfo.InvariantCulture) : "-1"));
        f.Add(new("ac_id", "0"));
        f.Add(new("fleets[]", "-1"));
        f.Add(new("simrate", r.SimRate.ToString(CultureInfo.InvariantCulture)));
        f.Add(new("flighttype", "0"));
        f.Add(new("limit_flights", "0"));
        if (r.PaxLimit is int pax) f.Add(new("limit_pax", pax.ToString(CultureInfo.InvariantCulture))); else f.Add(new("limit_pax_ch", "on"));
        if (r.CargoLimitKg is int cargo) f.Add(new("limit_cargo", cargo.ToString(CultureInfo.InvariantCulture))); else f.Add(new("limit_cargo_ch", "on"));
        f.Add(new("valider", "Insert Route"));
        return f;
    }

    /// <summary>Step 2 (the ticket price): every field the page carries, and the standard price it fills in.</summary>
    public static (Dictionary<string, string> fields, int standardPrice)? PriceStep(string html)
    {
        var price = Regex.Match(html, @"<input[^>]*name=""price""[^>]*>");
        if (!price.Success) return null;
        int.TryParse(Regex.Match(price.Value, @"value=""(\d+)""").Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int standard);
        var fields = new Dictionary<string, string>();
        foreach (Match m in Regex.Matches(html, @"<input[^>]*type=""hidden""[^>]*>"))
        {
            string name = Regex.Match(m.Value, @"name=""([^""]*)""").Groups[1].Value;
            if (name.Length > 0) fields[name] = WebUtility.HtmlDecode(Regex.Match(m.Value, @"value=""([^""]*)""").Groups[1].Value);
        }
        return fields.ContainsKey("dep") ? (fields, standard) : null;
    }

    /// <summary>What step 2's hidden fields did not carry back as sent ("passenger limit"), or null. Only figures
    /// that were sent are checked: an absent field says nothing (a page that does not echo it).</summary>
    public static string? EchoMismatch(FsaNewRoute r, IReadOnlyDictionary<string, string> echoed)
    {
        bool Lost(string key, int sent) => echoed.TryGetValue(key, out var v) && v.Trim() != sent.ToString(CultureInfo.InvariantCulture);
        var lost = new List<string>();
        if (r.PaxLimit is int pax && (Lost("limit_pax", pax) || !echoed.ContainsKey("limit_pax"))) lost.Add("passenger limit");
        if (r.CargoLimitKg is int cargo && (Lost("limit_cargo", cargo) || !echoed.ContainsKey("limit_cargo"))) lost.Add("cargo limit");
        return lost.Count == 0 ? null : string.Join(" and ", lost);
    }

    public static bool Added(string html) =>
        Regex.IsMatch(FsaCharterParser.MainText(html), @"\bFlight added\b", RegexOptions.IgnoreCase);
}
