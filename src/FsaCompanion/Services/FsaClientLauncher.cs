using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>
/// Starts the FSAirlines client with FSA Companion, and switches on the client's own "Automatic login at startup"
/// (<c>AutoLogin</c> in its <c>%APPDATA%\FSAirlines\fsairlines.ini</c>) first, when the client has a saved password.
/// It also sets the client's "Aircraft fueling method" to Read Only (<c>SimpleFuel = 2</c>; 0 is Standard): on
/// Standard the client writes fuel into the simulator itself, and airliner add-ons that run their own fuel system
/// ignore that write (a Fenix A320 kept 10,218 kg after the client set 2,212 kg, 2026-11-28), so the client must
/// read the fuel the pilot loads through the aircraft.
/// That is the client's own setting, the same as ticking its Options box: the program itself is never touched
/// (design rule 1). The ini is written only while the client is closed, because the client rewrites it on exit.
/// </summary>
public static class FsaClientLauncher
{
    public static string IniPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FSAirlines", "fsairlines.ini");

    /// <summary>FSAirlines.exe: beside the uninstaller the installer registered, else the usual Program Files folders.</summary>
    public static string? FindExe()
    {
        foreach (var root in new[] { Registry.LocalMachine, Registry.CurrentUser })
            foreach (var path in new[] { @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\FSAirlines Client", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\FSAirlines Client" })
            {
                try
                {
                    using var key = root.OpenSubKey(path);
                    if (key?.GetValue("UninstallString") is string u && Path.GetDirectoryName(u.Trim('"')) is { } dir)
                    {
                        string exe = Path.Combine(dir, "FSAirlines.exe");
                        if (File.Exists(exe)) return exe;
                    }
                }
                catch (Exception ex) { Log.Debug("fsairlines", $"client path from registry: {ex.Message}"); }
            }
        foreach (var pf in new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles })
        {
            string exe = Path.Combine(Environment.GetFolderPath(pf), "FSAirlines", "FSAirlines.exe");
            if (File.Exists(exe)) return exe;
        }
        return null;
    }

    /// <summary>The ini with <c>AutoLogin = 1</c>, or null when nothing should change: already on, no such line, or
    /// no saved password (auto-login would only fail). Every other byte is kept, line endings included.</summary>
    public static string? WithAutoLogin(string ini)
    {
        var line = new Regex(@"^([ \t]*AutoLogin[ \t]*=[ \t]*)0([ \t]*\r?)$", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!line.IsMatch(ini) || !HasSavedPassword(ini)) return null;
        return line.Replace(ini, "${1}1${2}", 1);
    }

    /// <summary>The client's "Aircraft fueling method" value for Read Only (0 is Standard; its log says "fuelmethod=2").</summary>
    public const int ReadOnlyFuel = 2;

    /// <summary>The ini with <c>SimpleFuel = 2</c> (Read Only), or null when it already is. With no such line (a client
    /// that has never saved its options) the line goes first in the [settings] section; with no [settings] section,
    /// nothing changes. Every other byte is kept, line endings included.</summary>
    public static string? WithReadOnlyFuel(string ini)
    {
        var line = new Regex(@"^([ \t]*SimpleFuel[ \t]*=[ \t]*)(\d*)([ \t]*\r?)$", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var m = line.Match(ini);
        if (m.Success)
            return m.Groups[2].Value == "2" ? null : line.Replace(ini, "${1}2${3}", 1);
        var section = new Regex(@"^[ \t]*\[settings\][ \t]*(\r?\n)", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Match(ini);
        if (!section.Success) return null;
        return ini.Insert(section.Index + section.Length, "SimpleFuel = 2" + section.Groups[1].Value);
    }

    /// <summary>
    /// The client's own autosave set to None ("EnableAutosave = 0" in [settings], the Options page's Enable autosave
    /// list: 0 None, 1 FSA Data only, 2 Flight + Data; null when it is already None, or there is no [settings]
    /// section). A precaution: the long freezes seen (Marshall, Gus; 11 to 28 minutes) came next to an "Autosave
    /// Finished" line, but that line is logged every two minutes even on None (Declan, 2026-11-30), so the link is
    /// not proven.
    /// </summary>
    public static string? WithAutosaveOff(string ini)
    {
        var line = new Regex(@"^([ \t]*EnableAutosave[ \t]*=[ \t]*)(\d*)([ \t]*\r?)$", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var m = line.Match(ini);
        if (m.Success)
            return m.Groups[2].Value == "0" ? null : line.Replace(ini, "${1}0${3}", 1);
        var section = new Regex(@"^[ \t]*\[settings\][ \t]*(\r?\n)", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Match(ini);
        if (!section.Success) return null;
        return ini.Insert(section.Index + section.Length, "EnableAutosave = 0" + section.Groups[1].Value);
    }

    /// <summary>The [login] section carries a password (plain or encrypted).</summary>
    public static bool HasSavedPassword(string ini) =>
        Regex.IsMatch(ini, @"^[ \t]*Password(Crypt)?[ \t]*=[ \t]*[^\s]", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// Starts the client when it is not running. With <paramref name="autoLogin"/>, first switches on the client's
    /// own automatic login (see <see cref="WithAutoLogin"/>); with <paramref name="readOnlyFuel"/>, sets its fueling
    /// method to Read Only (see <see cref="WithReadOnlyFuel"/>). Returns what to tell the pilot, or null on success
    /// with nothing to add.
    /// </summary>
    public static (bool started, string? note) Start(bool autoLogin, bool readOnlyFuel, bool autosaveOff = false)
    {
        var running = Process.GetProcessesByName(FsaClientWindow.ProcessName);
        bool any = running.Length > 0;
        foreach (var p in running) p.Dispose();
        if (any) return (false, null);
        string? exe = FindExe();
        if (exe == null) return (false, "The FS Airlines client was not found, so it was not started. Install it from the FS Airlines website.");
        string? note = null;
        if (autoLogin || readOnlyFuel || autosaveOff)
        {
            try
            {
                if (File.Exists(IniPath))
                {
                    string ini = File.ReadAllText(IniPath, System.Text.Encoding.Latin1), original = ini;
                    if (autoLogin)
                    {
                        if (WithAutoLogin(ini) is { } on) { ini = on; Log.Info("fsairlines", "client automatic login switched on"); }
                        else if (!HasSavedPassword(ini))
                            note = "The FS Airlines client has no saved login, so log in once in the client with Automatic login at startup ticked.";
                    }
                    if (readOnlyFuel && WithReadOnlyFuel(ini) is { } fuel) { ini = fuel; Log.Info("fsairlines", "client fueling method set to Read Only"); }
                    if (autosaveOff && WithAutosaveOff(ini) is { } noSave) { ini = noSave; Log.Info("fsairlines", "client autosave switched off"); }
                    if (ini != original) File.WriteAllText(IniPath, ini, System.Text.Encoding.Latin1);
                }
            }
            catch (Exception ex) { Log.Warn("fsairlines", $"client options: {ex.Message}"); }
        }
        try
        {
            Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = true })?.Dispose();
            Log.Info("fsairlines", "client started");
            return (true, note);
        }
        catch (Exception ex)
        {
            Log.Warn("fsairlines", $"client start: {ex.Message}");
            return (false, "The FS Airlines client could not be started.");
        }
    }
}
