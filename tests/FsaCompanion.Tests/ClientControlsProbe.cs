using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>Manual, read-only: FSA_LIVE=1 lists every control of the running FS Airlines client window (hidden ones
/// too), with its id, kind, text and checked state. Nothing is pressed.</summary>
public class ClientControlsProbe(ITestOutputHelper output)
{
    [Fact]
    public void List_client_controls()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1") return;
        var main = FsaClientWindow.Find();
        Assert.NotEqual(IntPtr.Zero, main);
        foreach (var c in FsaClientWindow.Controls(main, visibleOnly: false))
            output.WriteLine($"{c.Id} {c.Kind} enabled={c.Enabled} checked={c.Checked} bounds={c.Bounds} text='{c.Text}' items={string.Join('|', c.Items)}");
    }

    /// <summary>Manual: FSA_LIVE=1 opts the running client out of Windows power throttling, as FSA Companion does on attach.</summary>
    [Fact]
    public void Keep_client_from_throttling()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1") return;
        var main = FsaClientWindow.Find();
        Assert.NotEqual(IntPtr.Zero, main);
        Assert.True(FsaClientWindow.KeepFromBeingThrottled(main));
    }
}
