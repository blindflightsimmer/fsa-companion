using System.Runtime.InteropServices;
using FsaCompanion.Infrastructure;

namespace FsaCompanion;

/// <summary>
/// System-wide hotkeys, so the pilot never has to leave the simulator: Ctrl+Alt+Shift+A brings FSA Companion
/// forward and Ctrl+Alt+Shift+S speaks the one-sentence status. A combination another program already owns is
/// reported, never silently missing.
/// </summary>
public sealed class GlobalHotkeys : NativeWindow, IDisposable
{
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_NOREPEAT = 0x4000;
    private const int ShowId = 1, StatusId = 2;
    private readonly List<int> _registered = new();

    public event Action? ShowPressed;
    public event Action? StatusPressed;

    public GlobalHotkeys() => CreateHandle(new CreateParams());

    /// <summary>Registers both keys; returns the names of any another program already owns.</summary>
    public List<string> Register()
    {
        Unregister();
        var failed = new List<string>();
        foreach (var (id, key, name) in new[] { (ShowId, (uint)Keys.A, "Ctrl+Alt+Shift+A"), (StatusId, (uint)Keys.S, "Ctrl+Alt+Shift+S") })
        {
            if (RegisterHotKey(Handle, id, MOD_CONTROL | MOD_ALT | MOD_SHIFT | MOD_NOREPEAT, key)) _registered.Add(id);
            else
            {
                failed.Add(name);
                Log.Warn("Hotkeys", $"{name} is already used by another program");
            }
        }
        return failed;
    }

    public void Unregister()
    {
        foreach (int id in _registered) UnregisterHotKey(Handle, id);
        _registered.Clear();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY)
        {
            int id = m.WParam.ToInt32();
            if (id == ShowId) ShowPressed?.Invoke();
            else if (id == StatusId) StatusPressed?.Invoke();
            return;
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        Unregister();
        DestroyHandle();
    }
}
