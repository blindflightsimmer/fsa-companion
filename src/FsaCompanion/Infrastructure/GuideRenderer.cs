using System.Net;
using System.Text.RegularExpressions;

namespace FsaCompanion.Infrastructure;

/// <summary>
/// Turns the README that ships beside the exe into a plain, offline HTML page for Help, User guide: real headings
/// (H in browse mode jumps between them), lists, tables with header cells, and nothing else on the page. Handles
/// only the Markdown the README uses: # headings, paragraphs, - and 1. lists, | tables, **bold**, *italic*,
/// `code` and [links](url). In-page links (#first-start) work because every heading gets the GitHub-style id.
/// </summary>
public static class GuideRenderer
{
    public static string ToHtml(string markdown, string title)
    {
        var body = new StringBuilder();
        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        var para = new List<string>();
        string? listTag = null;
        var slugs = new Dictionary<string, int>(StringComparer.Ordinal);

        void FlushPara()
        {
            if (para.Count == 0) return;
            body.Append("<p>").Append(Inline(string.Join(" ", para))).Append("</p>\n");
            para.Clear();
        }
        void CloseList()
        {
            if (listTag == null) return;
            body.Append($"</{listTag}>\n");
            listTag = null;
        }

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            string t = line.Trim();
            if (t.Length == 0) { FlushPara(); CloseList(); continue; }

            var h = Regex.Match(t, @"^(#{1,6})\s+(.*)$");
            if (h.Success)
            {
                FlushPara(); CloseList();
                int level = h.Groups[1].Length;
                string text = h.Groups[2].Value;
                body.Append($"<h{level} id=\"{UniqueSlug(text, slugs)}\">{Inline(text)}</h{level}>\n");
                continue;
            }

            if (t.StartsWith('|'))
            {
                FlushPara(); CloseList();
                var rows = new List<string>();
                while (i < lines.Length && lines[i].Trim().StartsWith('|')) rows.Add(lines[i++].Trim());
                i--;
                body.Append(Table(rows));
                continue;
            }

            var bullet = Regex.Match(t, @"^[-*]\s+(.*)$");
            var number = Regex.Match(t, @"^\d+\.\s+(.*)$");
            if (bullet.Success || number.Success)
            {
                FlushPara();
                string tag = bullet.Success ? "ul" : "ol";
                if (listTag != tag) { CloseList(); body.Append($"<{tag}>\n"); listTag = tag; }
                body.Append("<li>").Append(Inline((bullet.Success ? bullet : number).Groups[1].Value)).Append("</li>\n");
                continue;
            }

            if (listTag != null && line.StartsWith("  "))
            {
                // a continuation line of the list item above
                int at = body.ToString().LastIndexOf("</li>", StringComparison.Ordinal);
                if (at >= 0) { body.Insert(at, " " + Inline(t)); continue; }
            }

            CloseList();
            para.Add(t);
        }
        FlushPara(); CloseList();

        return "<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n" +
               $"<title>{WebUtility.HtmlEncode(title)}</title>\n" +
               "<style>body{font-family:Segoe UI,sans-serif;max-width:52em;margin:2em auto;padding:0 1em;line-height:1.5}" +
               "table{border-collapse:collapse}th,td{border:1px solid #888;padding:.3em .6em;text-align:left}code{font-size:1.05em}</style>\n" +
               "</head>\n<body>\n<main>\n" + body + "</main>\n</body>\n</html>\n";
    }

    private static string Table(List<string> rows)
    {
        static string[] Cells(string row) => row.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray();
        var sb = new StringBuilder("<table>\n");
        bool hasHeader = rows.Count > 1 && Regex.IsMatch(rows[1], @"^\|?\s*:?-+");
        for (int r = 0; r < rows.Count; r++)
        {
            if (hasHeader && r == 1) continue;   // the --- separator row
            string cell = hasHeader && r == 0 ? "th" : "td";
            string scope = cell == "th" ? " scope=\"col\"" : "";
            sb.Append("<tr>");
            foreach (var c in Cells(rows[r])) sb.Append($"<{cell}{scope}>{Inline(c)}</{cell}>");
            sb.Append("</tr>\n");
        }
        return sb.Append("</table>\n").ToString();
    }

    /// <summary>Bold, italic, code and links, after HTML-encoding the text.</summary>
    public static string Inline(string text)
    {
        string s = WebUtility.HtmlEncode(text);
        s = Regex.Replace(s, @"`([^`]+)`", "<code>$1</code>");
        s = Regex.Replace(s, @"\[([^\]]+)\]\(([^)\s]+)\)", m => $"<a href=\"{Href(m.Groups[2].Value)}\">{m.Groups[1].Value}</a>");
        s = Regex.Replace(s, @"\*\*([^*]+)\*\*", "<strong>$1</strong>");
        s = Regex.Replace(s, @"(?<![*\w])\*([^*\s][^*]*)\*(?![*\w])", "<em>$1</em>");
        return s;
    }

    /// <summary>A link to another file of the repository goes to it on GitHub; web and in-page links stay.</summary>
    private static string Href(string href) =>
        href.StartsWith("http", StringComparison.OrdinalIgnoreCase) || href.StartsWith('#')
            ? href : "https://github.com/blindflightsimmer/fsa-companion/blob/main/" + href;

    /// <summary>The heading's id as GitHub numbers repeats: the first is plain, the next "-1", then "-2".</summary>
    public static string UniqueSlug(string heading, Dictionary<string, int> seen)
    {
        string slug = Slug(heading);
        if (!seen.TryGetValue(slug, out int n)) { seen[slug] = 0; return slug; }
        string numbered;
        do numbered = $"{slug}-{++n}"; while (seen.ContainsKey(numbered));
        seen[slug] = n;
        seen[numbered] = 0;
        return numbered;
    }

    /// <summary>The id GitHub gives a heading: lower case, punctuation dropped, spaces to hyphens.</summary>
    public static string Slug(string heading)
    {
        string s = Regex.Replace(heading.ToLowerInvariant(), @"[^\w\s-]", "");
        return Regex.Replace(s.Trim(), @"\s", "-");
    }
}
