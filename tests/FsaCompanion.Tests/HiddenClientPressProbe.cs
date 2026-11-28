using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>
/// Manual: FSA_LIVE_CLIENT=1 presses the RUNNING client's harmless Options page button, reads the page, then
/// presses Home to go back — proving presses and reading both work while the client is hidden. Skipped otherwise.
/// </summary>
public class HiddenClientPressProbe(ITestOutputHelper output)
{
    [Fact]
    public async Task Press_options_then_home_on_the_running_client()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE_CLIENT") != "1") return;
        IntPtr w = FsaClientWindow.Find();
        Assert.True(w != IntPtr.Zero, "the FSAirlines client is not running");
        output.WriteLine($"off the desktop: {FsaClientWindow.IsOffDesktop(w)}");
        using var ocr = new FsaOcr();
        async Task<string> TitleAsync()
        {
            await Task.Delay(1500);
            var controls = FsaClientWindow.Controls(w);
            using var bmp = FsaClientWindow.Capture(w)!;
            var words = await ocr.ReadAsync(bmp, FsaPageBuilder.OcrRegions, controls.Where(c => c.Bounds.X >= 190 || c.Kind != FsaControlKind.Button).Select(c => c.Bounds).ToList());
            return FsaPageBuilder.Build(words!, controls).Title;
        }
        Assert.True(FsaClientWindow.ClickButtonByText(w, "Options"));
        output.WriteLine("after Options: " + await TitleAsync());
        Assert.True(FsaClientWindow.ClickButtonByText(w, "Home"));
        output.WriteLine("after Home: " + await TitleAsync());
    }
}
