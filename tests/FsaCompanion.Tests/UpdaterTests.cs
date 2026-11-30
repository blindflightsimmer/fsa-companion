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

public class ChangelogTests
{
    private const string Text = """
        # FSA Companion changelog

        Newest first.

        ## 1.15.1 - 30 November 2026
        - A crash exits at once.
        - Says OK.

        ## 1.15.0 - 30 November 2026
        - Repair.
          Continued on a second line.

        ## 1.14.0 - 30 November 2026
        - Freeze fix.
        """;

    [Fact]
    public void Parse_reads_versions_dates_and_changes()
    {
        var e = Changelog.Parse(Text);
        Assert.Equal(new[] { "1.15.1", "1.15.0", "1.14.0" }, e.Select(x => x.Version));
        Assert.Equal("30 November 2026", e[0].Date);
        Assert.Equal(new[] { "A crash exits at once.", "Says OK." }, e[0].Changes);
        Assert.Equal(new[] { "Repair. Continued on a second line." }, e[1].Changes);
        Assert.Empty(Changelog.Parse(null));
    }

    [Fact]
    public void Since_keeps_only_what_is_newer_than_the_running_version_up_to_the_release()
    {
        var e = Changelog.Parse(Text);
        Assert.Equal(new[] { "1.15.1", "1.15.0" }, Changelog.Since(e, "1.14.0", "1.15.1").Select(x => x.Version));
        Assert.Equal(new[] { "1.15.0" }, Changelog.Since(e, "1.14.0", "1.15.0").Select(x => x.Version));
        Assert.Empty(Changelog.Since(e, "1.15.1", "1.15.1"));
    }

    [Fact]
    public void Lines_give_a_heading_per_version_then_its_changes()
    {
        var lines = Changelog.Lines(Changelog.Since(Changelog.Parse(Text), "1.14.0"));
        Assert.Equal(new[]
        {
            "Version 1.15.1, 30 November 2026: 2 changes", "A crash exits at once.", "Says OK.",
            "Version 1.15.0, 30 November 2026: 1 change", "Repair. Continued on a second line.",
        }, lines);
    }

    [Fact]
    public void The_repository_changelog_parses_and_leads_with_the_version_being_built()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "CHANGELOG.md");
        Assert.True(File.Exists(path), "CHANGELOG.md is not shipped beside the app");
        var e = Changelog.Parse(File.ReadAllText(path));
        Assert.True(e.Count > 40);
        Assert.All(e, x => Assert.NotEmpty(x.Changes));
        // a release must not go out without its own entry: the update offer would have nothing to show
        Assert.Equal(AppPaths.Version, e[0].Version);
    }
}
