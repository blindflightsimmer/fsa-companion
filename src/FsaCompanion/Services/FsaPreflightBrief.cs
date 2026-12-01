namespace FsaCompanion.Services;

/// <summary>
/// Pure: the brief under the Ready list's checks, before Fly!: what to load, the fuel, when the flight is due off and
/// on blocks, and the stand. The checks say what is wrong; this says what the flight IS, so a pilot does not have to
/// collect it from the briefing, the SimBrief plan and the Booked flight list. Every line is left out when what it
/// needs is not known. The departure stand is not here: it leads the whole Ready list (where to be comes first).
/// </summary>
public static class FsaPreflightBrief
{
    public static List<string> Lines(FsaBriefing? briefing, SimBriefPlan? plan, FsaBookedFlight booked, DateTime nowUtc)
    {
        var l = new List<string>();

        // the load sheet: FS Airlines' own figures, the ones the client checks the aircraft against
        string? pax = FsaReadyCheck.BriefingField(briefing, "Passengers");
        double? bags = FsaReadyCheck.BriefingKg(briefing, "Baggage"), cargo = FsaReadyCheck.BriefingKg(briefing, "Cargo"),
                packages = FsaReadyCheck.BriefingKg(briefing, "Packages"), zfw = FsaReadyCheck.BriefingKg(briefing, "ZFW");
        if (zfw is double z)
        {
            var parts = new List<string>();
            int paxCount = pax != null && System.Text.RegularExpressions.Regex.Match(pax, @"^\d+") is { Success: true } m ? int.Parse(m.Value) : booked.Passengers;
            if (paxCount > 0) parts.Add(paxCount == 1 ? "1 passenger" : $"{paxCount} passengers");
            if (bags is double bg && bg > 0) parts.Add($"{FsaWeight.Text(bg)} of bags");
            double freight = (cargo ?? 0) + (packages ?? 0);
            if (cargo != null || packages != null)
                parts.Add(packages is double pk && pk > 0 ? $"{FsaWeight.Text(freight)} of cargo and packages" : $"{FsaWeight.Text(freight)} of cargo");
            l.Add(parts.Count > 0
                ? $"Load sheet: {string.Join(", ", parts)}. Load the aircraft to a zero fuel weight of {FsaWeight.Text(z)}."
                : $"Load sheet: no passengers or cargo. Load the aircraft to a zero fuel weight of {FsaWeight.Text(z)}.");
        }

        // fuel: the briefing's estimate, and what the plan for these airports carries
        double? estimate = FsaReadyCheck.BriefingKg(briefing, "Estimated fuel");
        bool planFits = plan != null && Same(plan.Origin, booked.Dep) && Same(plan.Destination, booked.Arr);
        if (planFits && plan!.RampFuelKg > 0)
            l.Add(estimate is double e
                ? $"Fuel: your SimBrief plan carries {FsaWeight.Text(plan.RampFuelKg)}; FS Airlines estimates {FsaWeight.Text(e)}."
                : $"Fuel: your SimBrief plan carries {FsaWeight.Text(plan.RampFuelKg)}.");
        else if (estimate is double e2) l.Add($"Fuel: FS Airlines estimates {FsaWeight.Text(e2)}.");

        // the plan's times, on the date SimBrief planned them for (a plan for another date is a Ready check instead)
        if (planFits && plan!.Times is { } times)
        {
            var t = FsaOnTime.For(booked.Number, booked.Dep, booked.Arr);
            if (t.AttachPlan(times, plan.Origin, plan.Destination, nowUtc) && t.Plan is { } p)
            {
                int toGo = (int)Math.Round((p.OutUtc - nowUtc).TotalMinutes);
                string when = toGo >= 0 ? $"in {FsaOnTime.Span(toGo)}" : $"{FsaOnTime.Span(-toGo)} ago";
                string Hm(DateTime d) => d.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
                l.Add($"Planned off blocks {Hm(p.OutUtc)} UTC, {when}; on blocks {Hm(p.InUtc)} UTC (your SimBrief plan).");
            }
        }

        return l;
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
