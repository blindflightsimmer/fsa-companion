using System.Globalization;
using System.Text.RegularExpressions;

namespace FsaCompanion.Services;

/// <summary>
/// Pure: how a SimBrief plan meets FS Airlines. A plan matches a scheduled flight by its departure and destination
/// only, never by flight number: pilots dispatch every flight under one callsign (BVI's owner always plans as
/// BVI2DW), so the plan's number says nothing about which scheduled flight it is.
/// </summary>
public static class FsaPlanMatch
{
    /// <summary>The airline's scheduled flights on the plan's route, the one departing nearest the plan's time first.</summary>
    public static List<FsaRoute> ScheduledFlights(SimBriefPlan plan, IEnumerable<FsaRoute> routes) =>
        routes.Where(r => Same(r.Dep, plan.Origin) && Same(r.Arr, plan.Destination))
              .OrderBy(r => plan.DepTimeUtc < 0 || r.DepTime < 0 ? 0 : MinutesApart(r.DepTime, plan.DepTimeUtc))
              .ThenBy(r => r.Number, StringComparer.Ordinal)
              .ToList();

    /// <summary>Clock distance between two HHMM times, wrapping midnight.</summary>
    internal static int MinutesApart(int a, int b)
    {
        int ma = a / 100 * 60 + a % 100, mb = b / 100 * 60 + b % 100;
        int d = Math.Abs(ma - mb);
        return Math.Min(d, 24 * 60 - d);
    }

    /// <summary>
    /// What a booked flight and the plan disagree on, one sentence each; empty when they agree. Passengers more
    /// than 5 apart, or cargo more than 500 kg apart, change the fuel a plan carries, so they count.
    /// </summary>
    public static List<string> Differences(SimBriefPlan plan, FsaBookedFlight b, string bookedIcao)
    {
        var d = new List<string>();
        if (!Same(plan.Origin, b.Dep) || !Same(plan.Destination, b.Arr))
        {
            d.Add($"Your latest SimBrief plan is {plan.Origin} to {plan.Destination}, not {b.Dep} to {b.Arr}.");
            return d;   // a plan for another flight: its loads say nothing about this one
        }
        if (bookedIcao.Length > 0 && plan.AircraftIcao.Length > 0 && !Same(bookedIcao, plan.AircraftIcao))
            d.Add($"The SimBrief plan is for a {plan.AircraftIcao}; the booked aircraft is a {bookedIcao}.");
        // SimBrief never plans more passengers than the airframe seats (FS Airlines' A320neo has 195, an add-on's
        // airframe 174): a plan at its airframe's seats is as close as it can be
        bool atSeats = plan.AirframePassengers > 0 && plan.Passengers < b.Passengers && plan.Passengers >= plan.AirframePassengers;
        if (Math.Abs(plan.Passengers - b.Passengers) > 5 && !atSeats)
            d.Add($"The SimBrief plan has {plan.Passengers} passengers; the booking has {b.Passengers}. In SimBrief, set {b.Passengers} passengers.");
        // the plan's freight against the booking's cargo, which already holds the packages loaded on the aircraft
        // (measured 2026-12-01, BVI0090: booking cargo 5,475 = the briefing's cargo 75 + packages 5,400)
        // a plan SimBrief trimmed to the aircraft's maximum zero fuel weight is not a mismatch (LoadNote says so)
        if (Math.Abs(plan.CargoKg - b.CargoKg) > 500 && !TrimmedToMzfw(plan, b))
            d.Add(FreightLine(plan, b));
        return d;
    }

    /// <summary>
    /// The freight difference in words a pilot can act on. SimBrief's OFP lists Baggage and Payload but no freight
    /// line, so a plan with no freight reads as "19,511 lbs Baggage" there while this says "no freight": the line
    /// names the baggage as the passengers' bags so the two do not seem to contradict, and says what to enter.
    /// </summary>
    internal static string FreightLine(SimBriefPlan plan, FsaBookedFlight b)
    {
        string planPart = plan.CargoKg < 1
            ? plan.BaggageKg >= 1
                ? $"The SimBrief plan has no freight: its {FsaWeight.Text(plan.BaggageKg)} of baggage is the passengers' bags."
                : "The SimBrief plan has no freight."
            : $"The SimBrief plan has {FsaWeight.Text(plan.CargoKg)} of freight, not counting the passengers' bags.";
        string bookingPart = b.CargoKg < 1
            ? "The booking has no freight. In SimBrief, set Freight to 0."
            : $"The booking has {FsaWeight.Text(b.CargoKg)} of freight, packages included. In SimBrief, enter {FsaWeight.Text(b.CargoKg)} in Freight.";
        return FormattableString.Invariant($"{planPart} {bookingPart}");
    }

    /// <summary>The plan carries less freight than booked because the airframe can carry no more: SimBrief trimmed
    /// it, or Plan in SimBrief left the excess off the link (the plan's freight is then all its airframe has room
    /// for beside its passengers, within 500 kg).</summary>
    private static bool TrimmedToMzfw(SimBriefPlan plan, FsaBookedFlight b) =>
        plan.CargoKg < b.CargoKg && (plan.LimitedByMzfw || AtAirframeLimit(plan));

    private static bool AtAirframeLimit(SimBriefPlan plan) =>
        FsaPayloadRoom.AirframeCargoRoom(new FsaAirframeWeights(plan.AircraftIcao, plan.OewKg, plan.MzfwKg, plan.PaxKg, ""), plan.Passengers) is double room
        && plan.CargoKg >= room - 500;

    /// <summary>
    /// What the Ready list adds under a matching plan: SimBrief carries less freight than booked because it kept the
    /// aircraft within its maximum zero fuel weight (FS Airlines often fills an aircraft to it, and SimBrief's empty
    /// weight is a little heavier: BVI0090, a PMDG 737-800, was planned 800 kg heavier). Nothing to fix. Null otherwise.
    /// </summary>
    public static string? LoadNote(SimBriefPlan plan, FsaBookedFlight b) =>
        Same(plan.Origin, b.Dep) && Same(plan.Destination, b.Arr) && Math.Abs(plan.CargoKg - b.CargoKg) > 500 && TrimmedToMzfw(plan, b)
            ? FormattableString.Invariant($"SimBrief carries {FsaWeight.Text(plan.CargoKg)} of freight, less than the booking's {FsaWeight.Text(b.CargoKg)}, because it kept the aircraft within its maximum zero fuel weight. That is fine: load the aircraft to the briefing's zero fuel weight.")
            : null;

    /// <summary>The route the Add to schedule window starts with: the website's next flight number (not the plan's
    /// callsign, which would name every route the same), the plan's airports, times and route, daily, all aircraft
    /// and sim rate 16, as BVI's schedule is set up.</summary>
    public static FsaNewRoute NewRoute(SimBriefPlan plan, FsaRouteForm form) => new(
        form.SuggestedNumber, plan.Origin, plan.Destination, plan.DepTimeUtc, plan.ArrTimeUtc, "1234567",
        IsRealRoute(plan.Route) ? Truncate(plan.Route, MaxRoute) : "", "", "", null, 16, null);

    /// <summary>
    /// A SimBrief dispatch link with the pilot's own matching plan filled in: when the plan is for the same two
    /// airports, its route and departure time replace the link's (FS Airlines' link carries the schedule's time and
    /// never a route). Passengers, cargo, aircraft and flight number stay the link's, because those are the booking.
    /// A plan for other airports, or one with neither a route nor a time, leaves the link unchanged. A plan for another
    /// date (<see cref="FsaOnTime.PlanDateFits"/>) gives its route only: copying its time would make the new plan the
    /// same wrong day again, so the departure is <see cref="NewPlanDeparture"/> instead, with that date.
    /// </summary>
    public static string WithPlanRouteAndTime(string dispatchUrl, SimBriefPlan? plan, string dep, string arr, out bool used, DateTime? nowUtc = null)
    {
        used = false;
        if (plan == null || !Same(plan.Origin, dep) || !Same(plan.Destination, arr)) return dispatchUrl;
        // a plan SimBrief made with an empty route field reads "DCT": copying it forward would plan every later flight
        // direct too (a pilot's EGLL-EDDF, 2026-11-30), so a direct-only route counts as no route
        bool hasRoute = IsRealRoute(plan.Route), hasTime = plan.DepTimeUtc >= 0 && ValidTime(plan.DepTimeUtc);
        DateTime? fresh = nowUtc is { } now && plan.Times is { } times && !FsaOnTime.PlanDateFits(times.OutUtc, now)
            ? NewPlanDeparture(now) : null;
        if (fresh != null) hasTime = true;
        // North Atlantic (and Pacific) tracks are published for one day: an old plan's "NATA" route on another date
        // names a track that no longer exists or now runs elsewhere, so SimBrief is left to route that plan itself
        if (fresh != null && hasRoute && HasDailyTrack(plan.Route)) hasRoute = false;
        if (!hasRoute && !hasTime) return dispatchUrl;

        int q = dispatchUrl.IndexOf('?');
        string head = q < 0 ? dispatchUrl : dispatchUrl[..q];
        var replaced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (hasRoute) replaced.Add("route");
        if (hasTime) { replaced.Add("deph"); replaced.Add("depm"); }
        // the plan's own date goes with its time: without one SimBrief takes today, and a plan for tomorrow morning
        // (or this evening's, copied after midnight) would be planned on the wrong day
        DateTime? planDate = fresh == null && hasTime && plan.Times is { } pt ? DayOf(plan.DepTimeUtc, pt.OutUtc) : null;
        if (fresh != null || planDate != null) replaced.Add("date");
        var pairs = (q < 0 ? "" : dispatchUrl[(q + 1)..]).Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !replaced.Contains(p.Split('=')[0])).ToList();
        if (hasRoute) pairs.Add("route=" + Uri.EscapeDataString(plan.Route.Trim()));
        if (fresh is { } f)
        {
            pairs.Add("date=" + f.ToString("ddMMMyy", CultureInfo.InvariantCulture).ToUpperInvariant());
            pairs.Add("deph=" + f.Hour.ToString(CultureInfo.InvariantCulture));
            pairs.Add("depm=" + f.Minute.ToString(CultureInfo.InvariantCulture));
        }
        else if (hasTime)
        {
            if (planDate is { } d) pairs.Add("date=" + d.ToString("ddMMMyy", CultureInfo.InvariantCulture).ToUpperInvariant());
            pairs.Add("deph=" + (plan.DepTimeUtc / 100).ToString(CultureInfo.InvariantCulture));
            pairs.Add("depm=" + (plan.DepTimeUtc % 100).ToString(CultureInfo.InvariantCulture));
        }
        used = true;
        return head + "?" + string.Join("&", pairs);
    }

    /// <summary>The day a plan's "HHMM" departure falls on: the day of its off-block estimate, moved a day when the two
    /// sit either side of midnight (est_out is the scheduled time in practice, but they are separate fields).</summary>
    internal static DateTime DayOf(int hhmm, DateTime outUtc)
    {
        var t = outUtc.Date.AddHours(hhmm / 100).AddMinutes(hhmm % 100);
        if ((t - outUtc).TotalHours > 12) t = t.AddDays(-1);
        else if ((outUtc - t).TotalHours > 12) t = t.AddDays(1);
        return t;
    }

    /// <summary>
    /// Time to set up: a dispatch link whose departure is already past, or less than <see cref="SetupMinutes"/>
    /// minutes away, leaves <see cref="NewPlanDeparture"/> instead (30 minutes from now), with today's date. FS
    /// Airlines gives a charter the minute it was booked as its departure, so a plan made straight after booking
    /// said "planned off blocks 5 minutes ago" before the pilot had loaded the aircraft (EGNX to EFRO, 2026-12-08).
    /// A departure further ahead (a flight planned for later today) is kept; a link with no time gets one.
    /// </summary>
    public static string WithSetupTime(string dispatchUrl, DateTime nowUtc)
    {
        int q = dispatchUrl.IndexOf('?');
        string head = q < 0 ? dispatchUrl : dispatchUrl[..q];
        var pairs = (q < 0 ? "" : dispatchUrl[(q + 1)..]).Split('&', StringSplitOptions.RemoveEmptyEntries).ToList();
        int? Value(string name) => pairs.Select(p => p.Split('=', 2)).Where(kv => kv.Length == 2 && kv[0].Equals(name, StringComparison.OrdinalIgnoreCase))
            .Select(kv => int.TryParse(kv[1], NumberStyles.None, CultureInfo.InvariantCulture, out int v) ? v : (int?)null).FirstOrDefault();
        string? dateText = pairs.Select(p => p.Split('=', 2)).Where(kv => kv.Length == 2 && kv[0].Equals("date", StringComparison.OrdinalIgnoreCase))
            .Select(kv => Uri.UnescapeDataString(kv[1])).FirstOrDefault();
        if (Value("deph") is int dh && Value("depm") is int dm && dh is >= 0 and < 24 && dm is >= 0 and < 60
            && dateText != null && DateTime.TryParseExact(dateText, "ddMMMyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            // a dated departure says which day itself: kept when it is at least the setup time away and within a day
            // (a plan for this evening is 13 hours ahead of a morning and was being moved to 30 minutes from now)
            double away = (day.Date.AddHours(dh).AddMinutes(dm) - nowUtc).TotalMinutes;
            if (away >= SetupMinutes && away <= FsaOnTime.PlanAheadHours * 60) return dispatchUrl;
        }
        else if (Value("deph") is int h && Value("depm") is int m && h is >= 0 and < 24 && m is >= 0 and < 60)
        {
            // minutes until that time of day comes round next; more than 12 hours "ahead" is a time already past today
            double ahead = ((h * 60 + m) - (nowUtc.Hour * 60 + nowUtc.Minute) + 1440) % 1440;
            if (ahead >= SetupMinutes && ahead <= 720) return dispatchUrl;
        }
        var t = NewPlanDeparture(nowUtc);
        pairs.RemoveAll(p => p.Split('=')[0].ToLowerInvariant() is "deph" or "depm" or "date");
        pairs.Add("date=" + t.ToString("ddMMMyy", CultureInfo.InvariantCulture).ToUpperInvariant());
        pairs.Add("deph=" + t.Hour.ToString(CultureInfo.InvariantCulture));
        pairs.Add("depm=" + t.Minute.ToString(CultureInfo.InvariantCulture));
        return head + "?" + string.Join("&", pairs);
    }

    public const int SetupMinutes = 30;

    /// <summary>The departure a new plan gets when the old one is for another date: 30 minutes from now, rounded up
    /// to the next 5 minutes (time to set up), in UTC.</summary>
    public static DateTime NewPlanDeparture(DateTime nowUtc)
    {
        var t = nowUtc.AddMinutes(30);
        t = new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0, DateTimeKind.Utc);
        int extra = (5 - t.Minute % 5) % 5;
        return t.AddMinutes(extra);
    }

    /// <summary>
    /// The briefing as list lines, with its route made plain. The website's route is FS Airlines' own (the
    /// schedule's) and never follows SimBrief, so it is named "FS Airlines route", and the pilot's latest SimBrief
    /// route follows it: a route chosen in SimBrief after booking used to look ignored. With no plan (no username,
    /// or SimBrief not reached) the briefing reads as before apart from that name.
    /// </summary>
    public static List<string> BriefingLines(FsaBriefing briefing, SimBriefPlan? plan, string dep, string arr)
    {
        var lines = new List<string>();
        foreach (var section in briefing.Sections)
        {
            lines.Add(section.Heading + ":");
            bool isRoute = section.Heading == "Route", placed = false;
            foreach (var line in section.Lines)
            {
                if (isRoute && !placed && line.StartsWith("Route: ", StringComparison.Ordinal))
                {
                    lines.Add("FS Airlines route: " + line["Route: ".Length..]);
                    if (SimBriefRouteLine(plan, dep, arr) is { } sb) lines.Add(sb);
                    placed = true;
                }
                else lines.Add(line);
            }
            if (isRoute && !placed && SimBriefRouteLine(plan, dep, arr) is { } last) lines.Add(last);
        }
        return lines;
    }

    /// <summary>The pilot's latest SimBrief route for this flight, or why it is not this flight's; null with no plan.</summary>
    public static string? SimBriefRouteLine(SimBriefPlan? plan, string dep, string arr)
    {
        if (plan == null) return null;
        if (!Same(plan.Origin, dep) || !Same(plan.Destination, arr))
            return $"SimBrief route: your latest SimBrief plan is for {plan.Origin} to {plan.Destination}, not this flight";
        return "SimBrief route: " + (IsRealRoute(plan.Route) ? plan.Route.Trim() : "direct");
    }

    /// <summary>
    /// A SimBrief dispatch link carrying this booking's load, filling only what the link lacks. FS Airlines' own link
    /// already sends it, packages included, and is never changed: "pax=152&amp;cargo=5.815&amp;units=KGS" for a booking with
    /// 75 kg of cargo, 5,400 kg of packages and 340 kg of cabin crew (measured 2026-12-01, BVI0090). Our own link, made
    /// when the briefing has none, gets the booking's passengers and cargo (which holds the packages too).
    /// </summary>
    public static string WithLoad(string dispatchUrl, int passengers, double cargoKg)
    {
        int q = dispatchUrl.IndexOf('?');
        string head = q < 0 ? dispatchUrl : dispatchUrl[..q];
        var pairs = (q < 0 ? "" : dispatchUrl[(q + 1)..]).Split('&', StringSplitOptions.RemoveEmptyEntries).ToList();
        bool Has(string k) => pairs.Any(p => p.Split('=')[0].Equals(k, StringComparison.OrdinalIgnoreCase));
        if (!Has("pax") && passengers > 0) pairs.Add("pax=" + passengers.ToString(CultureInfo.InvariantCulture));
        if (!Has("cargo") && cargoKg > 0)
        {
            pairs.Add("cargo=" + (cargoKg / 1000).ToString("0.###", CultureInfo.InvariantCulture));
            if (!Has("units")) pairs.Add("units=KGS");
        }
        return head + "?" + string.Join("&", pairs);
    }

    /// <summary>
    /// The link made to fill in for the pilot's own SimBrief setup: "type=" names their saved airframe for the booked
    /// type when one is known (SimBrief drops the link's passengers and freight for a bare type such as "type=A35K",
    /// even with the pilot's own airframe selected, measured 2026-12-07; see <see cref="SimBriefMyAirframes"/>), and
    /// the freight goes in the pilot's units, because the link's "units=" switches the whole plan to it (FS Airlines'
    /// link always says KGS). Null leaves that part of the link as it is.
    /// </summary>
    /// <summary>
    /// The unit for the SimBrief link: the pilot's own choice in Settings when they made one ("lbs" or "kg"), since a
    /// plan made from FS Airlines' link (always KGS) would otherwise teach kilograms and keep every later link in
    /// kilograms; with "account", the unit of their latest SimBrief plans, else the app's.
    /// </summary>
    public static bool LinkPounds(string? preference, bool? plansInPounds, bool appPounds) => preference switch
    {
        "lbs" => true,
        "kg" => false,
        _ => plansInPounds ?? appPounds,
    };

    /// <summary>The freight a dispatch link carries, kg ("cargo" is in thousands of the link's units); null when it has none.</summary>
    public static double? LinkCargoKg(string dispatchUrl)
    {
        int q = dispatchUrl.IndexOf('?');
        if (q < 0) return null;
        string? Value(string k) => dispatchUrl[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(p => p.Split('=')[0].Equals(k, StringComparison.OrdinalIgnoreCase)) is { } p ? Uri.UnescapeDataString(p[(p.IndexOf('=') + 1)..]) : null;
        if (Value("cargo") is not { } text || !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double cargo)) return null;
        bool pounds = (Value("units") ?? "").StartsWith("LB", StringComparison.OrdinalIgnoreCase);
        return cargo * 1000 * (pounds ? 0.45359237 : 1);
    }

    /// <summary>The link with its freight replaced by this many kg (in kilograms; <see cref="WithPilotSetup"/> turns
    /// it into the pilot's unit): for a booking whose freight does not fit the pilot's airframe.</summary>
    public static string WithCargo(string dispatchUrl, double cargoKg)
    {
        int q = dispatchUrl.IndexOf('?');
        string head = q < 0 ? dispatchUrl : dispatchUrl[..q];
        var pairs = (q < 0 ? "" : dispatchUrl[(q + 1)..]).Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !p.Split('=')[0].Equals("cargo", StringComparison.OrdinalIgnoreCase) && !p.Split('=')[0].Equals("units", StringComparison.OrdinalIgnoreCase)).ToList();
        pairs.Add("cargo=" + (Math.Max(0, cargoKg) / 1000).ToString("0.###", CultureInfo.InvariantCulture));
        pairs.Add("units=KGS");
        return head + "?" + string.Join("&", pairs);
    }

    public static string WithPilotSetup(string dispatchUrl, string? airframeId, bool? pounds)
    {
        int q = dispatchUrl.IndexOf('?');
        if (q < 0) return dispatchUrl;
        var pairs = dispatchUrl[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries).ToList();
        string Key(string p) => p.Split('=')[0];
        string? Value(string k) => pairs.FirstOrDefault(p => Key(p).Equals(k, StringComparison.OrdinalIgnoreCase)) is { } p
            ? Uri.UnescapeDataString(p[(p.IndexOf('=') + 1)..]) : null;
        void Set(string k, string v)
        {
            int i = pairs.FindIndex(p => Key(p).Equals(k, StringComparison.OrdinalIgnoreCase));
            string pair = k + "=" + Uri.EscapeDataString(v);
            if (i < 0) pairs.Add(pair); else pairs[i] = pair;
        }
        if (!string.IsNullOrWhiteSpace(airframeId)) Set("type", airframeId.Trim());
        // the detailed navlog, always: the dispatch page's defaults turned it off (his plan of 2026-12-07 came back
        // with navlog=0), and the expected landing, the fuel checks and the position reports all read it
        Set("navlog", "1");
        // "cargo" is in thousands of the link's units
        if (pounds is { } lbs && Value("cargo") is { } cargoText
            && double.TryParse(cargoText, NumberStyles.Float, CultureInfo.InvariantCulture, out double cargo))
        {
            bool linkPounds = (Value("units") ?? "").StartsWith("LB", StringComparison.OrdinalIgnoreCase);
            if (linkPounds != lbs)
            {
                double converted = lbs ? cargo / 0.45359237 : cargo * 0.45359237;
                Set("cargo", converted.ToString("0.###", CultureInfo.InvariantCulture));
                Set("units", lbs ? "LBS" : "KGS");
            }
        }
        return dispatchUrl[..q] + "?" + string.Join("&", pairs);
    }

    /// <summary>The link's scheduled arrival ("steh"/"stem") set to <paramref name="arrHhmm"/>, replacing whatever it had.</summary>
    public static string WithScheduledArrival(string dispatchUrl, int arrHhmm)
    {
        int q = dispatchUrl.IndexOf('?');
        if (q < 0 || arrHhmm < 0) return dispatchUrl;
        var pairs = dispatchUrl[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => p.Split('=')[0] is not ("steh" or "stem")).ToList();
        pairs.Add("steh=" + (arrHhmm / 100).ToString(CultureInfo.InvariantCulture));
        pairs.Add("stem=" + (arrHhmm % 100).ToString(CultureInfo.InvariantCulture));
        return dispatchUrl[..q] + "?" + string.Join("&", pairs);
    }

    /// <summary>
    /// The briefing room's choices on a dispatch link, applied last (SimBrief's API parameters): extra fuel as minutes
    /// ("addedfuel" with "addedfuel_units=min"), a longer taxi out ("taxiout", SimBrief's normal 15 minutes plus the
    /// extra), the alternate ("altn"), the departure ("date", "deph", "depm": it replaces whatever
    /// <see cref="WithSetupTime"/> set) and the dispatcher remark ("manualrmk"). A parameter of the same name is
    /// replaced where it stands, never duplicated; a new one goes on the end; everything else keeps its place. Zero
    /// minutes, no alternate, no departure or no remark leaves that part of the link as it is.
    /// </summary>
    public static string WithBriefing(string url, int extraFuelMinutes, int extraTaxiMinutes, string? alternate, DateTime? departureUtc, string? remark)
    {
        int q = url.IndexOf('?');
        string head = q < 0 ? url : url[..q];
        var pairs = (q < 0 ? "" : url[(q + 1)..]).Split('&', StringSplitOptions.RemoveEmptyEntries).ToList();
        bool changed = false;
        void Set(string k, string v)
        {
            string pair = k + "=" + Uri.EscapeDataString(v);
            int i = pairs.FindIndex(p => p.Split('=')[0].Equals(k, StringComparison.OrdinalIgnoreCase));
            if (i < 0) pairs.Add(pair);
            else
            {
                pairs[i] = pair;
                // a link that already had the name twice keeps one
                for (int j = pairs.Count - 1; j > i; j--)
                    if (pairs[j].Split('=')[0].Equals(k, StringComparison.OrdinalIgnoreCase)) pairs.RemoveAt(j);
            }
            changed = true;
        }
        if (extraFuelMinutes > 0)
        {
            Set("addedfuel", extraFuelMinutes.ToString(CultureInfo.InvariantCulture));
            Set("addedfuel_units", "min");
        }
        if (extraTaxiMinutes > 0) Set("taxiout", (FsaBriefingFuel.NormalTaxiOutMinutes + extraTaxiMinutes).ToString(CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(alternate)) Set("altn", alternate.Trim().ToUpperInvariant());
        if (departureUtc is { } t)
        {
            Set("date", t.ToString("ddMMMyy", CultureInfo.InvariantCulture).ToUpperInvariant());
            Set("deph", t.Hour.ToString(CultureInfo.InvariantCulture));
            Set("depm", t.Minute.ToString(CultureInfo.InvariantCulture));
        }
        if (!string.IsNullOrWhiteSpace(remark)) Set("manualrmk", remark.Trim());
        return changed ? head + "?" + string.Join("&", pairs) : url;
    }

    /// <summary>The runways to plan on a dispatch link (SimBrief's "origrwy" and "destrwy"), replacing any already
    /// there; a null or blank one leaves that end to SimBrief.</summary>
    public static string WithRunways(string url, string? departureRunway, string? arrivalRunway)
    {
        int q = url.IndexOf('?');
        string head = q < 0 ? url : url[..q];
        var pairs = (q < 0 ? "" : url[(q + 1)..]).Split('&', StringSplitOptions.RemoveEmptyEntries).ToList();
        bool changed = false;
        void Set(string k, string? v)
        {
            if (string.IsNullOrWhiteSpace(v)) return;
            pairs.RemoveAll(p => p.Split('=')[0].Equals(k, StringComparison.OrdinalIgnoreCase));
            pairs.Add(k + "=" + Uri.EscapeDataString(v.Trim().ToUpperInvariant()));
            changed = true;
        }
        Set("origrwy", departureRunway);
        Set("destrwy", arrivalRunway);
        return changed ? head + "?" + string.Join("&", pairs) : url;
    }

    /// <summary>A route using an organised track published for one day: a North Atlantic track ("NATA") or a
    /// Pacific one ("PACOTS"/"PACF").</summary>
    public static bool HasDailyTrack(string? route) =>
        System.Text.RegularExpressions.Regex.IsMatch(route ?? "", @"(^|\s)(NAT[A-Z]|PACOTS\w*|PAC[A-Z0-9]{1,2})(\s|$)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>A route with at least one waypoint or airway: empty, "DCT" and "DCT DCT" are not.</summary>
    public static bool IsRealRoute(string? route) =>
        (route ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(t => !t.Equals("DCT", StringComparison.OrdinalIgnoreCase));

    /// <summary>The route a SimBrief dispatch link carries (its <c>route=</c> value), or "" when it has none.</summary>
    public static string RouteInLink(string url)
    {
        int q = url.IndexOf('?');
        if (q < 0) return "";
        foreach (var p in url[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int e = p.IndexOf('=');
            if (e > 0 && p[..e].Equals("route", StringComparison.OrdinalIgnoreCase))
                return Uri.UnescapeDataString(p[(e + 1)..].Replace('+', ' '));
        }
        return "";
    }

    public const int MaxNumber = 7, MaxIcao = 7, MaxRoute = 512, MaxRemarks = 50;

    /// <summary>Why the website would refuse the route (its own field limits), or null when it is fine.</summary>
    public static string? Validate(FsaNewRoute r)
    {
        if (r.Number.Trim().Length is 0 or > MaxNumber) return $"The flight number must be 1 to {MaxNumber} characters.";
        if (!Icao(r.Dep)) return "Enter the departure airport's ICAO code.";
        if (!Icao(r.Arr)) return "Enter the destination airport's ICAO code.";
        if (Same(r.Dep, r.Arr)) return "The departure and destination are the same airport.";
        if (!ValidTime(r.DepTime)) return "Enter the departure time as four digits, for example 0930.";
        if (!ValidTime(r.ArrTime)) return "Enter the arrival time as four digits, for example 1145.";
        if (!r.Days.Any(c => c is >= '1' and <= '7')) return "Choose at least one day the flight operates.";
        if (r.Route.Length > MaxRoute) return $"The route is longer than {MaxRoute} characters.";
        if (r.Remarks.Length > MaxRemarks) return $"The remarks are longer than {MaxRemarks} characters.";
        if (r.TechnicalStops.Length > MaxRemarks) return $"The technical stops are longer than {MaxRemarks} characters.";
        if (r.Price is int p && (p < 1 || p > 9999)) return "The ticket price must be between 1 and 9999.";
        // not 0: how FS Airlines stores a limit of 0 is not known, and it may read it as no limit at all, so a pilot
        // who ticked the box and left it at 0 would believe the route limited when it is not
        if (r.PaxLimit is int pax && (pax < 1 || pax > 99999)) return "The passenger limit must be between 1 and 99999. For no limit, untick Limit passengers.";
        if (r.CargoLimitKg is int cargo && (cargo < 1 || cargo > 999999)) return "The cargo limit must be between 1 and 999999 kilograms. For no limit, untick Limit cargo.";
        return null;
    }

    /// <summary>"0930" or "930" → 930; anything else (or an impossible time) → -1.</summary>
    public static int ParseTime(string text)
    {
        string t = text.Trim().Replace(":", "");
        if (!Regex.IsMatch(t, @"^\d{3,4}$")) return -1;
        int v = int.Parse(t, CultureInfo.InvariantCulture);
        return ValidTime(v) ? v : -1;
    }

    public static bool ValidTime(int t) => t >= 0 && t / 100 < 24 && t % 100 < 60;

    private static bool Icao(string s) => Regex.IsMatch(s.Trim(), @"^[A-Za-z0-9]{3,7}$");

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}
