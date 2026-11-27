namespace FsaCompanion.Infrastructure;

/// <summary>Where FSA Companion keeps its files: everything under %APPDATA%\FSACompanion.</summary>
public static class AppPaths
{
    public const string AppName = "FSA Companion";

    public static string DataFolder
    {
        get
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FSACompanion");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string LogsFolder
    {
        get
        {
            string dir = Path.Combine(DataFolder, "logs");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string SettingsFile => Path.Combine(DataFolder, "settings.json");

    public static string Version =>
        typeof(AppPaths).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "1.0.0";
}
