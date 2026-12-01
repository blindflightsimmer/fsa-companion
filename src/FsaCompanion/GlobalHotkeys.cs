using System.Runtime.InteropServices;
using FsaCompanion.Infrastructure;

namespace FsaCompanion;

/// <summary>
/// Pure: the choices for the two global hotkeys and what Windows needs for them. The default stays
/// Ctrl+Alt+Shift because a shorter combination is likely to be taken already, by the simulator, MSFS Blind Assist
/// or the screen reader; the pilot can pick another in Settings.
/// </summary>
public static class HotkeyChoice
{
    public const string DefaultModifiers = "Ctrl+Alt+Shift", DefaultShowKey = "A", DefaultStatusKey = "S", DefaultAcarsKey = "R";
    private const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4;

    public static readonly string[] ModifierNames = { "Ctrl+Alt+Shift", "Ctrl+Alt", "Ctrl+Shift", "Alt+Shift" };

    public static readonly string[] KeyNames =
        Enumerable.Range('A', 26).Select(c => ((char)c).ToString())
            .Concat(Enumerable.Range(0, 10).Select(n => n.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            .Concat(Enumerable.Range(1, 12).Select(n => "F" + n.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            .ToArray();

    /// <summary>A saved modifier name, or the default when it is not one of the choices.</summary>
    public static string Modifiers(string? name) => ModifierNames.FirstOrDefault(m => m == name) ?? DefaultModifiers;

    /// <summary>A saved key name, or <paramref name="fallback"/> when it is not one of the choices.</summary>
    public static string Key(string? name, string fallback) =>
        KeyNames.FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase)) ?? fallback;

    public static uint ModifierFlags(string name) => Modifiers(name) switch
    {
        "Ctrl+Alt" => MOD_CONTROL | MOD_ALT,
        "Ctrl+Shift" => MOD_CONTROL | MOD_SHIFT,
        "Alt+Shift" => MOD_ALT | MOD_SHIFT,
        _ => MOD_CONTROL | MOD_ALT | MOD_SHIFT,
    };

    public static Keys VirtualKey(string name)
    {
        string k = Key(name, DefaultShowKey);
        if (k.Length > 1 && k[0] == 'F') return Keys.F1 + (int.Parse(k[1..], System.Globalization.CultureInfo.InvariantCulture) - 1);
        if (char.IsDigit(k[0])) return Keys.D0 + (k[0] - '0');
        return (Keys)k[0];
    }

    /// <summary>"Ctrl+Alt+Shift+A".</summary>
    public static string Name(string modifiers, string key) => Modifiers(modifiers) + "+" + Key(key, key);

    public static string ShowName(UserSettings s) => Name(s.HotkeyModifiers, Key(s.ShowWindowHotkey, DefaultShowKey));
    public static string StatusName(UserSettings s) => Name(s.HotkeyModifiers, Key(s.StatusHotkey, DefaultStatusKey));
    public static string AcarsName(UserSettings s) => Name(s.HotkeyModifiers, Key(s.AcarsHotkey, DefaultAcarsKey));
}

/// <summary>
/// System-wide hotkeys, so the pilot never has to leave the simulator: one brings FSA Companion forward, one
/// speaks the one-sentence status and one reads the ACARS messages (Ctrl+Alt+Shift+A, S and R unless changed in
/// Settings). A combination another
/// program already owns is reported, never silently missing.
/// </summary>
public sealed class GlobalHotkeys : NativeWindow, IDisposable
{
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_NOREPEAT = 0x4000;
    private const int ShowId = 1, StatusId = 2, AcarsId = 3;
    private readonly List<int> _registered = new();

    public event Action? ShowPressed;
    public event Action? StatusPressed;
    public event Action? AcarsPressed;

    public GlobalHotkeys() => CreateHandle(new CreateParams());

    /// <summary>Registers the keys from the settings; returns the names of any another program already owns.</summary>
    public List<string> Register(UserSettings s)
    {
        Unregister();
        var failed = new List<string>();
        uint mods = HotkeyChoice.ModifierFlags(s.HotkeyModifiers) | MOD_NOREPEAT;
        string showKey = HotkeyChoice.Key(s.ShowWindowHotkey, HotkeyChoice.DefaultShowKey);
        string statusKey = HotkeyChoice.Key(s.StatusHotkey, HotkeyChoice.DefaultStatusKey);
        string acarsKey = HotkeyChoice.Key(s.AcarsHotkey, HotkeyChoice.DefaultAcarsKey);
        foreach (var (id, key, name) in new[] { (ShowId, showKey, HotkeyChoice.ShowName(s)), (StatusId, statusKey, HotkeyChoice.StatusName(s)),
                     (AcarsId, acarsKey, HotkeyChoice.AcarsName(s)) })
        {
            if (RegisterHotKey(Handle, id, mods, (uint)HotkeyChoice.VirtualKey(key))) _registered.Add(id);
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
            else if (id == AcarsId) AcarsPressed?.Invoke();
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
