namespace FsaCompanion.Infrastructure;

/// <summary>
/// Writes a file whole or not at all: to a temporary file beside it, then moved over the old one. A crash or power
/// cut mid-write leaves the old file as it was, never half a file (which would read as empty and lose what was kept).
/// </summary>
public static class AtomicFile
{
    public static void Write(string path, string text)
    {
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, path, overwrite: true);
    }
}
