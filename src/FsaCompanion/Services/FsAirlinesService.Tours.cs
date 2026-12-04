using System.Reflection;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>
/// Tours (<see cref="FsaTours"/>): the catalogue built into the program (data/tours.json) with the copy on FSA
/// Companion's GitHub laid over it, downloaded at most twice a day (so new tours need no release); the pilot's own
/// tours kept on this computer; and who else is flying which tour, worked out from the airline's logbook, which the
/// app reads anyway. No extra FS Airlines requests of its own.
/// </summary>
public sealed partial class FsAirlinesService
{
    public const string ToursUrl = "https://raw.githubusercontent.com/blindflightsimmer/fsa-companion/main/data/tours.json";
    private static string ToursFile => Path.Combine(AppPaths.DataFolder, "tours.json");
    private List<FsaTour>? _tours;
    private DateTime _toursAt = DateTime.MinValue;
    private FsaTourState? _tourState;
    private List<FsaTourPilot>? _tourBoard;
    private (int count, int newest, List<FsaTour> tours, int me) _tourBoardOf;

    /// <summary>The pilot's own tours (read from the data folder the first time).</summary>
    public FsaTourState TourState => _tourState ??= FsaTourState.Load();

    public static List<FsaTour> BuiltInTours() => FsaTours.Parse(BuiltInToursJson());

    private static string BuiltInToursJson()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("tours.json");
        if (s == null) return "";
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    /// <summary>Every tour: the built-in catalogue with GitHub's newer copy laid over it. Never fails.</summary>
    public async Task<List<FsaTour>> ToursAsync()
    {
        try { return await ToursCoreAsync(); }
        catch (Exception ex)
        {
            Log.Warn("tours", ex.Message);
            return _tours ??= BuiltInTours();
        }
    }

    private async Task<List<FsaTour>> ToursCoreAsync()
    {
        if (_tours != null && DateTime.UtcNow - _toursAt < TimeSpan.FromHours(6)) return _tours;
        string? json = null;
        // asked at most twice a day; an answer that was no catalogue (404 before it is published) counts as asked
        string asked = ToursFile + ".asked";
        bool fresh = (File.Exists(ToursFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(ToursFile) < TimeSpan.FromHours(12))
                     || (File.Exists(asked) && DateTime.UtcNow - File.GetLastWriteTimeUtc(asked) < TimeSpan.FromHours(12));
        if (!fresh)
        {
            try
            {
                using var r = await RealWorldHttp.GetAsync(ToursUrl);
                if (r.IsSuccessStatusCode)
                {
                    json = await r.Content.ReadAsStringAsync();
                    // only a catalogue that reads is kept: a broken edit on GitHub must not empty everyone's tours
                    if (FsaTours.Parse(json).Count > 0) AtomicFile.Write(ToursFile, json);
                    else { Log.Info("tours", "the GitHub copy does not read; keeping the last one"); json = null; AtomicFile.Write(asked, DateTime.UtcNow.ToString("o")); }
                }
                else
                {
                    Log.Info("tours", $"HTTP {(int)r.StatusCode}");
                    AtomicFile.Write(asked, DateTime.UtcNow.ToString("o"));
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
            {
                Log.Info("tours", ex.Message);
            }
        }
        if (json == null && File.Exists(ToursFile))
            try { json = File.ReadAllText(ToursFile); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        // a downloaded copy older than the one built into this version is not laid over it (a newer version of the
        // program may carry corrections the kept file does not have yet)
        if (json != null && string.CompareOrdinal(FsaTours.Generated(json), FsaTours.Generated(BuiltInToursJson())) < 0) { Log.Info("tours", "the downloaded catalogue is older than the built-in one; not used"); json = null; }
        _tours = FsaTours.Merge(BuiltInTours(), json == null ? null : FsaTours.Parse(json));
        _toursAt = DateTime.UtcNow;
        return _tours;
    }

    /// <summary>The other pilots seen on tours in the airline's logbook (the pilot signed in is left out: their own
    /// tours are known exactly). Empty when the logbook cannot be read. Kept until the logbook changes.</summary>
    public async Task<List<FsaTourPilot>> TourBoardAsync()
    {
        try
        {
            var log = await AirlineLogAsync();
            if (log == null) return _tourBoard ?? new();
            var tours = await ToursAsync();
            int me = Pilot?.PilotId ?? 0;
            var key = (log.Count, log.Count == 0 ? 0 : log.Max(f => f.Id), tours, me);
            if (_tourBoard != null && key.Item1 == _tourBoardOf.count && key.Item2 == _tourBoardOf.newest && ReferenceEquals(tours, _tourBoardOf.tours) && me == _tourBoardOf.me) return _tourBoard;
            var board = await Task.Run(() => FsaTours.Board(tours, log, me));
            _tourBoard = board;
            _tourBoardOf = key;
            return board;
        }
        catch (Exception ex) { Log.Warn("tours", ex.Message); return _tourBoard ?? new(); }
    }

    /// <summary>The board last worked out, without reading anything (the Live flights tab reads nothing of FS Airlines).</summary>
    public List<FsaTourPilot> TourBoardKept => _tourBoard ?? new();

    /// <summary>The pilot's joined tours brought up to date from their own flights. Returns what changed, for the
    /// news after a flight: the tours that gained a leg, and those finished by it. Nothing when the flights cannot
    /// be read (the kept progress stays).</summary>
    public async Task<(List<FsaTourEntry> advanced, List<FsaTourEntry> finished)> UpdateMyToursAsync()
    {
        var advanced = new List<FsaTourEntry>();
        var finished = new List<FsaTourEntry>();
        try
        {
            var state = TourState;
            if (!state.Tours.Any(e => e.Active)) return (advanced, finished);
            var mine = await MyFlightsAsync();
            if (mine == null) return (advanced, finished);
            foreach (var e in state.Tours.Where(e => e.Active).ToList())
                if (FsaTours.Update(e, mine, out bool done)) { advanced.Add(e); if (done) finished.Add(e); }
            if (advanced.Count > 0) state.Save();
        }
        catch (Exception ex) { Log.Warn("tours", ex.Message); }
        return (advanced, finished);
    }

    /// <summary>The pilot's own runs in progress, for naming a booked flight as a tour's next leg.</summary>
    public IEnumerable<(FsaTour tour, int legsDone)> MyTourRuns() =>
        TourState.Tours.Where(e => e.Active).Select(e => (e.Tour, e.LegsDone));

    /// <summary>What a flight between two airports would be on the pilot's own tours ("leg 4 of 8 of the Nordic
    /// Capitals tour"); null when none.</summary>
    public string? MyTourLegWords(string dep, string arr, string? aircraftType = null) =>
        FsaTours.NextLegWords(MyTourRuns(), dep, arr, aircraftType);

    /// <summary>What another pilot's flight between two airports would be on the tours they are seen flying.</summary>
    public string? OtherTourLegWords(IEnumerable<FsaTourPilot> board, int pilotId, string pilotName, string dep, string arr)
    {
        var now = DateTime.UtcNow;
        var runs = board.Where(b => FsaTours.StillFlying(b, now) && (pilotId != 0 ? b.PilotId == pilotId : b.Pilot.Equals(pilotName, StringComparison.OrdinalIgnoreCase)))
            .Select(b => (b.Tour, b.Progress.LegsDone));
        return FsaTours.NextLegWords(runs, dep, arr);
    }

    /// <summary>The sentence for another pilot's report that was a tour flight: "That was leg 3 of 8 of the Nordic
    /// Capitals tour." or "Robin Kipp has completed the Nordic Capitals tour!"; null when it was none.</summary>
    public async Task<string?> TourNewsAsync(IReadOnlyList<FsaAirlineFlight> airline, FsaAirlineFlight flight)
    {
        try
        {
            var log = airline.Any(f => f.Id == flight.Id) ? airline : airline.Append(flight).ToList();
            var board = FsaTours.Board(await ToursAsync(), log.Where(f => f.PilotId == flight.PilotId).ToList());
            var hit = board.Where(b => b.Progress.FlightIds.Count > 0 && b.Progress.FlightIds[^1] == flight.Id)
                .OrderByDescending(b => b.Progress.LegsDone).FirstOrDefault();
            if (hit == null) return null;
            return hit.Completed
                ? $"{flight.Pilot} has completed the {hit.Tour.Name} tour!"
                : $"That was leg {hit.Progress.LegsDone} of {hit.Tour.Legs} of the {hit.Tour.Name} tour.";
        }
        catch (Exception ex) { Log.Info("tours", ex.Message); return null; }
    }
}
