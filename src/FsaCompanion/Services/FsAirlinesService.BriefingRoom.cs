using FsaCompanion.Infrastructure;
using FsaCompanion.NavData;

namespace FsaCompanion.Services;

/// <summary>
/// The briefing room's gathering (its own class, so it can be run without the rest of the service): everything public the flight ahead can be judged from, read for the booked flight
/// and a departure time, and handed to <see cref="FsaBriefingRoom.Compose"/>. Never a call to FS Airlines: airport
/// weather and forecasts and SIGMETs (aviationweather.gov), winds aloft (Open-Meteo), VATSIM's public feeds, the
/// navigation database, and the airline's log already kept on disk (for the fuel price).
/// </summary>
public sealed partial class FsaBriefingGatherer
{
    private readonly Func<IAirportDataProvider?> _airports;
    private readonly Func<List<FsaAirlineFlight>?> _airlineLog;
    public VatsimActivity Vatsim { get; }

    /// <param name="airlineLog">The airline's log already kept on disk (never a request), for the fuel price.</param>
    public FsaBriefingGatherer(Func<IAirportDataProvider?> airports, VatsimActivity vatsim, Func<List<FsaAirlineFlight>?> airlineLog)
    {
        _airports = airports;
        Vatsim = vatsim;
        _airlineLog = airlineLog;
    }

    private static bool Same(string a, string b) => a.Trim().Equals(b.Trim(), StringComparison.OrdinalIgnoreCase);
    private static string AirportName(IAirportDataProvider? db, string icao) => FsAirlinesService.AirportName(db, icao);

    /// <summary>Minutes from off the stand to take-off, and from landing to on the stand, assumed before a plan exists.</summary>
    private const int BriefingTaxiOutMinutes = 15;

    /// <summary>What the last briefing for a booking suggested and what the pilot took, for the ready list's check of
    /// the SimBrief plan and the re-check in flight. Kept for the booking's two airports.</summary>
    public sealed record BriefingKept(string Dep, string Arr, int SuggestedFuelMinutes, int? ChosenFuelMinutes, DateTime DepartureUtc, DateTime LandingUtc, DateTime MadeUtc);

    public BriefingKept? KeptBriefing { get; private set; }
    private BriefingKept? _briefingLast;

    /// <summary>The pilot went on to SimBrief from the briefing room: what was suggested and taken is kept.</summary>
    public void KeepBriefingChoice(FsaBookedFlight b, BriefingChoice? choice)
    {
        if (_briefingLast is not { } last || !Same(last.Dep, b.Dep) || !Same(last.Arr, b.Arr)) return;
        KeptBriefing = last with { ChosenFuelMinutes = choice?.ExtraFuelMinutes, MadeUtc = DateTime.UtcNow };
    }

    /// <summary>The kept briefing when it is for this booking; null otherwise.</summary>
    public BriefingKept? KeptBriefingFor(FsaBookedFlight b) =>
        KeptBriefing is { } k && Same(k.Dep, b.Dep) && Same(k.Arr, b.Arr) ? k : null;

    /// <param name="onVatsim">The pilot is flying this on VATSIM: its events, traffic and controllers are read and
    /// weighed. Off, VATSIM is neither asked nor mentioned.</param>
    public async Task<BriefingView> BriefingRoomAsync(FsaBookedFlight b, DateTime departureUtc, bool fresh, bool onVatsim)
    {
        var db = _airports();
        var now = DateTime.UtcNow;
        string icao = b.Aircraft?.Icao ?? "";
        string depName = AirportName(db, b.Dep), arrName = AirportName(db, b.Arr);
        string flight = $"{(b.IsCharter ? "Charter" : b.Number)}, {depName} to {arrName}";
        var depApt = db?.GetAirport(b.Dep);
        var arrApt = db?.GetAirport(b.Arr);
        var unreachable = new List<string>();

        // reports and forecasts for both ends, and VATSIM, are asked while the winds are worked out
        var metarTask = PublicMetar.GetManyAsync(new[] { b.Dep, b.Arr });
        var tafTask = PublicMetar.GetTafsDecodedAsync(new[] { b.Dep, b.Arr });
        var sigmetTask = PublicMetar.GetSigmetsAsync();
        var vatsimTask = onVatsim ? BriefingVatsimReadAsync(fresh) : Task.FromResult<BriefingVatsim?>(null);
        // the runways in use now matter only for an end the flight is at soon
        bool depSoon = (departureUtc - now).TotalMinutes <= AtisRunwayMinutes;
        var depAtisTask = depSoon ? AtisRunwaysAsync(b.Dep, onVatsim) : Task.FromResult<FsaAtisRunways?>(null);

        // ---- the way there: distance, level, winds, and so the landing time ----
        double distance = depApt != null && arrApt != null ? FsaPenaltyGuard.DistanceNm(depApt.Latitude, depApt.Longitude, arrApt.Latitude, arrApt.Longitude) : 0;
        var takeOff = departureUtc.AddMinutes(BriefingTaxiOutMinutes);
        var windLines = new List<string>();
        int airMinutes = 0;
        FsaCruise? cruise = null;
        List<FsaRouteSample> samples = new();
        if (depApt != null && arrApt != null && distance > 0)
        {
            double track = FsaRouteWinds.Bearing(depApt.Latitude, depApt.Longitude, arrApt.Latitude, arrApt.Longitude);
            cruise = FsaCruiseGuess.For(icao, distance, track);
            airMinutes = FsaCruiseGuess.BlockMinutes(distance, cruise.TasKts, 0, cruise.ClimbDescentMinutes);
            samples = FsaRouteWinds.GreatCircle(depApt.Latitude, depApt.Longitude, arrApt.Latitude, arrApt.Longitude);
            if (distance >= 300 && cruise.CruiseFt >= 18000 && samples.Count > 0)
            {
                try
                {
                    var points = FsaRouteWinds.TimedPoints(samples, takeOff, cruise.TasKts, cruise.ClimbDescentMinutes / 2.0);
                    var winds = await OpenMeteoWinds.AloftAsync(points, cruise.CruiseFt);
                    var estimate = winds is { Count: > 0 } ? FsaRouteWinds.Estimate(FsaRouteWinds.WithWinds(samples, winds, distance), cruise.TasKts, distance) : null;
                    if (estimate != null)
                    {
                        windLines.AddRange(FsaRouteWinds.BriefingLines(estimate, cruise.CruiseFt, cruise.ClimbDescentMinutes));
                        windLines.Add("Worked on the straight line between the airports at a likely cruise level; the plan's own route comes after SimBrief.");
                        airMinutes = FsaCruiseGuess.BlockMinutes(distance, cruise.TasKts, estimate.AverageHeadwindKts, cruise.ClimbDescentMinutes);
                    }
                    else unreachable.Add("the wind forecast");
                }
                catch (Exception ex) { Log.Info("briefing", $"winds: {ex.Message}"); unreachable.Add("the wind forecast"); }
            }
        }
        if (airMinutes <= 0) airMinutes = b.Route is { DurationMinutes: > 0 } r ? Math.Max(10, r.DurationMinutes - 25) : 90;
        var landing = takeOff.AddMinutes(airMinutes);

        // ---- weather at both ends, at the times the flight is there ----
        Dictionary<string, string?> metars;
        Dictionary<string, FsaTaf?> tafs;
        try { metars = await metarTask; } catch { metars = new(); }
        try { tafs = await tafTask; } catch { tafs = new(); }
        string? depMetar = metars.GetValueOrDefault(b.Dep), arrMetar = metars.GetValueOrDefault(b.Arr);
        var depTaf = tafs.GetValueOrDefault(b.Dep);
        var arrTaf = tafs.GetValueOrDefault(b.Arr);
        if (depMetar == null && arrMetar == null && depTaf == null && arrTaf == null) unreachable.Add("the weather service");
        // no forecast written for the airport: the weather model's hour there stands in for one
        depTaf ??= await ModelForecastAsync(b.Dep, depApt, takeOff, now);
        arrTaf ??= await ModelForecastAsync(b.Arr, arrApt, landing, now);
        var depRunways = db?.GetRunways(b.Dep);
        var arrRunways = db?.GetRunways(b.Arr);
        var depWx = FsaWeatherAtTime.Assess(depTaf, depMetar, takeOff, now, depRunways, icao, arrival: false);
        var arrWx = FsaWeatherAtTime.Assess(arrTaf, arrMetar, landing, now, arrRunways, icao, arrival: true);

        var notes = new List<BriefingNote>();

        // ---- the runways in use now, from an ATIS: SayIntentions', VATSIM's, else the airport's own ----
        BriefingRunway? depRunway = null, arrRunway = null;
        try
        {
            if (await depAtisTask is { } depAtis)
            {
                notes.Add(new BriefingNote(BriefingPart.Departure, AtisRunwayLine(depAtis)));
                double? toDest = depApt != null && arrApt != null ? FsaRouteWinds.Bearing(depApt.Latitude, depApt.Longitude, arrApt.Latitude, arrApt.Longitude) : null;
                depRunway = AtisRunwayPick(depAtis, depAtis.Departing, depRunways, depWx.LikelyRunway, needIls: false, "departures", toDest, icao);
            }
            if ((landing - now).TotalMinutes <= AtisRunwayMinutes && await AtisRunwaysAsync(b.Arr, onVatsim) is { } arrAtis)
            {
                // the arrival runway is left to SimBrief to pick (his ruling): told, and warned about without an ILS
                notes.Add(new BriefingNote(BriefingPart.Arrival, AtisRunwayLine(arrAtis)));
                if (NoIlsAmong(arrAtis.Landing, arrRunways) is { } without)
                    notes.Add(new BriefingNote(BriefingPart.Arrival, $"None of the runways in use for landing at {arrName} now has an ILS.", BriefingWeight.Know,
                        Short: $"the runways in use for landing at {arrName} now, {without}, have no ILS"));
            }
        }
        catch (Exception ex) { Log.Info("briefing", $"ATIS runways: {ex.Message}"); }

        // ---- warnings on the way (SIGMETs) ----
        try
        {
            var sigmets = await sigmetTask;
            if (sigmets == null) unreachable.Add("the en-route weather warnings");
            else if (samples.Count > 0 && cruise != null)
            {
                var route = samples.Select(s => new FsaRoutePoint(s.Lat, s.Lon, cruise.CruiseFt,
                    cruise.ClimbDescentMinutes / 2.0 + s.FromStartNm / cruise.TasKts * 60, distance - s.FromStartNm, FsaRouteWinds.Place(s.Lat, s.Lon))).ToList();
                var hits = FsaSigmets.Affecting(sigmets, route, distance, p => takeOff.AddMinutes(p.ElapsedMinutes));
                notes.AddRange(SigmetNotes(hits, arrName));
            }
        }
        catch (Exception ex) { Log.Info("briefing", $"SIGMETs: {ex.Message}"); }

        // ---- VATSIM: events, traffic due, controllers ----
        var vatsim = await vatsimTask;
        if (vatsim == null) { if (onVatsim) unreachable.Add("VATSIM"); }
        else notes.AddRange(BriefingVatsimNotes(vatsim, b, depName, arrName, departureUtc, landing, now, samples, takeOff, cruise));

        // ---- an alternate, when the destination gives a reason to choose one with care ----
        BriefingAlternate? alternate = null;
        bool doubt = arrWx.Findings.Count > 0 || arrWx.Source == WeatherAtTimeSource.None || arrWx.LikelyRunway != null && !arrWx.LikelyRunwayHasIls
                     || notes.Any(n => n.Reason is { Group: FuelGroup.Destination });
        if (doubt && db != null && arrApt != null)
            try { alternate = await BriefingAlternateAsync(db, b, arrApt, landing.AddMinutes(30), now, icao); }
            catch (Exception ex) { Log.Info("briefing", $"alternate: {ex.Message}"); }

        // ---- what fuel costs the airline (from the log already kept; never asked for) ----
        double? price = null;
        string? priceAt = null;
        try { price = FsaDispatch.PricePerKg(_airlineLog(), b.Dep, out priceAt); }
        catch (Exception ex) { Log.Info("briefing", $"fuel price: {ex.Message}"); }

        int flown = airMinutes + BriefingTaxiOutMinutes;
        var input = new BriefingInput(flight, b.Dep, depName, b.Arr, arrName, icao.Length > 0 ? icao : null, departureUtc, landing, now, distance)
        {
            DepartureWeather = depWx,
            ArrivalWeather = arrWx,
            Notes = notes,
            WindLines = windLines,
            Alternate = alternate,
            DepartureRunway = depRunway,
            ArrivalRunway = arrRunway,
            Unreachable = unreachable.Distinct().ToList(),
            FuelPricePerKg = price,
            FuelPriceAirport = priceAt,
            FuelPriceAirportName = priceAt != null ? AirportName(db, priceAt) : null,
            // a later departure against the forecast and the events already read: nothing new is asked
            DestinationMinutesAt = t =>
            {
                var then = t.AddMinutes(flown);
                if (arrTaf == null || then > arrTaf.ToUtc) return null;
                int weather = FsaBriefingRoom.WeatherMinutes(FsaWeatherAtTime.Assess(arrTaf, null, then, now, arrRunways, icao, arrival: true));
                int traffic = vatsim != null ? BriefingVatsimArrivalMinutes(vatsim, b, then, now) : 0;
                var advice = FsaBriefingFuel.Work(new[]
                {
                    new FuelReason(FuelGroup.Destination, FuelCause.Weather, weather, ""),
                    new FuelReason(FuelGroup.Destination, FuelCause.Traffic, traffic, ""),
                });
                return advice.DestinationMinutes;
            },
            Credit = windLines.Count > 0 ? OpenMeteoWinds.Attribution + "." : null,
        };
        var view = FsaBriefingRoom.Compose(input);
        _briefingLast = new BriefingKept(b.Dep, b.Arr, view.ExtraFuelMinutes, null, departureUtc, landing, now);
        Log.Info("briefing", $"briefing room {b.Dep}-{b.Arr} leaving {departureUtc:HH:mm}Z landing {landing:HH:mm}Z: {view.Headline} extra {view.ExtraFuelMinutes} min, taxi {view.ExtraTaxiMinutes} min");
        return view;
    }

    /// <summary>An ATIS's runways are planned only for an end the flight is at within this many minutes: later, the
    /// runways in use now say little.</summary>
    public const int AtisRunwayMinutes = 90;

    /// <summary>The runways in use at an airport now, from the first ATIS that names any: SayIntentions' (when it
    /// is running and has one), VATSIM's (when flying on VATSIM), else the airport's own real-world ATIS.</summary>
    private static async Task<FsaAtisRunways?> AtisRunwaysAsync(string icao, bool onVatsim)
    {
        try
        {
            if (SayIntentionsAtis.Read(icao) is { Text.Length: > 0 } si
                && FsaRealAtis.Combine("SayIntentions' ATIS", new[] { (si.Kind, si.Letter, si.Text) }) is { } fromSi) return fromSi;
        }
        catch (Exception ex) { Log.Info("briefing", $"SayIntentions ATIS {icao}: {ex.Message}"); }
        if (onVatsim)
            try
            {
                var list = await VatsimAtis.ForAsync(icao);
                if (FsaRealAtis.Combine("VATSIM's ATIS", list.Select(a => (a.Kind is "arrival" or "departure" ? a.Kind : "", a.Letter, a.Text))) is { } fromVatsim) return fromVatsim;
            }
            catch (Exception ex) { Log.Info("briefing", $"VATSIM ATIS {icao}: {ex.Message}"); }
        return await FsaRealAtis.GetAsync(icao);
    }

    private static string AtisRunwayLine(FsaAtisRunways a)
    {
        static string List(IReadOnlyList<string> r) => string.Join(", ", r.Select(FsaWeatherAtTime.RunwayWords));
        string info = a.Letter.Length > 0 ? $", information {a.Letter}" : "";
        var parts = new List<string>();
        if (a.Departing.Count > 0) parts.Add($"departing {List(a.Departing)}");
        if (a.Landing.Count > 0) parts.Add($"landing {List(a.Landing)}");
        return $"Runways in use now, from {a.Source}{info}: {string.Join("; ", parts)}.";
    }

    /// <summary>The runway to plan out of those an ATIS names for one side: the one the wind already pointed to when
    /// it is among them, else (for a landing) the first with an ILS, else the first. Null when the ATIS names none
    /// the airport's data knows.</summary>
    /// <remarks>Between parallel runways in use for departures (Atlanta's 26L and 27R), the choice is the one real
    /// controllers most often make: the runway on the side of the airport the flight turns to, so it does not cross
    /// the other's departures. Ground may still assign the other (it also goes by where the aircraft is parked,
    /// which is not known here), and the words say so. A runway too short for the type is never picked.</remarks>
    internal static BriefingRunway? AtisRunwayPick(FsaAtisRunways atis, IReadOnlyList<string> named, IReadOnlyList<Runway>? runways, string? likely, bool needIls, string forWhat,
        double? bearingToDestination = null, string? aircraftIcao = null)
    {
        if (named.Count == 0 || runways == null) return null;
        var known = named.Select(n => runways.FirstOrDefault(r => FsaAtcRunways.Clean(r.RunwayID) == FsaAtcRunways.Clean(n))).Where(r => r != null).Select(r => r!).ToList();
        if (aircraftIcao is { Length: > 0 } && FsaAirportFit.MinRunwayFt(aircraftIcao) is int need && known.Any(r => r.Length >= need))
            known = known.Where(r => r.Length >= need).ToList();
        if (known.Count == 0) return null;
        string how = "";
        Runway? pick = null;
        if (!needIls && bearingToDestination is double to && known.Count > 1 && known.All(r => HeadingApart(r.Heading, known[0].Heading) <= 15))
        {
            // parallels: each runway's place across the departure direction (positive to the right), and the turn
            double heading = known[0].Heading;
            double turn = ((to - heading + 540) % 360) - 180;
            if (Math.Abs(turn) is >= 20 and <= 160)
            {
                double Across(Runway r) =>
                    FsaPenaltyGuard.DistanceNm(known[0].StartLat, known[0].StartLon, r.StartLat, r.StartLon)
                    * Math.Sin((FsaRouteWinds.Bearing(known[0].StartLat, known[0].StartLon, r.StartLat, r.StartLon) - heading) * Math.PI / 180);
                pick = turn > 0 ? known.MaxBy(Across) : known.MinBy(Across);
                how = $": it is on the {(turn > 0 ? "right" : "left")}, the side your route turns to, though ground may assign another";
            }
        }
        pick ??= known.FirstOrDefault(r => likely != null && FsaAtcRunways.Clean(r.RunwayID) == FsaAtcRunways.Clean(likely))
                 ?? (needIls ? known.FirstOrDefault(r => r.ILSFreq > 0 && r.ILSHasGlideslope) : null) ?? known[0];
        string info = atis.Letter.Length > 0 ? $", information {atis.Letter}" : "";
        string others = known.Count > 1 ? $" (with {string.Join(", ", known.Where(r => r != pick).Select(r => FsaWeatherAtTime.RunwayWords(r.RunwayID)))})" : "";
        return new BriefingRunway(pick.RunwayID, $"in use for {forWhat} now{others}, from {atis.Source}{info}{how}");
    }

    private static double HeadingApart(double a, double b) => Math.Abs(((a - b + 540) % 360) - 180);

    /// <summary>The runways named, in words, when the airport's data knows at least one of them and none of those
    /// has an ILS with a glidepath; null otherwise.</summary>
    internal static string? NoIlsAmong(IReadOnlyList<string> named, IReadOnlyList<Runway>? runways)
    {
        if (runways == null) return null;
        var known = named.Select(n => runways.FirstOrDefault(r => FsaAtcRunways.Clean(r.RunwayID) == FsaAtcRunways.Clean(n))).Where(r => r != null).Select(r => r!).ToList();
        return known.Count > 0 && !known.Any(r => r.ILSFreq > 0 && r.ILSHasGlideslope) ? string.Join(", ", known.Select(r => FsaWeatherAtTime.RunwayWords(r.RunwayID))) : null;
    }

    /// <summary>
    /// Before a flight is booked: a note when the runway the pilot would land on has no ILS, from the runways in use
    /// now (SayIntentions', VATSIM's or the airport's own ATIS, when the landing is within 90 minutes) or else from
    /// the wind forecast for the landing time. Null when it has one, or nothing can be told. No FS Airlines calls.
    /// </summary>
    public async Task<string?> NoIlsNoteAsync(string dep, string arr, string? aircraftIcao, bool onVatsim)
    {
        var db = _airports();
        var runways = db?.GetRunways(arr);
        if (db == null || runways == null || runways.Count == 0) return null;
        string name = AirportName(db, arr);
        var withIls = runways.Where(r => r.ILSFreq > 0 && r.ILSHasGlideslope).Select(r => FsaWeatherAtTime.RunwayWords(r.RunwayID)).ToList();
        if (withIls.Count == 0) return $"Note: {name} has no runway with an ILS.";
        var now = DateTime.UtcNow;
        int air = 90;
        if (db.GetAirport(dep) is { } d && db.GetAirport(arr) is { } a)
        {
            double nm = FsaPenaltyGuard.DistanceNm(d.Latitude, d.Longitude, a.Latitude, a.Longitude);
            var cruise = FsaCruiseGuess.For(aircraftIcao, nm, FsaRouteWinds.Bearing(d.Latitude, d.Longitude, a.Latitude, a.Longitude));
            air = Math.Max(10, FsaCruiseGuess.BlockMinutes(nm, cruise.TasKts, 0, cruise.ClimbDescentMinutes));
        }
        var landing = now.AddMinutes(BriefingLeaving.DefaultMinutes + BriefingTaxiOutMinutes + air);
        string has = $" Runways with an ILS there: {string.Join(", ", withIls)}.";
        if ((landing - now).TotalMinutes <= AtisRunwayMinutes && await AtisRunwaysAsync(arr, onVatsim) is { Landing.Count: > 0 } atis)
        {
            // the runways really in use settle it, either way
            return NoIlsAmong(atis.Landing, runways) is { } without
                ? $"Note: your arrival runway at {name}, {without}, in use now from {atis.Source}, has no ILS.{has}" : null;
        }
        var tafs = await PublicMetar.GetTafsDecodedAsync(new[] { arr });
        var metars = await PublicMetar.GetManyAsync(new[] { arr });
        var wx = FsaWeatherAtTime.Assess(tafs.GetValueOrDefault(arr), metars.GetValueOrDefault(arr), landing, now, runways, aircraftIcao, arrival: true);
        if (wx.LikelyRunway is not { } likely || wx.LikelyRunwayHasIls) return null;
        return FormattableString.Invariant($"Note: your arrival runway at {name}, {FsaWeatherAtTime.RunwayWords(likely)}, likely from the wind forecast for about {landing:HH:mm} UTC, has no ILS.{has}");
    }

    /// <summary>For an airport with no written forecast: the weather model's hour there, as a one-hour forecast.
    /// Null when the time is close enough for the current report to serve, or the model cannot be read.</summary>
    private static async Task<FsaTaf?> ModelForecastAsync(string icao, Airport? apt, DateTime whenUtc, DateTime nowUtc)
    {
        if (apt == null || Math.Abs((whenUtc - nowUtc).TotalHours) <= FsaWeatherAtTime.ReportHours) return null;
        try
        {
            var f = await OpenMeteoWinds.SurfaceAsync(apt.Latitude, apt.Longitude, whenUtc);
            return f == null ? null
                : FsaTaf.FromForecast(icao, whenUtc, f.WindDirFromTrue, f.WindKts, f.GustKts, f.Thunder, f.Snow, f.FreezingRain, f.VisibilityMetres);
        }
        catch (Exception ex) { Log.Info("briefing", $"model forecast {icao}: {ex.Message}"); return null; }
    }

    /// <summary>SIGMETs on the way as notes. Thunderstorms across the route are a little extra fuel for going
    /// round them; volcanic ash or a cyclone in the last 150 miles is the destination's.</summary>
    internal static List<BriefingNote> SigmetNotes(IReadOnlyList<FsaSigmetHit> hits, string arrName)
    {
        var notes = new List<BriefingNote>();
        if (hits.Count == 0) return notes;
        var lines = FsaSigmets.Lines(hits);
        // Lines gives two lines a hit (what it is, where the route meets it): kept together as one note each
        int per = lines.Count / hits.Count;
        bool stormCounted = false;
        for (int k = 0; k < hits.Count; k++)
        {
            var h = hits[k];
            string words = per >= 1 ? string.Join(" ", lines.Skip(k * per).Take(per)) : FsaSigmets.HazardWords(h.Sigmet.Hazard, h.Sigmet.Qualifier);
            string hazard = h.Sigmet.Hazard.ToUpperInvariant();
            bool nearDestination = h.At.ToGoNm <= 150;
            FuelReason? reason = null;
            var weight = BriefingWeight.Know;
            string what = FsaSigmets.HazardWords(h.Sigmet.Hazard, h.Sigmet.Qualifier);
            if (hazard == "VA" && nearDestination)
            {
                reason = new FuelReason(FuelGroup.Destination, FuelCause.Weather, FsaBriefingMinutes.VolcanicAshNearDestination, $"volcanic ash near {arrName}", "ASH");
                weight = BriefingWeight.Serious;
            }
            else if (hazard == "TC" && nearDestination)
            {
                reason = new FuelReason(FuelGroup.Destination, FuelCause.Weather, FsaBriefingMinutes.CycloneNearDestination, $"a tropical cyclone near {arrName}", "CYCLONE");
                weight = BriefingWeight.Serious;
            }
            else if (hazard == "TS" && !stormCounted)
            {
                reason = new FuelReason(FuelGroup.EnRoute, FuelCause.Weather, FsaBriefingMinutes.StormsAcrossRoute, $"thunderstorms across your route over {h.Sigmet.Region}", "ENR TS");
                stormCounted = true;
            }
            notes.Add(new BriefingNote(BriefingPart.EnRoute, words, weight, reason, $"{what} on the way, over {h.Sigmet.Region}"));
        }
        return notes;
    }

    /// <summary>The nearest alternate suitable for the type whose forecast at the time is clear of anything that
    /// calls for fuel, with an ILS on its likely runway; null when none of the first few qualifies.</summary>
    private async Task<BriefingAlternate?> BriefingAlternateAsync(IAirportDataProvider db, FsaBookedFlight b, Airport arrApt, DateTime whenUtc, DateTime nowUtc, string icao)
    {
        var candidates = (await FsAirlinesService.AlternatesAsync(db, b.Dep, b.Arr, arrApt, icao.Length > 0 ? icao : null)).OrderBy(a => a.DistanceNm).Take(4).ToList();
        if (candidates.Count == 0) return null;
        var tafs = await PublicMetar.GetTafsDecodedAsync(candidates.Select(c => c.Icao));
        foreach (var c in candidates)
        {
            var wx = FsaWeatherAtTime.Assess(tafs.GetValueOrDefault(c.Icao), null, whenUtc, nowUtc, db.GetRunways(c.Icao), icao, arrival: true);
            // a forecast is needed to call it good at that time, unless it is soon enough for the report it was picked on
            bool soon = Math.Abs((whenUtc - nowUtc).TotalHours) <= FsaWeatherAtTime.ReportHours;
            if (wx.Source == WeatherAtTimeSource.None && !soon) continue;
            if (wx.Findings.Count > 0 || wx.LikelyRunway != null && !wx.LikelyRunwayHasIls) continue;
            string weather = wx.Source == WeatherAtTimeSource.Forecast ? "its forecast for then has nothing against it" : "its weather now is good";
            string runway = wx.LikelyRunway != null ? $", likely runway {FsaWeatherAtTime.RunwayWords(wx.LikelyRunway)} with an ILS" : "";
            return new BriefingAlternate(c.Icao, c.Name, c.DistanceNm, weather + runway + ".");
        }
        return null;
    }
}

/// <summary>What the briefing room read from VATSIM in one go; any part may be missing.</summary>
public sealed record BriefingVatsim(List<VatsimEvent>? Events, List<VatsimBooking>? Bookings, System.Text.Json.JsonElement? Feed,
    VatsimMapData? Map, VatsimAtcNow? Atc);

public sealed partial class FsaBriefingGatherer
{
    /// <summary>A weekly controller evening has a handful of event bookings; an event is called bigger on its
    /// bookings only from this many positions (measured 2026-12-11: weekly evenings 4 to 13, real events more).</summary>
    internal const int EventBookingsThatCount = 8;

    /// <summary>VATSIM's events, controller bookings, live feed and map, read together; null when nothing could be read.</summary>
    private async Task<BriefingVatsim?> BriefingVatsimReadAsync(bool fresh)
    {
        async Task<T?> Safe<T>(Func<Task<T?>> read) where T : class
        {
            try
            {
                var t = read();
                return await Task.WhenAny(t, Task.Delay(TimeSpan.FromSeconds(10))) == t ? await t : null;
            }
            catch (Exception ex) { Log.Info("briefing", $"VATSIM: {ex.Message}"); return null; }
        }
        var events = Safe(() => Vatsim.EventsAsync(fresh));
        var bookings = Safe(() => VatsimBookings.GetAsync(fresh));
        var atc = Safe(() => Vatsim.AtcAsync(fresh));
        var map = Safe(() => Vatsim.MapDataAsync());
        System.Text.Json.JsonElement? feed = null;
        try
        {
            var f = Vatsim.FeedAsync(fresh);
            if (await Task.WhenAny(f, Task.Delay(TimeSpan.FromSeconds(10))) == f) feed = await f;
        }
        catch (Exception ex) { Log.Info("briefing", $"VATSIM feed: {ex.Message}"); }
        var v = new BriefingVatsim(await events, await bookings, feed, await map, await atc);
        return v.Events == null && v.Feed == null ? null : v;
    }

    /// <summary>The extra fuel an event at (or near) the arrival calls for: by its size, more when it runs on slots
    /// (a flight without one is the one that waits).</summary>
    internal static int ArrivalEventMinutes(VatsimEventHit h) => h.Where switch
    {
        VatsimEventWhere.Arrival => h.Size switch
        {
            VatsimEventSize.Network => h.MentionsSlots ? FsaBriefingMinutes.EventNetworkNoSlot : FsaBriefingMinutes.EventNetwork,
            VatsimEventSize.Regional => h.MentionsSlots ? FsaBriefingMinutes.EventRegionalNoSlot : FsaBriefingMinutes.EventRegional,
            _ => FsaBriefingMinutes.EventSmall,
        },
        VatsimEventWhere.NearArrival => FsaBriefingMinutes.EventNearArrival,
        _ => 0,
    };

    /// <summary>An event's busiest hour of arrivals from which it is called large (regional) or very large
    /// (network-wide) whatever its name says: the same figures as busy and saturated traffic.</summary>
    internal const int MeasuredLargePerHour = 18, MeasuredVeryLargePerHour = 42;

    /// <summary>
    /// An event at the arrival measured, not only named: the aircraft on VATSIM already flying there or filed to,
    /// due from half an hour before the event to an hour and a half after it, in all and in the busiest hour. A
    /// floor (more file as it nears), so it can only make the event bigger than its name did, never smaller.
    /// </summary>
    internal static (int total, int peakHour) EventDemand(System.Text.Json.JsonElement feed, string icao, Func<string, (double lat, double lon)?> airportAt,
        DateTime startUtc, DateTime endUtc, DateTime nowUtc)
    {
        if (airportAt(icao) is not { } pos) return (0, 0);
        try
        {
            DateTime from = startUtc.AddMinutes(-30), to = endUtc.AddMinutes(90);
            var due = VatsimArrivalForecast.Etas(feed, icao, pos, nowUtc).Where(e => e.etaUtc >= from && e.etaUtc <= to).OrderBy(e => e.etaUtc).ToList();
            double peak = 0;
            foreach (var first in due)
                peak = Math.Max(peak, due.Where(e => e.etaUtc >= first.etaUtc && e.etaUtc < first.etaUtc.AddHours(1)).Sum(e => e.weight));
            return ((int)Math.Round(due.Sum(e => e.weight), MidpointRounding.AwayFromZero), (int)Math.Round(peak, MidpointRounding.AwayFromZero));
        }
        catch (Exception ex) { Log.Info("briefing", $"event demand {icao}: {ex.Message}"); return (0, 0); }
    }

    /// <summary>An arrival event with what was measured for it: the hit made larger when the aircraft already due
    /// say so, and the sentence that tells the pilot the count.</summary>
    private (VatsimEventHit hit, string measured) Measured(BriefingVatsim v, VatsimEventHit h, string arr, DateTime nowUtc)
    {
        if (h.Where != VatsimEventWhere.Arrival || v.Feed is not { } feed || Vatsim.AirportAt is not { } at) return (h, "");
        var (total, peak) = EventDemand(feed, arr, at, h.Event.StartUtc, h.Event.EndUtc, nowUtc);
        if (total == 0) return (h, "");
        var size = peak >= MeasuredVeryLargePerHour ? VatsimEventSize.Network : peak >= MeasuredLargePerHour ? VatsimEventSize.Regional : VatsimEventSize.Small;
        string words = $" So far {total} aircraft flying or filed {(total == 1 ? "is" : "are")} due there during it, {peak} in its busiest hour" +
                       (size > h.Size ? $": by that count it is {(size == VatsimEventSize.Network ? "a very large event" : "a large event")}." : ", and more will file.");
        return (size > h.Size ? h with { Size = size } : h, words);
    }

    internal static int TrafficMinutes(VatsimTrafficLevel level) => level switch
    {
        VatsimTrafficLevel.Moderate => FsaBriefingMinutes.TrafficModerate,
        VatsimTrafficLevel.Busy => FsaBriefingMinutes.TrafficBusy,
        VatsimTrafficLevel.VeryBusy => FsaBriefingMinutes.TrafficVeryBusy,
        VatsimTrafficLevel.Saturated => FsaBriefingMinutes.TrafficSaturated,
        _ => 0,
    };

    private Func<VatsimEvent, int>? EventBookingCount(BriefingVatsim v) => v.Bookings == null ? null
        : e => VatsimEventImpact.EventBookings(e, v.Bookings, Vatsim.IsAirport) is var n && n >= EventBookingsThatCount ? n : 0;

    private static string SizeWords(VatsimEventSize s) => s switch
    {
        VatsimEventSize.Network => "a very large VATSIM event",
        VatsimEventSize.Regional => "a large VATSIM event",
        _ => "a VATSIM event",
    };

    /// <summary>The traffic part of the destination's extra fuel at another landing time, from what was already read.</summary>
    private int BriefingVatsimArrivalMinutes(BriefingVatsim v, FsaBookedFlight b, DateTime landingUtc, DateTime nowUtc)
    {
        int minutes = 0;
        if (v.Events != null)
            minutes = VatsimEventImpact.Affecting(v.Events, b.Dep, b.Arr, null, landingUtc.AddHours(-1), landingUtc, null, Vatsim.AirportAt, null, EventBookingCount(v))
                .Select(h => ArrivalEventMinutes(Measured(v, h, b.Arr, nowUtc).hit)).DefaultIfEmpty(0).Max();
        if (v.Feed is { } feed && Vatsim.AirportAt is { } at)
            try
            {
                var level = VatsimArrivalForecast.Forecast(feed, b.Arr, landingUtc, at, nowUtc)?.Level ?? VatsimTrafficLevel.Unknown;
                if (level == VatsimTrafficLevel.Unknown) level = VatsimArrivalForecast.LevelOf(AlreadyDue(feed, b.Arr, at, landingUtc, nowUtc));
                minutes = Math.Max(minutes, TrafficMinutes(level));
            }
            catch (Exception ex) { Log.Info("briefing", $"arrival forecast: {ex.Message}"); }
        return minutes;
    }

    /// <summary>VATSIM for the briefing: events at, near and between the two airports at the times the flight is
    /// there (known days ahead), the traffic due at the landing time (known only within two and a half hours),
    /// the queue at the departure, controllers online and booked. Events and traffic give the extra-fuel reasons.</summary>
    private List<BriefingNote> BriefingVatsimNotes(BriefingVatsim v, FsaBookedFlight b, string depName, string arrName, DateTime departureUtc,
        DateTime landingUtc, DateTime nowUtc, IReadOnlyList<FsaRouteSample> samples, DateTime takeOffUtc, FsaCruise? cruise)
    {
        var notes = new List<BriefingNote>();
        var db = _airports();
        string NameOf(string icao) => AirportName(db, icao);
        var route = cruise == null ? null : samples.Select(s => (s.Lat, s.Lon, takeOffUtc.AddMinutes(cruise.ClimbDescentMinutes / 2.0 + s.FromStartNm / cruise.TasKts * 60))).ToList();
        bool arrivalEvent = false;
        try
        {
            if (v.Events != null)
            {
                foreach (var found in VatsimEventImpact.Affecting(v.Events, b.Dep, b.Arr, null, departureUtc, landingUtc, route, Vatsim.AirportAt, NameOf, EventBookingCount(v)))
                {
                    // an event at the arrival is measured as well as named: the aircraft already due there during it
                    var (h, measured) = Measured(v, found, b.Arr, nowUtc);
                    if (measured.Length > 0) h = h with { Words = h.Words + measured };
                    string size = SizeWords(h.Size);
                    switch (h.Where)
                    {
                        case VatsimEventWhere.Arrival:
                            arrivalEvent = true;
                            notes.Add(new BriefingNote(BriefingPart.Arrival, h.Words, h.Size == VatsimEventSize.Network && h.MentionsSlots ? BriefingWeight.Serious : BriefingWeight.Know,
                                new FuelReason(FuelGroup.Destination, FuelCause.Traffic, ArrivalEventMinutes(h),
                                    $"{size} at {arrName} at your landing time{(h.MentionsSlots && h.Size != VatsimEventSize.Small ? ", which runs on slots" : "")}", "VATSIM EVENT"),
                                $"{size} at {arrName} when you land, {h.Event.Name}"));
                            break;
                        case VatsimEventWhere.NearArrival:
                            notes.Add(new BriefingNote(BriefingPart.Arrival, h.Words, BriefingWeight.Know,
                                new FuelReason(FuelGroup.Destination, FuelCause.Traffic, ArrivalEventMinutes(h), $"a VATSIM event near {arrName} at your landing time", "EVENT NEARBY"),
                                $"a VATSIM event near {arrName} when you land, {h.Event.Name}"));
                            break;
                        case VatsimEventWhere.Departure:
                            notes.Add(new BriefingNote(BriefingPart.Departure, h.Words, BriefingWeight.Know,
                                new FuelReason(FuelGroup.Departure, FuelCause.Traffic, h.Size == VatsimEventSize.Network ? FsaBriefingMinutes.DepartureNetworkEvent : FsaBriefingMinutes.DepartureEventOrQueue,
                                    $"{size} at {depName} when you leave", "DEP EVENT"),
                                $"{size} at {depName} when you leave, {h.Event.Name}"));
                            break;
                        case VatsimEventWhere.NearDeparture:
                            notes.Add(new BriefingNote(BriefingPart.Departure, h.Words));
                            break;
                        case VatsimEventWhere.Alternate:
                            notes.Add(new BriefingNote(BriefingPart.Arrival, h.Words, BriefingWeight.Know, Short: $"a VATSIM event at an alternate, {h.Event.Name}"));
                            break;
                        case VatsimEventWhere.Oceanic:
                            notes.Add(new BriefingNote(BriefingPart.EnRoute, h.Words, BriefingWeight.Serious, Short: $"{h.Event.Name} is on over the ocean: without a slot expect to be held and kept low"));
                            break;
                        default:
                            notes.Add(new BriefingNote(BriefingPart.EnRoute, h.Words, BriefingWeight.Know,
                                new FuelReason(FuelGroup.EnRoute, FuelCause.Traffic, FsaBriefingMinutes.EventOnRoute, $"a VATSIM event near your route, {h.Event.Name}", "ENR EVENT"),
                                $"a VATSIM event near your route, {h.Event.Name}"));
                            break;
                    }
                }
                foreach (string exam in VatsimEventImpact.ExamNotes(v.Events, b.Dep, b.Arr, departureUtc, landingUtc, NameOf))
                    notes.Add(new BriefingNote(exam.Contains("arrival", StringComparison.OrdinalIgnoreCase) ? BriefingPart.Arrival : BriefingPart.Departure, exam));
            }
        }
        catch (Exception ex) { Log.Info("briefing", $"VATSIM events: {ex.Message}"); }

        // the traffic due at the landing time: countable only within two and a half hours. Further ahead the events
        // list is what can be known, so it is said plainly whether one is on.
        try
        {
            if (v.Feed is { } feed && Vatsim.AirportAt is { } at)
            {
                var outlook = VatsimArrivalForecast.Forecast(feed, b.Arr, landingUtc, at, nowUtc);
                if (outlook != null && outlook.Level != VatsimTrafficLevel.Unknown)
                {
                    int minutes = TrafficMinutes(outlook.Level);
                    string level = VatsimArrivalForecast.LevelWords(outlook.Level);
                    notes.Add(new BriefingNote(BriefingPart.Arrival, "VATSIM traffic at " + arrName + ". " + outlook.Words,
                        outlook.Level >= VatsimTrafficLevel.Busy ? BriefingWeight.Know : BriefingWeight.Info,
                        minutes > 0 ? new FuelReason(FuelGroup.Destination, FuelCause.Traffic, minutes, $"{level} VATSIM traffic into {arrName} at your landing time", "VATSIM TFC") : null,
                        $"{level} VATSIM traffic into {arrName} when you land"));
                }
                else if (AlreadyDue(feed, b.Arr, at, landingUtc, nowUtc) is var due && VatsimArrivalForecast.LevelOf(due) is var floor && floor >= VatsimTrafficLevel.Moderate)
                {
                    // too far ahead to count everyone, but those already flying or filed for that hour are a floor:
                    // a long-haul event shows here hours before (most of its traffic is airborne or filed by then)
                    string level = VatsimArrivalForecast.LevelWords(floor);
                    notes.Add(new BriefingNote(BriefingPart.Arrival,
                        $"VATSIM traffic at {arrName}. Already {due} aircraft flying or filed are due there within half an hour of your landing: {level} at least, and more will file. Checked again in flight.",
                        floor >= VatsimTrafficLevel.Busy ? BriefingWeight.Know : BriefingWeight.Info,
                        new FuelReason(FuelGroup.Destination, FuelCause.Traffic, TrafficMinutes(floor), $"{level} VATSIM traffic already due into {arrName} at your landing time", "VATSIM TFC"),
                        $"{level} VATSIM traffic already due into {arrName} when you land"));
                }
                else
                {
                    string events = v.Events == null ? "" : arrivalEvent ? " An event is listed there for your landing time, above." : $" No VATSIM event is listed at {arrName} for your landing time.";
                    string soFar = due > 0 ? $" So far {due} aircraft flying or filed {(due == 1 ? "is" : "are")} due there within half an hour of your landing." : "";
                    notes.Add(new BriefingNote(BriefingPart.Arrival, VatsimArrivalForecast.TooFarAhead + soFar + events + (outlook != null ? " " + outlook.NowWords : "")));
                }
                if ((departureUtc - nowUtc).TotalMinutes <= 60 && VatsimArrivalForecast.DepartureQueue(feed, b.Dep, at, nowUtc) is int waiting && waiting > 0)
                    notes.Add(new BriefingNote(BriefingPart.Departure, "VATSIM at " + depName + " now. " + VatsimArrivalForecast.QueueWords(waiting),
                        waiting >= DepartureQueueThatCounts ? BriefingWeight.Know : BriefingWeight.Info,
                        waiting >= DepartureQueueThatCounts ? new FuelReason(FuelGroup.Departure, FuelCause.Traffic, FsaBriefingMinutes.DepartureEventOrQueue, $"{waiting} aircraft waiting to depart at {depName}", "DEP QUEUE") : null,
                        $"{waiting} aircraft waiting to depart at {depName}"));
            }
            else if (v.Events != null && !arrivalEvent)
                notes.Add(new BriefingNote(BriefingPart.Arrival, $"No VATSIM event is listed at {arrName} for your landing time."));
        }
        catch (Exception ex) { Log.Info("briefing", $"VATSIM traffic: {ex.Message}"); }

        // controllers: online now where the flight is there soon, booked for the times it is there
        try
        {
            if (v.Atc is { } atc)
            {
                if ((departureUtc - nowUtc).TotalMinutes <= 90) notes.Add(new BriefingNote(BriefingPart.Departure, VatsimAtc.Line(atc, b.Dep, NameOf)));
                if ((landingUtc - nowUtc).TotalMinutes <= 90) notes.Add(new BriefingNote(BriefingPart.Arrival, VatsimAtc.Line(atc, b.Arr, NameOf)));
            }
            if (v.Bookings != null)
            {
                string depBooked = VatsimBookings.Words(VatsimBookings.ForAirport(v.Bookings, b.Dep, departureUtc.AddMinutes(-15), departureUtc.AddMinutes(30), Vatsim.IsAirport), "your departure");
                if (depBooked != VatsimBookings.NoneListed) notes.Add(new BriefingNote(BriefingPart.Departure, depBooked));
                string arrBooked = VatsimBookings.Words(VatsimBookings.ForAirport(v.Bookings, b.Arr, landingUtc.AddMinutes(-30), landingUtc.AddMinutes(30), Vatsim.IsAirport), "your arrival");
                if (arrBooked != VatsimBookings.NoneListed) notes.Add(new BriefingNote(BriefingPart.Arrival, arrBooked));
            }
            if (route is { Count: > 0 })
                foreach (string line in VatsimRouteAtc.Lines(route, v.Map, v.Feed, v.Bookings))
                    notes.Add(new BriefingNote(BriefingPart.EnRoute, line));
        }
        catch (Exception ex) { Log.Info("briefing", $"VATSIM controllers: {ex.Message}"); }
        return notes;
    }

    /// <summary>The aircraft on VATSIM already flying to an airport, or filed to, whose arrival falls within half an
    /// hour either side of a landing time however far ahead: an hour's worth, so it reads as arrivals an hour. A
    /// floor, not a forecast: flights not yet filed are not in it.</summary>
    internal static int AlreadyDue(System.Text.Json.JsonElement feed, string icao, Func<string, (double lat, double lon)?> airportAt, DateTime landingUtc, DateTime nowUtc)
    {
        if (airportAt(icao) is not { } pos) return 0;
        try
        {
            return (int)Math.Round(VatsimArrivalForecast.Etas(feed, icao, pos, nowUtc)
                .Where(e => Math.Abs((e.etaUtc - landingUtc).TotalMinutes) <= 30).Sum(e => e.weight), MidpointRounding.AwayFromZero);
        }
        catch (Exception ex) { Log.Info("briefing", $"already due {icao}: {ex.Message}"); return 0; }
    }

    /// <summary>A queue at the departure is extra taxi fuel from this many aircraft waiting. High, because the count
    /// takes in aircraft parked with a flight plan filed, not only those at the hold (Heathrow read 13 and Frankfurt
    /// 28 on an ordinary Friday evening, 2026-12-11).</summary>
    internal const int DepartureQueueThatCounts = 25;
}
