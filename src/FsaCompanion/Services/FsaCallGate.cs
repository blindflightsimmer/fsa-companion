using System.Globalization;
using System.Text.Json;

namespace FsaCompanion.Services;

/// <summary>
/// Every FS Airlines API call goes through here, because the airline's developer key is SHARED by every copy of FSA
/// Companion and FS Airlines gives it a small daily allowance (measured 2026-11-28 on the key's own usage page: the
/// key was refused from the 500th call of the day, though the page lists 3,500 an hour for the airline). It:
/// <list type="bullet">
/// <item>keeps each answer for as long as it can be trusted (<see cref="Ttl"/>), in memory and on disk, so a restart
/// does not fetch it all again;</item>
/// <item>answers a smaller request from a larger one already kept (the newest 500 flights out of the newest 2,000,
/// the latest report out of a pilot's whole history), since getFlightReports lists newest first;</item>
/// <item>shares one request between callers asking the same thing at the same time;</item>
/// <item>stops asking for a while once FS Airlines refuses the key (refused calls still count), answering from what it
/// kept instead, however old;</item>
/// <item>never keeps a pilot's own actions (booking, cancelling, moving, signing in): those change things, and FS
/// Airlines does not count booking calls.</item>
/// </list>
/// A "fresh" read (<see cref="Fresh"/>, the pilot's own Refresh or F5) skips the kept answer unless it is only seconds old.
/// </summary>
public sealed class FsaCallGate
{
    public sealed record Answer(string Status, string? DataJson, string? Error);

    private sealed record Entry(string Status, string DataJson, int Count, DateTime At);

    /// <summary>How long FS Airlines refuses to be asked again after it refused the key.</summary>
    public static readonly TimeSpan BlockFor = TimeSpan.FromMinutes(30);

    /// <summary>After a call got no answer (HTTP error, timeout, no connection) the same call is not sent again for
    /// this long: what is kept is answered instead (else the failure itself), so repeated failures cannot burst.</summary>
    public static readonly TimeSpan BackOffFor = TimeSpan.FromMinutes(2);

    /// <summary>A fresh read still takes an answer this young (a second F5, two Refresh buttons at once).</summary>
    public static readonly TimeSpan FreshEnough = TimeSpan.FromSeconds(20);

    private readonly Func<string, IDictionary<string, string>, Task<Answer>> _send;
    private readonly Func<DateTime> _now;
    private readonly string? _folder;
    private readonly Dictionary<string, Entry> _kept = new();
    private readonly Dictionary<string, (int count, Task<Answer> task, object token)> _inFlight = new();
    private readonly Dictionary<string, (DateTime until, Answer failure)> _backOff = new();
    private readonly object _lock = new();
    private static readonly AsyncLocal<bool> FreshScope = new();
    private DateTime _blockedUntil;

    public int NetworkCalls { get; private set; }
    public int Answered { get; private set; }

    /// <summary>These functions' kept answers were forgotten (null: everything). Copies kept above the gate
    /// (parsed lists) must be dropped too, or they outlive what changed.</summary>
    public event Action<string[]?>? Forgotten;

    /// <summary>FS Airlines refused the key; raised once per block, with when the gate asks again.</summary>
    public event Action<DateTime>? Blocked;

    /// <param name="send">The real request: function and arguments (without the key) to its answer.</param>
    /// <param name="folder">Where kept answers survive a restart; null keeps them in memory only.</param>
    public FsaCallGate(Func<string, IDictionary<string, string>, Task<Answer>> send, Func<DateTime>? now = null, string? folder = null)
    {
        _send = send;
        _now = now ?? (() => DateTime.UtcNow);
        _folder = folder;
        if (_folder != null) LoadBlock();
    }

    /// <summary>How long an answer to <paramref name="function"/> is kept; null: never (a pilot action, or a call
    /// FS Airlines does not count).</summary>
    public static TimeSpan? Ttl(string function) => function switch
    {
        // the schedule, fleet names and ranks rarely change: kept a week, and read again AT ONCE when something
        // turns up that they do not know (a bookable route, an aircraft's fleet, a rank): see the callers
        // the schedule a day: which flights are training flights is set in it (BVI changed them 2026-11-29), and a
        // week-old copy counted the wrong ones for a new pilot
        "getRouteList" => TimeSpan.FromHours(24),
        "getFleetList" or "getRankList" => TimeSpan.FromDays(7),
        "getAirlineData" => TimeSpan.FromHours(24),
        "getAircraftData" or "getReportDetail" => TimeSpan.FromDays(30),   // a type's data, a filed report: never change
        // The pilot's own state changes only through the pilot: booking, cancelling or moving here, Fly! and the
        // filed report in the client's log, and each of those updates or forgets it. The time limit only catches
        // what happened elsewhere (a booking on the website); Refresh or F5 reads at once.
        "getBookedFlights" or "getActiveFlights" or "getPilotStatus" => TimeSpan.FromMinutes(30),
        // only the pilot's own actions change it (booking, cancelling, moving, a filed flight), and each forgets it
        "getPilotData" => TimeSpan.FromHours(6),
        "getAircraftList" => TimeSpan.FromMinutes(30),  // other pilots move aircraft; booking checks availability live
        "getFlightReports" => TimeSpan.FromHours(1),    // the airline's log for standings; a filed flight forgets it
        "getTransferCost" => TimeSpan.FromHours(1),     // the price of one move: asked, then asked again on Yes
        "getMetar" => TimeSpan.FromMinutes(10),
        "getAirportPackageSummary" => TimeSpan.FromMinutes(15),   // other pilots take packages
        "getAircraftPackages" => TimeSpan.FromHours(1),           // loading and the filed report forget it
        _ => null,   // pilotLogin, bookFlight, cancelFlight, transferPilot, getBookable*
    };

    /// <summary>
    /// How long an answer is trusted while the airline's flights are WATCHED (<see cref="WatchedSince"/>): the fleet
    /// and the airline's log change only when a flight starts or ends, which FS Airlines' public Flight Monitor shows
    /// for free, and the service forgets them the moment it does. So while the watch has been running since the
    /// answer came in, the answer is current, and the time limit is only a backstop. Null: not watched.
    /// </summary>
    public static TimeSpan? WatchedTtl(string function, IDictionary<string, string> args) =>
        function switch
        {
            // an admin can still move or ground an aircraft without a flight: a backstop of a couple of hours
            "getAircraftList" => TimeSpan.FromHours(2),
            "getFlightReports" when !args.ContainsKey("pilot_id") => TimeSpan.FromHours(6),
            _ => null,
        };

    /// <summary>Since when the airline's flights have been watched without a break (the Flight Monitor read
    /// successfully every few minutes); null when they are not. An answer from before then is not covered: a
    /// flight may have ended unseen while the app was closed or the website did not answer.</summary>
    public Func<DateTime?>? WatchedSince { get; set; }

    /// <summary>The trust time for this exact call: a pilot's OWN flight history changes only when they file a
    /// flight, and the filed flight is added to it (FsaApiClient.MergeNewPilotFlights), so it is kept a day.</summary>
    public static TimeSpan? Ttl(string function, IDictionary<string, string> args) =>
        function == "getFlightReports" && args.ContainsKey("pilot_id") ? TimeSpan.FromHours(24) : Ttl(function);

    /// <summary>Within the returned scope, reads skip kept answers older than <see cref="FreshEnough"/>.</summary>
    public static IDisposable Fresh()
    {
        bool before = FreshScope.Value;
        FreshScope.Value = true;
        return new Restore(() => FreshScope.Value = before);
    }

    /// <summary>Inside a <see cref="Fresh"/> scope, a kept answer is fine after all (another source confirmed it).</summary>
    public static IDisposable Kept()
    {
        bool before = FreshScope.Value;
        FreshScope.Value = false;
        return new Restore(() => FreshScope.Value = before);
    }

    /// <summary>True inside a <see cref="Fresh"/> scope (the pilot pressed F5 or Refresh).</summary>
    public static bool IsFresh => FreshScope.Value;

    private sealed class Restore(Action undo) : IDisposable { public void Dispose() => undo(); }

    public bool IsBlocked => _now() < _blockedUntil;

    /// <summary>What is kept for this call, however old, without asking FS Airlines; null when nothing is.</summary>
    public string? Peek(string function, IDictionary<string, string> args)
    {
        lock (_lock) return Get(Key(function, args))?.DataJson;
    }
    public DateTime BlockedUntil => _blockedUntil;

    /// <summary>Whether a call would be answered from what is kept, without asking FS Airlines.</summary>
    public bool IsCurrent(string function, IDictionary<string, string> args)
    {
        var ttl = Ttl(function, args);
        if (ttl == null) return false;
        int count = args.TryGetValue("count", out var c) && int.TryParse(c, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : -1;
        lock (_lock)
        {
            var e = Get(Key(function, args));
            if (e == null || !Covers(e, count)) return false;
            var keep = ttl.Value;
            if (WatchedTtl(function, args) is TimeSpan watched && WatchedSince?.Invoke() is DateTime since && e.At >= since) keep = watched;
            return _now() - e.At < (FreshScope.Value ? FreshEnough : keep);
        }
    }

    /// <summary>The kept answer for this call is confirmed current by another source (the website shows nothing
    /// newer): it counts as just answered. Nothing happens when nothing is kept.</summary>
    public void Confirm(string function, IDictionary<string, string> args)
    {
        lock (_lock)
        {
            string key = Key(function, args);
            if (Get(key) is { } e) Put(key, e with { At = _now() });
        }
    }

    /// <summary>When the kept answer for this call came from FS Airlines (UTC); null when nothing is kept.</summary>
    public DateTime? KeptAt(string function, IDictionary<string, string> args)
    {
        lock (_lock) return Get(Key(function, args))?.At;
    }

    public async Task<Answer> CallAsync(string function, IDictionary<string, string> args)
    {
        Answered++;
        var ttl = Ttl(function, args);
        if (ttl == null) return await SendAsync(function, args);   // never kept, never held back
        int count = args.TryGetValue("count", out var c) && int.TryParse(c, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : -1;
        string key = Key(function, args);
        bool fresh = FreshScope.Value;
        Task<Answer>? shared = null;
        lock (_lock)
        {
            ForgetDeferredLocked();
            var e = Get(key);
            if (e != null && Covers(e, count))
            {
                var age = _now() - e.At;
                var keep = ttl.Value;
                if (WatchedTtl(function, args) is TimeSpan watched && WatchedSince?.Invoke() is DateTime since && e.At >= since) keep = watched;
                if (age < (fresh ? FreshEnough : keep)) return Slice(e, count);
                if (IsBlocked) return Slice(e, count);   // refused for now: what was kept, however old
            }
            else if (IsBlocked) return new Answer("DEVELOPER RATE LIMIT EXCEEDED", null, null);
            // no answer a moment ago: not asked again yet; what is kept, however old, else that failure
            if (_backOff.TryGetValue(key, out var b))
            {
                if (_now() < b.until) return e != null ? Slice(e, count) : b.failure;
                _backOff.Remove(key);
            }
            if (_inFlight.TryGetValue(key, out var f) && (count < 0 || f.count < 0 || f.count >= count)) shared = f.task;
            else
            {
                // (a larger request replaces a smaller one still on its way: each removes only its own registration)
                var token = new object();
                shared = FetchAsync(function, args, key, count, token);
                _inFlight[key] = (count, shared, token);
            }
        }
        var a = await shared.ConfigureAwait(false);
        if (count < 0 || a.DataJson == null) return a;
        lock (_lock) { var e = Get(key); return e != null && Covers(e, count) && a.Status == e.Status ? Slice(e, count) : a; }
    }

    private async Task<Answer> FetchAsync(string function, IDictionary<string, string> args, string key, int count, object token)
    {
        // never finish inside the caller's lock: the request is registered as in flight only after this returns
        await Task.Yield();
        try
        {
            int generation;
            lock (_lock) generation = _generation.GetValueOrDefault(function);
            var a = await SendAsync(function, args).ConfigureAwait(false);
            lock (_lock)
            {
                // (not kept when the function was forgotten while this was on its way: it describes the time before)
                if (a.Error == null && a.Status is "SUCCESS" or "NOT FOUND")
                {
                    _backOff.Remove(key);
                    if (_generation.GetValueOrDefault(function) == generation)
                        Put(key, new Entry(a.Status, a.DataJson ?? "null", count, _now()));
                }
                else if (IsRateLimit(a.Status))
                {
                    if (Get(key) is { } old) return Slice(old, count);
                }
                else if (a.Error != null)
                {
                    // no answer (HTTP error, timeout, no connection): what was kept, however old, and a pause
                    // before this call is sent again
                    _backOff[key] = (_now() + BackOffFor, a);
                    if (Get(key) is { } old) return Slice(old, count);
                }
            }
            return a;
        }
        finally
        {
            lock (_lock)
                if (_inFlight.TryGetValue(key, out var mine) && ReferenceEquals(mine.token, token)) _inFlight.Remove(key);
        }
    }

    private async Task<Answer> SendAsync(string function, IDictionary<string, string> args)
    {
        NetworkCalls++;
        var a = await _send(function, args).ConfigureAwait(false);
        if (IsRateLimit(a.Status))
        {
            bool first;
            lock (_lock) { first = !IsBlocked; _blockedUntil = _now() + BlockFor; SaveBlock(); }
            if (first) Blocked?.Invoke(_blockedUntil);
        }
        return a;
    }

    public static bool IsRateLimit(string status) => status.Contains("LIMIT", StringComparison.OrdinalIgnoreCase);

    /// <summary>Forgets kept answers of these functions (the pilot booked, cancelled, moved, flew, filed a report).</summary>
    public void Forget(params string[] functions)
    {
        lock (_lock)
        {
            foreach (var f in functions) _generation[f] = _generation.GetValueOrDefault(f) + 1;
            // refused for now: the kept answer is all there is to show until the block lifts, so it is forgotten
            // then, not now (deleting it left the Fleet and Airline tabs with only "rate limit exceeded")
            if (IsBlocked) foreach (var f in functions) _forgetLater.Add(f);
            else ForgetLocked(functions);
        }
        Forgotten?.Invoke(functions);
    }

    /// <summary>Bumped by every forget of a function: an answer asked for before the forget is not kept after it
    /// (a booking read still on its way when the booking was made would otherwise be stored as current).</summary>
    private readonly Dictionary<string, int> _generation = new();
    private readonly HashSet<string> _forgetLater = new();
    private readonly List<string> _forgetKeysLater = new();

    private void ForgetLocked(IEnumerable<string> functions)
    {
        var fs = functions.ToList();
        foreach (var k in _kept.Keys.Where(k => fs.Contains(k.Split('|')[0])).ToList()) _kept.Remove(k);
        if (_folder != null && Directory.Exists(_folder))
            foreach (var f in fs)
                foreach (var file in Directory.EnumerateFiles(_folder, FileStem(f) + "*.json"))
                    try { File.Delete(file); } catch (IOException) { }
    }

    private void ForgetKeyLocked(string key)
    {
        _kept.Remove(key);
        if (_folder != null) try { File.Delete(PathFor(key)); } catch (IOException) { }
    }

    /// <summary>The block has lifted: what was to be forgotten while it lasted is forgotten now.</summary>
    private void ForgetDeferredLocked()
    {
        if (IsBlocked || (_forgetLater.Count == 0 && _forgetKeysLater.Count == 0)) return;
        ForgetLocked(_forgetLater);
        foreach (var k in _forgetKeysLater) ForgetKeyLocked(k);
        _forgetLater.Clear();
        _forgetKeysLater.Clear();
    }

    /// <summary>Forgets one call's kept answer (one list, not every list of that function).</summary>
    public void ForgetKey(string function, IDictionary<string, string> args)
    {
        string key = Key(function, args);
        lock (_lock)
        {
            _generation[function] = _generation.GetValueOrDefault(function) + 1;
            if (IsBlocked) _forgetKeysLater.Add(key);
            else ForgetKeyLocked(key);
        }
        Forgotten?.Invoke(new[] { function });
    }

    /// <summary>
    /// Marks one call's kept answer as due to be read again WITHOUT throwing it away. The next call for it reads FS
    /// Airlines exactly as after <see cref="ForgetKey"/> — unless the caller has a free way to prove the kept answer
    /// still current (the airline log's website check, which needs the kept list to compare with: forgetting the list
    /// made that check impossible, so every flight leaving the map cost two reads, report or no report).
    /// </summary>
    public void ExpireKey(string function, IDictionary<string, string> args)
    {
        string key = Key(function, args);
        lock (_lock)
        {
            _generation[function] = _generation.GetValueOrDefault(function) + 1;
            if (Get(key) is { } e) Put(key, e with { At = DateTime.MinValue });
        }
        Forgotten?.Invoke(new[] { function });
    }

    /// <summary>Replaces one call's kept answer with what the caller knows to be current (a filed flight added to
    /// the pilot's history), as if FS Airlines had just answered it.</summary>
    public void ReplaceKept(string function, IDictionary<string, string> args, string dataJson, int count)
    {
        lock (_lock) Put(Key(function, args), new Entry("SUCCESS", dataJson, count, _now()));
    }

    /// <summary>Forgets everything (a different airline or key).</summary>
    public void ForgetAll()
    {
        lock (_lock)
        {
            _kept.Clear();
            _backOff.Clear();
            if (_folder != null && Directory.Exists(_folder))
                foreach (var file in Directory.EnumerateFiles(_folder, "*.json"))
                    try { File.Delete(file); } catch (IOException) { }
        }
        Forgotten?.Invoke(null);
    }

    // ---------------- keeping ----------------

    internal static string Key(string function, IDictionary<string, string> args) =>
        function + "|" + string.Join("&", args.Where(kv => kv.Key != "count").OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value));

    private static bool Covers(Entry e, int count) => count < 0 || e.Count < 0 || e.Count >= count || e.Status == "NOT FOUND" || Rows(e) < e.Count;

    private static int Rows(Entry e)
    {
        try { using var d = JsonDocument.Parse(e.DataJson); return d.RootElement.ValueKind == JsonValueKind.Array ? d.RootElement.GetArrayLength() : 1; }
        catch (JsonException) { return 0; }
    }

    /// <summary>The newest <paramref name="count"/> rows of a kept list (FS Airlines lists newest first).</summary>
    private static Answer Slice(Entry e, int count)
    {
        if (count < 0 || e.Count == count) return new Answer(e.Status, e.DataJson, null);
        using var d = JsonDocument.Parse(e.DataJson);
        if (d.RootElement.ValueKind != JsonValueKind.Array || d.RootElement.GetArrayLength() <= count) return new Answer(e.Status, e.DataJson, null);
        return new Answer(e.Status, JsonSerializer.Serialize(d.RootElement.EnumerateArray().Take(count)), null);
    }

    private Entry? Get(string key)
    {
        if (_kept.TryGetValue(key, out var e)) return e;
        if (_folder == null) return null;
        string path = PathFor(key);
        try
        {
            if (!File.Exists(path)) return null;
            using var d = JsonDocument.Parse(File.ReadAllText(path));
            var r = d.RootElement;
            if (r.GetProperty("key").GetString() != key) return null;
            e = new Entry(r.GetProperty("status").GetString() ?? "", r.GetProperty("data").GetRawText(), r.GetProperty("count").GetInt32(),
                DateTime.Parse(r.GetProperty("at").GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
            _kept[key] = e;
            return e;
        }
        catch (Exception ex) when (ex is IOException or JsonException or KeyNotFoundException or FormatException or InvalidOperationException) { return null; }
    }

    private void Put(string key, Entry e)
    {
        _kept[key] = e;
        if (_folder == null) return;
        try
        {
            Directory.CreateDirectory(_folder);
            string json = $"{{\"key\":{JsonSerializer.Serialize(key)},\"status\":{JsonSerializer.Serialize(e.Status)},\"count\":{e.Count}," +
                          $"\"at\":\"{e.At.ToString("O", CultureInfo.InvariantCulture)}\",\"data\":{e.DataJson}}}";
            string path = PathFor(key), tmp = path + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, path, overwrite: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string FileStem(string function) => function + "_";

    private string PathFor(string key)
    {
        string function = key.Split('|')[0];
        uint h = 2166136261;
        foreach (char ch in key) h = (h ^ ch) * 16777619;
        return Path.Combine(_folder!, FileStem(function) + h.ToString("x8", CultureInfo.InvariantCulture) + ".json");
    }

    private string BlockFile => Path.Combine(_folder!, "blocked.txt");

    private void LoadBlock()
    {
        try
        {
            if (File.Exists(BlockFile) && DateTime.TryParse(File.ReadAllText(BlockFile).Trim(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t))
                _blockedUntil = t;
        }
        catch (IOException) { }
    }

    private void SaveBlock()
    {
        if (_folder == null) return;
        try { Directory.CreateDirectory(_folder); File.WriteAllText(BlockFile, _blockedUntil.ToString("O", CultureInfo.InvariantCulture)); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
