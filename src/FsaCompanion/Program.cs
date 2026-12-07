using System.Diagnostics;
using System.Runtime.InteropServices;
using FsaCompanion.Infrastructure;

namespace FsaCompanion;

internal static class Program
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? cls, string title);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr GetLastActivePopup(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);

    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(true, @"Local\FSACompanion.SingleInstance", out bool first);
        if (!first)
        {
            // already running: bring that window forward instead of starting a second copy
            IntPtr w = FindWindow(null, "FSA Companion");
            if (w != IntPtr.Zero)
            {
                ShowWindow(w, 9);
                // a dialog of the app is open: IT comes forward (the main window takes no keys while it is up)
                IntPtr popup = GetLastActivePopup(w);
                SetForegroundWindow(popup != IntPtr.Zero && popup != w && IsWindowVisible(popup) ? popup : w);
            }
            return;
        }

        // Everything this app says and shows is English: numbers are written the English way ("1,520 feet",
        // "2.1 g") whatever Windows is set to, or a German or Dutch Windows makes it "1.520 feet", which a screen
        // reader reads as one point five two. Dates and times keep the Windows format.
        var culture = (System.Globalization.CultureInfo)System.Globalization.CultureInfo.CurrentCulture.Clone();
        culture.NumberFormat = (System.Globalization.NumberFormatInfo)System.Globalization.CultureInfo.InvariantCulture.NumberFormat.Clone();
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = culture;
        System.Globalization.CultureInfo.CurrentCulture = culture;

        Log.Init();
        SettingsManager.Load();
        // Must run before anything touches a SimConnect type (CompanionApp is only JIT-compiled after this).
        SelectSimConnectDll();

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Error("App", "unhandled UI exception", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Log.Error("App", "unhandled exception", e.ExceptionObject as Exception);
            // going down: a client left off the desktop would have nobody to keep it tracking
            Services.FsaClientWindow.PutBackIfHidden();
        };
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Error("App", "unobserved task exception", e.Exception); e.SetObserved(); };

        try
        {
            var app = new CompanionApp();
            Application.Run(app.CreateMainWindow());
        }
        finally
        {
            Log.Shutdown();
        }
    }

    /// <summary>
    /// SimConnect.dll must match the simulator: FS2024's when it is running, FS2020's otherwise (FS2020's also
    /// talks to FS2024, so a sim started later still connects). Best effort — a read-only install folder keeps the
    /// FS2020 copy the package ships as SimConnect.dll.
    /// </summary>
    private static void SelectSimConnectDll()
    {
        try
        {
            string dir = AppContext.BaseDirectory;
            bool fs2024 = Process.GetProcessesByName("FlightSimulator2024").Length > 0;
            string source = Path.Combine(dir, fs2024 ? "SimConnect_msfs_2024.dll" : "SimConnect_msfs_2020.dll");
            string target = Path.Combine(dir, "SimConnect.dll");
            if (!File.Exists(source)) return;
            var s = new FileInfo(source);
            var t = new FileInfo(target);
            if (t.Exists && t.Length == s.Length && File.ReadAllBytes(source).AsSpan().SequenceEqual(File.ReadAllBytes(target))) return;
            File.Copy(source, target, overwrite: true);
            Log.Info("App", $"SimConnect.dll set to {s.Name}");
        }
        catch (Exception ex)
        {
            Log.Warn("App", $"could not choose SimConnect.dll: {ex.Message}");
        }
    }
}
