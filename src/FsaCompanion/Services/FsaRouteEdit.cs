using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>What a SimBrief plan brings to a scheduled route: its route string and its UTC times (HHMM). Null keeps
/// what the schedule has (a plan with no route, or with no times).</summary>
public sealed record FsaPlanEdit(string? Route, int? DepTime, int? ArrTime)
{
    /// <summary>The parts of a plan worth writing: a non-empty route that fits the field, and both times when BOTH are
    /// valid HHMM (one alone would pair a new departure with the old arrival: a 0905 departure against a 1610 arrival
    /// is a seven-hour block for a 70-minute flight).</summary>
    public static FsaPlanEdit FromPlan(string? route, int depTime, int arrTime)
    {
        string r = FsaRouteEditParser.Normalise(route);
        bool times = ValidTime(depTime) && ValidTime(arrTime);
        // a direct-only plan ("DCT", what SimBrief makes of an empty route field) is no route to put in the schedule
        bool real = FsaPlanMatch.IsRealRoute(r) && r.Length <= FsaPlanMatch.MaxRoute;
        return new(real ? r : null, times ? depTime : null, times ? arrTime : null);
    }

    public bool IsEmpty => Route == null && DepTime == null && ArrTime == null;

    /// <summary>"route and times", "route", "times": what this edit sets, for the spoken line.</summary>
    public string What => Route != null && (DepTime != null || ArrTime != null) ? "route and times" : Route != null ? "route" : "times";

    private static bool ValidTime(int t) => t >= 0 && t / 100 < 24 && t % 100 < 60;
}

/// <summary>What happened when a scheduled route was brought up to date from a SimBrief plan.</summary>
public enum FsaRouteEditOutcome
{
    /// <summary>The website now holds the plan's route and times (read back after the edit).</summary>
    Updated,
    /// <summary>The schedule already had them; nothing was sent.</summary>
    AlreadyCurrent,
    /// <summary>No edit form on the page: this pilot may not edit the schedule.</summary>
    NoForm,
    /// <summary>The form was not the route asked for, or held text that could not be sent back unchanged; nothing was sent.</summary>
    Refused,
    /// <summary>The website could not be reached, or the read-back did not show the new values.</summary>
    Failed,
    /// <summary>The edit went through, but the read-back shows another field changed too (one the website treats
    /// differently from how the form was sent back). A manager should look at the route.</summary>
    ChangedOthers,
}

/// <summary>
/// Bringing a scheduled route's route string and times up to date: the crew centre's Edit Route form (status=route_edit&amp;id=N,
/// linked from every row of the airline's Flight plan page; an airline admin page like Insert Route). The form holds
/// the WHOLE route (number, airports, times, days, aircraft, fleets, sim rate, type, price, limits), and the post
/// replaces it all, so the form is sent back exactly as a browser would send it untouched, with only "route",
/// "deptime" and "arrtime" changed.
/// Read 2026-11-29 on BVI3479 (route id 27126182, the API's route id). The answer to the post is not relied on: the
/// form is read again and the edit counts only when it shows the new values.
/// </summary>
public sealed partial class FsaWebsite
{
    /// <summary>A route's Edit Route form as it stands (null when the page has none), or the reason it could not be read.</summary>
    public async Task<(FsaRouteEditForm? form, string? error)> GetRouteEditFormAsync(int vaId, int pilotId, int routeId, Func<Task<bool>> signIn)
    {
        var (html, error) = await GetPageAsync(vaId, pilotId, "status=route_edit&id=" + routeId.ToString(CultureInfo.InvariantCulture), signIn).ConfigureAwait(false);
        return html == null ? (null, error ?? "the website could not be reached") : (FsaRouteEditParser.Parse(html), null);
    }

    public async Task<(FsaRouteEditOutcome outcome, string detail)> UpdateFromPlanAsync(int vaId, int pilotId,
        FsaRoute route, FsaPlanEdit edit, Func<Task<bool>> signIn)
    {
        string query = "status=route_edit&id=" + route.Id.ToString(CultureInfo.InvariantCulture);
        var (html, error) = await GetPageAsync(vaId, pilotId, query, signIn).ConfigureAwait(false);
        if (html == null) return (FsaRouteEditOutcome.Failed, error ?? "the website could not be reached");
        var form = FsaRouteEditParser.Parse(html);
        if (form == null) return (FsaRouteEditOutcome.NoForm, "no edit form");
        if (!form.IsRoute(route)) return (FsaRouteEditOutcome.Refused, $"the form is for {form.Value("number")} {form.Value("dep")}-{form.Value("arr")}");
        if (edit.IsEmpty || form.Holds(edit)) return (FsaRouteEditOutcome.AlreadyCurrent, "");
        if (form.NotUnderstood is { } unclear) return (FsaRouteEditOutcome.Refused, unclear);
        if (!form.SafeToResend) return (FsaRouteEditOutcome.Refused, "a field holds text that may not survive being sent back");
        try
        {
            await PostPairsAsync(CrewUrl(vaId, pilotId, query), form.With(edit)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Log.Warn("fsairlines", $"route edit: {ex.Message}");
            return (FsaRouteEditOutcome.Failed, "the website could not be reached");
        }
        var (after, _) = await GetPageAsync(vaId, pilotId, query, signIn).ConfigureAwait(false);
        var check = after == null ? null : FsaRouteEditParser.Parse(after);
        if (check == null || !check.Holds(edit)) return (FsaRouteEditOutcome.Failed, "the read-back does not show the new values");
        string was = $"was \"{form.Value("route")}\" {form.Value("deptime")}-{form.Value("arrtime")}";
        var others = form.ChangedFields(check, "route", "deptime", "arrtime");
        return others.Count == 0
            ? (FsaRouteEditOutcome.Updated, was)
            : (FsaRouteEditOutcome.ChangedOthers, $"{was}; also changed: {string.Join("; ", others)}");
    }
}

public sealed partial class FsaWebsite
{
    /// <summary>
    /// Sets named fields of a route's Edit Route form (for example "flighttype" 1 = training, 0 = scheduled) and
    /// sends everything else back as read, then reads the form again: Updated only when every field now holds its new
    /// value. The same guards as the route update: the form must be this route's, and its text plain ASCII.
    /// </summary>
    public async Task<(FsaRouteEditOutcome outcome, string detail)> UpdateRouteFieldsAsync(int vaId, int pilotId,
        FsaRoute route, IReadOnlyDictionary<string, string> changes, Func<Task<bool>> signIn)
    {
        string query = "status=route_edit&id=" + route.Id.ToString(CultureInfo.InvariantCulture);
        var (form, error) = await GetRouteEditFormAsync(vaId, pilotId, route.Id, signIn).ConfigureAwait(false);
        if (error != null) return (FsaRouteEditOutcome.Failed, error);
        if (form == null) return (FsaRouteEditOutcome.NoForm, "no edit form");
        if (!form.IsRoute(route)) return (FsaRouteEditOutcome.Refused, $"the form is for {form.Value("number")} {form.Value("dep")}-{form.Value("arr")}");
        if (changes.Keys.Any(k => form.Fields.All(f => f.Key != k))) return (FsaRouteEditOutcome.Refused, "a field to change is not on the form");
        if (changes.All(c => form.Value(c.Key) == c.Value)) return (FsaRouteEditOutcome.AlreadyCurrent, "");
        if (form.NotUnderstood is { } unclear) return (FsaRouteEditOutcome.Refused, unclear);
        if (!form.SafeToResend) return (FsaRouteEditOutcome.Refused, "a field holds text that may not survive being sent back");
        try
        {
            await PostPairsAsync(CrewUrl(vaId, pilotId, query), form.WithFields(changes)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Log.Warn("fsairlines", $"route edit: {ex.Message}");
            return (FsaRouteEditOutcome.Failed, "the website could not be reached");
        }
        var (check, _) = await GetRouteEditFormAsync(vaId, pilotId, route.Id, signIn).ConfigureAwait(false);
        if (check == null || !changes.All(c => check.Value(c.Key) == c.Value)) return (FsaRouteEditOutcome.Failed, "the read-back does not show the new values");
        string what = string.Join(", ", changes.Select(c => $"{c.Key} {form.Value(c.Key)} -> {c.Value}"));
        var others = form.ChangedFields(check, changes.Keys.ToArray());
        return others.Count == 0
            ? (FsaRouteEditOutcome.Updated, what)
            : (FsaRouteEditOutcome.ChangedOthers, $"{what}; also changed: {string.Join("; ", others)}");
    }
}

/// <summary>The Edit Route form as a browser would submit it: name/value pairs in page order.</summary>
public sealed class FsaRouteEditForm
{
    private readonly List<KeyValuePair<string, string>> _fields;

    private readonly Dictionary<string, string> _locked;

    /// <param name="locked">Text fields the page shows but locks (disabled): never sent back, as a browser would not,
    /// but still what the route IS — a route someone has booked shows its airports locked (BVI0883, 2026-11-30).</param>
    /// <param name="notUnderstood">Why the form cannot be sent back as a browser would (a list that could not be read
    /// for certain); null when it can.</param>
    public FsaRouteEditForm(List<KeyValuePair<string, string>> fields, Dictionary<string, string>? locked = null, string? notUnderstood = null)
    {
        _fields = fields;
        _locked = locked ?? new Dictionary<string, string>();
        NotUnderstood = notUnderstood;
    }

    /// <summary>Set when a control could not be read for certain (a list with no end, or a one-choice list with
    /// several options marked chosen): the post replaces the whole route, so such a form is never sent back on a
    /// guess. Null when every control was understood.</summary>
    public string? NotUnderstood { get; }

    /// <summary>What the page shows for a field: the value sent back, else the locked value.</summary>
    private string Shown(string name) => _fields.Any(f => f.Key == name) ? Value(name) : _locked.GetValueOrDefault(name, "");

    public IReadOnlyList<KeyValuePair<string, string>> Fields => _fields;

    /// <summary>The first value posted under <paramref name="name"/>, or "".</summary>
    public string Value(string name) => _fields.FirstOrDefault(f => f.Key == name).Value ?? "";

    /// <summary>The form is the route asked for: same number and airports (a guard against a wrong id).</summary>
    public bool IsRoute(FsaRoute r) =>
        Shown("number").Trim().Equals(r.Number, StringComparison.OrdinalIgnoreCase)
        && Shown("dep").Trim().Equals(r.Dep, StringComparison.OrdinalIgnoreCase)
        && Shown("arr").Trim().Equals(r.Arr, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Every value is plain ASCII. Anything else (an accented remark) is skipped rather than risked: the page is read
    /// as text and the post is UTF-8, and if the website stores another encoding a resent remark would come back
    /// garbled on a route the pilot never asked to change.
    /// </summary>
    public bool SafeToResend => _fields.All(f => f.Value.All(c => c < 128));

    /// <summary>The form already holds every part the edit sets.</summary>
    public bool Holds(FsaPlanEdit e) =>
        (e.Route == null || FsaRouteEditParser.SameRoute(Value("route"), e.Route))
        && (e.DepTime == null || SameTime(Value("deptime"), e.DepTime.Value))
        && (e.ArrTime == null || SameTime(Value("arrtime"), e.ArrTime.Value));

    /// <summary>The same fields with the edit's parts replaced and everything else as read.</summary>
    public List<KeyValuePair<string, string>> With(FsaPlanEdit e) => _fields.Select(f => f.Key switch
    {
        "route" when e.Route != null => new KeyValuePair<string, string>("route", FsaRouteEditParser.Normalise(e.Route)),
        "deptime" when e.DepTime != null => new KeyValuePair<string, string>("deptime", Hhmm(e.DepTime.Value)),
        "arrtime" when e.ArrTime != null => new KeyValuePair<string, string>("arrtime", Hhmm(e.ArrTime.Value)),
        _ => f,
    }).ToList();

    /// <summary>The same fields with the named ones set and everything else as read.</summary>
    public List<KeyValuePair<string, string>> WithFields(IReadOnlyDictionary<string, string> changes) =>
        _fields.Select(f => changes.TryGetValue(f.Key, out var v) ? new KeyValuePair<string, string>(f.Key, v) : f).ToList();

    /// <summary>
    /// Every field (other than <paramref name="edited"/>) whose values differ between this form and <paramref name="after"/>,
    /// as "name: before -> after". The post replaces the whole route, so this is the check that nothing else moved:
    /// an aircraft list, a passenger limit or a remark the form did not carry back would show here.
    /// </summary>
    public List<string> ChangedFields(FsaRouteEditForm after, params string[] edited)
    {
        var skip = new HashSet<string>(edited, StringComparer.Ordinal);
        static string Values(FsaRouteEditForm f, string name) =>
            string.Join(",", f._fields.Where(x => x.Key == name).Select(x => x.Value.Trim()).OrderBy(v => v, StringComparer.Ordinal));
        return _fields.Select(f => f.Key).Concat(after._fields.Select(f => f.Key)).Distinct()
            .Where(n => !skip.Contains(n))
            .Select(n => (n, a: Values(this, n), b: Values(after, n)))
            .Where(x => x.a != x.b)
            .Select(x => $"{x.n}: \"{x.a}\" -> \"{x.b}\"")
            .ToList();
    }

    private static string Hhmm(int t) => t.ToString("0000", CultureInfo.InvariantCulture);

    private static bool SameTime(string field, int t) =>
        int.TryParse(field.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v == t;
}

/// <summary>Pure: reading the Edit Route form.</summary>
public static class FsaRouteEditParser
{
    /// <summary>Upper case, single spaces: how a route string is compared and written.</summary>
    public static string Normalise(string? route) =>
        Regex.Replace((route ?? "").Trim(), @"\s+", " ").ToUpperInvariant();

    public static bool SameRoute(string? a, string? b) => Normalise(a) == Normalise(b);

    /// <summary>
    /// The edit form (the one with a "route" field and an "Edit" submit), or null when the page has none. Successful
    /// controls only, as a browser submits them: enabled text and hidden inputs, checked checkboxes and radios, each
    /// select's selected option (else its first; a "multiple" list posts every selected option, and nothing when
    /// none is), textareas, and the "Edit" button itself. A list that cannot be read for certain marks the form
    /// <see cref="FsaRouteEditForm.NotUnderstood"/>.
    /// </summary>
    public static FsaRouteEditForm? Parse(string html)
    {
        foreach (Match fm in Regex.Matches(html, @"<form\b[^>]*>(.*?)</form>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
        {
            string body = fm.Groups[1].Value;
            if (!Regex.IsMatch(body, @"name\s*=\s*[""']?route[""'\s>]", RegexOptions.IgnoreCase)) continue;
            if (!Regex.IsMatch(body, @"name\s*=\s*[""']?valider[""']?[^>]*value\s*=\s*[""']?Edit", RegexOptions.IgnoreCase)) continue;
            var fields = new List<KeyValuePair<string, string>>();
            var locked = new Dictionary<string, string>();
            string? unclear = null;
            foreach (Match c in Regex.Matches(body, @"<(input|select|textarea)\b([^>]*)>", RegexOptions.IgnoreCase))
                unclear ??= AddControl(fields, locked, c.Groups[1].Value, c.Groups[2].Value, body, c.Index + c.Length);
            EnableSetLimits(fields, locked);
            return fields.Any(f => f.Key == "route") ? new FsaRouteEditForm(fields, locked, unclear) : null;
        }
        return null;
    }

    /// <summary>
    /// The page's script enables a limit's value box when its "no limit" box is unticked; the markup has the box
    /// disabled (the Insert Route page does: limit_pax and limit_cargo disabled='true'). Read as plain markup, a route
    /// WITH a limit would post neither the box nor the value, and the site could clear the limit on any edit. So a
    /// set limit is posted as the browser would: its value, when the "no limit" box is not ticked.
    /// </summary>
    internal static void EnableSetLimits(List<KeyValuePair<string, string>> fields, Dictionary<string, string> locked)
    {
        foreach (string limit in new[] { "limit_pax", "limit_cargo" })
            if (!fields.Any(f => f.Key == limit + "_ch") && !fields.Any(f => f.Key == limit)
                && locked.TryGetValue(limit, out var v) && v.Trim().Length > 0)
            {
                fields.Add(new(limit, v.Trim()));
                locked.Remove(limit);
            }
    }

    /// <returns>Null, or why this control could not be read as a browser would submit it.</returns>
    private static string? AddControl(List<KeyValuePair<string, string>> fields, Dictionary<string, string> locked, string tag, string attrs, string body, int at)
    {
        string? name = Attr(attrs, "name");
        if (string.IsNullOrEmpty(name)) return null;
        if (HasFlag(attrs, "disabled"))
        {
            // not sent, but remembered for what the route is (a locked text field's value)
            if (tag.Equals("input", StringComparison.OrdinalIgnoreCase) && (Attr(attrs, "type") ?? "text").Equals("text", StringComparison.OrdinalIgnoreCase))
                locked.TryAdd(name, Attr(attrs, "value") ?? "");
            return null;
        }
        switch (tag.ToLowerInvariant())
        {
            case "input":
            {
                string type = (Attr(attrs, "type") ?? "text").ToLowerInvariant();
                if (type is "checkbox" or "radio")
                {
                    if (HasFlag(attrs, "checked")) fields.Add(new(name, Attr(attrs, "value") ?? "on"));
                }
                else if (type == "submit")
                {
                    if (name == "valider" && (Attr(attrs, "value") ?? "") == "Edit") fields.Add(new(name, "Edit"));
                }
                else if (type is not ("button" or "reset" or "image" or "file"))
                    fields.Add(new(name, Attr(attrs, "value") ?? ""));
                break;
            }
            case "select":
            {
                int end = body.IndexOf("</select>", at, StringComparison.OrdinalIgnoreCase);
                // no end, or another list starting inside it: where this list's options stop is a guess
                if (end < 0 || body.IndexOf("<select", at, end - at, StringComparison.OrdinalIgnoreCase) >= 0)
                    return $"the form's list \"{name}\" could not be read for certain";
                string inner = body[at..end];
                var options = Regex.Matches(inner, @"<option\b([^>]*)>([^<]*)", RegexOptions.IgnoreCase).Cast<Match>().ToList();
                if (options.Count == 0) return null;
                static string Posted(Match o) => Attr(o.Groups[1].Value, "value") ?? WebUtility.HtmlDecode(o.Groups[2].Value).Trim();
                var selected = options.Where(o => HasFlag(o.Groups[1].Value, "selected")).ToList();
                if (HasFlag(attrs, "multiple"))
                {
                    // a browser posts every selected option of a multiple list, and nothing at all when none is
                    foreach (var o in selected) fields.Add(new(name, Posted(o)));
                    break;
                }
                // one choice only, yet several marked chosen: which one the website means is a guess
                if (selected.Count > 1) return $"the form's list \"{name}\" has more than one option marked as chosen";
                // nothing marked: a browser shows, and posts, the first option
                fields.Add(new(name, Posted(selected.Count == 1 ? selected[0] : options[0])));
                break;
            }
            case "textarea":
            {
                int end = body.IndexOf("</textarea>", at, StringComparison.OrdinalIgnoreCase);
                // a browser drops ONE newline straight after the opening tag; keeping it would add one per resend
                string text = end < 0 ? "" : body[at..end];
                if (text.StartsWith("\r\n", StringComparison.Ordinal)) text = text[2..];
                else if (text.StartsWith('\n')) text = text[1..];
                fields.Add(new(name, WebUtility.HtmlDecode(text)));
                break;
            }
        }
        return null;
    }

    /// <summary>An attribute's value (double, single or no quotes), entity-decoded; null when absent.</summary>
    private static string? Attr(string attrs, string name)
    {
        var m = Regex.Match(attrs, $@"(?:^|[\s,]){name}\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        string v = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value;
        return WebUtility.HtmlDecode(v);
    }

    /// <summary>
    /// A boolean attribute ("checked", "selected", "disabled", or disabled="disabled"/'true'). The website writes the
    /// chosen option of its flight-type list as value="1"selected, with NO space after the quote (measured
    /// 2026-11-29): a flag may follow a closing quote too, or the first option is taken as chosen and a training
    /// route sent back as "scheduled".
    /// Quoted values are blanked first (each becomes one space), so a remark reading "Disabled pax" or a title
    /// mentioning "checked" is never taken for the flag itself.
    /// </summary>
    private static bool HasFlag(string attrs, string flag) =>
        Regex.IsMatch(Regex.Replace(attrs, @"""[^""]*""|'[^']*'", " "), $@"(?:^|[\s,]){flag}(?:\s*=|[\s>/]|$)", RegexOptions.IgnoreCase);
}
