using System.Collections.Concurrent;

namespace FsaCompanion.Infrastructure;

/// <summary>
/// The one log, %APPDATA%\FSACompanion\logs\companion.log. Lines are written by a background thread so a log call
/// never blocks the window; the file rolls over at 5 MB (one backup kept).
/// </summary>
public static class Log
{
    private static readonly BlockingCollection<string> Queue = new(new ConcurrentQueue<string>(), 10000);
    private static Thread? _writer;
    private const long MaxBytes = 5 * 1024 * 1024;

    public static string FilePath => Path.Combine(AppPaths.LogsFolder, "companion.log");

    public static void Init()
    {
        if (_writer != null) return;
        _writer = new Thread(WriteLoop) { IsBackground = true, Name = "Log writer" };
        _writer.Start();
        Info("App", $"{AppPaths.AppName} {AppPaths.Version} starting");
    }

    public static void Shutdown()
    {
        Queue.CompleteAdding();
        _writer?.Join(1000);
    }

    public static void Debug(string category, string message) => Write("DEBUG", category, message);
    public static void Info(string category, string message) => Write("INFO", category, message);
    public static void Warn(string category, string message) => Write("WARN", category, message);
    public static void Error(string category, string message, Exception? ex = null) =>
        Write("ERROR", category, ex == null ? message : $"{message}: {ex}");

    private static void Write(string level, string category, string message)
    {
        if (_writer == null || Queue.IsAddingCompleted) return;   // tests never start the writer
        Queue.TryAdd($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] [{category}] {message}");
    }

    private static void WriteLoop()
    {
        foreach (var line in Queue.GetConsumingEnumerable())
        {
            try
            {
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > MaxBytes)
                {
                    string old = FilePath + ".1";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(FilePath, old);
                }
                File.AppendAllText(FilePath, line + Environment.NewLine);
            }
            catch { /* a log write never brings the app down */ }
        }
    }
}
