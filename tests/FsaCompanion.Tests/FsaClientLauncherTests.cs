using System.Drawing;
using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaClientLauncherTests
{
    // the client's own fsairlines.ini layout (v2.6.2), credentials replaced
    private const string Ini =
        "[login]\nUser = someone@example.com\nPassword = secret\nPasswordCrypt = 0123456789abcdef\n\n\n" +
        "[report]\nBackup = 0\nCode = 0\nContinue = 0\n\n\n" +
        "[settings]\nAutoLogin = 0\nTracker = 1\nFSMessages = 0\n";

    [Fact]
    public void Automatic_login_is_switched_on_and_nothing_else_changes()
    {
        string? changed = FsaClientLauncher.WithAutoLogin(Ini);
        Assert.Equal(Ini.Replace("AutoLogin = 0", "AutoLogin = 1"), changed);
    }

    [Fact]
    public void Windows_line_endings_are_kept()
    {
        string crlf = Ini.Replace("\n", "\r\n");
        Assert.Equal(crlf.Replace("AutoLogin = 0", "AutoLogin = 1"), FsaClientLauncher.WithAutoLogin(crlf));
    }

    [Fact]
    public void Nothing_changes_when_already_on_or_without_a_saved_password()
    {
        Assert.Null(FsaClientLauncher.WithAutoLogin(Ini.Replace("AutoLogin = 0", "AutoLogin = 1")));
        string noPassword = Ini.Replace("Password = secret", "Password = ").Replace("PasswordCrypt = 0123456789abcdef", "PasswordCrypt = ");
        Assert.False(FsaClientLauncher.HasSavedPassword(noPassword));
        Assert.Null(FsaClientLauncher.WithAutoLogin(noPassword));   // it would only fail at the login page
        Assert.True(FsaClientLauncher.HasSavedPassword(Ini.Replace("Password = secret", "Password = ")));   // the encrypted one is enough
    }

    [Fact]
    public void Standard_fuelling_becomes_read_only_and_nothing_else_changes()
    {
        string standard = Ini + "SimpleFuel = 0\n";
        Assert.Equal(Ini + "SimpleFuel = 2\n", FsaClientLauncher.WithReadOnlyFuel(standard));
        string crlf = standard.Replace("\n", "\r\n");
        Assert.Equal(crlf.Replace("SimpleFuel = 0", "SimpleFuel = 2"), FsaClientLauncher.WithReadOnlyFuel(crlf));
        Assert.Equal(Ini + "SimpleFuel = 2\n", FsaClientLauncher.WithReadOnlyFuel(Ini + "SimpleFuel = 1\n"));
    }

    [Fact]
    public void Read_only_fuelling_is_left_alone() =>
        Assert.Null(FsaClientLauncher.WithReadOnlyFuel(Ini + "SimpleFuel = 2\n"));

    [Fact]
    public void A_missing_fueling_line_goes_into_the_settings_section_only()
    {
        Assert.Equal(Ini.Replace("[settings]\n", "[settings]\nSimpleFuel = 2\n"), FsaClientLauncher.WithReadOnlyFuel(Ini));
        string crlf = Ini.Replace("\n", "\r\n");
        Assert.Equal(crlf.Replace("[settings]\r\n", "[settings]\r\nSimpleFuel = 2\r\n"), FsaClientLauncher.WithReadOnlyFuel(crlf));
        Assert.Null(FsaClientLauncher.WithReadOnlyFuel("[login]\nUser = x\n"));
    }

    [Fact]
    public void An_all_black_frame_is_recognised_and_a_real_page_is_not()
    {
        using var black = new Bitmap(60, 40);
        using (var g = Graphics.FromImage(black)) g.Clear(Color.Black);
        Assert.True(FsaClientWindow.MostlyBlack(black));
        using var page = new Bitmap(60, 40);
        using (var g = Graphics.FromImage(page)) { g.Clear(Color.Gainsboro); g.FillRectangle(Brushes.Black, 0, 0, 10, 10); }
        Assert.False(FsaClientWindow.MostlyBlack(page));
    }

    [Fact]
    public void Autosave_is_switched_off()
    {
        Assert.Equal(Ini.Replace("[settings]\n", "[settings]\nEnableAutosave = 0\n"), FsaClientLauncher.WithAutosaveOff(Ini));
        Assert.Equal("[settings]\r\nEnableAutosave = 0\r\nX = 1\r\n", FsaClientLauncher.WithAutosaveOff("[settings]\r\nEnableAutosave = 1\r\nX = 1\r\n"));
        Assert.Null(FsaClientLauncher.WithAutosaveOff("[settings]\nEnableAutosave = 0\n"));
        Assert.Null(FsaClientLauncher.WithAutosaveOff("[login]\nA = 1\n"));
    }
}
