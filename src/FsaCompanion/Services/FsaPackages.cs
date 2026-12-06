using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace FsaCompanion.Services;

/// <summary>A destination's packages waiting at an airport (API <c>getAirportPackageSummary</c>).</summary>
public sealed record FsaPackageDestination(string Icao, string City, double DistanceNm, double Bearing, int Count, double TotalKg,
    IReadOnlyDictionary<int, int> BySize);

/// <summary>One package on the airline's Packages page.</summary>
public sealed record FsaPackage(long Id, string Destination, int SizeKg, bool Priority, double Payment, string Date);

/// <summary>An aircraft the Packages page can load ("Load Airbus A320neo G-ADSV Available:3,238 kg (Max: 200 kg)").</summary>
public sealed record FsaPackageAircraft(string Action, int AircraftId, string Label, double AvailableKg, double MaxPackageKg);

/// <summary>A package already loaded on an aircraft at the airport, as the Packages page lists it (with what
/// releasing it costs and who loaded it).</summary>
public sealed record FsaLoadedOnAircraft(string Aircraft, FsaPackage Package, double ReleaseValue, string Pilot);

public sealed record FsaPackagePage(IReadOnlyList<FsaPackageAircraft> Aircraft, IReadOnlyList<FsaPackage> Packages,
    IReadOnlyList<FsaLoadedOnAircraft>? Loaded = null)
{
    public IReadOnlyList<FsaLoadedOnAircraft> LoadedPackages => Loaded ?? Array.Empty<FsaLoadedOnAircraft>();
}

/// <summary>A package already loaded on an aircraft (API <c>getAircraftPackages</c>).</summary>
public sealed record FsaLoadedPackage(long Id, string Arrival, int SizeKg, double Payment);

/// <summary>Pure: the crew centre's Packages page (<c>status=va_packages</c>, measured 2026-11-27).</summary>
public static class FsaPackageParser
{
    public static FsaPackagePage Parse(string html)
    {
        var aircraft = new List<FsaPackageAircraft>();
        var action = Regex.Match(html, @"<select name='action'.*?</select>", RegexOptions.Singleline);
        foreach (Match o in Regex.Matches(action.Value, @"<option[^>]*value='(a_(\d+))'[^>]*>(.*?)</option>", RegexOptions.Singleline))
        {
            string label = Clean(o.Groups[3].Value);
            double avail = FsaWeight.ParseKg(Regex.Match(label, @"Available:\s*([\d.,]+\s*\w+)").Groups[1].Value) ?? 0;
            double max = FsaWeight.ParseKg(Regex.Match(label, @"Max:\s*([\d.,]+\s*\w+)").Groups[1].Value) ?? 0;
            string name = Regex.Replace(label, @"^Load\s+", "");
            name = Regex.Replace(name, @"\s*Available:.*$", "").Trim();
            aircraft.Add(new FsaPackageAircraft(o.Groups[1].Value, int.Parse(o.Groups[2].Value, CultureInfo.InvariantCulture), name, avail, max));
        }
        // Each table is read by its OWN header row (cells are unclosed: "<th>#<th>Destination<th>Size..."):
        // "Available Packages" has Destination/Size/Priority/Payment/Date; an aircraft's table (under its <h3>
        // name) adds Distance, Release Value and Pilot — measured 2026-11-27 after loading two packages.
        var packages = new List<FsaPackage>();
        var loaded = new List<FsaLoadedOnAircraft>();
        foreach (Match table in Regex.Matches(html, @"<table[^>]*>(.*?)</table>", RegexOptions.Singleline))
        {
            string body = table.Groups[1].Value;
            if (!body.Contains("name='packages[]'", StringComparison.Ordinal)) continue;
            var headerRow = Regex.Match(body, @"<tr[^>]*>((?:(?!</tr>).)*?<th.*?)</tr>", RegexOptions.Singleline);
            var headers = Regex.Split(headerRow.Groups[1].Value, @"<th[^>]*>").Skip(1).Select(h => Clean(h.Replace("</th>", ""))).ToList();
            int Col(string name) => headers.FindIndex(h => h.Equals(name, StringComparison.OrdinalIgnoreCase));
            int cDest = Col("Destination"), cSize = Col("Size"), cPri = Col("Priority"), cPay = Col("Payment"), cDate = Col("Date"),
                cRelease = Col("Release Value"), cPilot = Col("Pilot");
            if (cDest < 0 || cSize < 0) continue;
            string heading = "";
            var before = html[..table.Index];
            var h3 = Regex.Matches(before, @"<h3>(.*?)</h3>", RegexOptions.Singleline);
            if (h3.Count > 0) heading = Clean(h3[^1].Groups[1].Value);
            foreach (Match row in Regex.Matches(body, @"<tr[^>]*>(.*?)</tr>", RegexOptions.Singleline))
            {
                var id = Regex.Match(row.Groups[1].Value, @"name='packages\[\]'\s+value='(\d+)'");
                if (!id.Success) continue;
                var cells = Regex.Split(row.Groups[1].Value, @"<td[^>]*>").Skip(1).Select(c => Clean(c.Replace("</td>", ""))).ToList();
                string Cell(int i) => i >= 0 && i < cells.Count ? cells[i] : "";
                var pkg = new FsaPackage(long.Parse(id.Groups[1].Value, CultureInfo.InvariantCulture), Cell(cDest), (int)Math.Round(FsaWeight.ParseKg(Cell(cSize)) ?? Kg(Cell(cSize))),
                    Cell(cPri).StartsWith("Priority", StringComparison.OrdinalIgnoreCase), Money(Cell(cPay)), Cell(cDate));
                if (cRelease >= 0) loaded.Add(new FsaLoadedOnAircraft(heading, pkg, Money(Cell(cRelease)), Cell(cPilot)));
                else packages.Add(pkg);
            }
        }
        return new FsaPackagePage(aircraft, packages, loaded);
    }

    /// <summary>The search form's selects, each at its selected (else first) value — the defaults to post back.</summary>
    public static Dictionary<string, string> SearchDefaults(string html)
    {
        var fields = new Dictionary<string, string>();
        foreach (string name in new[] { "to_ap", "to_dist", "size_min", "size_max" })
        {
            var sel = Regex.Match(html, $@"<select name='{name}'.*?</select>", RegexOptions.Singleline);
            if (!sel.Success) continue;
            var opts = Regex.Matches(sel.Value, @"<option([^>]*)value='([^']*)'([^>]*)>", RegexOptions.Singleline);
            var chosen = opts.Cast<Match>().FirstOrDefault(m => (m.Groups[1].Value + m.Groups[3].Value).Contains("selected")) ?? opts.Cast<Match>().FirstOrDefault();
            if (chosen != null) fields[name] = chosen.Groups[2].Value;
        }
        return fields;
    }

    internal static double Kg(string s)
    {
        // a second figure in brackets ("136,078 kg (300,000 lb)") is another unit, never more digits of this one
        string first = (s ?? "").Split('(')[0];
        string digits = Regex.Replace(first, @"[^\d]", "");
        return double.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out double v) ? v : 0;
    }

    /// <summary>"637v$", "1.234v$" or "1,234v$" — whole v$ (the site writes thousands with either separator).</summary>
    internal static double Money(string s) => Kg(Regex.Replace(s ?? "", @"v\$.*$", ""));

    private static string Clean(string html) =>
        Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " ")), @"\s+", " ").Trim();
}

/// <summary>
/// Chooses packages for one aircraft: each no bigger than the aircraft's largest package, the total within the room
/// given (the free payload, or less when the maximum zero fuel weight leaves less: <see cref="FsaPayloadRoom"/>).
/// Priority packages go first (best paying first); then, in what is left, the set that pays the most (a knapsack:
/// filling by pay alone could leave a well-paying package out for want of a few kilograms). Pure.
/// </summary>
public static class FsaPackagePicker
{
    /// <summary>The knapsack works in steps of this many kilograms at most, so a big room never takes long; sizes are
    /// rounded UP to a step and the room DOWN, so the chosen set never weighs more than the room.</summary>
    private const long MaxCells = 4_000_000;

    public static List<FsaPackage> Pick(IEnumerable<FsaPackage> packages, double availableKg, double maxPackageKg)
    {
        var chosen = new List<FsaPackage>();
        double left = Math.Floor(availableKg);
        var fit = packages.Where(p => p.SizeKg > 0 && (maxPackageKg <= 0 || p.SizeKg <= maxPackageKg)).ToList();
        foreach (var p in fit.Where(p => p.Priority).OrderByDescending(p => p.Payment).ThenBy(p => p.Id))
        {
            if (p.SizeKg > left) continue;
            chosen.Add(p);
            left -= p.SizeKg;
        }
        var rest = fit.Where(p => !p.Priority && p.SizeKg <= left).OrderByDescending(p => p.Payment).ThenBy(p => p.Id).ToList();
        if (rest.Count == 0 || left <= 0) return chosen;
        if (rest.Sum(p => (double)p.SizeKg) <= left) { chosen.AddRange(rest); return chosen; }
        int unit = 1;
        while ((long)(left / unit) * rest.Count > MaxCells) unit *= 10;
        int cap = (int)(left / unit);
        int n = rest.Count;
        var w = rest.Select(p => (int)Math.Ceiling(p.SizeKg / (double)unit)).ToArray();
        var best = new double[cap + 1];
        var take = new bool[n, cap + 1];
        for (int i = 0; i < n; i++)
            for (int c = cap; c >= w[i]; c--)
            {
                double v = best[c - w[i]] + rest[i].Payment;
                if (v > best[c]) { best[c] = v; take[i, c] = true; }
            }
        var picked = new List<FsaPackage>();
        for (int i = n - 1, c = cap; i >= 0; i--)
            if (take[i, c]) { picked.Add(rest[i]); c -= w[i]; }
        chosen.AddRange(picked.OrderByDescending(p => p.Payment).ThenBy(p => p.Id));
        return chosen;
    }
}
