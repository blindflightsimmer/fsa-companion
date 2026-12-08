using System.Globalization;
using System.Text.RegularExpressions;

namespace FsaCompanion.Services;

/// <summary>What the ready-to-fly check compares: the booking (API + briefing) and the simulator right now.</summary>
public sealed record FsaReadyInputs(
    string BookedIcao, string BookedTypeName, string SimIcao,
    double? DistanceFromDepartureNm, string DepartureIcao,
    double SimFuelKg, double? EstimatedFuelKg,
    double SimZfwKg, double? ExpectedZfwKg,
    double SimTotalKg, double? MaxTakeOffKg)
{
    /// <summary>The simulator aircraft's own empty weight, when the simulator reports it.</summary>
    public double? SimEmptyKg { get; init; }
    /// <summary>The empty weight FS Airlines counts for the type (the briefing's DOW).</summary>
    public double? ExpectedDowKg { get; init; }
    /// <summary>The type's maximum zero fuel weight as SimBrief has it, when known.</summary>
    public double? MaxZeroFuelKg { get; init; }
    /// <summary>The zero fuel weight of the pilot's SimBrief plan for THIS booking (same airports and type), when
    /// there is one: the aircraft is loaded to the plan, so the simulator is checked against it, not against FS
    /// Airlines' figure (which is for its own generic aircraft and can be more than the add-on can weigh).</summary>
    public double? PlanZfwKg { get; init; }
    /// <summary>The maximum zero fuel weight of the pilot's SimBrief airframe for the type, and what to call it.</summary>
    public double? AirframeMzfwKg { get; init; }
    public string AirframeName { get; init; } = "";
}

/// <summary>
/// The silent check before Fly!: says nothing when all is well, otherwise the mismatches, one sentence each. The
/// thresholds are the client's own failure points where known — it aborts an overweight flight ("Flight is
/// overweight"), shows a zero-fuel-weight difference in red on Confirm Flight (measured 2026-11-27: +62,700 kg), and
/// starts its fuel accounting from what is loaded. Pure.
/// </summary>
public static class FsaReadyCheck
{
    public const double AwayFromDepartureNm = 3, ZfwToleranceKg = 1500, ZfwToleranceFraction = 0.05;
    /// <summary>How close to the plan's zero fuel weight counts as loaded to the plan.</summary>
    public const double PlanZfwToleranceKg = 700, PlanZfwToleranceFraction = 0.015;

    public static List<string> Evaluate(FsaReadyInputs i)
    {
        var w = new List<string>();
        if (i.BookedIcao.Length > 0 && i.SimIcao.Length > 0 && !string.Equals(i.BookedIcao, i.SimIcao, StringComparison.OrdinalIgnoreCase))
            w.Add($"The aircraft in the simulator is the {FsaLiveTracker.ShortTypeName(i.SimIcao)}; the booked aircraft is {i.BookedTypeName}.");
        if (i.DistanceFromDepartureNm is double d && d > AwayFromDepartureNm)
            w.Add(FormattableString.Invariant($"You are {d:N0} nautical miles from the departure airport, {i.DepartureIcao}."));
        if (i.EstimatedFuelKg is double est && est > 0 && i.SimFuelKg < est)
            w.Add(FormattableString.Invariant($"Fuel on board is {FsaWeight.Text(i.SimFuelKg)}, less than the briefing's estimate of {FsaWeight.Text(est)}."));
        if (i.PlanZfwKg is double planZfw && planZfw > 0)
        {
            // loaded to the plan is loaded right, whatever FS Airlines' own figure says
            double off = i.SimZfwKg - planZfw;
            if (Math.Abs(off) > Math.Max(PlanZfwToleranceKg, planZfw * PlanZfwToleranceFraction))
                w.Add(FormattableString.Invariant($"The simulator's zero fuel weight is {FsaWeight.Text(i.SimZfwKg)}; your SimBrief plan has {FsaWeight.Text(planZfw)}, ") +
                      FormattableString.Invariant($"{FsaWeight.Text(Math.Abs(off))} {(off > 0 ? "heavier" : "lighter")}. Load the aircraft to the plan."));
        }
        else if (i.ExpectedZfwKg is double over && i.AirframeMzfwKg is double afMax && afMax > 0 && over > afMax)
        {
            // FS Airlines' figure is more than the airframe can weigh: the maximum is the target, not that figure
            if (Math.Abs(i.SimZfwKg - afMax) > Math.Max(ZfwToleranceKg, afMax * ZfwToleranceFraction) || i.SimZfwKg > afMax)
                w.Add(FormattableString.Invariant($"The simulator's zero fuel weight is {FsaWeight.Text(i.SimZfwKg)}. FS Airlines expects {FsaWeight.Text(over)}, which is more than the maximum zero fuel weight of {FsaWeight.Text(afMax)}") +
                      (i.AirframeName.Length > 0 ? $" ({i.AirframeName})" : "") + ": load the aircraft to its maximum, not to FS Airlines' figure.");
        }
        else if (i.ExpectedZfwKg is double zfw && zfw > 0)
        {
            double diff = i.SimZfwKg - zfw;
            if (Math.Abs(diff) > Math.Max(ZfwToleranceKg, zfw * ZfwToleranceFraction))
                w.Add(FormattableString.Invariant($"The simulator's zero fuel weight is {FsaWeight.Text(i.SimZfwKg)}; FS Airlines expects {FsaWeight.Text(zfw)}, ") +
                      FormattableString.Invariant($"{FsaWeight.Text(Math.Abs(diff))} {(diff > 0 ? "heavier" : "lighter")}. ") + ZfwCause(i, diff) + LighterNote(i, diff));
        }
        if (i.MaxTakeOffKg is double mtow && mtow > 0 && i.SimTotalKg > mtow)
            w.Add(FormattableString.Invariant($"The take-off weight is {FsaWeight.Text(i.SimTotalKg)}, over the maximum of {FsaWeight.Text(mtow)}. FS Airlines aborts an overweight flight."));
        return w;
    }

    /// <summary>
    /// Why the zero fuel weights differ, when the aircraft's empty weight says: the simulator aircraft's own empty
    /// weight is often not the DOW FS Airlines counts for the type (an add-on's model against the airline's figure),
    /// and then even the booked load cannot give FS Airlines' ZFW. Says how much of the difference is the aircraft,
    /// and what payload gives FS Airlines' figure. Without those weights, the old advice.
    /// </summary>
    internal static string ZfwCause(FsaReadyInputs i, double diff)
    {
        if (i.SimEmptyKg is not double empty || empty <= 0 || i.ExpectedDowKg is not double dow || dow <= 0 || i.ExpectedZfwKg is not double zfw)
            return "Adjust the payload.";
        double aircraft = empty - dow, load = diff - aircraft;
        double tolerance = Math.Max(ZfwToleranceKg, zfw * ZfwToleranceFraction);
        string aircraftPart = FormattableString.Invariant(
            $"The aircraft itself weighs {FsaWeight.Text(empty)} empty in the simulator; FS Airlines counts {FsaWeight.Text(dow)}.");
        if (Math.Abs(aircraft) < 300) return "Adjust the payload.";
        // the aircraft alone weighs more than FS Airlines' whole zero fuel weight: no payload can match it
        if (zfw - empty <= 0)
            return aircraftPart + FormattableString.Invariant(
                $" That is more than FS Airlines' zero fuel weight of {FsaWeight.Text(zfw)} with no load at all, so the difference is the aircraft: load the booked passengers and cargo and fly it.");
        if (Math.Abs(load) <= tolerance)
            return aircraftPart + FormattableString.Invariant(
                $" So your load matches the booking, and the {FsaWeight.Text(Math.Abs(aircraft))} is the aircraft. To show FS Airlines' figure, load a payload of {FsaWeight.Text(zfw - empty)}.");
        return aircraftPart + FormattableString.Invariant(
            $" To show FS Airlines' figure, load a payload of {FsaWeight.Text(zfw - empty)} (now {FsaWeight.Text(i.SimZfwKg - empty)}).");
    }

    /// <summary>How close to the type's maximum zero fuel weight counts as "loaded to the maximum".</summary>
    public const double AtMaximumKg = 500;

    /// <summary>
    /// What a pilot whose simulator aircraft is LIGHTER than the booking needs to hear after the advice: when FS
    /// Airlines loaded the booking to the type's maximum, that this is why a plan with less room had to leave load
    /// behind (a pilot who had taken cargo off because his plan would not carry it was only told to put it back,
    /// 2026-12-05). Only with some load on board (an empty aircraft is simply not loaded yet) and only when the
    /// booking is AT the maximum, not over it. It no longer says flying lighter is paid in full: that was never
    /// measured, and it sat inside a box headed "FS Airlines may not accept this". Nothing for a heavier aircraft.
    /// </summary>
    internal static string LighterNote(FsaReadyInputs i, double diff)
    {
        if (diff >= 0 || i.ExpectedZfwKg is not double zfw) return "";
        bool loaded = i.SimEmptyKg is not double empty || i.SimZfwKg - empty > AtMaximumKg;
        return loaded && i.MaxZeroFuelKg is double mzfw && mzfw > 0 && Math.Abs(zfw - mzfw) <= AtMaximumKg
            ? FormattableString.Invariant($" FS Airlines loaded this booking to the aircraft's maximum zero fuel weight ({FsaWeight.Text(mzfw)}), so a plan with less room has to leave some of the load behind.")
            : "";
    }

    /// <summary>A briefing line's value ("Flightnr.: BVI0090" gives "BVI0090"), or null.</summary>
    public static string? BriefingField(FsaBriefing? b, string label) =>
        b?.Sections.SelectMany(s => s.Lines).FirstOrDefault(l => l.StartsWith(label + ":", StringComparison.OrdinalIgnoreCase)) is { } line
            ? line[(label.Length + 1)..].Trim() : null;

    /// <summary>
    /// The booking page shows the booking already held: same flight number, airports, aircraft and passengers. Then
    /// the pilot's F5 needs no API call for it (the page is read with the website sign-in, none of the shared
    /// allowance). Anything missing or different says no, and the API is asked.
    /// </summary>
    public static bool BriefingShowsBooking(FsaBriefing? b, FsaBookedFlight kept)
    {
        if (b == null) return false;
        string? number = BriefingField(b, "Flightnr."), dep = BriefingField(b, "Origin"), arr = BriefingField(b, "Destination"),
                reg = BriefingField(b, "Registration"), pax = BriefingField(b, "Passengers");
        if (number == null || dep == null || arr == null || pax == null) return false;
        bool Same(string x, string y) => string.Equals(x.Trim(), y.Trim(), StringComparison.OrdinalIgnoreCase);
        if (!Same(number, kept.Number) || !Same(dep, kept.Dep) || !Same(arr, kept.Arr)) return false;
        if (kept.Aircraft is { Registration.Length: > 0 } ac && (reg == null || !Same(reg, ac.Registration))) return false;
        var m = Regex.Match(pax, @"^\d+");
        if (!m.Success || int.Parse(m.Value, CultureInfo.InvariantCulture) != kept.Passengers) return false;
        // the booking's cargo is the page's cargo and packages together: packages loaded since change it
        // within 2 kg: a page in pounds rounds each figure to the pound
        return BriefingKg(b, "Cargo") is double cargo && BriefingKg(b, "Packages") is double packages && Math.Abs(cargo + packages - kept.CargoKg) < 2;
    }

    /// <summary>A kilogram figure from a briefing line ("ZFW: 64,300 kg", "Estimated fuel: 2,317 kg").</summary>
    public static double? BriefingKg(FsaBriefing? b, string label)
    {
        var line = b?.Sections.SelectMany(s => s.Lines).FirstOrDefault(l => l.StartsWith(label + ":", StringComparison.OrdinalIgnoreCase));
        if (line == null) return null;
        int colon = line.IndexOf(':');
        return FsaWeight.ParseKg(colon >= 0 ? line[(colon + 1)..] : line);
    }
}
