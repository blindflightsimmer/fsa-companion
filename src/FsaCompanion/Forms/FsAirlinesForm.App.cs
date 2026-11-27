using System.Diagnostics;
using System.Runtime.InteropServices;
using FsaCompanion.Infrastructure;
using FsaCompanion.Services;

namespace FsaCompanion.Forms;

/// <summary>What the window needs to be the whole app: the menu bar, the hotkey bring-forward, the runway suggestion.</summary>
public sealed partial class FsAirlinesForm
{
    public const string ProjectUrl = "https://github.com/blindflightsimmer/fsa-companion";

    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    private const int SW_RESTORE = 9;

    private MenuStrip BuildMenu()
    {
        var menu = new MenuStrip { AccessibleName = "Menu" };

        var file = new ToolStripMenuItem("&File");
        var settings = new ToolStripMenuItem("&Settings...") { ShortcutKeys = Keys.Control | Keys.Oemcomma, ShortcutKeyDisplayString = "Ctrl+Comma" };
        settings.Click += (_, _) => SettingsRequested?.Invoke();
        var logs = new ToolStripMenuItem("Open the &log folder");
        logs.Click += (_, _) => Open(AppPaths.LogsFolder);
        var exit = new ToolStripMenuItem("E&xit");
        exit.Click += (_, _) => { ExitRequested = true; Close(); };
        file.DropDownItems.AddRange(new ToolStripItem[] { settings, logs, new ToolStripSeparator(), exit });

        var help = new ToolStripMenuItem("&Help");
        var guide = new ToolStripMenuItem("&User guide") { ShortcutKeys = Keys.F1 };
        guide.Click += (_, _) => OpenGuide();
        var updates = new ToolStripMenuItem("Check for &updates");
        updates.Click += (_, _) => Open(ProjectUrl + "/releases/latest");
        var about = new ToolStripMenuItem("&About");
        about.Click += (_, _) => MessageBox.Show(this,
            $"{AppPaths.AppName} {AppPaths.Version}\n\nA screen-reader companion for the FS Airlines client and website.\n" +
            "Built from the FS Airlines support in MSFS Blind Assist.\n\nLicensed under the GNU GPL version 3.\n" + ProjectUrl,
            "About " + AppPaths.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
        help.DropDownItems.AddRange(new ToolStripItem[] { guide, updates, about });

        menu.Items.AddRange(new ToolStripItem[] { file, help });
        return menu;
    }

    /// <summary>
    /// Help, User guide (F1): the README shipped beside the exe, rendered to a plain local page with real headings
    /// and opened in the browser — offline, and without GitHub's page around it. Falls back to the online guide
    /// only when the README is missing.
    /// </summary>
    private static void OpenGuide()
    {
        try
        {
            string readme = Path.Combine(AppContext.BaseDirectory, "README.md");
            if (!File.Exists(readme)) { Open(ProjectUrl + "#readme"); return; }
            string html = GuideRenderer.ToHtml(File.ReadAllText(readme), $"{AppPaths.AppName} user guide");
            string target = Path.Combine(AppPaths.DataFolder, "guide.html");
            File.WriteAllText(target, html, new UTF8Encoding(false));
            Open(target);
        }
        catch (Exception ex)
        {
            Log.Warn("App", $"guide: {ex.Message}");
            Open(ProjectUrl + "#readme");
        }
    }

    private static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Warn("App", $"open {target}: {ex.Message}"); }
    }

    /// <summary>Ctrl+Alt+Shift+A: restore and focus the window from any program.</summary>
    public void BringForward()
    {
        if (WindowState == FormWindowState.Minimized) ShowWindow(Handle, SW_RESTORE);
        Show();
        Activate();
        SetForegroundWindow(Handle);
        BringToFront();
    }

    /// <summary>
    /// The landing runway at the booked destination, picked from its METAR wind (most headwind, an ILS breaking a
    /// tie, else the longest) — spoken, since there is no MSFS Blind Assist here to hand it to. Needs a navigation
    /// database for the runways.
    /// </summary>
    private async Task SuggestRunwayAsync()
    {
        if (_svc.Booked == null) await RefreshFlightAsync();
        if (_svc.Booked is not { } b) { SayResult("You have no FS Airlines flight booked."); return; }
        if (_svc.Airports is not { DatabaseExists: true })
        {
            SayResult("No navigation database found, so there are no runways to choose from. Settings explains how to get one.");
            return;
        }
        var pick = await _svc.PickDestinationRunwayAsync(b.Arr);
        if (pick is not { } p) { SayResult($"{b.Arr} is not in your navigation database."); return; }
        string name = string.IsNullOrWhiteSpace(p.airport.Name) ? b.Arr : $"{p.airport.Name} ({b.Arr})";
        SayResult($"Runway {p.runway.RunwayID} at {name}: {p.reason}.");
    }
}
