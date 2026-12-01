using System.Media;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>
/// The chime a new ACARS message plays: Sounds\acars.wav beside the program, FSA Companion's own two-note company
/// call (made for it, so it is free to ship). A pilot who prefers another sound replaces the file with any WAV of
/// the same name. Played at most once in 5 seconds, so messages arriving together chime once; never throws.
/// </summary>
public static class AcarsChime
{
    private static SoundPlayer? _player;
    private static DateTime _last = DateTime.MinValue;

    public static string FilePath => Path.Combine(AppContext.BaseDirectory, "Sounds", "acars.wav");

    public static void Play()
    {
        if ((DateTime.UtcNow - _last).TotalSeconds < 5) return;
        _last = DateTime.UtcNow;
        try
        {
            if (!File.Exists(FilePath)) return;
            _player ??= new SoundPlayer(FilePath);
            _player.Play();   // plays on its own thread; never blocks the window
        }
        catch (Exception ex) { Log.Info("acars", $"chime: {ex.Message}"); }
    }
}
