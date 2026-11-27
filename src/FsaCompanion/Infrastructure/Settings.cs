using System.Text.Json;

namespace FsaCompanion.Infrastructure;

/// <summary>
/// Everything the pilot can set. The airline defaults to BVI virtual and its key
/// (<see cref="Services.FsaDefaults"/>); VaId 0 / an empty key mean "use the default". The password is stored only
/// DPAPI-protected (<see cref="Services.FsaSecret"/>), readable by the same Windows account alone.
/// </summary>
public class UserSettings
{
    // The property names match MSFS Blind Assist's, so its FS Airlines settings can be brought over as they are.
    public bool FsAirlinesEnabled { get; set; } = true;
    public bool FsAirlinesSpeakEvents { get; set; } = true;
    public bool FsAirlinesPenaltyGuard { get; set; } = true;
    public bool FsAirlinesSpeakReport { get; set; } = true;
    public bool FsAirlinesFixClientLabels { get; set; } = true;
    public int FsAirlinesVaId { get; set; } = 0;
    public string FsAirlinesApiKey { get; set; } = "";
    public string FsAirlinesUsername { get; set; } = "";
    public string FsAirlinesPasswordProtected { get; set; } = "";

    /// <summary>"ScreenReader" or "SAPI" (Windows speech).</summary>
    public string AnnouncementMode { get; set; } = "ScreenReader";

    /// <summary>Ctrl+Alt+Shift+A shows the window and Ctrl+Alt+Shift+S speaks the status, from any program.</summary>
    public bool GlobalHotkeys { get; set; } = true;

    /// <summary>Optional: a navigation database (the one MSFS Blind Assist builds). Blank = find it automatically.</summary>
    public string NavDatabasePath { get; set; } = "";

    /// <summary>Set once the first-run steps (import from MSFS Blind Assist, opening Settings) have happened.</summary>
    public bool FirstRunDone { get; set; } = false;

    public UserSettings Clone() => (UserSettings)MemberwiseClone();
}

public static class SettingsManager
{
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static UserSettings Current { get; private set; } = new();

    public static void Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
                Current = JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(AppPaths.SettingsFile)) ?? new UserSettings();
        }
        catch (Exception ex)
        {
            Log.Warn("Settings", $"settings.json unreadable, using defaults: {ex.Message}");
            Current = new UserSettings();
        }
        Current.FsAirlinesEnabled = true;   // the whole app is FS Airlines support; there is nothing to switch off
    }

    public static void Replace(UserSettings settings)
    {
        Current = settings;
        Save();
    }

    public static void Save()
    {
        string json;
        lock (Gate) json = JsonSerializer.Serialize(Current, Options);
        try
        {
            string tmp = AppPaths.SettingsFile + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, AppPaths.SettingsFile, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Warn("Settings", $"save failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Brings over MSFS Blind Assist's FS Airlines settings (sign-in, airline, options), once, on first run. Its
    /// password was protected for this same Windows account, so it carries across unchanged. Returns true when a
    /// sign-in was found.
    /// </summary>
    public static bool TryImportFromBlindAssist()
    {
        try
        {
            if (!File.Exists(AppPaths.BlindAssistSettingsFile)) return false;
            using var doc = JsonDocument.Parse(File.ReadAllText(AppPaths.BlindAssistSettingsFile));
            var root = doc.RootElement;
            string Str(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            bool? Bool(string name) => root.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
            string user = Str("FsAirlinesUsername");
            if (user.Length == 0) return false;
            var s = Current;
            s.FsAirlinesUsername = user;
            s.FsAirlinesPasswordProtected = Str("FsAirlinesPasswordProtected");
            s.FsAirlinesApiKey = Str("FsAirlinesApiKey");
            if (root.TryGetProperty("FsAirlinesVaId", out var va) && va.TryGetInt32(out int id)) s.FsAirlinesVaId = id;
            s.FsAirlinesSpeakEvents = Bool("FsAirlinesSpeakEvents") ?? s.FsAirlinesSpeakEvents;
            s.FsAirlinesPenaltyGuard = Bool("FsAirlinesPenaltyGuard") ?? s.FsAirlinesPenaltyGuard;
            s.FsAirlinesSpeakReport = Bool("FsAirlinesSpeakReport") ?? s.FsAirlinesSpeakReport;
            s.FsAirlinesFixClientLabels = Bool("FsAirlinesFixClientLabels") ?? s.FsAirlinesFixClientLabels;
            string mode = Str("AnnouncementMode");
            if (mode.Length > 0) s.AnnouncementMode = mode;
            Log.Info("Settings", "Imported the FS Airlines sign-in from MSFS Blind Assist");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("Settings", $"Blind Assist import failed: {ex.Message}");
            return false;
        }
    }
}
