namespace FsaCompanion.Infrastructure;

/// <summary>
/// Writes a file whole or not at all: to a temporary file beside it, then moved over the old one. A crash or power
/// cut mid-write leaves the old file as it was, never half a file (which would read as empty and lose what was kept).
/// </summary>
public static class AtomicFile
{
    public static void Write(string path, string text)
    {
        // a temp name of its own per write: two writes of the same file at once never share (and trample) one
        string tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tmp, text);
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }
}
