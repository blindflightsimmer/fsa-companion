using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>
/// When the FS Airlines client's log goes quiet in the middle of a flight. In flight the client writes several lines
/// a second (its cheat checks run once a second), so a silence of <see cref="SilenceSeconds"/> means the whole client
/// has stopped — the freezes of 2 to 28 minutes that lost Gus's and Marshall's flights (2026-11-29), during which the
/// sim flew on and nothing at all was written. Pure: it only decides WHEN something is worth recording.
/// </summary>
public sealed class FsaStallDetector
{
    public const int SilenceSeconds = 15;
    public const int RepeatSeconds = 60;

    public enum Kind { Started, Continuing, Ended }

    public readonly record struct Event(Kind Kind, DateTime SinceUtc, int Seconds);

    private DateTime? _lastLineUtc;
    private DateTime? _stallSinceUtc;
    private DateTime _lastReportUtc;

    public bool Stalled => _stallSinceUtc != null;

    /// <summary>When the client's last line was written, while it is silent; null while it is writing.</summary>
    public DateTime? StalledSinceUtc => _stallSinceUtc;

    /// <summary>One look, once a second. <paramref name="gotLines"/>: the client wrote something since the last look.</summary>
    public Event? Step(DateTime nowUtc, bool flightActive, bool gotLines)
    {
        if (gotLines)
        {
            _lastLineUtc = nowUtc;
            if (_stallSinceUtc is { } since)
            {
                _stallSinceUtc = null;
                return new Event(Kind.Ended, since, (int)Math.Round((nowUtc - since).TotalSeconds));
            }
            return null;
        }
        if (!flightActive || _lastLineUtc == null)
        {
            // not flying (the idle client writes a line every 5 minutes), or nothing seen yet to measure from
            if (!flightActive) { _stallSinceUtc = null; _lastLineUtc = null; }
            return null;
        }
        var quiet = nowUtc - _lastLineUtc.Value;
        if (_stallSinceUtc == null)
        {
            if (quiet.TotalSeconds < SilenceSeconds) return null;
            _stallSinceUtc = _lastLineUtc;
            _lastReportUtc = nowUtc;
            return new Event(Kind.Started, _lastLineUtc.Value, (int)Math.Round(quiet.TotalSeconds));
        }
        if ((nowUtc - _lastReportUtc).TotalSeconds < RepeatSeconds) return null;
        _lastReportUtc = nowUtc;
        return new Event(Kind.Continuing, _stallSinceUtc.Value, (int)Math.Round(quiet.TotalSeconds));
    }

    public void Reset() { _lastLineUtc = null; _stallSinceUtc = null; }
}

/// <summary>
/// Records what the client and the network are doing while it is frozen, so the next freeze says WHY:
/// whether its window still answers (Windows' own "not responding" test), whether it is using CPU (spinning) or
/// waiting, which connections it has open (one to FS Airlines left open the whole time points at a stuck upload),
/// whether the FS Airlines website answers FSA Companion meanwhile, and whether the sim is still sending FSA
/// Companion its data. Log only: nothing is spoken (the catch-up is, by the log parser), nothing touches the client.
/// Everything here reads; nothing can make the client wait.
/// </summary>
public sealed class FsaHangWatch
{
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool sort, int af, int tableClass, uint reserved);

    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
    [DllImport("user32.dll")] private static extern bool GetUpdateRect(IntPtr h, IntPtr rect, bool erase);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
    private delegate bool EnumProc(IntPtr h, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int InternalGetWindowText(IntPtr h, System.Text.StringBuilder s, int n);

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public int Size, Flags;
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int L, T, R, B;
    }

    private const int AF_INET = 2, AF_INET6 = 23, TCP_TABLE_OWNER_PID_ALL = 5;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private const string Website = "https://www.fsairlines.net/";

    private readonly FsaStallDetector _detector = new();
    private TimeSpan? _cpuAtStart;
    private int _unresponsiveSeconds, _stallLooks;
    private HashSet<IPAddress>? _fsaAddresses;
    private volatile bool _probing;

    /// <summary>Once a second from the client loop (UI thread). The heavy reads run on a worker.</summary>
    public void Step(IntPtr client, bool flightActive, bool gotLines, Func<double?> simDataAgeSeconds)
    {
        var e = _detector.Step(DateTime.UtcNow, flightActive, gotLines);
        if (_detector.Stalled)
        {
            _stallLooks++;
            if (client != IntPtr.Zero && IsHungAppWindow(client)) _unresponsiveSeconds++;
        }
        if (e is not { } ev) return;
        double? simAge = simDataAgeSeconds();
        if (ev.Kind == FsaStallDetector.Kind.Ended)
        {
            var cpu = CpuOf(client);
            string used = cpu is { } c && _cpuAtStart is { } s ? $"{(c - s).TotalSeconds:0.0} s" : "unknown";
            Log.Warn("hang", $"FS Airlines client writing again after {ev.Seconds} s silent (since {Local(ev.SinceUtc)}); " +
                             $"window not responding for {_unresponsiveSeconds} of {_stallLooks} looks; CPU used while silent {used}");
            _cpuAtStart = null;
            _unresponsiveSeconds = _stallLooks = 0;
            return;
        }
        if (ev.Kind == FsaStallDetector.Kind.Started)
        {
            _cpuAtStart = CpuOf(client);
            _unresponsiveSeconds = 0;
            _stallLooks = 1;
            if (client != IntPtr.Zero && IsHungAppWindow(client)) _unresponsiveSeconds = 1;
        }
        if (_probing) return;   // the last website check is still out (it can take up to 15 s)
        _probing = true;
        IntPtr window = client;
        _ = Task.Run(async () =>
        {
            try { await ReportAsync(ev, window, simAge); }
            catch (Exception ex) { Log.Debug("hang", $"report: {ex.Message}"); }
            finally { _probing = false; }
        });
    }

    /// <summary>When the client went silent in flight, or null while it is writing (see <see cref="FsaStallDetector"/>).</summary>
    public DateTime? StalledSinceUtc => _detector.StalledSinceUtc;

    public void Reset()
    {
        _detector.Reset();
        _cpuAtStart = null;
        _unresponsiveSeconds = _stallLooks = 0;
    }

    private async Task ReportAsync(FsaStallDetector.Event ev, IntPtr client, double? simAge)
    {
        using var proc = ProcessOf(client);
        string responding = client == IntPtr.Zero ? "no window" : IsHungAppWindow(client) ? "NOT responding" : "responding";
        string cpu = proc != null && Cpu(proc) is { } now
            ? (_cpuAtStart is { } s ? $"{(now - s).TotalSeconds:0.0} s used since silent" : $"{now.TotalSeconds:0.0} s total")
            : "unknown";
        string threads = proc != null ? ThreadSummary(proc) : "unknown";
        string conns = proc != null ? await ConnectionsAsync(proc.Id) : "unknown";
        string sim = simAge is { } a ? (a < 5 ? $"arriving ({a:0.0} s old)" : $"STOPPED {a:0} s ago") : "not connected";
        string ui = client != IntPtr.Zero ? UiThread(client, proc) : "unknown";
        string others = proc != null ? OtherWindows(proc.Id, client) : "unknown";
        string readers = proc != null ? ScreenReaderModules(proc) : "unknown";
        string capture = FsaClientWindow.LastCaptureStartUtc == default ? "none yet"
            : FsaClientWindow.CaptureInProgress ? $"STILL WAITING, begun {Local(FsaClientWindow.LastCaptureStartUtc)}"
            : $"last begun {Local(FsaClientWindow.LastCaptureStartUtc)}, took {FsaClientWindow.LastCaptureMs} ms";
        string web = await ProbeWebsiteAsync();
        string what = ev.Kind == FsaStallDetector.Kind.Started ? "silent" : "still silent";
        // where its threads wait: at the start, and a minute in (with a minidump) — the one thing the lines above
        // cannot say, and what decides what holds it (Andreas 2026-11-30: idle, responding, no connection, 30 min)
        bool firstMinute = ev.Kind == FsaStallDetector.Kind.Continuing && ev.Seconds < FsaStallDetector.SilenceSeconds + 2 * FsaStallDetector.RepeatSeconds;
        string stacks = proc != null && (ev.Kind == FsaStallDetector.Kind.Started || firstMinute) ? "; " + FsaClientStacks.Describe(proc) : "";
        string dump = proc != null && firstMinute ? "; " + FsaClientStacks.Dump(proc) : "";
        Log.Warn("hang", $"FS Airlines client {what} for {ev.Seconds} s (since {Local(ev.SinceUtc)}). Window {responding}; " +
                         $"CPU {cpu}; threads {threads}; window thread {ui}; its other windows {others}; screen reader parts inside it {readers}; " +
                         $"FSA Companion's capture of its window {capture}; connections {conns}; FSA Companion's sim data {sim}; FS Airlines website {web}{stacks}{dump}");
    }

    /// <summary>The thread that owns the window: what it waits on, whether it sits in a menu or a move/size loop
    /// (both stop an idle loop), and whether the window has a repaint outstanding (a repaint that never completes
    /// starves the window's timers, which run only when nothing else is waiting).</summary>
    private static string UiThread(IntPtr client, Process? proc)
    {
        uint tid = GetWindowThreadProcessId(client, out _);
        var parts = new List<string>();
        try
        {
            proc?.Refresh();
            var t = proc?.Threads.Cast<ProcessThread>().FirstOrDefault(x => x.Id == (int)tid);
            if (t != null)
            {
                parts.Add(t.ThreadState == System.Diagnostics.ThreadState.Wait ? $"wait {t.WaitReason}" : t.ThreadState.ToString());
                parts.Add($"{t.TotalProcessorTime.TotalSeconds:0.0} s CPU in all");
            }
        }
        catch (Exception) { }
        var gi = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
        if (GetGUIThreadInfo(tid, ref gi))
        {
            var modes = new List<string>();
            if ((gi.Flags & 0x4) != 0) modes.Add("in a menu");
            if ((gi.Flags & 0x8) != 0) modes.Add("being moved or sized");
            if ((gi.Flags & 0x10) != 0) modes.Add("popup menu open");
            if ((gi.Flags & 0x20) != 0) modes.Add("system menu open");
            parts.Add(modes.Count == 0 ? "no menu or move loop" : string.Join(", ", modes));
            if (gi.Capture != IntPtr.Zero) parts.Add("mouse captured");
        }
        parts.Add(GetUpdateRect(client, IntPtr.Zero, false) ? "REPAINT OUTSTANDING" : "nothing to repaint");
        return string.Join(", ", parts);
    }

    /// <summary>Any other visible window the client has up (a message box nobody can see would hold it).</summary>
    private static string OtherWindows(int pid, IntPtr main)
    {
        var found = new List<string>();
        EnumWindows((h, _) =>
        {
            if (h == main || !IsWindowVisible(h)) return true;
            if (GetWindowThreadProcessId(h, out uint owner) == 0 || owner != pid) return true;
            var cls = new System.Text.StringBuilder(64);
            var title = new System.Text.StringBuilder(128);
            GetClassName(h, cls, 64);
            InternalGetWindowText(h, title, 128);   // read from the window manager: never waits on the client
            found.Add($"{cls} \"{title}\"");
            return true;
        }, IntPtr.Zero);
        return found.Count == 0 ? "none" : string.Join("; ", found);
    }

    /// <summary>Screen reader code loaded inside the client (NVDA, JAWS and others put a part of themselves in every
    /// program to follow what it draws; if the screen reader stalls, a program can stall with it).</summary>
    private static string ScreenReaderModules(Process p)
    {
        try
        {
            var names = p.Modules.Cast<ProcessModule>().Select(m => m.ModuleName)
                .Where(n => n.Contains("nvda", StringComparison.OrdinalIgnoreCase) || n.StartsWith("jhook", StringComparison.OrdinalIgnoreCase)
                    || n.StartsWith("jfw", StringComparison.OrdinalIgnoreCase) || n.StartsWith("fsdom", StringComparison.OrdinalIgnoreCase)
                    || n.Contains("freedom", StringComparison.OrdinalIgnoreCase) || n.Contains("supernova", StringComparison.OrdinalIgnoreCase)
                    || n.Contains("dolphin", StringComparison.OrdinalIgnoreCase) || n.Contains("zoomtext", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return names.Count == 0 ? "none seen" : string.Join(", ", names);
        }
        catch (Exception ex) { return $"could not list ({ex.GetType().Name})"; }
    }

    private static string Local(DateTime utc) => utc.ToLocalTime().ToString("HH:mm:ss");

    private static Process? ProcessOf(IntPtr window)
    {
        try
        {
            if (window != IntPtr.Zero && GetWindowThreadProcessId(window, out uint pid) != 0 && pid != 0)
                return Process.GetProcessById((int)pid);
            return Process.GetProcessesByName(FsaClientWindow.ProcessName).FirstOrDefault();
        }
        catch (ArgumentException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    private static TimeSpan? CpuOf(IntPtr window)
    {
        using var p = ProcessOf(window);
        return p == null ? null : Cpu(p);
    }

    private static TimeSpan? Cpu(Process p)
    {
        try { p.Refresh(); return p.TotalProcessorTime; }
        catch (Exception) { return null; }
    }

    /// <summary>How many threads, and what the waiting ones wait for ("UserRequest" covers network and pipes; a thread
    /// stuck on disk shows "PageIn"/"Executive"; "Running" means it is busy).</summary>
    private static string ThreadSummary(Process p)
    {
        try
        {
            p.Refresh();
            var groups = new SortedDictionary<string, int>();
            foreach (ProcessThread t in p.Threads)
            {
                string k;
                try { k = t.ThreadState == System.Diagnostics.ThreadState.Wait ? $"wait {t.WaitReason}" : t.ThreadState.ToString(); }
                catch (Exception) { k = "unknown"; }
                groups[k] = groups.GetValueOrDefault(k) + 1;
            }
            return $"{p.Threads.Count} (" + string.Join(", ", groups.Select(g => $"{g.Value} {g.Key}")) + ")";
        }
        catch (Exception) { return "unknown"; }
    }

    private async Task<string> ConnectionsAsync(int pid)
    {
        if (_fsaAddresses == null)
        {
            try { _fsaAddresses = (await Dns.GetHostAddressesAsync("www.fsairlines.net")).ToHashSet(); }
            catch (SocketException) { }
        }
        var rows = TcpRows(pid, AF_INET).Concat(TcpRows(pid, AF_INET6))
            .Where(r => !IPAddress.IsLoopback(r.Remote) && !r.Remote.Equals(IPAddress.Any) && !r.Remote.Equals(IPAddress.IPv6Any))
            .Select(r => $"{r.Remote}:{r.Port} {r.State}{(_fsaAddresses?.Contains(r.Remote) == true ? " (FS Airlines)" : "")}")
            .ToList();
        return rows.Count == 0 ? "none open" : string.Join("; ", rows);
    }

    private readonly record struct TcpRow(IPAddress Remote, int Port, string State);

    private static readonly string[] States =
        { "", "CLOSED", "LISTEN", "SYN_SENT", "SYN_RCVD", "ESTABLISHED", "FIN_WAIT1", "FIN_WAIT2", "CLOSE_WAIT", "CLOSING", "LAST_ACK", "TIME_WAIT", "DELETE_TCB" };

    /// <summary>The process's TCP connections, from the system table (no access to the process needed).</summary>
    private static List<TcpRow> TcpRows(int pid, int af)
    {
        var list = new List<TcpRow>();
        int size = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref size, false, af, TCP_TABLE_OWNER_PID_ALL, 0);
        if (size <= 0) return list;
        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buf, ref size, false, af, TCP_TABLE_OWNER_PID_ALL, 0) != 0) return list;
            int count = Marshal.ReadInt32(buf);
            int rowSize = af == AF_INET ? 24 : 56;
            for (int i = 0; i < count; i++)
            {
                IntPtr row = buf + 4 + i * rowSize;
                int state, owner, port;
                IPAddress remote;
                if (af == AF_INET)
                {
                    // MIB_TCPROW_OWNER_PID: state, localAddr, localPort, remoteAddr, remotePort, pid
                    state = Marshal.ReadInt32(row, 0);
                    remote = new IPAddress((uint)Marshal.ReadInt32(row, 12));
                    port = PortOf(Marshal.ReadInt32(row, 16));
                    owner = Marshal.ReadInt32(row, 20);
                }
                else
                {
                    // MIB_TCP6ROW_OWNER_PID: localAddr[16], localScope, localPort, remoteAddr[16], remoteScope, remotePort, state, pid
                    var bytes = new byte[16];
                    Marshal.Copy(row + 24, bytes, 0, 16);
                    remote = new IPAddress(bytes);
                    port = PortOf(Marshal.ReadInt32(row, 44));
                    state = Marshal.ReadInt32(row, 48);
                    owner = Marshal.ReadInt32(row, 52);
                }
                if (owner != pid) continue;
                list.Add(new TcpRow(remote, port, state >= 0 && state < States.Length ? States[state] : state.ToString()));
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
        return list;
    }

    private static int PortOf(int raw) => ((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF);   // network byte order, low 16 bits

    /// <summary>A plain page fetch on a fresh connection (no API call, so nothing counts against the key).</summary>
    private static async Task<string> ProbeWebsiteAsync()
    {
        var sw = Stopwatch.StartNew();
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, Website);
            req.Headers.ConnectionClose = true;
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
            return $"answered {(int)resp.StatusCode} in {sw.ElapsedMilliseconds} ms";
        }
        catch (TaskCanceledException) { return $"no answer in {sw.Elapsed.TotalSeconds:0} s"; }
        catch (HttpRequestException ex) { return $"failed after {sw.ElapsedMilliseconds} ms ({ex.Message})"; }
    }
}
