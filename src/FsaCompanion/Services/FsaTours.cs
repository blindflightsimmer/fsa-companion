using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>
/// One tour: airports flown in order, one flight between each two. Built by tools/tours/build_tours.py, which checks
/// every stop for an ordinary ILS (a glidepath of 2 to 4 degrees that leads to the runway) and a runway long enough
/// for the tour's aircraft class (data/tours.json). Only a Skill tour may keep a harder airport, named in <see cref="Hard"/>.
/// </summary>
public sealed class FsaTour
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Geography, World, Aircraft, Real world, Historic, Skill, Seasonal, Fun, Airline.</summary>
    public string Kind { get; set; } = "";
    public string Region { get; set; } = "";
    /// <summary>regional, narrow, wide, a380, any.</summary>
    public string Class { get; set; } = "any";
    public string Blurb { get; set; } = "";
    public string[] Airports { get; set; } = Array.Empty<string>();
    public int Nm { get; set; }
    /// <summary>The longest flight in nautical miles; 0 in a tour joined before it was kept.</summary>
    public int Longest { get; set; }
    /// <summary>First and last day ("2027-01-31", UTC) the tour is listed above the featured ones. Null: never.</summary>
    public string? SpotlightFrom { get; set; }
    public string? SpotlightTo { get; set; }
    /// <summary>ICAO type codes or their beginnings ("B77" is any 777): a flight counts only in one of them. Null: any.</summary>
    public string[]? Types { get; set; }
    public bool Cargo { get; set; }
    /// <summary>The months it is in season (1 to 12), for the featured list. Null: all year.</summary>
    public int[]? Months { get; set; }
    /// <summary>The stops whose approach is a hard one (a steep ILS such as London City's, or one that ends in a visual
    /// turn such as Innsbruck's). Only a Skill tour has any; such a tour is said to be one and is never featured. Null: none.</summary>
    public string[]? Hard { get; set; }
    [JsonIgnore] public bool HasHardApproach => Hard is { Length: > 0 };

    [JsonIgnore] public int Legs => Math.Max(0, Airports.Length - 1);
    [JsonIgnore] public bool Usable => Id.Length > 0 && Name.Length > 0 && Legs >= 2 && Airports.All(a => a.Length == 4);
    /// <summary>Roughly how long the whole tour takes to fly: the time a flight of the distance needs elsewhere in the
    /// app (<see cref="FsaFlyNext.MinutesFor"/>: 440 knots and 25 minutes a flight), slower for regional aircraft.</summary>
    [JsonIgnore] public double Hours => FlyingHours(Nm, Legs);
    /// <summary>0 short (up to 10 hours' flying), 1 medium (up to 30), 2 long. By time, not flights: four flights can be 50 hours.</summary>
    [JsonIgnore] public int LengthBand => Hours <= 10 ? 0 : Hours <= 30 ? 1 : 2;

    private double FlyingHours(int nm, int flights) => nm / (Class == "regional" ? 330.0 : 440.0) + flights * 25 / 60.0;

    /// <summary>"about 50 hours of flying, longest flight about 19 hours"; without the longest when it is not known.</summary>
    public string TimeWords() => $"about {FsaTours.HoursWords(Hours)} of flying" + (Longest > 0 ? $", longest flight about {FsaTours.HoursWords(FlyingHours(Longest, 1))}" : "");

    /// <summary>"about 3 hours", for one flight of the tour.</summary>
    public string LegTimeWords(double nm) => "about " + FsaTours.HoursWords(FlyingHours((int)nm, 1));

    public bool InSpotlight(DateTime utc)
    {
        string day = utc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return SpotlightFrom is { Length: 10 } from && SpotlightTo is { Length: 10 } to &&
               string.CompareOrdinal(from, day) <= 0 && string.CompareOrdinal(day, to) <= 0;
    }

    public (string dep, string arr) Leg(int index) => (Airports[index], Airports[index + 1]);

    /// <summary>Whether a flight in this aircraft type counts (a tour flown in one type); always true for the rest.</summary>
    public bool TypeFits(string? icaoType) =>
        Types is not { Length: > 0 } || (!string.IsNullOrWhiteSpace(icaoType) &&
            Types.Any(t => icaoType.Trim().StartsWith(t, StringComparison.OrdinalIgnoreCase)));

    /// <summary>"narrow-body airliner", "A350 only", "wide-body, cargo".</summary>
    public string AircraftWords()
    {
        string s = Types is { Length: > 0 }
            ? FsaTours.TypeWords(Types) + " only"
            : Class switch { "regional" => "regional aircraft", "narrow" => "narrow-body", "wide" => "wide-body", "a380" => "A380", _ => "any airliner" };
        return Cargo ? s + ", cargo" : s;
    }
}

/// <summary>How far one pilot is through one tour, worked out from the flights they filed.</summary>
/// <param name="LegsDone">Flights of the tour flown, in order.</param>
/// <param name="FlightIds">The report of each flown leg, in order.</param>
/// <param name="LastAircraftId">The aircraft of the last flown leg; 0 when not known.</param>
public sealed record FsaTourProgress(int LegsDone, IReadOnlyList<int> FlightIds, DateTime? LastLegUtc, int LastAircraftId)
{
    public static readonly FsaTourProgress None = new(0, Array.Empty<int>(), null, 0);
}

/// <summary>Another pilot seen on a tour in the airline's logbook.</summary>
public sealed record FsaTourPilot(int PilotId, string Pilot, FsaTour Tour, FsaTourProgress Progress)
{
    public bool Completed => Progress.LegsDone >= Tour.Legs;
}

/// <summary>A tour the pilot joined, kept on this computer. The tour's stops are copied in when it is joined, so a
/// tour changed or dropped from the catalogue later never changes under a pilot who is part-way through it.</summary>
public sealed class FsaTourEntry
{
    public string TourId { get; set; } = "";
    public FsaTour Tour { get; set; } = new();
    public DateTime JoinedUtc { get; set; }
    /// <summary>The last progress worked out (shown when the pilot's flights cannot be read).</summary>
    public int LegsDone { get; set; }
    public List<int> ReportIds { get; set; } = new();
    /// <summary>When the last counted leg was flown: later legs are looked for after it.</summary>
    public DateTime? LastLegUtc { get; set; }
    public DateTime? CompletedUtc { get; set; }
    /// <summary>Every time this tour was finished (it can be flown again).</summary>
    public List<DateTime> Completions { get; set; } = new();

    [JsonIgnore] public bool Active => CompletedUtc == null;
}

/// <summary>The pilot's tours, in tours-progress.json in the data folder.</summary>
public sealed class FsaTourState
{
    public List<FsaTourEntry> Tours { get; set; } = new();

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    public static string DefaultPath => Path.Combine(AppPaths.DataFolder, "tours-progress.json");

    public static FsaTourState Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<FsaTourState>(File.ReadAllText(path), Options) is { } s)
            {
                s.Tours = (s.Tours ?? new()).Where(e => e != null && e.TourId.Length > 0 && e.Tour is { Usable: true }).ToList();
                return s;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            // a file that does not read is kept beside the new one, never silently thrown away
            Log.Warn("tours", $"progress file not read: {ex.Message}");
            try { File.Copy(path, path + ".unreadable", overwrite: true); } catch (Exception) { }
        }
        return new FsaTourState();
    }

    public void Save(string? path = null)
    {
        try { AtomicFile.Write(path ?? DefaultPath, JsonSerializer.Serialize(this, Options)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("tours", $"progress file not saved: {ex.Message}"); }
    }

    public FsaTourEntry? Find(string tourId) => Tours.FirstOrDefault(e => e.TourId.Equals(tourId, StringComparison.OrdinalIgnoreCase));

    /// <summary>Joins (or starts again after finishing): counts from <paramref name="nowUtc"/>.</summary>
    public FsaTourEntry Join(FsaTour tour, DateTime nowUtc)
    {
        var e = Find(tour.Id);
        if (e == null) { e = new FsaTourEntry { TourId = tour.Id }; Tours.Add(e); }
        e.Tour = FsaTours.Copy(tour);
        e.JoinedUtc = nowUtc;
        e.LegsDone = 0;
        e.ReportIds = new();
        e.LastLegUtc = null;
        e.CompletedUtc = null;
        return e;
    }

    /// <summary>Leaves a tour: a finished one keeps its place in the completed list, an unfinished one is forgotten.</summary>
    public void Leave(string tourId)
    {
        if (Find(tourId) is not { } e) return;
        // the reports of the run given up are forgotten: they must not be named as legs of the finished one
        if (e.Completions.Count > 0) { e.CompletedUtc = e.Completions[^1]; e.LegsDone = e.Tour.Legs; e.ReportIds = new(); e.LastLegUtc = null; }
        else Tours.Remove(e);
    }
}

/// <summary>The tour rules, with nothing of the window or the network in them (tested on their own).</summary>
public static class FsaTours
{
    /// <summary>Another pilot is shown as flying a tour once this many of its flights are flown in order: one flight
    /// alone is too often a coincidence on a busy route.</summary>
    public const int LegsToCount = 2;
    /// <summary>A tour that opens out and back (a hub and its spokes: A to B, B to A) needs more: every ordinary
    /// return trip between the two would otherwise look like its start.</summary>
    public const int LegsToCountOutAndBack = 4;

    /// <summary>How many flights in order another pilot must have flown to be shown on this tour.</summary>
    public static int LegsNeeded(FsaTour t) =>
        Math.Min(t.Legs, t.Airports.Length > 2 && Same(t.Airports[0], t.Airports[2]) ? LegsToCountOutAndBack : LegsToCount);
    /// <summary>Another pilot's run of a tour is over when this long passes between two of its flights (their own
    /// tours never run out: the pilot joined them).</summary>
    public const int OthersGapDays = 45;
    /// <summary>How long after a tour flight its aircraft is taken to be waiting for that pilot.</summary>
    public const int AircraftHeldDays = 14;
    public const int FeaturedCount = 6;

    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    private sealed class Catalogue { public List<FsaTour>? Tours { get; set; } }

    /// <summary>The usable tours of a catalogue file; empty when it does not read.</summary>
    public static List<FsaTour> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try
        {
            var c = JsonSerializer.Deserialize<Catalogue>(json, Options);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<FsaTour>();
            foreach (var t in c?.Tours ?? new())
            {
                if (t == null) continue;
                t.Airports = (t.Airports ?? Array.Empty<string>()).Select(a => (a ?? "").Trim().ToUpperInvariant()).ToArray();
                t.Id = (t.Id ?? "").Trim(); t.Name = (t.Name ?? "").Trim(); t.Kind = (t.Kind ?? "").Trim();
                t.Region = (t.Region ?? "").Trim(); t.Class = (t.Class ?? "any").Trim().ToLowerInvariant(); t.Blurb = (t.Blurb ?? "").Trim();
                // a blank type would fit every aircraft
                t.Types = t.Types?.Select(x => (x ?? "").Trim()).Where(x => x.Length > 0).ToArray();
                if (t.Types is { Length: 0 }) t.Types = null;
                t.Hard = t.Hard?.Select(x => (x ?? "").Trim().ToUpperInvariant()).Where(x => x.Length == 4 && t.Airports.Contains(x)).Distinct().ToArray();
                if (t.Hard is { Length: 0 }) t.Hard = null;
                // no flight from an airport to itself
                bool sound = t.Usable && Enumerable.Range(0, t.Legs).All(i => t.Airports[i] != t.Airports[i + 1]);
                if (sound && seen.Add(t.Id)) list.Add(t);
            }
            return list;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException) { return new(); }
    }

    /// <summary>When a catalogue file was built ("2026-12-04", which sorts as text); "" when it does not say.</summary>
    public static string Generated(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return "";
        try
        {
            using var d = JsonDocument.Parse(json);
            return d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty("generated", out var g) && g.ValueKind == JsonValueKind.String ? g.GetString() ?? "" : "";
        }
        catch (JsonException) { return ""; }
    }

    /// <summary>The built-in list with a newer copy laid over it: the newer copy's tours first, in its order, then the
    /// built-in ones it does not have.</summary>
    public static List<FsaTour> Merge(List<FsaTour> builtIn, List<FsaTour>? newer)
    {
        if (newer is not { Count: > 0 }) return builtIn;
        var ids = new HashSet<string>(newer.Select(t => t.Id), StringComparer.OrdinalIgnoreCase);
        return newer.Concat(builtIn.Where(t => !ids.Contains(t.Id))).ToList();
    }

    public static FsaTour Copy(FsaTour t) => new()
    {
        Id = t.Id, Name = t.Name, Kind = t.Kind, Region = t.Region, Class = t.Class, Blurb = t.Blurb,
        Airports = t.Airports.ToArray(), Nm = t.Nm, Longest = t.Longest, Types = t.Types?.ToArray(), Cargo = t.Cargo, Months = t.Months?.ToArray(),
        Hard = t.Hard?.ToArray(),
    };

    /// <summary>"A350", "777", "A320 family": the type codes' beginnings in words.</summary>
    public static string TypeWords(string[] types)
    {
        string One(string t) => t.ToUpperInvariant() switch
        {
            "A35" => "A350", "A35K" => "A350-1000", "A359" => "A350-900", "A38" => "A380", "A33" => "A330", "A34" => "A340", "B77" => "777", "B74" => "747", "B78" => "787",
            "B75" => "757", "MD11" => "MD-11", "BCS" => "A220", "AT7" => "ATR 72", "DH8" => "Dash 8", "CRJ" => "CRJ",
            var x => x,
        };
        var up = types.Select(t => t.ToUpperInvariant()).ToList();
        if (up.Contains("A32") || up.Contains("A20")) return "A320 family";
        if (up.Contains("B73") || up.Contains("B38")) return "737";
        if (up.Contains("E17") || up.Contains("E19") || up.Contains("E75")) return "regional jet";
        return string.Join(" or ", up.Select(One).Distinct());
    }

    // ------------------------------------------------------------------ progress

    /// <summary>
    /// How far the flights go through the tour: its legs matched in order, each by the two airports it flew between
    /// (whatever the flight number, scheduled or charter), a diverted flight never (it did not land at the leg's
    /// airport), and for a tour flown in one aircraft type only flights in that type. Flights between two tour legs
    /// are ignored: a pilot may fly anything else and come back.
    /// </summary>
    /// <param name="since">Only flights from this moment on (when the pilot joined); null for all.</param>
    /// <param name="maxGapDays">When this many days pass between two legs the run is taken as given up and starts
    /// again at the first leg (other pilots, whose joining is not known); null for no limit.</param>
    /// <param name="startLeg">Legs already counted (the pilot's own tour, carried on from where it was).</param>
    public static FsaTourProgress Progress(FsaTour tour, IEnumerable<FsaAirlineFlight> flights, DateTime? since = null, int? maxGapDays = null, int startLeg = 0)
    {
        int done = Math.Clamp(startLeg, 0, tour.Legs);
        var ids = new List<int>();
        DateTime? last = null;
        int aircraft = 0;
        foreach (var f in flights.Where(f => f.When != null && (since == null || f.When >= since)).OrderBy(f => f.When).ThenBy(f => f.Id))
        {
            if (done >= tour.Legs) break;
            if (!tour.TypeFits(f.AircraftType)) continue;
            if (maxGapDays is { } gap && done > 0 && last is { } l && (f.When!.Value - l).TotalDays > gap)
            {
                done = 0; ids.Clear(); last = null; aircraft = 0;
            }
            var (dep, arr) = tour.Leg(done);
            if (!Same(f.Dep, dep) || !Same(f.Arr, arr))
            {
                // a pilot whose joining is not known: the first flight flown again is the later, likelier start
                // (the earlier one may have been an ordinary flight weeks before)
                if (maxGapDays != null && done == 1 && ids.Count == 1 && Same(f.Dep, tour.Airports[0]) && Same(f.Arr, tour.Airports[1]))
                {
                    ids[0] = f.Id; last = f.When; aircraft = f.AircraftId;
                }
                continue;
            }
            done++;
            ids.Add(f.Id);
            last = f.When;
            aircraft = f.AircraftId;
        }
        return new FsaTourProgress(done, ids, last, aircraft);
    }

    /// <summary>Brings a joined tour up to date from the pilot's flights; true when a leg was added or it was finished.
    /// The kept figure never goes down (a history that could not be read in full must not take flights away).</summary>
    public static bool Update(FsaTourEntry entry, IEnumerable<FsaAirlineFlight> myFlights, out bool finishedNow)
    {
        finishedNow = false;
        if (!entry.Active) return false;
        // carried on from the legs already counted, looking only at flights after the last of them: a counted
        // report that later drops out of the history must not make the tour wait for legs to be flown again
        var all = myFlights as IReadOnlyCollection<FsaAirlineFlight> ?? myFlights.ToList();
        var from = entry.LegsDone > 0 && (entry.LastLegUtc ?? all.Where(f => entry.ReportIds.Contains(f.Id)).Max(f => f.When)) is { } l ? l : entry.JoinedUtc;
        var p = Progress(entry.Tour, all.Where(f => !entry.ReportIds.Contains(f.Id)), from, null, entry.LegsDone);
        if (p.LegsDone <= entry.LegsDone) return false;
        entry.LegsDone = p.LegsDone;
        entry.ReportIds.AddRange(p.FlightIds);
        entry.LastLegUtc = p.LastLegUtc ?? entry.LastLegUtc;
        if (p.LegsDone >= entry.Tour.Legs)
        {
            entry.CompletedUtc = p.LastLegUtc ?? DateTime.UtcNow;
            entry.Completions.Add(entry.CompletedUtc.Value);
            finishedNow = true;
        }
        return true;
    }

    /// <summary>
    /// The other pilots flying tours, from the airline's logbook: for each pilot and tour, the run in progress (at
    /// least <see cref="LegsToCount"/> flights in order, or the whole tour). There is nowhere shared to record that a
    /// pilot joined a tour, so this is worked out from what was flown.
    /// </summary>
    public static List<FsaTourPilot> Board(IReadOnlyList<FsaTour> tours, IReadOnlyList<FsaAirlineFlight> log, int exceptPilotId = 0)
    {
        var list = new List<FsaTourPilot>();
        foreach (var g in log.Where(f => f.PilotId != 0 && f.PilotId != exceptPilotId && f.When != null).GroupBy(f => f.PilotId))
        {
            var flights = g.OrderBy(f => f.When).ThenBy(f => f.Id).ToList();
            var pairs = new HashSet<string>(flights.Select(f => Key(f.Dep, f.Arr)));
            string name = flights[^1].Pilot;
            foreach (var t in tours)
            {
                // quick way out: the first flights of the tour must both be in this pilot's flights at all
                int needed = LegsNeeded(t);
                if (t.Legs < LegsToCount || !pairs.Contains(Key(t.Airports[0], t.Airports[1])) || !pairs.Contains(Key(t.Airports[1], t.Airports[2]))) continue;
                var p = Progress(t, flights, null, OthersGapDays);
                if (p.LegsDone >= needed) list.Add(new FsaTourPilot(g.Key, name, t, p));
            }
        }
        return list;
    }

    /// <summary>Whether a run seen in the logbook is still going: not finished, and its last flight recent enough.</summary>
    public static bool StillFlying(FsaTourPilot p, DateTime nowUtc) =>
        !p.Completed && p.Progress.LastLegUtc is { } l && (nowUtc - l).TotalDays <= OthersGapDays;

    /// <summary>The tour flight a filed report was: "leg 3 of 8 of the Nordic Capitals tour"; null when it was none.
    /// When a flight fits two tours the one further along is named.</summary>
    public static string? LegWords(IEnumerable<FsaTourPilot> board, int pilotId, int reportId)
    {
        var hit = board.Where(b => b.PilotId == pilotId && b.Progress.FlightIds.Contains(reportId))
            .OrderByDescending(b => b.Progress.LegsDone).ThenBy(b => b.Tour.Legs).FirstOrDefault();
        if (hit == null) return null;
        int leg = hit.Progress.FlightIds.ToList().IndexOf(reportId) + 1;
        return leg >= hit.Tour.Legs ? $"the last leg of the {hit.Tour.Name} tour" : $"leg {leg} of {hit.Tour.Legs} of the {hit.Tour.Name} tour";
    }

    /// <summary>The tour flight a pilot's next flight between two airports would be (a flight booked or in the air):
    /// "leg 4 of 8 of the Nordic Capitals tour"; null when it continues none of the runs in progress.</summary>
    public static string? NextLegWords(IEnumerable<(FsaTour tour, int legsDone)> runs, string dep, string arr, string? aircraftType = null)
    {
        foreach (var (tour, done) in runs.OrderByDescending(r => r.legsDone))
        {
            if (done >= tour.Legs) continue;
            var (d, a) = tour.Leg(done);
            if (!Same(d, dep) || !Same(a, arr)) continue;
            if (aircraftType != null && !tour.TypeFits(aircraftType)) continue;
            return done + 1 >= tour.Legs ? $"the last leg of the {tour.Name} tour" : $"leg {done + 1} of {tour.Legs} of the {tour.Name} tour";
        }
        return null;
    }

    /// <summary>
    /// The pilot who is probably coming back for an aircraft: its last flight in the airline's logbook was a leg of
    /// another pilot's tour that is not finished, flown within <see cref="AircraftHeldDays"/> days, and the tour's
    /// next flight leaves from where that one landed. Null when there is no such pilot.
    /// </summary>
    public static FsaTourPilot? AircraftWaitingFor(int aircraftId, IEnumerable<FsaTourPilot> board, IReadOnlyList<FsaAirlineFlight> log,
        int myPilotId, DateTime nowUtc, string? nowAt = null)
    {
        if (aircraftId == 0) return null;
        var lastFlight = log.Where(f => f.AircraftId == aircraftId && f.When != null).OrderByDescending(f => f.When).ThenByDescending(f => f.Id).FirstOrDefault();
        if (lastFlight == null || lastFlight.PilotId == myPilotId || (nowUtc - lastFlight.When!.Value).TotalDays > AircraftHeldDays) return null;
        // moved since (a transfer is not a flight): it no longer stands where the tour left it
        if (!string.IsNullOrWhiteSpace(nowAt) && !Same(nowAt, lastFlight.Arr)) return null;
        return board.Where(b => b.PilotId == lastFlight.PilotId && !b.Completed && b.Progress.FlightIds.Count > 0 && b.Progress.FlightIds[^1] == lastFlight.Id)
            .OrderByDescending(b => b.Progress.LegsDone).FirstOrDefault();
    }

    // ------------------------------------------------------------------ featured and filters

    /// <summary>
    /// This month's featured tours: the same for every pilot (worked out from the month alone, nothing shared), a
    /// different set each month, tours in season first, no two of one kind until every kind is used, and a mix of
    /// lengths. The first is the tour of the month. A tour with a hard approach (<see cref="FsaTour.Hard"/>) is never
    /// featured: it is there for the pilot who looks for it.
    /// </summary>
    public static List<FsaTour> Featured(IReadOnlyList<FsaTour> tours, DateTime month, int count = FeaturedCount)
    {
        int seed = month.Year * 12 + month.Month;
        // a fixed shuffle for the month: by a hash of the tour's id with the month, not by the list's order, so adding
        // a tour to the catalogue does not reshuffle the month for everyone
        var order = tours.Where(t => !t.HasHardApproach).OrderBy(t => Hash(t.Id, seed)).ThenBy(t => t.Id, StringComparer.Ordinal).ToList();
        var inSeason = order.Where(t => t.Months is { Length: > 0 } && t.Months.Contains(month.Month)).ToList();
        var allYear = order.Where(t => t.Months is not { Length: > 0 }).ToList();
        var picked = new List<FsaTour>();
        void Take(IEnumerable<FsaTour> from, int upTo, bool newKindOnly)
        {
            foreach (var t in from)
            {
                if (picked.Count >= upTo) return;
                if (picked.Contains(t)) continue;
                if (newKindOnly && picked.Any(p => p.Kind == t.Kind)) continue;
                // one long one at most: most pilots want something they can finish this month
                if (t.LengthBand == 2 && picked.Count(p => p.LengthBand == 2) >= 1) continue;
                picked.Add(t);
            }
        }
        // the tour of the month is one most pilots can finish: short or medium, any aircraft, in season when there is one
        Take(inSeason.Where(t => t.LengthBand < 2 && t.Types == null), 1, false);
        Take(allYear.Where(t => t.LengthBand < 2 && t.Types == null), 1, false);
        Take(inSeason, Math.Min(count, 2), true);
        Take(allYear, count, true);
        Take(allYear, count, false);
        Take(order, count, false);
        return picked;
    }

    /// <summary>The tours in the spotlight today (a new aircraft, an event), the quickest to fly first.</summary>
    public static List<FsaTour> Spotlight(IEnumerable<FsaTour> tours, DateTime utc) =>
        tours.Where(t => t.InSpotlight(utc)).OrderBy(t => t.Hours).ThenBy(t => t.Id, StringComparer.Ordinal).ToList();

    /// <summary>"Spotlight until 31 January: A350 tours." when they all start with one aircraft, else the first one's name; "" for none.</summary>
    public static string SpotlightWords(IReadOnlyList<FsaTour> spotlight)
    {
        if (spotlight.Count == 0) return "";
        string until = DateTime.TryParseExact(spotlight.Min(t => t.SpotlightTo), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? " until " + d.ToString("d MMMM", CultureInfo.InvariantCulture) : "";
        var types = spotlight.Select(t => t.Types is { Length: > 0 } ty ? TypeWords(ty).Split('-')[0] : "").Distinct().ToList();
        string what = spotlight.Count == 1 ? spotlight[0].Name
            : types.Count == 1 && types[0].Length > 0 ? $"{spotlight.Count} {types[0]} tours"
            : $"{spotlight.Count} tours, first {spotlight[0].Name}";
        return $"Spotlight{until}: {what}.";
    }

    /// <summary>"1 hour", "2 and a half hours", "19 hours": to half an hour up to 5 hours, whole hours beyond.</summary>
    public static string HoursWords(double hours)
    {
        double h = hours < 5 ? Math.Max(0.5, Math.Round(hours * 2, MidpointRounding.AwayFromZero) / 2) : Math.Round(hours, MidpointRounding.AwayFromZero);
        int whole = (int)h;
        return h == 0.5 ? "half an hour" : h > whole ? $"{whole} and a half hours" : whole == 1 ? "1 hour" : $"{whole} hours";
    }

    private static uint Hash(string id, int seed)
    {
        // FNV-1a: the same on every computer and every version of .NET (string.GetHashCode is not)
        uint h = 2166136261;
        foreach (char c in id + "#" + seed.ToString(CultureInfo.InvariantCulture)) { h ^= c; h *= 16777619; }
        // The month is at the end of the text, where FNV-1a alone hardly changes the order: the same tours came back
        // month after month. These last steps (MurmurHash3's) spread it. December 2026 keeps the set it began with.
        if (seed <= 2026 * 12 + 12) return h;
        h ^= h >> 16; h *= 0x85ebca6b; h ^= h >> 13; h *= 0xc2b2ae35; h ^= h >> 16;
        return h;
    }

    /// <summary>The tours that pass the filters; each is null (or empty) for "any".</summary>
    /// <param name="aircraft">regional, narrow, wide, a380, type (flown in one aircraft type), cargo.</param>
    /// <param name="lengthBand">0 short, 1 medium, 2 long; null any.</param>
    public static List<FsaTour> Filter(IEnumerable<FsaTour> tours, string? kind, string? region, int? lengthBand, string? aircraft, string? search)
    {
        string[] words = (search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return tours.Where(t =>
            (string.IsNullOrEmpty(kind) || t.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrEmpty(region) || t.Region.Equals(region, StringComparison.OrdinalIgnoreCase)) &&
            (lengthBand == null || t.LengthBand == lengthBand) &&
            (string.IsNullOrEmpty(aircraft) || aircraft switch
            {
                "type" => t.Types is { Length: > 0 },
                "cargo" => t.Cargo,
                _ => t.Class.Equals(aircraft, StringComparison.OrdinalIgnoreCase),
            }) &&
            words.All(w => Contains(t.Name, w) || Contains(t.Blurb, w) || Contains(t.Kind, w) || Contains(t.Region, w) ||
                           t.Airports.Any(a => a.Equals(w, StringComparison.OrdinalIgnoreCase)) ||
                           (t.Types != null && Contains(TypeWords(t.Types), w)))).ToList();
    }

    /// <summary>"the approach at Innsbruck is a hard one (a steep ILS, or one that ends in a visual turn)."</summary>
    public static string HardWords(IReadOnlyList<string> airportNames)
    {
        string list = airportNames.Count switch
        {
            0 => "",
            1 => airportNames[0],
            2 => airportNames[0] + " and " + airportNames[1],
            _ => string.Join(", ", airportNames.Take(airportNames.Count - 1)) + " and " + airportNames[^1],
        };
        return airportNames.Count == 1
            ? $"the approach at {list} is a hard one (a steep ILS, or one that ends in a visual turn)."
            : $"the approaches at {list} are hard ones (a steep ILS, or one that ends in a visual turn).";
    }

    public static string FlightsWords(int n) => n == 1 ? "1 flight" : $"{n} flights";

    private static bool Contains(string s, string w) => s.Contains(w, StringComparison.OrdinalIgnoreCase);
    private static bool Same(string a, string b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
    private static string Key(string dep, string arr) => (dep ?? "").Trim().ToUpperInvariant() + ">" + (arr ?? "").Trim().ToUpperInvariant();
}
