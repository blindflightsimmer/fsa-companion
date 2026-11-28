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
    public void An_all_black_frame_is_recognised_and_a_real_page_is_not()
    {
        using var black = new Bitmap(60, 40);
        using (var g = Graphics.FromImage(black)) g.Clear(Color.Black);
        Assert.True(FsaClientWindow.MostlyBlack(black));
        using var page = new Bitmap(60, 40);
        using (var g = Graphics.FromImage(page)) { g.Clear(Color.Gainsboro); g.FillRectangle(Brushes.Black, 0, 0, 10, 10); }
        Assert.False(FsaClientWindow.MostlyBlack(page));
    }
}
