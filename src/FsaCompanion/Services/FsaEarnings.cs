using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>A flight to estimate: the route's fare and distance, the aircraft's seats (from its own past flights,
/// else its type's), and the pilot whose pay is estimated.</summary>
public sealed record FsaEarningsQuery(string Dep, string Arr, double Fare, double DistanceNm, int AircraftId, string AircraftType,
    int BlockMinutes, int PilotId);

/// <summary>One estimate. Money in v$. <see cref="Basis"/> says what it rests on, in words.</summary>
public sealed record FsaEarningsEstimate(double AirlineIncome, double PassengerRevenue, double CargoRevenue, double Costs,
    double Multiplier, int Passengers, int Seats, double LoadFactor, double? PilotPay, string Basis)
{
    /// <summary>"about 1.3 million v$", "about 640,000 v$": rounded so it does not sound more exact than it is.</summary>
    public static string Money(double v)
    {
        double a = Math.Abs(v);
        string s = a >= 1_000_000 ? (a / 1_000_000).ToString(a >= 10_000_000 ? "0" : "0.0", CultureInfo.InvariantCulture) + " million"
            : a >= 10_000 ? (Math.Round(a / 1000) * 1000).ToString("N0", CultureInfo.InvariantCulture)
            : (Math.Round(a / 100) * 100).ToString("N0", CultureInfo.InvariantCulture);
        return (v < 0 ? "minus " : "") + s + " v$";
    }

    /// <summary>The short form for a list line: "earns the airline about 1.3 million v$, your pay about 4,600 v$".</summary>
    public string Short => "earns the airline about " + Money(AirlineIncome) + (PilotPay is double p ? ", your pay about " + Money(p) : "");
}

/// <summary>What the airline's fares teach: the fare for a distance, how full a flight is at a fare, and the fare
/// that would earn the most on a route.</summary>
public sealed record FsaFareAdvice(double TypicalFare, double CurrentFare, double BestFare, double LoadAtCurrent, double LoadAtBest, int FlightsBehind);

/// <summary>
/// Estimates what a scheduled flight earns before it is booked, learned from the airline's own log (getFlightReports
/// without a pilot: about 2,000 flights, kept, so no extra API call). What FS Airlines pays is known exactly: passenger
/// revenue is the fare times the seats sold with business counting twice and first four times (every one of 1,347 BVI
/// flights checked, 2026-12-02), and the airline's income is (passengers + cargo + packages − the flight's costs) ×
/// the airline's multiplier (the report's income). What is NOT published is how many seats sell at a fare, so that is
/// learned: each past flight gives its own fare (passenger revenue ÷ weighted seats sold), its load (seats sold ÷ the
/// aircraft's seats), and its distance. A fare is compared with the airline's typical fare for the distance (a curve
/// fitted to those flights), and the load at each fare-to-typical ratio is a non-increasing curve fitted to them;
/// flights on the same airport pair then correct it (a small airport fills less). Costs are the type's median per mile.
/// Pure.
/// </summary>
public sealed class FsaEarnings
{
    /// <summary>Weighted seats: what passenger revenue counts (economy 1, business 2, first 4).</summary>
    public static int Weighted(int eco, int bus, int first) => eco + 2 * bus + 4 * first;

    private sealed record Seats(int Eco, int Bus, int First) { public int W => Weighted(Eco, Bus, First); public int Count => Eco + Bus + First; }

    private sealed record Sample(FsaAirlineFlight F, double Fare, double Ratio, double Load, Seats Cap);

    private readonly List<Sample> _samples = new();
    private readonly Dictionary<int, Seats> _seatsByAircraft = new();
    private readonly Dictionary<string, Seats> _seatsByType = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, double> _costPerNmByType = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, double> _payPerHourByPilot = new();
    private double _costShare = 0.1;
    private double _cargoPerNmPerSeat;
    private double _a = 4.65, _b = 0.6;   // typical fare = a × distance^b, refitted from the log
    private readonly double[] _edges = { 0, 0.8, 1.0, 1.15, 1.3, 1.5, 1.75, 2.0, 2.5, 3.0, 99 };
    private double[] _loadByBucket = Array.Empty<double>();
    private int[] _countByBucket = Array.Empty<int>();
    public double Multiplier { get; private set; } = 1;
    public int FlightsLearned => _samples.Count;

    /// <summary>Learns from the airline's log. Charters (their own pricing) and flights with nothing sold are left out
    /// of the fares; every flight counts for seats, costs and pay.</summary>
    public static FsaEarnings Learn(IReadOnlyList<FsaAirlineFlight> log)
    {
        var e = new FsaEarnings();
        var recent = log.Where(f => f.Multiplier > 0).OrderByDescending(f => f.When ?? DateTime.MinValue).Take(50).ToList();
        if (recent.Count > 0) e.Multiplier = recent.GroupBy(f => f.Multiplier).OrderByDescending(g => g.Count()).First().Key;

        foreach (var g in log.Where(f => f.AircraftId > 0).GroupBy(f => f.AircraftId))
            e._seatsByAircraft[g.Key] = new Seats(g.Max(f => f.PaxEconomy), g.Max(f => f.PaxBusiness), g.Max(f => f.PaxFirst));
        foreach (var g in log.Where(f => f.AircraftType.Length > 0 && f.AircraftId > 0).GroupBy(f => f.AircraftType, StringComparer.OrdinalIgnoreCase))
        {
            var caps = g.Select(f => e._seatsByAircraft[f.AircraftId]).Distinct().OrderBy(s => s.W).ToList();
            e._seatsByType[g.Key] = caps[caps.Count / 2];
        }

        // costs: what the report took off before the multiplier, per mile by type (median of at least 5), else a share
        var costs = log.Where(f => f.Multiplier > 0 && f.Distance >= 50 && Revenue(f) > 0)
            .Select(f => (f.AircraftType, perNm: Cost(f) / f.Distance, share: Cost(f) / Revenue(f))).Where(x => x.perNm >= 0).ToList();
        if (costs.Count > 0) e._costShare = Median(costs.Select(x => x.share));
        foreach (var g in costs.GroupBy(x => x.AircraftType, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() >= 5))
            e._costPerNmByType[g.Key] = Median(g.Select(x => x.perNm));

        // cargo: small next to the passengers; per mile per weighted seat, median
        var cargo = log.Where(f => f.Distance >= 50 && f.AircraftId > 0 && e._seatsByAircraft[f.AircraftId].W > 0)
            .Select(f => f.CargoIncome / f.Distance / e._seatsByAircraft[f.AircraftId].W).ToList();
        if (cargo.Count > 0) e._cargoPerNmPerSeat = Median(cargo);

        foreach (var g in log.Where(f => f.Hours > 0.2 && f.Salary > 0).GroupBy(f => f.PilotId))
            e._payPerHourByPilot[g.Key] = Median(g.OrderByDescending(f => f.When ?? DateTime.MinValue).Take(30).Select(f => f.Salary / f.Hours));

        // fares: each scheduled flight's own fare, from what its passengers paid
        var raw = new List<(FsaAirlineFlight f, double fare, Seats cap)>();
        foreach (var f in log)
        {
            if (f.Number.Equals("CHARTER", StringComparison.OrdinalIgnoreCase) || f.Distance < 50 || f.AircraftId <= 0) continue;
            int sold = Weighted(f.PaxEconomy, f.PaxBusiness, f.PaxFirst);
            var cap = e._seatsByAircraft[f.AircraftId];
            if (sold <= 0 || cap.W <= 0 || f.PaxIncome <= 0) continue;
            raw.Add((f, f.PaxIncome / sold, cap));
        }
        if (raw.Count >= 20)
        {
            // log(fare) = log(a) + b log(distance), least squares
            var xs = raw.Select(r => Math.Log(r.f.Distance)).ToList();
            var ys = raw.Select(r => Math.Log(r.fare)).ToList();
            double mx = xs.Average(), my = ys.Average();
            double sxx = xs.Sum(x => (x - mx) * (x - mx));
            if (sxx > 0)
            {
                e._b = xs.Zip(ys).Sum(p => (p.First - mx) * (p.Second - my)) / sxx;
                e._a = Math.Exp(my - e._b * mx);
            }
        }
        foreach (var (f, fare, cap) in raw)
            e._samples.Add(new Sample(f, fare, fare / e.TypicalFare(f.Distance), Math.Min(1, Weighted(f.PaxEconomy, f.PaxBusiness, f.PaxFirst) / (double)cap.W), cap));
        e.FitLoadCurve();
        return e;
    }

    /// <summary>What the airline's fares say a route of this length usually charges.</summary>
    public double TypicalFare(double distanceNm) => _a * Math.Pow(Math.Max(50, distanceNm), _b);

    private int Bucket(double ratio)
    {
        for (int i = 0; i < _edges.Length - 1; i++) if (ratio < _edges[i + 1]) return i;
        return _edges.Length - 2;
    }

    /// <summary>The load in each fare-ratio bucket, never rising as the fare rises (pooled where it would); a bucket
    /// with no flights lies in proportion between its neighbours, a fare below every flight takes the cheapest one's,
    /// and a high fare beyond every flight keeps falling 10 points per step.</summary>
    private void FitLoadCurve()
    {
        int n = _edges.Length - 1;
        var sum = new double[n]; var cnt = new int[n];
        foreach (var s in _samples) { int b = Bucket(s.Ratio); sum[b] += s.Load; cnt[b]++; }
        _countByBucket = cnt;
        // pool adjacent violators, weighted by flights
        var blocks = new List<(double mean, int weight, int from, int to)>();
        for (int i = 0; i < n; i++)
        {
            if (cnt[i] == 0) continue;
            blocks.Add((sum[i] / cnt[i], cnt[i], i, i));
            while (blocks.Count > 1 && blocks[^2].mean < blocks[^1].mean)
            {
                var b2 = blocks[^1]; var b1 = blocks[^2];
                blocks.RemoveRange(blocks.Count - 2, 2);
                int w = b1.weight + b2.weight;
                blocks.Add(((b1.mean * b1.weight + b2.mean * b2.weight) / w, w, b1.from, b2.to));
            }
        }
        _loadByBucket = new double[n];
        if (blocks.Count == 0) { for (int i = 0; i < n; i++) _loadByBucket[i] = Math.Max(0.2, 1 - 0.1 * Math.Max(0, i - 5)); return; }
        foreach (var b in blocks) for (int i = b.from; i <= b.to; i++) _loadByBucket[i] = b.mean;
        int firstSeen = blocks[0].from, lastSeen = blocks[^1].to;
        for (int i = 0; i < firstSeen; i++) _loadByBucket[i] = blocks[0].mean;
        // a bucket with no flights between two that have some: in proportion between them
        var seen = Enumerable.Range(0, n).Where(i => cnt[i] > 0).ToList();
        for (int k = 0; k + 1 < seen.Count; k++)
            for (int i = seen[k] + 1; i < seen[k + 1]; i++)
                _loadByBucket[i] = _loadByBucket[seen[k]] + (_loadByBucket[seen[k + 1]] - _loadByBucket[seen[k]]) * (i - seen[k]) / (double)(seen[k + 1] - seen[k]);
        for (int i = lastSeen + 1; i < n; i++) _loadByBucket[i] = Math.Max(0.05, _loadByBucket[i - 1] - 0.1);
    }

    /// <summary>The load the airline's fares predict at a fare-to-typical ratio (0 to 1).</summary>
    public double LoadAt(double ratio) => _loadByBucket.Length == 0 ? 1 : _loadByBucket[Bucket(ratio)];

    /// <summary>How many seats the aircraft has (the most of each class the airline's log saw it carry), else its
    /// type's; null when the log has neither.</summary>
    public int? SeatCount(int aircraftId, string type) => SeatsFor(aircraftId, type)?.Count;

    private Seats? SeatsFor(int aircraftId, string type) =>
        _seatsByAircraft.TryGetValue(aircraftId, out var s) && s.W > 0 ? s
        : type.Length > 0 && _seatsByType.TryGetValue(type, out var t) && t.W > 0 ? t : null;

    /// <summary>The airport pair's own correction: how its flights' loads compared with the curve (same direction
    /// first, else the other way), shrunk toward none while there are few. Also how many flights it rests on.</summary>
    private (double adjust, int flights) PairAdjust(string dep, string arr)
    {
        List<Sample> Pair(string a, string b) => _samples.Where(s => s.F.Dep.Equals(a, StringComparison.OrdinalIgnoreCase) && s.F.Arr.Equals(b, StringComparison.OrdinalIgnoreCase)).ToList();
        var same = Pair(dep, arr);
        var use = same.Count > 0 ? same : Pair(arr, dep);
        if (use.Count == 0)
        {
            // no flights on the pair: the two airports' own flights, shrunk harder
            var near = _samples.Where(s => s.F.Dep.Equals(dep, StringComparison.OrdinalIgnoreCase) || s.F.Arr.Equals(arr, StringComparison.OrdinalIgnoreCase)
                                           || s.F.Dep.Equals(arr, StringComparison.OrdinalIgnoreCase) || s.F.Arr.Equals(dep, StringComparison.OrdinalIgnoreCase)).ToList();
            if (near.Count == 0) return (0, 0);
            double r0 = near.Average(s => s.Load - LoadAt(s.Ratio));
            return (Math.Min(0, r0) * near.Count / (near.Count + 10.0), 0);
        }
        double r = use.Average(s => s.Load - LoadAt(s.Ratio));
        return (r * use.Count / (use.Count + 2.0), use.Count);
    }

    /// <summary>The estimate for one flight, or null when the aircraft's seats are not known from any past flight.</summary>
    public FsaEarningsEstimate? Estimate(FsaEarningsQuery q)
    {
        if (q.Fare <= 0 || q.DistanceNm < 1 || SeatsFor(q.AircraftId, q.AircraftType) is not { } seats) return null;
        double ratio = q.Fare / TypicalFare(q.DistanceNm);
        var (adj, onPair) = PairAdjust(q.Dep, q.Arr);
        double load = Math.Clamp(LoadAt(ratio) + adj, 0.05, 1);
        double paxRev = q.Fare * seats.W * load;
        double cargoRev = _cargoPerNmPerSeat * q.DistanceNm * seats.W;
        double costs = _costPerNmByType.TryGetValue(q.AircraftType, out double perNm) ? perNm * q.DistanceNm : _costShare * (paxRev + cargoRev);
        double income = (paxRev + cargoRev - costs) * Multiplier;
        double? pay = _payPerHourByPilot.TryGetValue(q.PilotId, out double ph) && q.BlockMinutes > 0 ? ph * q.BlockMinutes / 60.0 : null;
        string basis = onPair > 0
            ? $"from {onPair} earlier {(onPair == 1 ? "flight" : "flights")} on this route and the airline's {FlightsLearned} recent flights"
            : $"from the airline's {FlightsLearned} recent flights (none on this route yet)";
        int pax = (int)Math.Round(seats.Count * load);
        return new FsaEarningsEstimate(income, paxRev, cargoRev, costs, Multiplier, pax, seats.Count, load, pay, basis);
    }

    /// <summary>
    /// The fare that would earn the most on a route of this length (fare × load is highest), searched only where the
    /// airline has flown at least 20 flights at that fare ratio, so the advice never rests on a guess about fares
    /// nobody has tried. Null with too few flights.
    /// </summary>
    public FsaFareAdvice? Advise(string dep, string arr, double distanceNm, double currentFare)
    {
        if (_samples.Count < 50 || distanceNm < 50 || currentFare <= 0) return null;
        double typical = TypicalFare(distanceNm);
        var (adj, onPair) = PairAdjust(dep, arr);
        double Load(double r) => Math.Clamp(LoadAt(r) + adj, 0.05, 1);
        double bestR = 0, bestV = -1;
        for (double r = 0.6; r <= 3.0001; r += 0.05)
        {
            if (_countByBucket[Bucket(r)] < 20) continue;
            double v = r * Load(r);
            if (v > bestV + 1e-9) { bestV = v; bestR = r; }
        }
        if (bestV < 0) return null;
        double best = Math.Round(bestR * typical / 5) * 5;
        double cr = currentFare / typical;
        return new FsaFareAdvice(Math.Round(typical / 5) * 5, currentFare, best, Load(cr), Load(bestR), onPair);
    }

    /// <summary>The aircraft last flown between the two airports (either way), for an estimate when none of the
    /// airline's aircraft is free at the departure; null when nobody has flown it.</summary>
    public (int aircraftId, string type)? LastFlownOn(string dep, string arr)
    {
        var s = _samples.Where(x => (x.F.Dep.Equals(dep, StringComparison.OrdinalIgnoreCase) && x.F.Arr.Equals(arr, StringComparison.OrdinalIgnoreCase))
                                    || (x.F.Dep.Equals(arr, StringComparison.OrdinalIgnoreCase) && x.F.Arr.Equals(dep, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(x => x.F.When ?? DateTime.MinValue).FirstOrDefault();
        return s == null ? null : (s.F.AircraftId, s.F.AircraftType);
    }

    private static double Revenue(FsaAirlineFlight f) => f.PaxIncome + f.CargoIncome + f.PackagesIncome;
    private static double Cost(FsaAirlineFlight f) => Revenue(f) - f.Earned / f.Multiplier;

    private static double Median(IEnumerable<double> values)
    {
        var v = values.Where(x => !double.IsNaN(x) && !double.IsInfinity(x)).OrderBy(x => x).ToList();
        if (v.Count == 0) return 0;
        return v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2;
    }
}

/// <summary>The Estimate earnings window's lines for a route (pure): the route, an estimate for each type of the
/// airline's aircraft free at the departure (or the one last flown on it), what the money is made of, and what the
/// airline's flights say about the fare.</summary>
public static class FsaEarningsReport
{
    public const int MaxTypes = 5;

    public static List<string> Lines(FsaRoute route, double? distanceNm, FsaEarnings? model, IReadOnlyList<FsaAircraft>? fleet,
        int pilotId, Func<FsaAircraft, string> typeName)
    {
        var lines = new List<string>();
        string head = $"{route.Number}, {route.Dep} to {route.Arr}";
        if (route.Price <= 0) { lines.Add(head + ": the route has no fare set, so there is nothing to estimate."); return lines; }
        if (distanceNm is not double nm) { lines.Add(head + FormattableString.Invariant($", fare {route.Price:N0} v$: no estimate, the airports are not in your navigation database.")); return lines; }
        lines.Add(head + FormattableString.Invariant($", {nm:N0} nautical miles, fare {route.Price:N0} v$."));
        if (model == null) { lines.Add("No estimate: the airline's flights could not be read to learn from."); return lines; }

        var free = (fleet ?? Array.Empty<FsaAircraft>())
            .Where(a => a.Location.Equals(route.Dep, StringComparison.OrdinalIgnoreCase) && a.FreeForBooking && FsaFlyNext.Allowed(route, a)
                        && FsaTraining.FitsFlight(a, FsaTraining.IsTrainingRoute(route)))
            .GroupBy(a => a.Icao, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(a => a.Condition).First()).ToList();
        var shown = new List<(string label, FsaEarningsEstimate e)>();
        foreach (var a in free)
        {
            if (model.Estimate(new FsaEarningsQuery(route.Dep, route.Arr, route.Price, nm, a.Id, a.Icao, route.DurationMinutes, pilotId)) is { } e)
                shown.Add(($"{typeName(a)}, {a.Registration}", e));
        }
        shown = shown.OrderByDescending(x => x.e.AirlineIncome).Take(MaxTypes).ToList();
        if (shown.Count == 0 && model.LastFlownOn(route.Dep, route.Arr) is { } last
            && model.Estimate(new FsaEarningsQuery(route.Dep, route.Arr, route.Price, nm, last.aircraftId, last.type, route.DurationMinutes, pilotId)) is { } le)
        {
            lines.Add($"None of the airline's aircraft that can fly it is free at {route.Dep} now; estimated with the {last.type} last flown on it.");
            shown.Add((last.type, le));
        }
        if (shown.Count == 0) { lines.Add($"No estimate: none of the airline's aircraft at {route.Dep} has flown with passengers recently, so their seats are not known."); return lines; }
        foreach (var (label, e) in shown)
            lines.Add(FormattableString.Invariant($"{label}: about {e.Passengers} of {e.Seats} seats ({e.LoadFactor:P0} full), ") + e.Short + ".");
        var top = shown[0].e;
        lines.Add($"For the first: passengers about {FsaEarningsEstimate.Money(top.PassengerRevenue)}, cargo about {FsaEarningsEstimate.Money(top.CargoRevenue)}, " +
                  $"costs about {FsaEarningsEstimate.Money(top.Costs)}, times the airline's multiplier of {top.Multiplier.ToString("0.##", CultureInfo.InvariantCulture)}.");
        lines.Add($"Estimated {top.Basis}. Packages you load pay on top.");
        if (model.Advise(route.Dep, route.Arr, nm, route.Price) is { } adv) lines.AddRange(FareLines(adv));
        lines.Add("An estimate: FS Airlines does not publish how many seats sell at a fare, so this is learned from the airline's own flights.");
        return lines;
    }

    public static List<string> FareLines(FsaFareAdvice adv)
    {
        var l = new List<string>
        {
            FormattableString.Invariant($"Fare: about {adv.TypicalFare:N0} v$ is typical on the airline for a route this long; this one charges {adv.CurrentFare:N0}."),
        };
        if (adv.BestFare > adv.CurrentFare * 1.05)
            l.Add(FormattableString.Invariant($"The airline's flights suggest about {adv.BestFare:N0} v$ would earn the most: fewer passengers (about {adv.LoadAtBest:P0} full against {adv.LoadAtCurrent:P0}) paying more each."));
        else if (adv.BestFare < adv.CurrentFare * 0.95)
            l.Add(FormattableString.Invariant($"The airline's flights suggest about {adv.BestFare:N0} v$ would earn more: fuller flights (about {adv.LoadAtBest:P0} full against {adv.LoadAtCurrent:P0})."));
        else
            l.Add("That is about the fare that earns the most.");
        return l;
    }
}
