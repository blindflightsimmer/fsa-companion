using FsaCompanion.Infrastructure;

namespace FsaCompanion.Tests;

public class GuideRendererTests
{
    [Fact]
    public void Headings_lists_tables_and_inline_marks_render_as_html()
    {
        string md = "# Title\n\nSome **bold** and *\"quoted\"* text with `code`.\n\n## First start\n\n1. One\n2. Two\n\n- A\n- B [link](#first-start)\n\n| Key | What |\n|---|---|\n| F1 | Guide |\n";
        string html = GuideRenderer.ToHtml(md, "Guide");
        Assert.Contains("<h1 id=\"title\">Title</h1>", html);
        Assert.Contains("<h2 id=\"first-start\">First start</h2>", html);
        Assert.Contains("<strong>bold</strong>", html);
        Assert.Contains("<em>&quot;quoted&quot;</em>", html);
        Assert.Contains("<code>code</code>", html);
        Assert.Contains("<ol>\n<li>One</li>\n<li>Two</li>\n</ol>", html);
        Assert.Contains("<a href=\"#first-start\">link</a>", html);
        Assert.Contains("<th scope=\"col\">Key</th>", html);
        Assert.Contains("<td>F1</td><td>Guide</td>", html);
        Assert.DoesNotContain("---", html);
    }

    [Fact]
    public void Repository_links_point_at_github_and_web_links_stay()
    {
        string html = GuideRenderer.Inline("[design](docs/design.md) and [site](https://example.com)");
        Assert.Contains("href=\"https://github.com/blindflightsimmer/fsa-companion/blob/main/docs/design.md\"", html);
        Assert.Contains("href=\"https://example.com\"", html);
    }

    /// <summary>The shipped README: every heading the contents list links to must exist on the rendered page.</summary>
    [Fact]
    public void The_readme_contents_links_all_land_on_a_heading()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "README.md"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        string md = File.ReadAllText(Path.Combine(dir!, "README.md"));
        string html = GuideRenderer.ToHtml(md, "Guide");
        var targets = System.Text.RegularExpressions.Regex.Matches(html, "href=\"#([^\"]+)\"").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.NotEmpty(targets);
        foreach (var t in targets) Assert.Contains($"id=\"{t}\"", html);
    }

    [Fact]
    public void The_bvi_policy_renders_with_no_dokuwiki_markup_left()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "docs", "bvi-virtual-policy.md"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        string md = File.ReadAllText(Path.Combine(dir!, "docs", "bvi-virtual-policy.md"));
        foreach (var dokuwiki in new[] { "====", "[[", "{{" }) Assert.DoesNotContain(dokuwiki, md);
        string html = GuideRenderer.ToHtml(md, "BVI virtual policy");
        Assert.Contains("<h1 id=\"bvi-virtual-policy\">BVI virtual policy</h1>", html);
        Assert.Contains("<h2 id=\"flights-that-must-not-be-submitted\">Flights that must not be submitted</h2>", html);
        Assert.Contains("href=\"https://www.fsairlines.net/\"", html);
        Assert.Contains("<ol>", html);   // the after-landing check is a numbered list
        Assert.Contains("<th scope=\"col\">Rule</th><th scope=\"col\">In short</th>", html);   // the at-a-glance table has real header cells
        Assert.Contains("<strong>800 feet per minute</strong>", html);
        Assert.DoesNotContain("reposition", md, StringComparison.OrdinalIgnoreCase);   // the airline no longer repositions
    }
}

/// <summary>Manual: FSA_GUIDE_OUT=path writes the rendered README there, to look at the page.</summary>
public class GuideRenderProbe
{
    [Fact]
    public void Write_the_guide()
    {
        string? outPath = Environment.GetEnvironmentVariable("FSA_GUIDE_OUT");
        if (string.IsNullOrEmpty(outPath)) return;
        string? dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "README.md"))) dir = Path.GetDirectoryName(dir);
        File.WriteAllText(outPath, GuideRenderer.ToHtml(File.ReadAllText(Path.Combine(dir!, "README.md")), "FSA Companion user guide"));
    }
}
