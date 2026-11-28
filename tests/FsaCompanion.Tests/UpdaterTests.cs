using FsaCompanion.Infrastructure;

namespace FsaCompanion.Tests;

public class UpdaterTests
{
    private const string Release = """
    {
      "tag_name": "v1.1.0",
      "assets": [
        { "name": "notes.txt", "browser_download_url": "https://github.com/blindflightsimmer/fsa-companion/releases/download/v1.1.0/notes.txt" },
        { "name": "FSACompanion-v1.1.0.zip", "size": 52000000,
          "digest": "sha256:ABCDEF0123",
          "browser_download_url": "https://github.com/blindflightsimmer/fsa-companion/releases/download/v1.1.0/FSACompanion-v1.1.0.zip" }
      ]
    }
    """;

    [Fact]
    public void The_release_zip_and_its_checksum_are_found()
    {
        var r = UpdateChecker.ParseRelease(Release, "1.0.4");
        Assert.True(r.Newer);
        Assert.Equal("1.1.0", r.Latest);
        Assert.EndsWith("/FSACompanion-v1.1.0.zip", r.ZipUrl);
        Assert.Equal("abcdef0123", r.Sha256);
        Assert.Equal(52000000, r.ZipBytes);
    }

    [Fact]
    public void The_same_version_is_not_newer() => Assert.False(UpdateChecker.ParseRelease(Release, "1.1.0").Newer);

    [Fact]
    public void A_release_without_its_zip_cannot_be_installed() =>
        Assert.Equal("", UpdateChecker.ParseRelease("""{ "tag_name": "v2.0.0", "assets": [] }""", "1.0.0").ZipUrl);

    [Fact]
    public void A_download_from_anywhere_but_github_is_refused() =>
        Assert.Equal("", UpdateChecker.ParseRelease(Release.Replace("https://github.com/blindflightsimmer/fsa-companion/releases/download/v1.1.0/FSACompanion", "https://example.com/FSACompanion"), "1.0.0").ZipUrl);

    [Fact]
    public void The_app_folder_is_found_inside_the_zips_folder()
    {
        string root = Path.Combine(Path.GetTempPath(), "fsa-updater-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "FSACompanion"));
            Assert.Null(AutoUpdater.FindAppFolder(root));
            File.WriteAllText(Path.Combine(root, "FSACompanion", "FSACompanion.exe"), "");
            Assert.Equal(Path.Combine(root, "FSACompanion"), AutoUpdater.FindAppFolder(root));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
