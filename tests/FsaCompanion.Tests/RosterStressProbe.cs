using System.Diagnostics;
using System.Text.Json;
using FsaCompanion.Infrastructure;
using FsaCompanion.NavData;
using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>
/// Manual, read-only stress test of the roster builder: FSA_LIVE=1 builds rosters from many airports of the KEPT
/// schedule (no API call) with the website's aircraft export and the navigation database, across flight counts,
/// hours and the end-at-home choice, and checks every result against the rules, re-derived here independently of
/// the builder: chained from the start, inside the time, no route twice, every flight one this aircraft may book
/// and fly, ending at home when asked, the first flight from the bookable list, the note present exactly when short.
/// Where a roster is short of what was asked, an exhaustive search says whether a full one existed. Then "Show
/// another" is pressed repeatedly. FSA_STRESS_AIRPORTS caps the airports (default 20).
/// </summary>
public class RosterStressProbe(ITestOutputHelper output)
{
    [Fact]
    public async Task Stress_the_roster_builder()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1") return;
        string app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FSACompanion");
        var s = JsonDocument.Parse(File.ReadAllText(Path.Combine(app, "settings.json"))).RootElement;
        var api = new FsaApiClient(() => (FsaDefaults.VaId, ""), Path.Combine(app, "apicache"));
        var routes = api.ParseKeptRouteList()!;
        var web = new FsaWebsite();
        string user = s.GetProperty("FsAirlinesUsername").GetString() ?? "";
        string pw = FsaSecret.Unprotect(s.GetProperty("FsAirlinesPasswordProtected").GetString() ?? "");
        var (fleet, error) = await web.GetAircraftCsvAsync(FsaDefaults.VaId, () => web.SignInAsync(user, pw));
        Assert.True(fleet != null, error);
        var db = NavDatabase.Find(s.TryGetProperty("NavDatabasePath", out var nd) ? nd.GetString() : null);
        Assert.NotNull(db);
        var runways = db!.LongestRunways()!;
        FsaRunwayInfo? Rwy(string icao) => runways.TryGetValue(icao, out var r) ? r : null;
        var pos = new Dictionary<string, (double, double)?>(StringComparer.OrdinalIgnoreCase);
        (double, double)? P(string icao) { if (!pos.TryGetValue(icao, out var p)) pos[icao] = p = db!.GetAirport(icao) is { } a ? (a.Latitude, a.Longitude) : null; return p; }
        double? Nm(string a, string b) => P(a) is var (la, lo) && P(b) is var (lb, lob) ? FsaFuelCheck.Nm(la, lo, lb, lob) : null;
        var byId = routes.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());
        var booked = new List<string>();   // nobody else's bookings in this test

        var free = fleet!.Where(a => a.FreeForBooking && !FsaTraining.InTrainingFleet(a) && !FsaRoster.IsGeneralAviation(a) && a.Condition >= FsaFlyNext.MinCondition).ToList();
        var ga = fleet!.Where(a => a.FreeForBooking && FsaRoster.IsGeneralAviation(a)).ToList();
        var real = File.Exists(Path.Combine(app, "realworld-routes.json")) ? FsaRealWorldRoutes.Parse(File.ReadAllText(Path.Combine(app, "realworld-routes.json"))) : null;
        output.WriteLine($"real-world routes: {real?.Count.ToString() ?? "none"}; GA aircraft left out: {ga.Count} ({string.Join(" ", ga.Select(a => a.Icao).Distinct())})");
        int cap = int.TryParse(Environment.GetEnvironmentVariable("FSA_STRESS_AIRPORTS"), out int c0) ? c0 : 20;
        var airports = free.GroupBy(a => a.Location.ToUpperInvariant()).OrderByDescending(g => g.Count()).Take(cap).Select(g => g.Key).ToList();
        output.WriteLine($"schedule {routes.Count} routes, {free.Count} free aircraft, {airports.Count} airports: {string.Join(" ", airports)}");

        // the leg rules, independently of FsaRoster.Options
        int? LegMinutes(FsaRoute r, FsaAircraft ac)
        {
            if (!FsaAirportFit.Suits(ac.Icao, Rwy(r.Arr))) return null;
            if (r.FlightType == 1 || r.State != 0 || r.Dep.Equals(r.Arr, StringComparison.OrdinalIgnoreCase)) return null;
            if (r.AircraftId > 0 && r.AircraftId != ac.Id) return null;
            if (!FsaFlyNext.Allowed(r, ac)) return null;
            double? d = Nm(r.Dep, r.Arr);
            if (d is double nm && !FsaAircraftRange.CanFly(ac.Icao, nm)) return null;
            int m = d == null && r.DurationMinutes <= 0 ? 0 : FsaScheduleTimes.FlightMinutes(r, ac.Icao, d);
            return m >= FsaRoster.MinLegMinutes ? m : null;
        }
        var byDep = routes.ToLookup(r => r.Dep.Trim().ToUpperInvariant());

        // does any roster of exactly n flights exist? (exhaustive, first found wins)
        bool Exists(string here, FsaAircraft ac, int n, int minutes, bool home, HashSet<int>? first, Stopwatch budget)
        {
            var legs = new List<(string dep, string arr)>();
            bool Go(string at, int used, int depth)
            {
                if (budget.ElapsedMilliseconds > 4000) throw new TimeoutException();
                if (depth == n) return !home || at.Equals(here, StringComparison.OrdinalIgnoreCase);
                int after = n - depth - 1;
                foreach (var g in byDep[at].GroupBy(r => r.Arr.ToUpperInvariant()))
                {
                    foreach (var r in g)
                    {
                        if (depth == 0 && first != null && !first.Contains(r.Id)) continue;
                        if (LegMinutes(r, ac) is not int m) continue;
                        int turn = depth > 0 ? FsaRoster.TurnaroundMinutes : 0;
                        if (used + turn + m + after * (FsaRoster.TurnaroundMinutes + FsaRoster.MinLegMinutes) > minutes) continue;
                        var pair = (r.Dep.ToUpperInvariant(), r.Arr.ToUpperInvariant());
                        if (legs.Contains(pair)) continue;
                        legs.Add(pair);
                        bool ok = Go(pair.Item2, used + turn + m, depth + 1);
                        legs.RemoveAt(legs.Count - 1);
                        if (ok) return true;
                        break;   // one flight per destination, as the builder
                    }
                }
                return false;
            }
            return Go(here, 0, 0);
        }

        // the most of the time any roster of exactly n flights can use (exhaustive, small n only)
        int BestUse(string here, FsaAircraft ac, int n, int minutes, bool home, HashSet<int>? first, Stopwatch budget)
        {
            int best = -1;
            var legs = new List<(string, string)>();
            void Go(string at, int used, int depth)
            {
                if (budget.ElapsedMilliseconds > 6000) throw new TimeoutException();
                if (depth == n) { if (!home || at.Equals(here, StringComparison.OrdinalIgnoreCase)) best = Math.Max(best, used); return; }
                int after = n - depth - 1;
                foreach (var g in byDep[at].GroupBy(r => r.Arr.ToUpperInvariant()))
                    foreach (var r in g)
                    {
                        if (depth == 0 && first != null && !first.Contains(r.Id)) continue;
                        if (LegMinutes(r, ac) is not int m) continue;
                        int turn = depth > 0 ? FsaRoster.TurnaroundMinutes : 0;
                        if (used + turn + m + after * (FsaRoster.TurnaroundMinutes + FsaRoster.MinLegMinutes) > minutes) continue;
                        var pair = (r.Dep.ToUpperInvariant(), r.Arr.ToUpperInvariant());
                        if (legs.Contains(pair)) continue;
                        legs.Add(pair);
                        Go(pair.Item2, used + turn + m, depth + 1);
                        legs.RemoveAt(legs.Count - 1);
                        break;
                    }
            }
            Go(here, 0, 0);
            return best;
        }
        var gaps = new List<string>();
        int compared = 0;
        var problems = new List<string>();
        var low = new List<string>();
        int builds = 0, full = 0, shortOk = 0, shortMissed = 0, unknown = 0, none = 0;
        var times = new List<long>();
        var use = new List<double>();
        var cases = new List<(int flights, double hours, bool home, bool rw)>();
        foreach (int f in new[] { 1, 2, 3, 4, 6 }) foreach (double h in new[] { 4.0, 8, 12 }) foreach (bool home in new[] { true, false }) cases.Add((f, h, home, false));
        if (real != null) foreach (int f in new[] { 3, 4 }) foreach (double h in new[] { 8.0, 12 }) foreach (bool home in new[] { true, false }) cases.Add((f, h, home, true));
        int newLegs = 0;

        foreach (var here in airports)
        {
            var atHere = free.Where(a => a.Location.Equals(here, StringComparison.OrdinalIgnoreCase)).ToList();
            var first = routes.Where(r => r.Dep.Equals(here, StringComparison.OrdinalIgnoreCase) && r.State == 0 && r.FlightType != 1).Select(r => r.Id).ToHashSet();
            // the "any aircraft" choice and, separately, the smallest type here (range and route limits bite hardest)
            if (atHere.Count == 0) continue;
            var smallest = atHere.OrderBy(a => FsaAircraftRange.Of(a.Icao) ?? 99999).First();
            foreach (var (label, fleetChoice) in new[] { ("any", atHere), ($"{smallest.Icao} {smallest.Registration}", new List<FsaAircraft> { smallest }) })
                foreach (var (flights, hours, home, rw) in cases)
                {
                    int minutes = (int)(hours * 60);
                    var q = new FsaRosterRequest(here, flights, minutes, home, fleetChoice, routes, booked, DateTime.UtcNow, Nm, rw ? real : null, FirstLegIds: first, Runway: Rwy);
                    var sw = Stopwatch.StartNew();
                    var r = FsaRoster.Build(q);
                    times.Add(sw.ElapsedMilliseconds);
                    builds++;
                    string tag = $"{here} [{label}] {flights}f {hours}h home={home}{(rw ? " rw" : "")}";
                    if (r.Plan is not { } p)
                    {
                        none++;
                        if (r.Note == null) problems.Add($"{tag}: no roster and no note");
                        CheckMissed(0);
                        continue;
                    }
                    var ac = fleetChoice.FirstOrDefault(a => a.Id == p.AircraftId);
                    if (ac == null) { problems.Add($"{tag}: aircraft {p.AircraftId} not among those offered"); continue; }
                    // the rules
                    if (!p.Legs[0].Dep.Equals(here, StringComparison.OrdinalIgnoreCase)) problems.Add($"{tag}: starts at {p.Legs[0].Dep}");
                    for (int i = 1; i < p.Legs.Count; i++)
                        if (!p.Legs[i].Dep.Equals(p.Legs[i - 1].Arr, StringComparison.OrdinalIgnoreCase)) problems.Add($"{tag}: leg {i + 1} not chained");
                    if (p.DutyMinutes > minutes) problems.Add($"{tag}: {p.DutyMinutes} min over {minutes}");
                    if (p.Legs.Count > flights) problems.Add($"{tag}: {p.Legs.Count} legs, asked {flights}");
                    if (p.Legs.Select(l => l.Dep + ">" + l.Arr).Distinct().Count() != p.Legs.Count) problems.Add($"{tag}: a route twice");
                    if (home && !p.Legs[^1].Arr.Equals(here, StringComparison.OrdinalIgnoreCase)) problems.Add($"{tag}: ends at {p.Legs[^1].Arr}, not home");
                    if (!p.Legs[0].IsNew && !first.Contains(p.Legs[0].RouteId)) problems.Add($"{tag}: first flight {p.Legs[0].Number} not bookable here");
                    foreach (var l in p.Legs)
                    {
                        if (!FsaAirportFit.Suits(ac.Icao, Rwy(l.Arr))) problems.Add($"{tag}: {ac.Icao} into {l.Arr} ({Rwy(l.Arr)!.LengthFt:0} ft)");
                        if (l.IsNew)
                        {
                            newLegs++;
                            if (!rw) { problems.Add($"{tag}: a new route without real-world routes asked"); continue; }
                            if (routes.Any(r => r.Dep.Equals(l.Dep, StringComparison.OrdinalIgnoreCase) && r.Arr.Equals(l.Arr, StringComparison.OrdinalIgnoreCase))) problems.Add($"{tag}: new route {l.Dep}-{l.Arr} is already scheduled");
                            if (Nm(l.Dep, l.Arr) is not double nn || nn < 60 || !FsaAircraftRange.CanFly(ac.Icao, nn)) problems.Add($"{tag}: new route {l.Dep}-{l.Arr} out of range or too short");
                            else if (FsaScheduleTimes.EstimateMinutes(nn, ac.Icao) != l.Minutes) problems.Add($"{tag}: new route {l.Dep}-{l.Arr} time {l.Minutes}");
                            continue;
                        }
                        if (!byId.TryGetValue(l.RouteId, out var route)) { problems.Add($"{tag}: {l.Number} not in the schedule"); continue; }
                        if (!route.Dep.Equals(l.Dep, StringComparison.OrdinalIgnoreCase) || !route.Arr.Equals(l.Arr, StringComparison.OrdinalIgnoreCase)) problems.Add($"{tag}: {l.Number} airports differ from the schedule");
                        if (LegMinutes(route, ac) is not int m) problems.Add($"{tag}: {l.Number} {l.Dep}-{l.Arr} breaks a leg rule for {ac.Icao}");
                        else if (m != l.Minutes) problems.Add($"{tag}: {l.Number} {l.Minutes} min, rules say {m}");
                    }
                    bool isShort = p.Legs.Count < flights;
                    if (isShort != (r.Note != null)) problems.Add($"{tag}: note {(r.Note == null ? "missing" : "on a full roster")}");
                    if (isShort && r.Note is { } note && note.Contains("would make the day"))
                    {
                        // the explanation must not contradict itself: the day it names is over the time
                        var m = System.Text.RegularExpressions.Regex.Match(note, @"would make the day (.+?), over");
                        if (m.Success && ParseHours(m.Groups[1].Value) is int day && day <= minutes) problems.Add($"{tag}: note says {m.Groups[1].Value}, which fits");
                    }
                    if (!isShort && flights <= 3 && !rw)
                    {
                        try
                        {
                            var budget = Stopwatch.StartNew();
                            int bestUse = BestUse(here, ac, flights, minutes, home, first, budget);
                            compared++;
                            if (bestUse - p.DutyMinutes > minutes * 0.15) gaps.Add($"{tag}: used {p.DutyMinutes}, best possible {bestUse} of {minutes} min: " + string.Join(", ", p.Legs.Select(l => $"{l.Dep}-{l.Arr} {l.Minutes}")));
                        }
                        catch (TimeoutException) { }
                    }
                    if (!isShort) { full++; use.Add(p.DutyMinutes / (double)minutes); if (p.DutyMinutes < minutes * 0.6) low.Add($"{tag}: {p.DutyMinutes} of {minutes} min: " + string.Join(", ", p.Legs.Select(l => $"{l.Dep}-{l.Arr} {l.Minutes}"))); }
                    else CheckMissed(p.Legs.Count);

                    void CheckMissed(int got)
                    {
                        // a fuller roster existed? (exhaustive, up to 4 flights, 4 s each)
                        if (flights > 4 || rw) { unknown++; return; }
                        var budget = Stopwatch.StartNew();
                        try
                        {
                            bool exists = fleetChoice.Any(a => Exists(here, a, flights, minutes, home, first, budget));
                            if (exists) { shortMissed++; problems.Add($"{tag}: gave {got} flights, but {flights} exist"); }
                            else shortOk++;
                        }
                        catch (TimeoutException) { unknown++; }
                    }
                }
        }

        // only light aircraft offered: no roster, said why
        if (ga.Count > 0)
        {
            var gr = FsaRoster.Build(new FsaRosterRequest(ga[0].Location, 2, 480, false, new[] { ga[0] }, routes, booked, DateTime.UtcNow, Nm));
            if (gr.Plan != null) problems.Add($"GA aircraft {ga[0].Icao} got a roster");
            output.WriteLine($"GA only: {gr.Note}");
        }

        // "Show another" pressed ten times: every roster different, and the fallback said honestly
        int repeats = 0;
        foreach (var here in airports.Take(5))
        {
            var atHere = free.Where(a => a.Location.Equals(here, StringComparison.OrdinalIgnoreCase)).ToList();
            var avoid = new List<string>();
            for (int i = 0; i < 10; i++)
            {
                var r = FsaRoster.Build(new FsaRosterRequest(here, 3, 480, true, atHere, routes, booked, DateTime.UtcNow, Nm, Avoid: avoid));
                if (r.Plan == null) { output.WriteLine($"another at {here}: none after {i}: {r.Note}"); break; }
                if (avoid.Contains(r.Plan.Signature)) repeats++;
                if (r.Plan.Legs.Count < 3 && avoid.Count > 0) output.WriteLine($"another at {here} #{i + 1}: fell back to {r.Plan.Legs.Count}: {r.Note}");
                avoid.Add(r.Plan.Signature);
            }
        }
        if (repeats > 0) problems.Add($"Show another repeated a roster {repeats} times");

        times.Sort();
        output.WriteLine($"builds {builds}: full {full}, short {shortOk + shortMissed + unknown} (correctly short {shortOk}, missed a full one {shortMissed}, not checked {unknown}), none {none}");
        output.WriteLine($"time per build: median {times[times.Count / 2]} ms, 95th {times[(int)(times.Count * 0.95)]} ms, max {times[^1]} ms");
        if (use.Count > 0) { use.Sort(); output.WriteLine($"time used by full rosters: median {use[use.Count / 2]:P0}, 10th percentile {use[use.Count / 10]:P0}, lowest {use[0]:P0}"); }
        output.WriteLine($"full rosters under 60% of the time: {low.Count}");
        foreach (var x in low.Take(40)) output.WriteLine("  low: " + x);
        output.WriteLine($"new routes used: {newLegs}");
        output.WriteLine($"compared with the best possible use of the time: {compared}; more than 15% short of it: {gaps.Count}");
        foreach (var x in gaps.Take(40)) output.WriteLine("  gap: " + x);
        output.WriteLine($"problems: {problems.Count}");
        foreach (var x in problems.Take(80)) output.WriteLine("  " + x);
    }

    private static int? ParseHours(string text)
    {
        var m = System.Text.RegularExpressions.Regex.Match(text, @"^(?:(\d+) hours? (\d+) minutes?|(\d+) hours?|(\d+) minutes?)$");
        if (!m.Success) return null;
        if (m.Groups[1].Success) return int.Parse(m.Groups[1].Value) * 60 + int.Parse(m.Groups[2].Value);
        if (m.Groups[3].Success) return int.Parse(m.Groups[3].Value) * 60;
        return int.Parse(m.Groups[4].Value);
    }
}
