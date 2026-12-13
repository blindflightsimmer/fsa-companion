namespace FsaCompanion.Services;

/// <summary>
/// Pure: a fuel check against the SimBrief plan, as airline crews make at points along the route. The plan's
/// waypoints give the planned and minimum fuel on board; the check finds the plan's figure for where the aircraft is
/// (by its distance to the destination, so it still works off the planned route) and compares the fuel on board.
/// The expected landing fuel is the plan's landing fuel moved by today's difference. Below the plan's minimum for
/// that point, or an expected landing fuel under the alternate fuel plus the final reserve, is a warning to speak.
/// </summary>
public sealed class FsaFuelCheck
{
    private readonly List<(double toGoNm, double planKg, double minKg)> _points;
    private readonly double _landingKg, _alternatePlusReserveKg;

    public FsaFuelCheck(IReadOnlyList<FsaNavFix> navlog, double destLat, double destLon, double plannedLandingKg, double alternateKg, double reserveKg)
    {
        _points = navlog.Where(f => f.FuelPlanKg > 0)
            .Select(f => (Nm(f.Lat, f.Lon, destLat, destLon), f.FuelPlanKg, f.FuelMinKg))
            .OrderByDescending(p => p.Item1).ToList();
        _landingKg = plannedLandingKg;
        _alternatePlusReserveKg = alternateKg + reserveKg;
    }

    /// <summary>The plan has fuel figures to check against.</summary>
    public bool Usable => _points.Count >= 2 && _landingKg > 0;

    /// <summary>The plan's fuel on board and minimum for a point this far from the destination (interpolated between
    /// waypoints; clamped at both ends).</summary>
    public (double planKg, double minKg) PlannedAt(double toGoNm)
    {
        if (_points.Count == 0) return (0, 0);
        if (toGoNm >= _points[0].toGoNm) return (_points[0].planKg, _points[0].minKg);
        for (int i = 1; i < _points.Count; i++)
        {
            var (a, b) = (_points[i - 1], _points[i]);
            if (toGoNm >= b.toGoNm)
            {
                double f = a.toGoNm - b.toGoNm < 0.1 ? 0 : (a.toGoNm - toGoNm) / (a.toGoNm - b.toGoNm);
                return (a.planKg + (b.planKg - a.planKg) * f, a.minKg + (b.minKg - a.minKg) * f);
            }
        }
        return (_points[^1].planKg, _points[^1].minKg);
    }

    /// <summary>The fuel that may be burned on top of the plan to save time, kilograms: half of what there is above both
    /// the plan's minimum here and the alternate fuel plus final reserve at landing, so half always stays in hand.</summary>
    public double SpareKg(double fuelOnBoardKg, double toGoNm)
    {
        var (plan, min) = PlannedAt(toGoNm);
        return Math.Max(0, Math.Min(fuelOnBoardKg - min, _landingKg + fuelOnBoardKg - plan - _alternatePlusReserveKg) / 2);
    }

    /// <summary>The check's message lines and, when the fuel needs acting on, the warning to speak.</summary>
    public (List<string> lines, string? warning) Check(string where, double fuelOnBoardKg, double toGoNm)
    {
        var (plan, min) = PlannedAt(toGoNm);
        double diff = fuelOnBoardKg - plan;
        double landing = _landingKg + diff;
        string verdict = Math.Abs(diff) < Math.Max(100, plan * 0.01) ? "on plan" : $"{FsaWeight.Text(Math.Abs(Math.Round(diff / 10) * 10))} {(diff > 0 ? "above" : "below")} plan";
        var l = new List<string>
        {
            $"Fuel check {where}, {Math.Round(toGoNm).ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} nautical miles from the destination.",
            $"Fuel on board {FsaWeight.Text(Math.Round(fuelOnBoardKg / 10) * 10)}, plan {FsaWeight.Text(Math.Round(plan / 10) * 10)}: {verdict}.",
            $"Expected landing fuel about {FsaWeight.Text(Math.Max(0, Math.Round(landing / 10) * 10))} (planned {FsaWeight.Text(_landingKg)}).",
        };
        if (min > 0) l.Add($"The plan's minimum here is {FsaWeight.Text(Math.Round(min / 10) * 10)}.");
        string? warning = null;
        if (min > 0 && fuelOnBoardKg < min)
            warning = $"Fuel warning: {FsaWeight.Text(Math.Round(fuelOnBoardKg / 10) * 10)} on board, below the plan's minimum of {FsaWeight.Text(Math.Round(min / 10) * 10)} for this point.";
        else if (_alternatePlusReserveKg > 0 && landing < _alternatePlusReserveKg)
            warning = $"Fuel warning: expected landing fuel about {FsaWeight.Text(Math.Max(0, Math.Round(landing / 10) * 10))}, less than the alternate fuel and final reserve, {FsaWeight.Text(_alternatePlusReserveKg)}.";
        if (warning != null) l.Insert(0, warning);
        return (l, warning);
    }

    internal static double Nm(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 3440.065;
        double dLat = (lat2 - lat1) * Math.PI / 180, dLon = (lon2 - lon1) * Math.PI / 180;
        double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(lat1 * Math.PI / 180) * Math.Cos(lat2 * Math.PI / 180) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * R * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }
}
