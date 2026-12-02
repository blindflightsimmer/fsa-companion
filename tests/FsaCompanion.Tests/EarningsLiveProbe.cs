using System.Text.Json;
using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>Manual: FSA_LIVE=1 measures the earnings estimate on the kept airline log in %APPDATA%\FSACompanion\apicache:
/// it learns from the older 70% of the flights and estimates the newest 30% at the fares they flew, against what they
/// really earned. No FS Airlines API calls.</summary>
public class EarningsLiveProbe(ITestOutputHelper output)
{
    [Fact]
    public void Estimate_the_newest_flights_from_the_older_ones()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1") return;
        string app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FSACompanion");
        var gate = new FsaCallGate((_, _) => throw new InvalidOperationException("no API calls here"), folder: Path.Combine(app, "apicache"));
        string kept = gate.Peek("getFlightReports", new Dictionary<string, string>()) ?? throw new InvalidOperationException("no kept log");
        using var doc = JsonDocument.Parse(kept);
        var rows = (doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement : doc.RootElement.GetProperty("data")).EnumerateArray()
            .Select(FsaApiClient.ParseAirlineFlight).OrderBy(f => f.When ?? DateTime.MinValue).ToList();
        int cut = rows.Count * 7 / 10;
        var model = FsaEarnings.Learn(rows.Take(cut).ToList());
        output.WriteLine($"learned from {model.FlightsLearned} fares, multiplier {model.Multiplier}; typical fare 500 nm {model.TypicalFare(500):0}, 2000 nm {model.TypicalFare(2000):0}, 6000 nm {model.TypicalFare(6000):0}");
        foreach (double r in new[] { 0.7, 0.9, 1.0, 1.2, 1.4, 1.6, 1.9, 2.2, 2.7 }) output.WriteLine($"  load at {r:0.0}x typical: {model.LoadAt(r):0.000}");
        var errs = new List<double>(); var loadErr = new List<double>();
        int skipped = 0;
        foreach (var f in rows.Skip(cut))
        {
            int sold = FsaEarnings.Weighted(f.PaxEconomy, f.PaxBusiness, f.PaxFirst);
            if (f.Number == "CHARTER" || sold <= 0 || f.PaxIncome <= 0 || f.Distance < 50 || f.Earned <= 0) { skipped++; continue; }
            double fare = f.PaxIncome / sold;
            var est = model.Estimate(new FsaEarningsQuery(f.Dep, f.Arr, fare, f.Distance, f.AircraftId, f.AircraftType, f.BlockMinutes, f.PilotId));
            if (est == null) { skipped++; continue; }
            // packages are loaded by the pilot, not sold by the fare: compared without them
            double actual = f.Earned - f.PackagesIncome * f.Multiplier;
            if (actual <= 0) { skipped++; continue; }
            errs.Add(Math.Abs(est.AirlineIncome - actual) / actual);
            loadErr.Add(Math.Abs(est.LoadFactor - (est.Seats > 0 ? (f.PaxEconomy + f.PaxBusiness + f.PaxFirst) / (double)est.Seats : 0)));
        }
        double Med(List<double> v) { var s = v.OrderBy(x => x).ToList(); return s.Count == 0 ? double.NaN : s[s.Count / 2]; }
        double P(List<double> v, double p) { var s = v.OrderBy(x => x).ToList(); return s.Count == 0 ? double.NaN : s[(int)(p * (s.Count - 1))]; }
        output.WriteLine($"estimated {errs.Count}, skipped {skipped}: income error median {Med(errs):P1}, 80th {P(errs, .8):P1}, 95th {P(errs, .95):P1}; within 10%: {errs.Count(e => e <= .1) / (double)errs.Count:P0}, within 25%: {errs.Count(e => e <= .25) / (double)errs.Count:P0}");
        output.WriteLine($"load error median {Med(loadErr):0.000}, 90th {P(loadErr, .9):0.000}");
        foreach (var (d, a, nm, fare) in new[] { ("CYVR", "CYYZ", 1808.0, 445.0), ("EDDF", "EGLL", 353.0, 126.0), ("KLAX", "EGLL", 4735.0, 1020.0) })
            if (model.Advise(d, a, nm, fare) is { } adv)
                output.WriteLine($"{d}-{a}: typical {adv.TypicalFare}, now {adv.CurrentFare} (load {adv.LoadAtCurrent:0.00}), best {adv.BestFare} (load {adv.LoadAtBest:0.00}), {adv.FlightsBehind} on the pair");
    }
}
