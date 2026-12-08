using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>
/// Pure: a journey to an airport over the airline's scheduled flights, one connecting to the next. The fewest
/// flights; among journeys of that many, the shortest way round. Training flights are not part of a journey.
/// </summary>
public static class FsaJourney
{
    public const int MaxFlights = 4;

    public sealed record Leg(string Dep, string Arr, double? Nm);

    /// <summary>The flights in order; empty when <paramref name="to"/> cannot be reached in <see cref="MaxFlights"/>
    /// flights (or the pilot is already there).</summary>
    public static List<Leg> Find(IEnumerable<FsaRoute> routes, string from, string to, Func<string, string, double?> distanceNm)
    {
        from = from.Trim().ToUpperInvariant(); to = to.Trim().ToUpperInvariant();
        if (from.Length == 0 || to.Length == 0 || from == to) return new List<Leg>();
        var next = new Dictionary<string, HashSet<string>>();
        foreach (var r in routes.Where(r => r.FlightType != 1))
        {
            string d = r.Dep.Trim().ToUpperInvariant(), a = r.Arr.Trim().ToUpperInvariant();
            if (d.Length == 0 || a.Length == 0 || d == a) continue;
            if (!next.TryGetValue(d, out var set)) next[d] = set = new HashSet<string>();
            set.Add(a);
        }
        // by number of flights, then by distance: each round keeps the shortest way to every airport reached in it
        var best = new Dictionary<string, (double Nm, List<Leg> Path)> { [from] = (0, new List<Leg>()) };
        var frontier = new Dictionary<string, (double Nm, List<Leg> Path)>(best);
        for (int flights = 1; flights <= MaxFlights && frontier.Count > 0; flights++)
        {
            var reached = new Dictionary<string, (double Nm, List<Leg> Path)>();
            foreach (var (at, (nm, path)) in frontier)
            {
                if (!next.TryGetValue(at, out var outs)) continue;
                foreach (string a in outs)
                {
                    if (best.ContainsKey(a)) continue;   // reached with fewer flights already
                    double? leg = distanceNm(at, a);
                    double total = nm + (leg ?? 500);
                    if (reached.TryGetValue(a, out var have) && have.Nm <= total) continue;
                    reached[a] = (total, path.Append(new Leg(at, a, leg)).ToList());
                }
            }
            if (reached.TryGetValue(to, out var found)) return found.Path;
            foreach (var kv in reached) best[kv.Key] = kv.Value;
            frontier = reached;
        }
        return new List<Leg>();
    }

    /// <summary>"3 flights, 1,240 nautical miles in all." then one line a flight.</summary>
    public static List<string> Lines(IReadOnlyList<Leg> legs, Func<string, string> place)
    {
        var inv = CultureInfo.InvariantCulture;
        var lines = new List<string>();
        double total = legs.Sum(l => l.Nm ?? 0);
        lines.Add(legs.Count == 1
            ? $"1 scheduled flight goes there direct{(total > 0 ? $", {total.ToString("N0", inv)} nautical miles" : "")}."
            : $"{legs.Count} flights{(total > 0 ? $", {total.ToString("N0", inv)} nautical miles in all" : "")}.");
        for (int i = 0; i < legs.Count; i++)
            lines.Add($"Flight {i + 1}: {place(legs[i].Dep)} to {place(legs[i].Arr)}{(legs[i].Nm is double nm ? $", {nm.ToString("N0", inv)} nautical miles" : "")}.");
        return lines;
    }
}
