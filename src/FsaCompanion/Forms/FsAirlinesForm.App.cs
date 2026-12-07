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
    [DllImport("user32.dll")] private static extern IntPtr GetLastActivePopup(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    private const int SW_RESTORE = 9;
    private bool _closingForUpdate;

    private MenuStrip BuildMenu()
    {
        var menu = new MenuStrip { AccessibleName = "Menu" };

        var file = new ToolStripMenuItem("&File");
        var settings = new ToolStripMenuItem("&Settings...") { ShortcutKeys = Keys.Control | Keys.Oemcomma, ShortcutKeyDisplayString = "Ctrl+Comma" };
        settings.Click += (_, _) => SettingsRequested?.Invoke();
        // the FS Airlines client: show it when FSA Companion has hidden it in the tray, hide it again
        var client = new ToolStripMenuItem("Show the FS Airlines &client");
        client.Click += (_, _) =>
        {
            if (!_svc.ClientRunning) { StartClient(); return; }
            if (_svc.ClientHidden) _svc.ShowClient(activate: true);
            else if (!_svc.HideClient()) SayResult("The FS Airlines client could not be hidden.");
        };
        file.DropDownOpening += (_, _) => client.Text = !_svc.ClientRunning ? "Start the FS Airlines &client" : !_svc.ClientHidden ? "Hide the FS Airlines &client" : "Show the FS Airlines &client";
        var logs = new ToolStripMenuItem("Open the &log folder");
        logs.Click += (_, _) => Open(AppPaths.LogsFolder);
        var exit = new ToolStripMenuItem("E&xit");
        exit.Click += (_, _) => Close();
        file.DropDownItems.AddRange(new ToolStripItem[] { settings, client, logs, new ToolStripSeparator(), exit });

        var help = new ToolStripMenuItem("&Help");
        var guide = new ToolStripMenuItem("&User guide") { ShortcutKeys = Keys.F1 };
        guide.Click += (_, _) => OpenGuide();
        var policy = new ToolStripMenuItem("BVI virtual &policy");
        policy.Click += (_, _) => OpenPolicy();
        var training = new ToolStripMenuItem("&Training flights");
        training.Click += async (_, _) => await OfferTrainingAsync();
        var updates = new ToolStripMenuItem("Check for &updates");
        updates.Click += async (_, _) => await CheckForUpdatesAsync();
        var about = new ToolStripMenuItem("&About");
        about.Click += (_, _) => MessageBox.Show(this,
            $"{AppPaths.AppName} {AppPaths.Version}\n\nA screen-reader companion for the FS Airlines client and website.\n" +
            "Includes code from MSFS Blind Assist.\n\nLicensed under the GNU GPL version 3.\n" + ProjectUrl,
            "About " + AppPaths.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
        var whatsNew = new ToolStripMenuItem("What's &new");
        whatsNew.Click += (_, _) => ShowWhatsNew();
        var saveLogs = new ToolStripMenuItem("Save &logs for support");
        saveLogs.Click += (_, _) => SaveSupportLogs();
        help.DropDownItems.AddRange(new ToolStripItem[] { guide, policy, training, whatsNew, updates, saveLogs, about });

        menu.Items.AddRange(new ToolStripItem[] { file, help });
        return menu;
    }

    /// <summary>Help, Save logs for support: one zip on the desktop to send to whoever is helping (SupportLogs).</summary>
    private void SaveSupportLogs()
    {
        try
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string path = SupportLogs.Save(desktop, DateTime.Now, new[] { Settings.FsAirlinesUsername, Settings.SimBriefUsername });
            Log.Info("App", $"support logs saved: {Path.GetFileName(path)}");
            MessageBox.Show(this, $"Saved to your desktop as \"{Path.GetFileName(path)}\". Send that file to whoever is helping you. " +
                "It holds FSA Companion's logs and the FS Airlines client's last three logs; your usernames and passwords are not in it.",
                "Logs saved", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "The logs could not be saved: " + ex.Message, "Logs not saved", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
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

    /// <summary>
    /// Help, BVI virtual policy: the airline's policy (from its wiki, DokuWiki markup turned into Markdown in
    /// docs/bvi-virtual-policy.md), shipped beside the exe and rendered like the guide, as its own page.
    /// </summary>
    private void OpenPolicy()
    {
        try
        {
            string file = Path.Combine(AppContext.BaseDirectory, "bvi-virtual-policy.md");
            if (!File.Exists(file)) { SayResult("The BVI virtual policy is missing from the FSA Companion folder. Reinstall FSA Companion to get it back."); return; }
            string html = GuideRenderer.ToHtml(File.ReadAllText(file), "BVI virtual policy");
            string target = Path.Combine(AppPaths.DataFolder, "bvi-virtual-policy.html");
            File.WriteAllText(target, html, new UTF8Encoding(false));
            Open(target);
        }
        catch (Exception ex)
        {
            Log.Warn("App", $"policy: {ex.Message}");
            SayResult("The BVI virtual policy could not be opened.");
        }
    }

    /// <summary>Help, What's new: the changelog this version shipped with, newest first.</summary>
    private void ShowWhatsNew()
    {
        var lines = Changelog.ShippedLines();
        if (lines.Count == 0) { Open(ProjectUrl + "/blob/main/CHANGELOG.md"); return; }
        using var dlg = new FsaChangesDialog("What's new", $"You have FSA Companion {AppPaths.Version}.", lines, "&Close", null);
        dlg.ShowDialog(this);
    }

    /// <summary>Help, Check for updates: asks GitHub, says the answer, and offers to open the download page.</summary>
    private async Task CheckForUpdatesAsync()
    {
        var r = await UpdateChecker.CheckAsync();
        if (!r.Ok)
        {
            if (MessageBox.Show(this, $"{r.Error}, so FSA Companion could not check for updates. Open the download page instead?",
                    "Check for updates", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                Open(UpdateChecker.ReleasesPage);
            return;
        }
        if (!r.Newer)
        {
            MessageBox.Show(this, $"You have the latest version, {AppPaths.Version}.", "Check for updates", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        await OfferUpdateAsync(r);
    }

    private bool _offeringUpdate;

    /// <summary>
    /// A newer release: asks, and on Yes installs it — download, check, close, copy, start again (AutoUpdater).
    /// Where it cannot install (no zip in the release, or a folder it may not write to) it offers the download page,
    /// as before; a failed install says why and offers the page too.
    /// </summary>
    public async Task OfferUpdateAsync(UpdateChecker.Result r)
    {
        if (_offeringUpdate || IsDisposed) return;
        _offeringUpdate = true;
        try
        {
            await WaitForNoOtherDialogAsync();   // never on top of a notice being read, Settings, a question or a pick list
            if (IsDisposed) return;
            bool canInstall = r.ZipUrl.Length > 0 && AutoUpdater.CanWriteInstallFolder();
            // what the update changes, from the new release's own changelog (a few seconds at most; without it the
            // offer is made as before)
            var changes = await Changelog.NewSinceAsync(AppPaths.Version, r.Latest);
            await WaitForNoOtherDialogAsync();   // one may have opened while the changes were read
            if (IsDisposed) return;
            if (changes.Count > 0)
            {
                string intro = $"FSA Companion {r.Latest} is available. You have {AppPaths.Version}.";
                using var dlg = new FsaChangesDialog("Update available", intro, changes,
                    canInstall ? "&Update now" : "&Open the download page", "&Later");
                if (dlg.ShowDialog(this) != DialogResult.Yes) return;
                if (!canInstall) { Open(UpdateChecker.ReleasesPage); return; }
            }
            else if (!canInstall)
            {
                if (MessageBox.Show(this, $"FSA Companion {r.Latest} is available. You have {AppPaths.Version}.\n\nOpen the download page? " +
                        "Download the zip and extract it over your current folder; your settings are kept.",
                        "Update available", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                    Open(UpdateChecker.ReleasesPage);
                return;
            }
            else if (MessageBox.Show(this, $"FSA Companion {r.Latest} is available. You have {AppPaths.Version}.\n\nUpdate now? " +
                    "FSA Companion downloads it, closes, and starts again by itself. Your settings are kept.",
                    "Update available", MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes)
                return;
            // only the download is worth saying ("Unpacking" takes a moment and is followed at once by "Installing")
            var progress = new Progress<string>(t => { if (!t.StartsWith("Unpacking", StringComparison.Ordinal)) _announcer.AnnounceImmediate(t); });
            string? error = await AutoUpdater.PrepareAsync(r, progress);
            if (error == null)
            {
                _announcer.AnnounceImmediate("Installing the update. FSA Companion will start again in a moment.");
                await Task.Delay(2500);   // let the sentence be heard before the app closes
                _closingForUpdate = true;
                Close();
                return;
            }
            if (MessageBox.Show(this, $"{error}, so the update was not installed.\n\nOpen the download page to update by hand?",
                    "Update not installed", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                Open(UpdateChecker.ReleasesPage);
        }
        finally
        {
            _offeringUpdate = false;
            if (!IsDisposed && _notices.Count > 0 && GetForegroundWindow() == Handle) BeginInvoke(new Action(ShowNextNotice));
        }
    }

    /// <summary>True while a dialog of the app is open over this window (Settings, a pick list, a message box, a notice).</summary>
    private bool OtherDialogOpen()
    {
        if (_showingNotice) return true;
        if (!IsHandleCreated) return false;
        IntPtr popup = GetLastActivePopup(Handle);
        return popup != IntPtr.Zero && popup != Handle && IsWindowVisible(popup);
    }

    private async Task WaitForNoOtherDialogAsync()
    {
        while (!IsDisposed && OtherDialogOpen()) await Task.Delay(500);
    }

    private static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Warn("App", $"open {target}: {ex.Message}"); }
    }

    /// <summary>The show-window hotkey (Ctrl+Alt+Shift+A by default): restore and focus the window from any program.</summary>
    public void BringForward()
    {
        if (WindowState == FormWindowState.Minimized) ShowWindow(Handle, SW_RESTORE);
        Show();
        // a dialog of ours is open (the debrief, a question, Settings): IT comes forward. Bringing this window,
        // which is switched off while the dialog is up, left the keyboard on a window that takes no keys
        IntPtr popup = GetLastActivePopup(Handle);
        if (popup != IntPtr.Zero && popup != Handle && IsWindowVisible(popup)) { SetForegroundWindow(popup); return; }
        Activate();
        SetForegroundWindow(Handle);
        BringToFront();
    }

    /// <summary>
    /// The landing runway at the booked destination, picked from its METAR wind (most headwind, an ILS breaking a
    /// tie, else the longest) — spoken. Needs a navigation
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
