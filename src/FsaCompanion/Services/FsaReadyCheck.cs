using System.Globalization;
using System.Text.RegularExpressions;

namespace FsaCompanion.Services;

/// <summary>What the ready-to-fly check compares: the booking (API + briefing) and the simulator right now.</summary>
public sealed record FsaReadyInputs(
    string BookedIcao, string BookedTypeName, string SimIcao,
    double? DistanceFromDepartureNm, string DepartureIcao,
    double SimFuelKg, double? EstimatedFuelKg,
    double SimZfwKg, double? ExpectedZfwKg,
    double SimTotalKg, double? MaxTakeOffKg);

/// <summary>
/// The silent check before Fly!: says nothing when all is well, otherwise the mismatches, one sentence each. The
/// thresholds are the client's own failure points where known — it aborts an overweight flight ("Flight is
/// overweight"), shows a zero-fuel-weight difference in red on Confirm Flight (measured 2026-11-27: +62,700 kg), and
/// starts its fuel accounting from what is loaded. Pure.
/// </summary>
public static class FsaReadyCheck
{
    public const double AwayFromDepartureNm = 3, ZfwToleranceKg = 1500, ZfwToleranceFraction = 0.05;

    public static List<string> Evaluate(FsaReadyInputs i)
    {
        var w = new List<string>();
        if (i.BookedIcao.Length > 0 && i.SimIcao.Length > 0 && !string.Equals(i.BookedIcao, i.SimIcao, StringComparison.OrdinalIgnoreCase))
            w.Add($"The simulator aircraft is a {i.SimIcao}; the booked aircraft is {i.BookedTypeName}.");
        if (i.DistanceFromDepartureNm is double d && d > AwayFromDepartureNm)
            w.Add(FormattableString.Invariant($"You are {d:N0} nautical miles from the departure airport, {i.DepartureIcao}."));
        if (i.EstimatedFuelKg is double est && est > 0 && i.SimFuelKg < est)
            w.Add(FormattableString.Invariant($"Fuel on board is {FsaWeight.Text(i.SimFuelKg)}, less than the briefing's estimate of {FsaWeight.Text(est)}."));
        if (i.ExpectedZfwKg is double zfw && zfw > 0)
        {
            double diff = i.SimZfwKg - zfw;
            if (Math.Abs(diff) > Math.Max(ZfwToleranceKg, zfw * ZfwToleranceFraction))
                w.Add(FormattableString.Invariant($"The simulator's zero fuel weight is {FsaWeight.Text(i.SimZfwKg)}; FS Airlines expects {FsaWeight.Text(zfw)}, ") +
                      FormattableString.Invariant($"{FsaWeight.Text(Math.Abs(diff))} {(diff > 0 ? "heavier" : "lighter")}. Adjust the payload."));
        }
        if (i.MaxTakeOffKg is double mtow && mtow > 0 && i.SimTotalKg > mtow)
            w.Add(FormattableString.Invariant($"The take-off weight is {FsaWeight.Text(i.SimTotalKg)}, over the maximum of {FsaWeight.Text(mtow)}. FS Airlines aborts an overweight flight."));
        return w;
    }

    /// <summary>A kilogram figure from a briefing line ("ZFW: 64,300 kg", "Estimated fuel: 2,317 kg").</summary>
    public static double? BriefingKg(FsaBriefing? b, string label)
    {
        var line = b?.Sections.SelectMany(s => s.Lines).FirstOrDefault(l => l.StartsWith(label + ":", StringComparison.OrdinalIgnoreCase));
        if (line == null) return null;
        var m = Regex.Match(line, @":\s*([\d.,]+)\s*kg");
        if (!m.Success) return null;
        string digits = Regex.Replace(m.Groups[1].Value, @"[^\d]", "");
        return double.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out double v) ? v : null;
    }
}
