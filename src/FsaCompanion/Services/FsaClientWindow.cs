using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

public enum FsaControlKind { Button, CheckBox, ComboBox, Edit, Other }

/// <summary>One live control of the FSAirlines client window.</summary>
public sealed record FsaControl(int Id, FsaControlKind Kind, string Text, Rectangle Bounds, bool Enabled,
    bool Checked, bool Password, IReadOnlyList<string> Items, int SelectedIndex);

/// <summary>
/// The FSAirlines client (v2.6.2) window, from outside: a 600x380 native MFC window whose children are real Win32
/// controls (owner-drawn Buttons, check boxes, ComboBoxes, Edits) while every label and value is PAINTED. Controls are
/// read and driven with plain window messages (BM_CLICK, WM_GETTEXT/WM_SETTEXT, CB_SETCURSEL + CBN_SELCHANGE) — no
/// focus change, no injection, nothing written to the program. Coordinates are relative to the window's top-left,
/// which is also the origin of <see cref="Capture"/>.
/// </summary>
public static class FsaClientWindow
{
    public const string ProcessName = "FSAirlines";

    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr lParam);
    private delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("user32.dll")] private static extern int GetDlgCtrlID(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr GetDlgItem(IntPtr h, int id);
    [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
    // Every message to the client is either POSTED (presses: never wait — a press that opens the client's own
    // modal question would otherwise hold BA's thread until somebody answered it, freezing both programs, as it
    // did on Exit) or SENT WITH A TIMEOUT (reads: a busy or hung client costs at most TimeoutMs, never a freeze).
    private const uint SMTO_ABORTIFHUNG = 0x2, SMTO_ERRORONEXIT = 0x20, TimeoutMs = 250;
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")]
    private static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")]
    private static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, StringBuilder l, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")]
    private static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, string l, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, uint cmd);

    private static IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l) =>
        SendMessageTimeout(h, m, w, l, SMTO_ABORTIFHUNG | SMTO_ERRORONEXIT, TimeoutMs, out var r) == IntPtr.Zero ? IntPtr.Zero : r;
    private static IntPtr SendMessage(IntPtr h, uint m, IntPtr w, StringBuilder l) =>
        SendMessageTimeout(h, m, w, l, SMTO_ABORTIFHUNG | SMTO_ERRORONEXIT, TimeoutMs, out var r) == IntPtr.Zero ? IntPtr.Zero : r;
    private static IntPtr SendMessage(IntPtr h, uint m, IntPtr w, string l) =>
        SendMessageTimeout(h, m, w, l, SMTO_ABORTIFHUNG | SMTO_ERRORONEXIT, TimeoutMs, out var r) == IntPtr.Zero ? IntPtr.Zero : r;

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }

    private const uint WM_GETTEXT = 0x000D, WM_GETTEXTLENGTH = 0x000E, WM_SETTEXT = 0x000C, WM_COMMAND = 0x0111;
    private const uint BM_CLICK = 0x00F5, BM_GETCHECK = 0x00F0;
    private const uint CB_GETCOUNT = 0x0146, CB_GETCURSEL = 0x0147, CB_GETLBTEXT = 0x0148, CB_GETLBTEXTLEN = 0x0149, CB_SETCURSEL = 0x014E;
    private const int CBN_SELCHANGE = 1, EN_CHANGE = 0x0300, EN_KILLFOCUS = 0x0200;
    private const int BS_TYPEMASK = 0xF, BS_CHECKBOX = 2, BS_AUTOCHECKBOX = 3, ES_PASSWORD = 0x20;

    /// <summary>The client's main window, or zero when it is not running.</summary>
    public static IntPtr Find()
    {
        foreach (var p in Process.GetProcessesByName(ProcessName))
        {
            try { if (p.MainWindowHandle != IntPtr.Zero) return p.MainWindowHandle; }
            catch (InvalidOperationException) { }
            finally { p.Dispose(); }
        }
        return IntPtr.Zero;
    }

    public static bool IsRunning() => Find() != IntPtr.Zero;

    public static bool IsAlive(IntPtr h) => h != IntPtr.Zero && IsWindow(h);

    /// <summary>All child controls; <paramref name="visibleOnly"/> keeps only what the page is showing.</summary>
    public static List<FsaControl> Controls(IntPtr main, bool visibleOnly = true)
    {
        var list = new List<FsaControl>();
        if (!IsAlive(main)) return list;
        GetWindowRect(main, out var mr);
        EnumChildWindows(main, (h, _) =>
        {
            if (GetParent(h) != main) return true;
            if (visibleOnly && !IsWindowVisible(h)) return true;
            var cls = new StringBuilder(64);
            GetClassName(h, cls, 64);
            int style = GetWindowLong(h, -16);
            GetWindowRect(h, out var r);
            var bounds = new Rectangle(r.L - mr.L, r.T - mr.T, r.R - r.L, r.B - r.T);
            int id = GetDlgCtrlID(h);
            string c = cls.ToString();
            FsaControlKind kind = c switch
            {
                "Button" => (style & BS_TYPEMASK) is BS_CHECKBOX or BS_AUTOCHECKBOX ? FsaControlKind.CheckBox : FsaControlKind.Button,
                "ComboBox" => FsaControlKind.ComboBox,
                "Edit" => FsaControlKind.Edit,
                _ => FsaControlKind.Other,
            };
            bool password = kind == FsaControlKind.Edit && (style & ES_PASSWORD) != 0;
            var items = new List<string>();
            int sel = -1;
            if (kind == FsaControlKind.ComboBox)
            {
                int n = (int)SendMessage(h, CB_GETCOUNT, IntPtr.Zero, IntPtr.Zero);
                for (int i = 0; i < n && i < 100; i++)
                {
                    // CB_GETLBTEXT takes no buffer size: a length call that timed out (0) or failed (-1) must not size
                    // the buffer, or the text call that does get through writes past its end
                    int len = (int)SendMessage(h, CB_GETLBTEXTLEN, (IntPtr)i, IntPtr.Zero);
                    if (len <= 0 || len > 1024) { items.Add(""); continue; }
                    var sb = new StringBuilder(len + 16);
                    SendMessage(h, CB_GETLBTEXT, (IntPtr)i, sb);
                    items.Add(sb.ToString());
                }
                sel = (int)SendMessage(h, CB_GETCURSEL, IntPtr.Zero, IntPtr.Zero);
            }
            list.Add(new FsaControl(id, kind, password ? "" : Text(h), bounds, IsWindowEnabled(h),
                kind == FsaControlKind.CheckBox && (int)SendMessage(h, BM_GETCHECK, IntPtr.Zero, IntPtr.Zero) == 1,
                password, items, sel));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    private static string Text(IntPtr h)
    {
        int len = (int)SendMessage(h, WM_GETTEXTLENGTH, IntPtr.Zero, IntPtr.Zero);
        if (len <= 0) return "";
        var sb = new StringBuilder(len + 2);
        SendMessage(h, WM_GETTEXT, (IntPtr)(len + 1), sb);
        return sb.ToString();
    }

    /// <summary>
    /// Presses the visible button with this caption (posted, as a mouse click would be), found by its caption
    /// rather than its control id: the client's Exit has id 0, which other controls can share, and GetDlgItem then
    /// hands back whichever comes first. False when no such button is showing.
    /// </summary>
    public static bool ClickButtonByText(IntPtr main, string caption)
    {
        Driven?.Invoke();
        if (!IsAlive(main)) return false;
        IntPtr found = IntPtr.Zero;
        EnumChildWindows(main, (h, _) =>
        {
            if (GetParent(h) != main || !IsWindowVisible(h)) return true;
            var cls = new StringBuilder(64);
            GetClassName(h, cls, 64);
            if (cls.ToString() != "Button" || !Text(h).Replace("&", "").Trim().Equals(caption, StringComparison.OrdinalIgnoreCase)) return true;
            found = h;
            return false;
        }, IntPtr.Zero);
        return found != IntPtr.Zero && PostMessage(found, BM_CLICK, IntPtr.Zero, IntPtr.Zero);
    }

    [DllImport("user32.dll")] private static extern bool EnableWindow(IntPtr h, bool enable);

    /// <summary>
    /// Greys out (or restores) one of the client's own buttons, so it cannot be pressed in the client's window
    /// either: End flight while a flight must not be submitted, Continue Flight after such a flight was exited. The
    /// client redraws its pages, so the caller repeats this while it matters. True when the button is now as asked.
    /// </summary>
    public static bool SetEnabled(IntPtr main, int id, bool enabled)
    {
        if (!IsAlive(main)) return false;
        var h = GetDlgItem(main, id);
        if (h == IntPtr.Zero) return false;
        if (IsWindowEnabled(h) != enabled) EnableWindow(h, enabled);
        return IsWindowEnabled(h) == enabled;
    }

    /// <summary>A press, exactly as a mouse click on the button would make it (and a toggle on a check box).</summary>
    public static bool Click(IntPtr main, int id)
    {
        Driven?.Invoke();
        var h = GetDlgItem(main, id);
        if (h == IntPtr.Zero || !IsWindowVisible(h)) return false;
        return PostMessage(h, BM_CLICK, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>Types into an edit box: the text plus the change/leave notifications its owner listens for.</summary>
    public static bool SetText(IntPtr main, int id, string text)
    {
        Driven?.Invoke();
        var h = GetDlgItem(main, id);
        if (h == IntPtr.Zero) return false;
        SendMessage(h, WM_SETTEXT, IntPtr.Zero, text);
        PostMessage(main, WM_COMMAND, (IntPtr)((EN_CHANGE << 16) | (id & 0xFFFF)), h);
        PostMessage(main, WM_COMMAND, (IntPtr)((EN_KILLFOCUS << 16) | (id & 0xFFFF)), h);
        return true;
    }

    public static string GetText(IntPtr main, int id)
    {
        var h = GetDlgItem(main, id);
        return h == IntPtr.Zero ? "" : Text(h);
    }

    /// <summary>Picks a dropdown entry and tells the owner, as a real selection would.</summary>
    public static bool SelectIndex(IntPtr main, int id, int index)
    {
        Driven?.Invoke();
        var h = GetDlgItem(main, id);
        if (h == IntPtr.Zero) return false;
        SendMessage(h, CB_SETCURSEL, (IntPtr)index, IntPtr.Zero);
        PostMessage(main, WM_COMMAND, (IntPtr)((CBN_SELCHANGE << 16) | (id & 0xFFFF)), h);
        return true;
    }

    /// <summary>The window as drawn (PrintWindow renders it even when covered), 24-bit.</summary>
    public static Bitmap? Capture(IntPtr main)
    {
        if (!IsAlive(main) || !GetWindowRect(main, out var r)) return null;
        int w = r.R - r.L, h = r.B - r.T;
        if (w < 50 || h < 50) return null;
        var bmp = Render(main, w, h, 2);
        // A window hidden off the desktop can hand back one all-black frame right after it is moved (seen live,
        // 2026-11-28; every capture after it was whole). The classic PrintWindow draws it too: use it then.
        if (MostlyBlack(bmp)) { bmp.Dispose(); bmp = Render(main, w, h, 0); }
        return bmp;
    }

    /// <summary>Raised whenever FSA Companion presses, types or selects in the client: its page may change.</summary>
    public static Action? Driven;

    public static DateTime LastCaptureStartUtc { get; private set; }
    public static int LastCaptureMs { get; private set; }
    public static volatile bool CaptureInProgress;

    private static Bitmap Render(IntPtr main, int w, int h, uint flags)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(bmp);
        IntPtr dc = g.GetHdc();
        // when the last capture began and how long the client took to draw it: the freeze log says whether a
        // capture came just before the client went silent, or is still waiting on it
        LastCaptureStartUtc = DateTime.UtcNow;
        CaptureInProgress = true;
        try { PrintWindow(main, dc, flags); }
        finally
        {
            g.ReleaseHdc(dc);
            LastCaptureMs = (int)(DateTime.UtcNow - LastCaptureStartUtc).TotalMilliseconds;
            CaptureInProgress = false;
            // THIS is what stops the client's tracking: picturing its window (either kind of PrintWindow) can leave its
            // message loop waiting for a message that is no longer there (reproduced 2026-11-30: a hidden client with
            // nothing else touching it ran for ever, and stopped within 4 to 18 captures, every time, until one
            // message was posted). So every capture is followed at once by the wake-up, besides the timer's.
            KeepTracking(main);
        }
        return bmp;
    }

    /// <summary>At least 95 percent of a coarse sample is near-black (the client's own pages are mostly light).</summary>
    internal static bool MostlyBlack(Bitmap bmp)
    {
        int dark = 0, n = 0;
        for (int y = 0; y < bmp.Height; y += 9)
            for (int x = 0; x < bmp.Width; x += 9)
            {
                var c = bmp.GetPixel(x, y);
                n++;
                if (c.R + c.G + c.B < 60) dark++;
            }
        return n > 0 && dark * 100 >= n * 95;
    }

    // ---------------- the client's own message boxes ----------------

    // ---------------- hiding the client (off the screen, off the taskbar) ----------------

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int i);
    private const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000;
    private const int SW_HIDE = 0, SW_SHOWNORMAL = 1, SW_SHOWNOACTIVATE = 4, SW_RESTORE = 9;
    private const uint SWP_NOSIZE = 0x1, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;
    private const int SM_XVIRTUALSCREEN = 76, SM_YVIRTUALSCREEN = 77, SM_CXVIRTUALSCREEN = 78, SM_CYVIRTUALSCREEN = 79;

    /// <summary>Where a window was before it was hidden: position and extended style, to put back exactly.</summary>
    public readonly record struct Placement(int Left, int Top, int ExStyle);

    /// <summary>
    /// Hides the client without minimising it: moved off the left of the desktop and made a tool window, so it has
    /// no taskbar button and is not in Alt+Tab. It stays SHOWN and drawn, which is what everything here needs —
    /// a minimised window cannot be captured (PrintWindow draws nothing), and a hidden one has no visible controls
    /// and is no longer the process's main window. Returns where it was, or null when it could not be hidden.
    /// </summary>
    public static Placement? HideFromDesktop(IntPtr main)
    {
        // these calls wait on the client's own window thread: never made while it is not answering (its mid-flight
        // freezes), or FSA Companion's window would freeze with it
        if (IsHungAppWindow(main)) return null;
        if (!IsAlive(main) || !GetWindowRect(main, out var r)) return null;
        if (IsIconic(main)) { ShowWindow(main, SW_RESTORE); GetWindowRect(main, out r); }
        int ex = GetWindowLong(main, GWL_EXSTYLE);
        var was = new Placement(r.L, r.T, ex);
        int x = GetSystemMetrics(SM_XVIRTUALSCREEN) - (r.R - r.L) - 400;
        // the taskbar reads the style when a window is shown, so hide, restyle, move, show again (without activating)
        ShowWindow(main, SW_HIDE);
        SetWindowLong(main, GWL_EXSTYLE, (ex | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW);
        SetWindowPos(main, IntPtr.Zero, x, r.T, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        ShowWindow(main, SW_SHOWNOACTIVATE);
        return was;
    }

    /// <summary>Puts the client back on the desktop and taskbar: where it was when known and still on a screen,
    /// else at the top left of the desktop. <paramref name="activate"/> brings it to the front.</summary>
    public static void ShowOnDesktop(IntPtr main, Placement? was, bool activate)
    {
        if (IsHungAppWindow(main)) { Log.Warn("fsairlines", "client not answering: not moved back on screen"); return; }
        if (!IsAlive(main) || !GetWindowRect(main, out var r)) return;
        int ex = was?.ExStyle ?? (GetWindowLong(main, GWL_EXSTYLE) & ~WS_EX_TOOLWINDOW);
        int vx = GetSystemMetrics(SM_XVIRTUALSCREEN), vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int vw = GetSystemMetrics(SM_CXVIRTUALSCREEN), vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);
        bool onScreen = was is { } p && p.Left >= vx && p.Left < vx + vw - 50 && p.Top >= vy && p.Top < vy + vh - 50;
        int x = onScreen ? was!.Value.Left : vx + 100, y = onScreen ? was!.Value.Top : vy + 100;
        ShowWindow(main, SW_HIDE);
        SetWindowLong(main, GWL_EXSTYLE, ex);
        SetWindowPos(main, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        ShowWindow(main, activate ? SW_SHOWNORMAL : SW_SHOWNOACTIVATE);
        if (activate) SetForegroundWindow(main);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottlingState { public uint Version, ControlMask, StateMask; }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetProcessInformation(IntPtr process, int infoClass, ref PowerThrottlingState info, int size);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    private const uint PROCESS_SET_INFORMATION = 0x0200;
    private const int ProcessPowerThrottling = 4;
    private const uint THROTTLE_EXECUTION_SPEED = 0x1, THROTTLE_IGNORE_TIMER_RESOLUTION = 0x4;

    /// <summary>
    /// Tells Windows never to throttle the client (Windows 11's "efficiency mode" / EcoQoS, and its slower timers for
    /// programs it takes to be in the background): kept off the desktop behind a full-screen simulator, the client
    /// looks exactly like such a program, and it tracks the flight from a timer loop. Opting a process out is the
    /// documented way (SetProcessInformation, ProcessPowerThrottling, the controls set and the state clear). Harmless
    /// where Windows would not have throttled it. False when it could not be set (logged).
    /// </summary>
    public static bool KeepFromBeingThrottled(IntPtr main)
    {
        if (!IsAlive(main)) return false;
        GetWindowThreadProcessId(main, out uint pid);
        IntPtr h = OpenProcess(PROCESS_SET_INFORMATION, false, pid);
        if (h == IntPtr.Zero) { Log.Info("fsairlines", $"client power throttling: could not open the process ({Marshal.GetLastWin32Error()})"); return false; }
        try
        {
            var state = new PowerThrottlingState { Version = 1, ControlMask = THROTTLE_EXECUTION_SPEED | THROTTLE_IGNORE_TIMER_RESOLUTION, StateMask = 0 };
            bool ok = SetProcessInformation(h, ProcessPowerThrottling, ref state, Marshal.SizeOf<PowerThrottlingState>());
            Log.Info("fsairlines", ok ? "client kept from power throttling" : $"client power throttling: not set ({Marshal.GetLastWin32Error()})");
            return ok;
        }
        finally { CloseHandle(h); }
    }

    private const uint WM_NULL = 0x0000;

    /// <summary>
    /// Posts the client an empty message (WM_NULL, which every window ignores) so its tracking keeps running. The
    /// client tracks the flight from its WINDOW thread's message loop (FSAirlines.exe 2.6.2, 0x43d041): it asks
    /// PeekMessage whether a message is waiting, without removing it; if none is, it runs one tracking pass; if one
    /// is, it calls GetMessage to fetch it. When the message PeekMessage saw is gone by then (a repaint that was
    /// settled in between is the usual way), GetMessage WAITS for the next posted message, and nothing tracks until
    /// one comes. On screen, mouse moves and repaints end that wait within moments; kept off the desktop the window
    /// gets none, and the wait lasted 2 to 30 minutes (the "freezes": window answering, no CPU, tracking silent, the
    /// flight lost to the altitude jump on waking). A SENT message (every read FSA Companion makes) is answered
    /// inside that wait and does not end it; a POSTED one does. Never blocks, and is harmless when the loop is running.
    /// </summary>
    public static bool KeepTracking(IntPtr main) =>
        main != IntPtr.Zero && IsWindow(main) && PostMessage(main, WM_NULL, IntPtr.Zero, IntPtr.Zero);

    // ---- the wake-up runs on its own thread ----
    // FSA Companion's once-a-second look at the client runs on its window thread and waits for the client's answers;
    // a busy window (a list loading, a dialog opening, a slow read) would delay a wake-up posted from there. This
    // timer belongs to nobody's window: it posts whatever else FSA Companion is doing, so a wait in the client can
    // never last longer than WakeEveryMs.
    public const int WakeEveryMs = 250;
    private static IntPtr _wakeTarget;
    private static System.Threading.Timer? _wakeTimer;
    private static long _wakesPosted, _wakesFailed;
    private static DateTime _wakeFailureLoggedUtc;

    /// <summary>Wake-ups posted to the client and refused by Windows since FSA Companion started (for the freeze log).</summary>
    public static (long posted, long failed) WakeCounts => (Interlocked.Read(ref _wakesPosted), Interlocked.Read(ref _wakesFailed));

    /// <summary>Starts (or, with zero, stops) the wake-ups for this client window.</summary>
    public static void KeepTrackingContinuously(IntPtr main)
    {
        _wakeTarget = main;
        if (main == IntPtr.Zero) return;   // the timer stays; it has nothing to post to
        _wakeTimer ??= new System.Threading.Timer(_ =>
        {
            IntPtr target = _wakeTarget;
            if (target == IntPtr.Zero) return;
            if (!IsWindow(target)) return;   // closed: the 1 s look finds that out and clears the target
            if (PostMessage(target, WM_NULL, IntPtr.Zero, IntPtr.Zero))
            {
                // said once in the log, so a support log shows the wake-ups were reaching the client
                if (Interlocked.Increment(ref _wakesPosted) == 20) Log.Info("fsairlines", $"wake-ups reaching the client (every {WakeEveryMs} ms)");
                return;
            }
            int error = Marshal.GetLastWin32Error();
            Interlocked.Increment(ref _wakesFailed);
            if ((DateTime.UtcNow - _wakeFailureLoggedUtc).TotalSeconds < 60) return;
            _wakeFailureLoggedUtc = DateTime.UtcNow;
            Log.Warn("fsairlines", $"wake-up message to the client refused by Windows (error {error}); its tracking can stall");
        }, null, WakeEveryMs, WakeEveryMs);
    }

    /// <summary>
    /// The client is hidden off the desktop and FSA Companion is going away (closing mid-flight, or failing): put
    /// it back on the desktop without bringing it forward. Off the desktop it gets no window messages at all, and
    /// with nobody posting wake-ups its tracking can stall for as long as it stays there; on the desktop its own
    /// repaints keep it going, as they did before FSA Companion existed.
    /// </summary>
    public static void PutBackIfHidden()
    {
        try
        {
            IntPtr main = Find();
            if (main != IntPtr.Zero && IsOffDesktop(main)) { ShowOnDesktop(main, null, activate: false); Log.Info("fsairlines", "client put back on the desktop"); }
        }
        catch { /* leaving: nothing more can be done */ }
    }

    /// <summary>The window sits wholly off the desktop (hidden by FSA Companion, perhaps by a run that did not
    /// close cleanly).</summary>
    public static bool IsOffDesktop(IntPtr main)
    {
        if (!IsAlive(main) || !GetWindowRect(main, out var r) || IsIconic(main)) return false;
        int vx = GetSystemMetrics(SM_XVIRTUALSCREEN), vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int vw = GetSystemMetrics(SM_CXVIRTUALSCREEN), vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);
        return r.R <= vx || r.L >= vx + vw || r.B <= vy || r.T >= vy + vh;
    }

    /// <summary>A message box the client has open ("Abort flight?"): its text and its buttons.</summary>
    public sealed record FsaDialog(IntPtr Handle, string Title, string Text, IReadOnlyList<(IntPtr handle, string label)> Buttons);

    /// <summary>The client's open message box (a visible #32770 window of its process), or null.</summary>
    public static FsaDialog? FindDialog(IntPtr main)
    {
        if (!IsAlive(main)) return null;
        GetWindowThreadProcessId(main, out uint pid);
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            if (h == main || !IsWindowVisible(h)) return true;
            GetWindowThreadProcessId(h, out uint p);
            if (p != pid) return true;
            var cls = new StringBuilder(64);
            GetClassName(h, cls, 64);
            if (cls.ToString() != "#32770") return true;
            found = h;
            return false;
        }, IntPtr.Zero);
        if (found == IntPtr.Zero) return null;
        var texts = new List<string>();
        var buttons = new List<(IntPtr, string)>();
        EnumChildWindows(found, (c, _) =>
        {
            if (!IsWindowVisible(c)) return true;
            var cls = new StringBuilder(64);
            GetClassName(c, cls, 64);
            string t = Text(c).Replace("&", "").Trim();
            if (t.Length == 0) return true;
            if (cls.ToString() == "Button") buttons.Add((c, t));
            else if (cls.ToString() is "Static" or "Edit") texts.Add(t);
            return true;
        }, IntPtr.Zero);
        return new FsaDialog(found, Text(found), string.Join(" ", texts), buttons);
    }

    /// <summary>
    /// Presses a button of the client's message box (posted, never waited on). The box is told its button was
    /// chosen (WM_COMMAND with the button's id, what the box itself receives from a click): unlike a simulated
    /// click on the button, that does not depend on the box being the active window, which a hidden client's box
    /// never is. A button with no id falls back to the simulated click.
    /// </summary>
    public static bool PressDialogButton(IntPtr button)
    {
        Driven?.Invoke();
        if (!IsWindow(button)) return false;
        int id = GetDlgCtrlID(button);
        IntPtr box = GetParent(button);
        return id > 0 && box != IntPtr.Zero
            ? PostMessage(box, WM_COMMAND, (IntPtr)(id & 0xFFFF), button)   // BN_CLICKED is 0 in the high word
            : PostMessage(button, BM_CLICK, IntPtr.Zero, IntPtr.Zero);
    }

    // ---------------- accessibility labels on the client itself ----------------

    [ComImport, Guid("6E26E776-04F0-495d-80E4-3330352E3169"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAccPropServices
    {
        void SetPropValue(IntPtr pIDString, int dwIDStringLen, Guid idProp, object var);
        void SetPropServer(IntPtr pIDString, int dwIDStringLen, IntPtr paProps, int cProps, IntPtr pServer, int annoScope);
        void ClearProps(IntPtr pIDString, int dwIDStringLen, IntPtr paProps, int cProps);
        void SetHwndProp(IntPtr hwnd, uint idObject, uint idChild, Guid idProp, object var);
        void SetHwndPropStr(IntPtr hwnd, uint idObject, uint idChild, Guid idProp, [MarshalAs(UnmanagedType.LPWStr)] string str);
    }

    private static readonly Guid CLSID_AccPropServices = new("b5f8350b-0548-48b1-a6ee-88bd00b4a5e7");
    private static readonly Guid PROPID_ACC_NAME = new("608d3df8-8128-4aa7-a428-f55e49267291");
    private static readonly Guid PROPID_ACC_ROLE = new("cb905ff2-7bd1-4c05-b3c8-e6c241364d70");
    private const uint OBJID_CLIENT = 0xFFFFFFFC, CHILDID_SELF = 0;
    private const int ROLE_PUSHBUTTON = 0x2B, ROLE_CHECKBUTTON = 0x2C;

    /// <summary>
    /// Gives the client's own controls proper names and roles through Windows' Dynamic Annotation (oleacc
    /// IAccPropServices) — the documented way for one program to correct another's accessible names. The client
    /// is not modified; the annotation lives with the window and is gone when it closes.
    /// </summary>
    public static int Relabel(IntPtr main, IEnumerable<(int id, string name, bool isCheckBox, bool isButton)> labels)
    {
        if (!IsAlive(main)) return 0;
        int done = 0;
        IAccPropServices? svc = null;
        try
        {
            var t = Type.GetTypeFromCLSID(CLSID_AccPropServices);
            if (t == null) return 0;
            svc = (IAccPropServices?)Activator.CreateInstance(t);
            if (svc == null) return 0;
            foreach (var (id, name, isCheck, isButton) in labels)
            {
                var h = GetDlgItem(main, id);
                if (h == IntPtr.Zero) continue;
                try
                {
                    if (!string.IsNullOrEmpty(name)) svc.SetHwndPropStr(h, OBJID_CLIENT, CHILDID_SELF, PROPID_ACC_NAME, name);
                    if (isCheck) svc.SetHwndProp(h, OBJID_CLIENT, CHILDID_SELF, PROPID_ACC_ROLE, ROLE_CHECKBUTTON);
                    else if (isButton) svc.SetHwndProp(h, OBJID_CLIENT, CHILDID_SELF, PROPID_ACC_ROLE, ROLE_PUSHBUTTON);
                    done++;
                }
                catch (COMException) { }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            FsaCompanion.Infrastructure.Log.Warn("fsairlines", $"relabel failed: {ex.Message}");
        }
        finally
        {
            if (svc != null) Marshal.ReleaseComObject(svc);
        }
        return done;
    }
}
