using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;

namespace FsaCompanion.Infrastructure;

/// <summary>
/// Installs a newer release by itself: downloads the release zip from GitHub, checks it (GitHub's SHA-256, without
/// which nothing is installed, and that it really holds FSACompanion.exe), unpacks it beside the download, then hands over
/// to a small PowerShell script that waits for this app to close, copies the new files over the app's folder and
/// starts it again. The app cannot overwrite its own running files, hence the hand-over. Settings, logs and the
/// airline key's override live in %APPDATA%\FSACompanion and are never touched. Nothing is copied until every check
/// has passed; a folder the app may not write to (Program Files) is refused before the download, with the
/// download page as the way out.
/// </summary>
public static class AutoUpdater
{
    private const string ExeName = "FSACompanion.exe";

    public static string InstallFolder => AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);

    /// <summary>Whether the app's own folder can be written (an update can only be copied there if so).</summary>
    public static bool CanWriteInstallFolder()
    {
        try
        {
            string probe = Path.Combine(InstallFolder, $".update-probe-{Environment.ProcessId}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { return false; }
    }

    /// <summary>
    /// Downloads and unpacks the update, then starts the hand-over script. Returns null when the script is running
    /// (the caller then closes the app at once), or why it could not.
    /// </summary>
    public static async Task<string?> PrepareAsync(UpdateChecker.Result release, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (WhyNotInstallable(release) is { } why) return why;
        if (!CanWriteInstallFolder()) return $"FSA Companion cannot write to its own folder ({InstallFolder})";
        // a name nobody can know beforehand: nothing can be waiting in the folder the update is unpacked in and run from
        string work = Path.Combine(Path.GetTempPath(), "FSACompanion-update-" + Guid.NewGuid().ToString("N"));
        string zip = Path.Combine(work, $"FSACompanion-{release.Latest}.zip");
        string unpacked = Path.Combine(work, release.Latest);
        try
        {
            RemoveOldWorkFolders();
            Directory.CreateDirectory(work);

            progress?.Report($"Downloading FSA Companion {release.Latest}...");
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("FSACompanion/" + AppPaths.Version);
                using var resp = await http.GetAsync(release.ZipUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) return $"GitHub answered {(int)resp.StatusCode} to the download";
                await using var file = File.Create(zip);
                await resp.Content.CopyToAsync(file, ct).ConfigureAwait(false);
            }
            string actual;
            await using (var file = File.OpenRead(zip)) actual = Convert.ToHexString(await SHA256.HashDataAsync(file, ct).ConfigureAwait(false)).ToLowerInvariant();
            if (actual != release.Sha256)
            {
                Log.Warn("Update", $"checksum mismatch: expected {release.Sha256}, got {actual}");
                return "The download was damaged (its checksum did not match)";
            }

            progress?.Report("Unpacking...");
            ZipFile.ExtractToDirectory(zip, unpacked);
            string? source = FindAppFolder(unpacked);
            if (source == null) return "The download does not contain FSA Companion";

            string script = Path.Combine(work, "install-update.ps1");
            File.WriteAllText(script, Script, new UTF8Encoding(true));
            string log = Path.Combine(AppPaths.LogsFolder, "update.log");
            var start = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            foreach (var a in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-File", script,
                         "-ProcessId", Environment.ProcessId.ToString(), "-Source", source, "-Target", InstallFolder,
                         "-Exe", Path.Combine(InstallFolder, ExeName), "-Log", log })
                start.ArgumentList.Add(a);
            Process.Start(start);
            Log.Info("Update", $"installing {release.Latest} from {source} into {InstallFolder}");
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or InvalidDataException or System.ComponentModel.Win32Exception)
        {
            Log.Warn("Update", $"prepare failed: {ex.Message}");
            return ex is HttpRequestException or TaskCanceledException ? "The download did not finish" : "The update could not be unpacked";
        }
    }

    /// <summary>Pure: why this release cannot be installed by the app itself, or null when it can be tried. Without
    /// GitHub's SHA-256 for the zip the download cannot be checked, so it is not installed (the caller offers the
    /// download page instead).</summary>
    public static string? WhyNotInstallable(UpdateChecker.Result release)
    {
        if (release.ZipUrl.Length == 0) return "This release has no download FSA Companion can install";
        if (release.Sha256.Length == 0) return "GitHub gave no checksum for this download, so FSA Companion cannot check that it is genuine";
        return null;
    }

    /// <summary>Work folders left by earlier updates (the old fixed name too), a day or more old; best effort.</summary>
    private static void RemoveOldWorkFolders()
    {
        try
        {
            foreach (string dir in Directory.GetDirectories(Path.GetTempPath(), "FSACompanion-update*"))
                try { if (DateTime.UtcNow - Directory.GetCreationTimeUtc(dir) > TimeSpan.FromDays(1)) Directory.Delete(dir, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Pure: the folder holding FSACompanion.exe — the zip's root or the one folder inside it (the release
    /// workflow zips a "FSACompanion" folder).</summary>
    public static string? FindAppFolder(string unpacked)
    {
        if (File.Exists(Path.Combine(unpacked, ExeName))) return unpacked;
        foreach (string dir in Directory.GetDirectories(unpacked))
            if (File.Exists(Path.Combine(dir, ExeName))) return dir;
        return null;
    }

    /// <summary>
    /// The hand-over: wait for the app to close (up to a minute), copy the new files over the old (robocopy retries
    /// a file still being released; extra files are left alone), then start the app again — the new one, or the old
    /// one if the copy failed, so the pilot is never left with no app. Everything is written to update.log.
    /// </summary>
    private const string Script = """
param([int]$ProcessId, [string]$Source, [string]$Target, [string]$Exe, [string]$Log)
function Say($t) { Add-Content -Path $Log -Value ("{0:yyyy-MM-dd HH:mm:ss} {1}" -f (Get-Date), $t) }
Say "waiting for FSA Companion ($ProcessId) to close"
try { Wait-Process -Id $ProcessId -Timeout 60 -ErrorAction Stop } catch { }
if (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue) {
    Say "still running after a minute; closing it"
    Stop-Process -Id $ProcessId -Force -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 1
}
Start-Sleep -Milliseconds 500
# the version in use is kept first, so a copy that fails part-way is undone (never a mix of old and new files)
$Backup = Join-Path ([IO.Path]::GetTempPath()) "FSACompanion-before-update"
if (Test-Path $Backup) { Remove-Item $Backup -Recurse -Force -ErrorAction SilentlyContinue }
robocopy "$Target" "$Backup" /E /R:2 /W:1 /NFL /NDL /NJH /NP | Out-Null
$kept = $LASTEXITCODE -lt 8
if (-not $kept) { Say "the version in use could not be kept aside (robocopy $LASTEXITCODE)" }
robocopy "$Source" "$Target" /E /R:10 /W:1 /NFL /NDL /NJH /NP | Out-Null
$code = $LASTEXITCODE
if ($code -lt 8) { Say "copied (robocopy $code)" }
elseif ($kept) {
    robocopy "$Backup" "$Target" /E /R:10 /W:1 /NFL /NDL /NJH /NP | Out-Null
    Say "copy FAILED (robocopy $code); the old version was put back (robocopy $LASTEXITCODE) and is started"
}
else { Say "copy FAILED (robocopy $code); starting what is there" }
Start-Process -FilePath $Exe -WorkingDirectory $Target
if ($code -lt 8 -and (Test-Path $Backup)) { Remove-Item $Backup -Recurse -Force -ErrorAction SilentlyContinue }
""";
}
