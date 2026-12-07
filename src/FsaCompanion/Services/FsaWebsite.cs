using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>One section of the flight briefing ("Route"): its lines, each one fact.</summary>
public sealed record FsaBriefingSection(string Heading, IReadOnlyList<string> Lines);

public sealed record FsaBriefing(IReadOnlyList<FsaBriefingSection> Sections, string? SimBriefUrl);

/// <summary>
/// The pieces of FS Airlines' crew centre that the API does not cover, READ ONLY. Signing in is the website's own
/// login form (POST /en/login_refresh with login_set/status/valider/name/pw, measured 2026-11-27); the crew centre is
/// /crewcenter/index.php?status=&lt;page&gt;&amp;status2=logged&amp;va=&lt;va&gt;&amp;p=&lt;pilot&gt;. Its Book Flight page shows the
/// booked or in-progress flight's BRIEFING (estimated fuel, passengers by class, weights, destination frequencies
/// and runways) — while there is a flight; with none it shows the booking form instead and there is no briefing.
/// The password is never logged.
/// </summary>
public sealed partial class FsaWebsite
{
    private const string Base = "https://www.fsairlines.net";

    /// <summary>What a page that is not the signed-in crew centre is reported as. It contains "could not be reached"
    /// on purpose: no caller takes that for a refusal (no permission, no repair) that is kept for the session.</summary>
    public const string NotCrewCentre = "The FS Airlines website could not be reached properly: it did not show its crew centre. Try again later";

    /// <summary>A signed-in crew centre page: every one carries the Logout link (all captured pages do); a
    /// maintenance or error page, or a login page, does not.</summary>
    public static bool IsCrewCentrePage(string html) => html.Contains("logout", StringComparison.OrdinalIgnoreCase);
    private readonly CookieContainer _cookies = new();
    private readonly HttpClient _http;
    private bool _signedIn;

    public FsaWebsite()
    {
        _http = new HttpClient(new HttpClientHandler { CookieContainer = _cookies, AllowAutoRedirect = true }) { Timeout = TimeSpan.FromSeconds(25) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("FSACompanion");
    }

    public void SignOut() { _signedIn = false; }

    /// <summary>Why the last sign-in failed, worded for the pilot: refused, unreachable, or no password to send.</summary>
    public string SignInFailure { get; private set; } = RefusedText;

    private const string RefusedText = "FS Airlines did not accept the username or password";
    private const string UnreachableText = "The FS Airlines website could not be reached";
    private const string NotAnsweringText = "The FS Airlines website could not be reached properly: it is not answering as expected. Try again later";
    private const string NoPasswordText = "There is no FS Airlines password to sign in with: the saved one could not be read, so enter it again in Settings";

    public async Task<bool> SignInAsync(string user, string password)
    {
        if (string.IsNullOrEmpty(password))
        {
            // an empty password is never sent: the saved one could not be decrypted (or none was entered)
            _signedIn = false;
            SignInFailure = NoPasswordText;
            Log.Warn("fsairlines", "website sign-in: no password");
            return false;
        }
        try
        {
            await _http.GetAsync(Base + "/en/login").ConfigureAwait(false);
            var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["login_set"] = "1", ["status"] = "login", ["valider"] = "1", ["name"] = user, ["pw"] = password,
            });
            using var r = await _http.PostAsync(Base + "/en/login_refresh", form).ConfigureAwait(false);
            string html = await r.Content.ReadAsStringAsync().ConfigureAwait(false);
            var answer = ClassifySignIn(r.IsSuccessStatusCode, html);
            _signedIn = answer == SignInAnswer.SignedIn;
            Log.Info("fsairlines", $"website sign-in: {(_signedIn ? "ok" : answer == SignInAnswer.Refused ? "refused" : $"not answering properly (HTTP {(int)r.StatusCode})")}");
            // only the login form coming back (or the site's own words) is a refusal: a maintenance or error page
            // says nothing about the username or password
            SignInFailure = answer == SignInAnswer.NotAnswering ? NotAnsweringText : RefusedText;
            return _signedIn;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Log.Warn("fsairlines", $"website sign-in failed: {ex.Message}");
            SignInFailure = UnreachableText;
            return false;
        }
    }

    internal enum SignInAnswer { SignedIn, Refused, NotAnswering }

    /// <summary>Pure: what the answer to the login post means. Signed in: the crew centre (its Logout link).
    /// Refused: the login form again (its password box) or the site saying the login is wrong. Anything else (an
    /// error status, a maintenance page, an empty page) is the website not answering properly.</summary>
    internal static SignInAnswer ClassifySignIn(bool httpOk, string html)
    {
        if (httpOk && IsCrewCentrePage(html)) return SignInAnswer.SignedIn;
        if (!httpOk) return SignInAnswer.NotAnswering;
        bool loginForm = Regex.IsMatch(html, @"name\s*=\s*[""']?pw\b", RegexOptions.IgnoreCase);
        bool saysWrong = Regex.IsMatch(html, @"\b(wrong|invalid|incorrect|unknown)\b[^<]{0,40}\b(password|username|user|login)\b|\blogin\s+failed\b", RegexOptions.IgnoreCase);
        return loginForm || saysWrong ? SignInAnswer.Refused : SignInAnswer.NotAnswering;
    }

    /// <summary>Every crew-centre page read (pilot id asked for, query, page): its menu says whether there are
    /// unread messages (FsaMessages), at no cost. Raised on the thread that read it.</summary>
    public event Action<int, string, string>? PageRead;

    /// <summary>The Messages page: every message, newest first. Opening it marks the unread ones read on the site.</summary>
    public Task<(string? html, string? error)> GetMessagesPageAsync(int vaId, int pilotId, Func<Task<bool>> signIn) =>
        GetPageAsync(vaId, pilotId, "status=messages", signIn);

    private async Task<(string? html, string? error)> GetPageAsync(int vaId, int pilotId, string query, Func<Task<bool>> signIn)
    {
        var (html, error) = await GetSignedInAsync(CrewUrl(vaId, pilotId, query), signIn).ConfigureAwait(false);
        if (html != null)
            try { PageRead?.Invoke(pilotId, query, html); }
            catch (Exception ex) { Log.Warn("fsairlines", $"page read hook: {ex.Message}"); }
        return (html, error);
    }

    /// <summary>A signed-in GET: signs in when needed, and once more when the answer is the login form (the session
    /// expired).</summary>
    private async Task<(string? html, string? error)> GetSignedInAsync(string url, Func<Task<bool>> signIn)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (!_signedIn && !await signIn().ConfigureAwait(false)) return (null, SignInFailure);
            try
            {
                string html = await _http.GetStringAsync(url).ConfigureAwait(false);
                if (html.Contains("name=\"pw\"", StringComparison.Ordinal) && !html.Contains("logout", StringComparison.OrdinalIgnoreCase))
                {
                    _signedIn = false;
                    continue;
                }
                return (html, null);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                Log.Warn("fsairlines", $"website page: {ex.Message}");
                return (null, "The FS Airlines website could not be reached");
            }
        }
        return (null, "The FS Airlines website kept asking to sign in");
    }

    /// <summary>The airline's crew-centre page ("Last 5 flights", the pilots and where they are). A website page
    /// with the pilot's own sign-in, not an API call.</summary>
    public Task<(string? html, string? error)> GetAirlinePageAsync(int vaId, int pilotId, Func<Task<bool>> signIn) =>
        GetPageAsync(vaId, pilotId, "status=va", signIn);

    /// <summary>A pilot's profile page (crew centre, signed in): where they are and their booked flight, if any.
    /// A website page, not an API call.</summary>
    public Task<(string? html, string? error)> GetProfilePageAsync(int vaId, int profilePilotId, Func<Task<bool>> signIn) =>
        GetPageAsync(vaId, profilePilotId, "status=profile", signIn);

    /// <summary>Every FS Airlines aircraft type (the crew centre's type database, one page, ~1,100 rows).</summary>
    public async Task<List<FsaAircraftType>?> GetAircraftTypesAsync(int vaId, int pilotId, Func<Task<bool>> signIn)
    {
        var (html, _) = await GetPageAsync(vaId, pilotId, "status=db_ac_types", signIn).ConfigureAwait(false);
        return html == null ? null : FsaTypeParser.ParseList(html);
    }

    /// <summary>One type's specifications ("Max Take Off Weight: 280000 kg"), as lines.</summary>
    public async Task<(List<string>? lines, string? error)> GetTypeSpecsAsync(int vaId, int pilotId, int typeId, Func<Task<bool>> signIn)
    {
        var (html, error) = await GetPageAsync(vaId, pilotId, $"status=aircraft_info_n&id={typeId.ToString(CultureInfo.InvariantCulture)}", signIn).ConfigureAwait(false);
        return html == null ? (null, error) : (FsaTypeParser.ParseSpecs(html), null);
    }

    /// <summary>
    /// The seats an aircraft has NOW (its Detailed info page's Configurations box, which the page loads by itself
    /// from <c>aircraft_config.php</c>): economy, business, first. Null when it cannot be read.
    /// </summary>
    public async Task<(int Economy, int Business, int First)?> GetAircraftSeatsAsync(int vaId, int pilotId, int aircraftId, Func<Task<bool>> signIn)
    {
        // the same expired-session retry as every crew-centre page (the box is not a page with a menu, so no PageRead)
        string url = $"{Base}/crewcenter/aircraft_config.php?id={aircraftId.ToString(CultureInfo.InvariantCulture)}&p={pilotId.ToString(CultureInfo.InvariantCulture)}&va={vaId.ToString(CultureInfo.InvariantCulture)}";
        var (html, _) = await GetSignedInAsync(url, signIn).ConfigureAwait(false);
        return html == null ? null : ParseAircraftSeats(html);
    }

    /// <summary>The box's own figures for the layout in use (<c>AircraftConfigCheck.economy = 376;</c>); pure.</summary>
    public static (int Economy, int Business, int First)? ParseAircraftSeats(string html)
    {
        int? Of(string name) => Regex.Match(html, @"AircraftConfigCheck\." + name + @"\s*=\s*(\d+)") is { Success: true } m ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
        return Of("economy") is int e && Of("business") is int b && Of("first") is int f ? (e, b, f) : null;
    }

    // ---------------- packages (the crew centre's Packages page; listing with pay, and loading, are not in the API) ----------------

    /// <summary>
    /// The Packages page at the pilot's airport: the aircraft it can load (free payload, largest package) and the
    /// packages, filtered to <paramref name="toIcao"/> when given (its own search form, posted with its defaults)
    /// and to packages no bigger than <paramref name="maxSizeKg"/>.
    /// </summary>
    public async Task<(FsaPackagePage? page, string? error)> GetPackagesAsync(int vaId, int pilotId, string? toIcao, int maxSizeKg, Func<Task<bool>> signIn)
    {
        var (html, error) = await GetPageAsync(vaId, pilotId, "status=va_packages", signIn).ConfigureAwait(false);
        if (html == null) return (null, error);
        if (!string.IsNullOrEmpty(toIcao))
        {
            var fields = FsaPackageParser.SearchDefaults(html);
            fields["to_ap"] = toIcao.ToUpperInvariant();
            fields["to_dist"] = "0";
            fields["size_min"] = "0";
            fields["size_max"] = maxSizeKg > 0 ? maxSizeKg.ToString(CultureInfo.InvariantCulture) : "100000";
            fields["search"] = "Search";
            try { html = await PostAsync(CrewUrl(vaId, pilotId, "status=va_packages"), fields).ConfigureAwait(false); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return (null, "The FS Airlines website could not be reached"); }
        }
        return (FsaPackageParser.Parse(html), null);
    }

    /// <summary>Releases (unloads) packages from an aircraft: the page's action "release" with the packages ticked.</summary>
    public Task<(bool ok, string message)> ReleasePackagesAsync(int vaId, int pilotId, IEnumerable<long> packageIds, Func<Task<bool>> signIn) =>
        LoadPackagesAsync(vaId, pilotId, "release", packageIds, signIn);

    /// <summary>Loads packages onto an aircraft, exactly as the page's "Load Selected" does (action "a_&lt;aircraft&gt;";
    /// action "release" unloads them).</summary>
    public async Task<(bool ok, string message)> LoadPackagesAsync(int vaId, int pilotId, string action, IEnumerable<long> packageIds, Func<Task<bool>> signIn)
    {
        var (_, error) = await GetPageAsync(vaId, pilotId, "status=va_packages", signIn).ConfigureAwait(false);
        if (error != null) return (false, error);
        var fields = new List<KeyValuePair<string, string>> { new("action", action) };
        fields.AddRange(packageIds.Select(id => new KeyValuePair<string, string>("packages[]", id.ToString(CultureInfo.InvariantCulture))));
        fields.Add(new("load_packages", "Load Selected"));
        try
        {
            using var r = await _http.PostAsync(CrewUrl(vaId, pilotId, "status=va_packages"), new FormUrlEncodedContent(fields)).ConfigureAwait(false);
            string html = await r.Content.ReadAsStringAsync().ConfigureAwait(false);
            return (r.IsSuccessStatusCode, FsaCharterParser.MainText(html));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return (false, "The FS Airlines website could not be reached");
        }
    }

    // ---------------- charters (the crew centre's "Book Charter Flight" wizard; not in the API) ----------------

    /// <summary>The charter wizard's step 1: the departure and the aircraft offered there (radio "ac").</summary>
    public async Task<(string? departure, List<FsaCharterAircraft>? aircraft, string? error)> GetCharterAircraftAsync(int vaId, int pilotId, Func<Task<bool>> signIn)
    {
        var (html, error) = await GetPageAsync(vaId, pilotId, "status=book_charter", signIn).ConfigureAwait(false);
        if (html == null) return (null, null, error);
        var (dep, list, message) = FsaCharterParser.ParseStep1(html);
        return (dep, list, list.Count == 0 ? message ?? "No aircraft can be chartered from your airport" : null);
    }

    /// <summary>
    /// Books a charter: step 1 (the aircraft), step 2 (destination and the optional passenger/cargo limits — the
    /// "no limit" box ticked means no limit, measured 2026-11-27). What step 2 answers decides the result: a
    /// briefing means booked; another form is a confirmation the pilot must see (returned as
    /// <see cref="FsaCharterResult.Confirm"/>, submitted only by <see cref="ConfirmCharterAsync"/>); anything else is
    /// the page's own message.
    /// </summary>
    public async Task<FsaCharterResult> BookCharterAsync(int vaId, int pilotId, int aircraftId, string arrival, int? paxLimit, int? cargoLimit, Func<Task<bool>> signIn)
    {
        var (_, error) = await GetPageAsync(vaId, pilotId, "status=book_charter", signIn).ConfigureAwait(false);
        if (error != null) return FsaCharterResult.Failed(error);
        string url = CrewUrl(vaId, pilotId, "status=book_charter");
        try
        {
            var step1 = await PostAsync(url, new() { ["ac"] = aircraftId.ToString(CultureInfo.InvariantCulture), ["aircraft"] = "Continue" }).ConfigureAwait(false);
            if (!step1.Contains("name='arr'", StringComparison.Ordinal) && !step1.Contains("name=\"arr\"", StringComparison.Ordinal))
                return FsaCharterResult.Failed(FsaCharterParser.MainText(step1) is { Length: > 0 } t ? t : "FS Airlines did not accept that aircraft");
            var form = new Dictionary<string, string>
            {
                ["arr"] = arrival.Trim().ToUpperInvariant(),
                ["ac"] = aircraftId.ToString(CultureInfo.InvariantCulture),
                ["route"] = "Submit",
            };
            if (paxLimit is int p) form["limit_pax"] = p.ToString(CultureInfo.InvariantCulture); else form["limit_pax_ch"] = "on";
            if (cargoLimit is int c) form["limit_cargo"] = c.ToString(CultureInfo.InvariantCulture); else form["limit_cargo_ch"] = "on";
            string step2 = await PostAsync(url, form).ConfigureAwait(false);
            return FsaCharterParser.Outcome(step2, url);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Log.Warn("fsairlines", $"charter: {ex.Message}");
            return FsaCharterResult.Failed("The FS Airlines website could not be reached");
        }
    }

    /// <summary>Submits a confirmation page the charter wizard showed (only after the pilot agreed).</summary>
    public async Task<FsaCharterResult> ConfirmCharterAsync(FsaPendingForm pending)
    {
        try
        {
            string html = await PostAsync(pending.Url, pending.Fields).ConfigureAwait(false);
            return FsaCharterParser.Outcome(html, pending.Url);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return FsaCharterResult.Failed("The FS Airlines website could not be reached");
        }
    }

    private static string CrewUrl(int vaId, int pilotId, string query) =>
        $"{Base}/crewcenter/index.php?{query}&status2=logged&va={vaId.ToString(CultureInfo.InvariantCulture)}&p={pilotId.ToString(CultureInfo.InvariantCulture)}";

    private async Task<string> PostAsync(string url, Dictionary<string, string> fields)
    {
        using var r = await _http.PostAsync(url, new FormUrlEncodedContent(fields)).ConfigureAwait(false);
        return await r.Content.ReadAsStringAsync().ConfigureAwait(false);
    }

    /// <summary>The flight briefing, or null when there is none (no flight booked) or the page could not be read.</summary>
    public async Task<(FsaBriefing? briefing, string? error)> GetBriefingAsync(int vaId, int pilotId, Func<Task<bool>> signIn)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (!_signedIn && !await signIn().ConfigureAwait(false)) return (null, SignInFailure);
            string url = $"{Base}/crewcenter/index.php?status=book_flight&status2=logged&va={vaId.ToString(CultureInfo.InvariantCulture)}&p={pilotId.ToString(CultureInfo.InvariantCulture)}";
            try
            {
                string html = await _http.GetStringAsync(url).ConfigureAwait(false);
                if (html.Contains("name=\"pw\"", StringComparison.Ordinal) && !html.Contains("preflight", StringComparison.Ordinal))
                {
                    _signedIn = false;   // the session expired: sign in again once
                    continue;
                }
                var b = FsaBriefingParser.Parse(html);
                return (b, b == null ? "There is no briefing: no FS Airlines flight is booked" : null);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                Log.Warn("fsairlines", $"briefing: {ex.Message}");
                return (null, "The FS Airlines website could not be reached");
            }
        }
        return (null, "The FS Airlines website kept asking to sign in");
    }
}

/// <summary>Pure: the Book Flight page's briefing (<c>div.preflight</c>) into readable sections.</summary>
public static class FsaBriefingParser
{
    public static FsaBriefing? Parse(string html)
    {
        int start = html.IndexOf("class='preflight'", StringComparison.Ordinal);
        if (start < 0) start = html.IndexOf("class=\"preflight\"", StringComparison.Ordinal);
        if (start < 0) return null;
        int end = html.IndexOf("class='linkarea'", start, StringComparison.Ordinal);
        string body = end > start ? html[start..end] : html[start..];

        string? simbrief = Regex.Match(body, @"href='(https?://www\.simbrief\.com/system/dispatch\.php[^']*)'").Groups[1].Value is { Length: > 0 } u
            ? WebUtility.HtmlDecode(u).Replace(" ", "%20") : null;

        // split at the <h4> headings; the block before the first is the document header
        var parts = Regex.Split(body, @"<h4>(.*?)</h4>", RegexOptions.Singleline);
        var sections = new List<FsaBriefingSection>();
        for (int i = 0; i < parts.Length; i += 2)
        {
            string heading = i == 0 ? "Document" : Clean(parts[i - 1]);
            var lines = TableLines(parts[i]);
            if (lines.Count == 0) continue;
            if (heading.Length == 0)
                heading = lines.Any(l => l.StartsWith("Runway ", StringComparison.Ordinal)) ? "Runways" : "Frequencies";
            sections.Add(new FsaBriefingSection(heading, lines));
        }
        return sections.Count == 0 ? null : new FsaBriefing(sections, simbrief);
    }

    private static List<string> TableLines(string block)
    {
        var lines = new List<string>();
        List<string>? headers = null;
        foreach (Match row in Regex.Matches(block, @"<tr[^>]*>(.*?)</tr>", RegexOptions.Singleline))
        {
            var cells = Regex.Matches(row.Groups[1].Value, @"<(th|td)[^>]*>(.*?)</\1>", RegexOptions.Singleline)
                .Select(m => (th: m.Groups[1].Value == "th", text: Clean(m.Groups[2].Value))).ToList();
            if (cells.Count == 0) continue;
            if (cells.All(c => c.th)) { headers = cells.Select(c => c.text).ToList(); continue; }
            if (headers != null && cells.All(c => !c.th))
            {
                // a table with a header row (runways): "Runway 08R, Length 10882 ft, ILS ID IGG ..."
                var parts = cells.Select((c, i) => (h: i < headers.Count ? headers[i] : "", v: c.text))
                    .Where(p => p.v.Length > 0).Select(p => p.h.Length > 0 ? $"{p.h} {p.v}" : p.v);
                lines.Add(string.Join(", ", parts));
                continue;
            }
            if (cells.Any(c => c.th))
            {
                // label (th) / value (td) pairs, two per row
                for (int i = 0; i < cells.Count; i++)
                    if (cells[i].th)
                    {
                        string value = i + 1 < cells.Count && !cells[i + 1].th ? cells[i + 1].text : "";
                        lines.Add(value.Length > 0 ? $"{cells[i].text}: {value}" : $"{cells[i].text}: none");
                    }
                continue;
            }
            if (cells.Count == 1) { if (cells[0].text.Length > 0) lines.Add(cells[0].text); continue; }
            // unlabelled pairs (frequencies): "Approach 118.95 MHz"
            for (int i = 0; i + 1 < cells.Count; i += 2)
                if (cells[i].text.Length > 0) lines.Add($"{Title(cells[i].text)} {cells[i + 1].text}");
        }
        return lines;
    }

    private static string Title(string s) => s.Length > 1 && s.All(c => !char.IsLetter(c) || char.IsUpper(c))
        ? char.ToUpperInvariant(s[0]) + s[1..].ToLowerInvariant() : s;

    private static string Clean(string html)
    {
        string s = Regex.Replace(html, "<[^>]+>", " ");
        s = WebUtility.HtmlDecode(s);
        s = Regex.Replace(s, @"\s+", " ").Trim();
        return s.Replace("v$", " v$").Replace("  ", " ");
    }
}

/// <summary>Pure: the crew centre's aircraft-type pages.</summary>
public static class FsaTypeParser
{
    /// <summary>The type database's rows: Manufacturer | Type | PAX | Price | link to aircraft_info_n&amp;id=N.</summary>
    public static List<FsaAircraftType> ParseList(string html)
    {
        var list = new List<FsaAircraftType>();
        foreach (Match row in Regex.Matches(html, @"<tr[^>]*>(.*?)</tr>", RegexOptions.Singleline))
        {
            var id = Regex.Match(row.Groups[1].Value, @"status=aircraft_info_n&(?:amp;)?id=(\d+)");
            if (!id.Success) continue;
            // the type database leaves its cells unclosed ("<td class=td1>Airbus<td class=td1>A350-900ULR...")
            var cells = Regex.Split(row.Groups[1].Value, @"<td[^>]*>").Skip(1)
                .Select(c => Clean(Regex.Replace(c, @"</td>", ""))).ToList();
            if (cells.Count < 3 || cells[1].Length == 0) continue;
            int.TryParse(cells[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int pax);
            list.Add(new FsaAircraftType(int.Parse(id.Groups[1].Value, CultureInfo.InvariantCulture), cells[0], cells[1], pax));
        }
        return list;
    }

    /// <summary>The type page's Specifications table: two cells per row, label and value.</summary>
    public static List<string> ParseSpecs(string html)
    {
        var lines = new List<string>();
        int start = html.IndexOf("Specifications", StringComparison.Ordinal);
        if (start < 0) return lines;
        int end = html.IndexOf("</table>", start, StringComparison.Ordinal);
        string table = end > start ? html[start..end] : html[start..];
        var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Admin edit", "References", "Price", "Still produced", "Float plane", "Ticket factor", "Business Class Factor", "First Class Factor" };
        foreach (Match row in Regex.Matches(table, @"<tr[^>]*>(.*?)</tr>", RegexOptions.Singleline))
        {
            var cells = Regex.Matches(row.Groups[1].Value, @"<td[^>]*>(.*?)</td>", RegexOptions.Singleline).Select(m => Clean(m.Groups[1].Value)).ToList();
            if (cells.Count != 2 || cells[0].Length == 0 || cells[1].Length == 0 || skip.Contains(cells[0])) continue;
            lines.Add($"{cells[0]}: {Figures(cells[0], cells[1])}");
        }
        return lines;
    }

    /// <summary>The website writes thousands with a full stop ("9.700 nm", "36.000 ft"): commas for a reader,
    /// and a year has none ("2.018" is 2018).</summary>
    internal static string Figures(string label, string value)
    {
        if (label.StartsWith("Year", StringComparison.OrdinalIgnoreCase))
            return Regex.Replace(value, @"(?<=\d)\.(?=\d{3}\b)", "");
        return Regex.Replace(value, @"(?<=\d)\.(?=\d{3}\b)", ",");
    }

    private static string Clean(string html) =>
        Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " ")), @"\s+", " ").Trim();
}

public sealed record FsaCharterAircraft(int Id, string Icao, string Registration, string Condition, string Operator, string Fuel);

/// <summary>A form the website answered with (a confirmation step): where it posts and what it sends.</summary>
public sealed record FsaPendingForm(string Url, Dictionary<string, string> Fields, string Text, string SubmitLabel);

public sealed record FsaCharterResult(bool Booked, string Message, FsaPendingForm? Confirm)
{
    public static FsaCharterResult Failed(string message) => new(false, message, null);
}

/// <summary>Pure: the charter wizard's pages.</summary>
public static class FsaCharterParser
{
    public static (string? departure, List<FsaCharterAircraft> aircraft, string? message) ParseStep1(string html)
    {
        string? dep = Regex.Match(html, @"Departure Aerodrome</th><td>(.*?)</td>", RegexOptions.Singleline).Groups[1].Value is { Length: > 0 } d ? Clean(d) : null;
        var list = new List<FsaCharterAircraft>();
        foreach (Match row in Regex.Matches(html, @"<tr[^>]*>(.*?)</tr>", RegexOptions.Singleline))
        {
            var id = Regex.Match(row.Groups[1].Value, @"name='ac'\s+value='(\d+)'");
            if (!id.Success) continue;
            var cells = Regex.Matches(row.Groups[1].Value, @"<td[^>]*>(.*?)</td>", RegexOptions.Singleline).Select(m => Clean(m.Groups[1].Value)).ToList();
            // cells: [radio] type, registration, condition, operator, fuel
            string Cell(int i) => i < cells.Count ? cells[i] : "";
            list.Add(new FsaCharterAircraft(int.Parse(id.Groups[1].Value, CultureInfo.InvariantCulture), Cell(1), Cell(2), Cell(3), Cell(4), Cell(5)));
        }
        return (dep, list, list.Count == 0 ? MainText(html) : null);
    }

    /// <summary>What the wizard answered after step 2: booked (a briefing), a confirmation form, or its message.</summary>
    public static FsaCharterResult Outcome(string html, string url)
    {
        if (html.Contains("class='preflight'", StringComparison.Ordinal) || html.Contains("class=\"preflight\"", StringComparison.Ordinal))
            return new FsaCharterResult(true, "Charter booked", null);
        string text = MainText(html);
        var form = Regex.Match(MainArea(html), @"<form[^>]*>(.*?)</form>", RegexOptions.Singleline);
        // step 2 shown AGAIN (a refused destination) has the destination as a visible TEXT box; a confirmation
        // step may carry it hidden — only the first is "not booked, here is why"
        // (either quote style)
        bool step2Again = Regex.IsMatch(form.Groups[1].Value, @"<input[^>]*type=['""]text['""][^>]*name=['""]arr['""]|<input[^>]*name=['""]arr['""][^>]*type=['""]text['""]", RegexOptions.IgnoreCase);
        // measured 2026-11-27 (a live charter EIDW-EGKK): the wizard answers "Book Charter Flight / Flight booked /
        // continue". The phrase counts only on such a page: inside a refusal ("You already have a flight booked")
        // or on a page that shows the form again, it is not a booking
        if (!step2Again && Regex.IsMatch(text, @"\bFlight booked\b", RegexOptions.IgnoreCase)
            && !Regex.IsMatch(text, @"\b(already|cannot|can't|not|no)\b[^.]{0,40}\bflight booked\b", RegexOptions.IgnoreCase))
            return new FsaCharterResult(true, "Charter booked", null);
        if (form.Success && !step2Again)
        {
            var fields = new Dictionary<string, string>();
            string submit = "Submit";
            foreach (Match input in Regex.Matches(form.Groups[1].Value, @"<input[^>]*>", RegexOptions.Singleline))
            {
                string tag = input.Value;
                string type = Attr(tag, "type").ToLowerInvariant();
                string name = Attr(tag, "name");
                if (name.Length == 0) continue;
                if (type is "hidden" or "text") fields[name] = WebUtility.HtmlDecode(Attr(tag, "value"));
                else if (type == "submit" && !fields.ContainsKey(name)) { fields[name] = WebUtility.HtmlDecode(Attr(tag, "value")); submit = fields[name]; }
                else if (type is "checkbox" or "radio" && tag.Contains("checked", StringComparison.OrdinalIgnoreCase)) fields[name] = Attr(tag, "value") is { Length: > 0 } v ? v : "on";
            }
            if (fields.Count > 0) return new FsaCharterResult(false, text, new FsaPendingForm(url, fields, text, submit));
        }
        return new FsaCharterResult(false, text.Length > 0 ? text : "FS Airlines did not say whether the charter was booked", null);
    }

    private static string Attr(string tag, string name) =>
        Regex.Match(tag, name + @"\s*=\s*(?:'([^']*)'|""([^""]*)""|([^\s>]+))", RegexOptions.IgnoreCase) is { Success: true } m
            ? (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value) : "";

    private static string MainArea(string html)
    {
        int i = html.IndexOf("id=\"MainText\"", StringComparison.Ordinal);
        if (i < 0) return html;
        string main = html[i..];
        int j = main.IndexOf("class='linkarea'", StringComparison.Ordinal);
        if (j > 0)
        {
            int open = main.LastIndexOf('<', j);   // cut before the "<div" that opens the link area, not inside it
            main = main[..(open > 0 ? open : j)];
        }
        return main;
    }

    /// <summary>The page's own words (its main area, without menus or scripts), one sentence-ish run.</summary>
    public static string MainText(string html)
    {
        string main = Regex.Replace(MainArea(html), @"(?s)<script.*?</script>|<select.*?</select>", " ");
        string text = Clean(main.Replace("id=\"MainText\">", ""));
        return text.Length > 600 ? text[..600] : text;
    }

    private static string Clean(string html) =>
        Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " ")), @"\s+", " ").Trim();
}
