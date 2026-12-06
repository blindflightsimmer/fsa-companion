using System.Drawing;
using System.Text.RegularExpressions;

namespace FsaCompanion.Services;

/// <summary>A painted line of the client's page.</summary>
public sealed record FsaLine(string Text, int Top, int Bottom, string Label);

/// <summary>A client control as BA presents it: a proper name, what it does, and whether to confirm first.</summary>
public sealed record FsaPageControl(FsaControl Control, string Name, string Description, string? Confirm, bool InContent);

public sealed record FsaPage(string Title, IReadOnlyList<string> Pilot, IReadOnlyList<FsaLine> Lines, IReadOnlyList<FsaPageControl> Controls)
{
    /// <summary>The penalty/event lines listed under "Penalties/Events:" on the Flying page.</summary>
    public IReadOnlyList<string> PenaltyLines
    {
        get
        {
            int i = Lines.ToList().FindIndex(l => l.Text.StartsWith("Penalties", StringComparison.OrdinalIgnoreCase));
            return i < 0 ? Array.Empty<string>() : Lines.Skip(i + 1).Select(l => l.Text).ToList();
        }
    }
}

/// <summary>
/// Builds the readable page from one capture's OCR words plus the live controls. Layout constants are the client's
/// fixed 600x380 skin (v2.6.2, measured from captures 2026-11-27): the pilot panel on the left (x 18-185, y 104-215),
/// the page's white-on-blue title bar (x 192-582, y 84-104) and its body (y 104-366), navigation buttons below the
/// pilot panel (x &lt; 190). The Flying page lays its debug values out in TWO columns split near x 360; those are read
/// column by column, one fact per line.
/// </summary>
public static class FsaPageBuilder
{
    public static readonly Rectangle PilotArea = new(18, 104, 168, 112);
    public static readonly Rectangle TitleArea = new(192, 84, 390, 20);
    public static readonly Rectangle BodyArea = new(192, 104, 394, 263);
    private const int ColumnSplitX = 355, SegmentGap = 14, RowTolerance = 6;

    /// <summary>The regions to OCR, the title bar inverted.</summary>
    public static IReadOnlyList<(Rectangle area, bool inverted)> OcrRegions { get; } = new[]
    {
        (PilotArea, false), (TitleArea, true), (BodyArea, false),
    };

    /// <summary>Window chrome (minimise, restore, close) — never presented.</summary>
    private static readonly HashSet<int> ChromeIds = new() { 2, 12, 13 };

    public static FsaPage Build(IReadOnlyList<FsaWord> words, IReadOnlyList<FsaControl> controls)
    {
        string title = Snap(Tidy(string.Join(" ", Rows(words.Where(w => In(TitleArea, w))).Select(r => r.text))), KnownTitles);
        var pilot = Rows(words.Where(w => In(PilotArea, w))).Select(r => FixLabel(Numbers(Tidy(r.text)))).Where(t => t.Length > 0).ToList();
        var lines = BodyLines(words.Where(w => In(BodyArea, w)).ToList());

        var presented = new List<FsaPageControl>();
        foreach (var c in controls.Where(c => !ChromeIds.Contains(c.Id) && c.Kind != FsaControlKind.Other)
                     .OrderBy(c => c.Bounds.X < 190 ? 1 : 0).ThenBy(c => c.Bounds.Y).ThenBy(c => c.Bounds.X))
        {
            bool inContent = c.Bounds.X >= 190;
            FsaLine? row = inContent ? NearestRow(lines, c.Bounds) : null;
            presented.Add(Present(c, row?.Label ?? "", inContent));
        }
        return new FsaPage(title, pilot, lines, presented);
    }

    private static bool In(Rectangle r, FsaWord w) => r.Contains(w.X + w.W / 2, w.Y + w.H / 2);

    /// <summary>Where the pilot panel's values start (the labels end before it).</summary>
    internal const int PilotValueX = 78;

    /// <summary>
    /// The lines of pilot-panel labels ("Budget:") that came back with no value beside them, in window coordinates,
    /// to be read again on their own (<see cref="FsaOcr.ReadEnlargedAsync"/>): the whole line, label and all, which
    /// Windows OCR reads far more reliably than the value cropped alone. The panel's shaded right edge is left out.
    /// </summary>
    public static List<Rectangle> MissingPilotValues(IReadOnlyList<FsaWord> words)
    {
        var inBox = words.Where(w => In(PilotArea, w)).ToList();
        var missing = new List<Rectangle>();
        foreach (var label in inBox.Where(w => w.X < PilotValueX && w.Text.EndsWith(':')))
        {
            int cy = label.Y + label.H / 2;
            if (inBox.Any(w => HasValueOn(w, cy))) continue;
            int top = Math.Max(PilotArea.Top, cy - 11);
            missing.Add(new Rectangle(PilotArea.Left + 2, top, PilotArea.Width - 6, Math.Min(22, PilotArea.Bottom - top)));
        }
        return missing;
    }

    /// <summary>The words of a second read that are the value on the missing line (its label is already there).</summary>
    public static List<FsaWord> PilotValueWords(IReadOnlyList<FsaWord> again, Rectangle line)
    {
        int cy = line.Y + line.Height / 2;
        return again.Where(w => HasValueOn(w, cy)).ToList();
    }

    private static bool HasValueOn(FsaWord w, int cy) => w.X >= PilotValueX - 2 && Math.Abs(w.Y + w.H / 2 - cy) <= RowTolerance;

    private static FsaLine? NearestRow(IReadOnlyList<FsaLine> lines, Rectangle b)
    {
        int cy = b.Y + b.Height / 2;
        return lines.Where(l => cy >= l.Top - RowTolerance - 4 && cy <= l.Bottom + RowTolerance + 4)
            .OrderBy(l => Math.Abs((l.Top + l.Bottom) / 2 - cy)).FirstOrDefault();
    }

    /// <summary>Words grouped into rows by vertical centre, each row split into segments at wide gaps.</summary>
    private static List<(int top, int bottom, List<(int x, string text, bool red)> segs, string text)> Rows(IEnumerable<FsaWord> words)
    {
        var rows = new List<(int top, int bottom, List<FsaWord> ws)>();
        foreach (var w in words.OrderBy(w => w.Y + w.H / 2.0))
        {
            int cy = w.Y + w.H / 2;
            int i = rows.FindIndex(r => Math.Abs((r.top + r.bottom) / 2 - cy) <= RowTolerance);
            if (i < 0) rows.Add((w.Y, w.Y + w.H, new List<FsaWord> { w }));
            else
            {
                var r = rows[i];
                r.ws.Add(w);
                rows[i] = (Math.Min(r.top, w.Y), Math.Max(r.bottom, w.Y + w.H), r.ws);
            }
        }
        var result = new List<(int, int, List<(int, string, bool)>, string)>();
        foreach (var r in rows.OrderBy(r => r.top))
        {
            var segs = new List<(int x, string text, bool red)>();
            int lastRight = int.MinValue;
            foreach (var w in r.ws.OrderBy(w => w.X))
            {
                if (segs.Count == 0 || w.X - lastRight > SegmentGap) segs.Add((w.X, w.Text, w.Red));
                else { var s = segs[^1]; segs[^1] = (s.x, s.text + " " + w.Text, s.red && w.Red); }
                lastRight = w.X + w.W;
            }
            result.Add((r.top, r.bottom, segs, string.Join(" ", segs.Select(s => s.text))));
        }
        return result;
    }

    private static List<FsaLine> BodyLines(List<FsaWord> words)
    {
        var rows = Rows(words);
        var lines = new List<FsaLine>();
        var rightColumn = new List<FsaLine>();
        void FlushRight() { lines.AddRange(rightColumn); rightColumn.Clear(); }

        foreach (var (top, bottom, segs, _) in rows)
        {
            int split = segs.FindIndex(s => s.x >= ColumnSplitX);
            // a second LABEL to the right (starts with a letter), not a value of the left label ("44300 kg", "(Over ...")
            bool twoColumns = split > 0 && segs.Take(split).Any(s => s.text.Contains(':'))
                              && segs[split].text.Length > 0 && char.IsLetter(segs[split].text[0]);
            if (twoColumns)
            {
                lines.Add(MakeLine(segs.Take(split).ToList(), top, bottom));
                rightColumn.Add(MakeLine(segs.Skip(split).ToList(), top, bottom));
            }
            else
            {
                FlushRight();
                lines.Add(MakeLine(segs, top, bottom));
            }
        }
        FlushRight();
        return lines.Where(l => l.Text.Length > 0).ToList();
    }

    private static FsaLine MakeLine(List<(int x, string text, bool red)> segs, int top, int bottom)
    {
        var parts = segs.Select(s => s.red ? s.text + " (in red)" : s.text);
        string text = FixLabel(Numbers(Tidy(string.Join(" ", parts))));
        string first = FixLabel(Tidy(segs.Count > 0 ? segs[0].text : ""));
        int colon = first.IndexOf(':');
        string label = (colon > 0 ? first[..colon] : first).Trim();
        // "Passengers: 161 x 102 kg" puts the count in the label's own segment; keep the words only
        label = Regex.Replace(label, @"[:]?\s+[\d.,]+.*$", "").Trim();
        label = Snap(Tidy(label), KnownLabels);
        return new FsaLine(text, top, bottom, label);
    }

    /// <summary>OCR artefacts: the bullet the location's icon reads as, doubled spaces, a spaced colon.</summary>
    internal static string Tidy(string s)
    {
        s = s.Replace("•", "").Replace(" :", ":");
        s = Regex.Replace(s, @"\s{2,}", " ");
        return s.Trim();
    }

    /// <summary>The client's page titles (v2.6.2 captures + the program's own strings).</summary>
    internal static readonly string[] KnownTitles =
    {
        "Home - News", "Checklist", "Options", "Flight Information", "Confirm Flight", "Flying", "Refuel Aircraft", "Fuel",
        "Divert", "Flight Report", "Report - Route", "Report - Penalties/Events", "Estimated Report - Finances", "Login", "Update",
    };

    /// <summary>Labels the client paints (captures 2026-11-27 + FSAirlines.exe strings).</summary>
    internal static readonly string[] KnownLabels =
    {
        "Name", "Surname", "Rank", "Location", "Budget", "Flight Simulator", "Flight booked",
        "Dry Operating Weight", "Passengers", "Cargo", "Crew", "Zero Fuel Weight", "Simulator ZFW", "Initial Fuel", "Additional Fuel",
        "Total Fuel", "Reserve Fuel", "Maximum Payload", "Take Off Weight", "Max Take Off Weight", "Landing weight", "Current weight",
        "Flight State", "Destination", "Distance", "Bearing", "Parking Brakes", "Fuel", "Speed (IAS)", "Speed (GS)",
        "Altitude (above ground)", "Altitude (std)", "Sim Rate", "Landing Gear", "Penalties/Events", "Debug Information",
        "General Client Settings", "In Flight Settings", "Automatic login at startup", "Aircraft fueling method", "Play sounds",
        "Flight Simulator interface", "Flight monitor tracking", "Display text in Flight Simulator", "Disable minor penalties",
        "Enable autosave (beta)", "Fuel Price", "Fuel(tanked)", "Zero Fuel Weight",
    };

    /// <summary>The known string within a fifth of its length in edits of <paramref name="s"/> (case-insensitive), else s.</summary>
    internal static string Snap(string s, IEnumerable<string> known)
    {
        if (s.Length < 3) return s;
        string best = s; int bestD = int.MaxValue;
        foreach (var k in known)
        {
            int d = Levenshtein(s.ToLowerInvariant(), k.ToLowerInvariant());
            if (d < bestD) { bestD = d; best = k; }
        }
        return bestD <= (best.Length >= 6 ? Math.Max(2, best.Length / 4) : 1) ? best : s;
    }

    /// <summary>Corrects the label at the start of a line ("Parging Brakes: true" → "Parking Brakes: true").</summary>
    internal static string FixLabel(string line)
    {
        int colon = line.IndexOf(':');
        if (colon <= 0)
        {
            // the OCR reads a colon as a full stop or semicolon now and then ("Landing Geer. Down")
            int dot = line.IndexOfAny(new[] { '.', ';' });
            if (dot > 2 && dot + 1 < line.Length && line[dot + 1] == ' ' && !char.IsDigit(line[dot - 1])
                && KnownLabels.Contains(Snap(line[..dot].Trim(), KnownLabels)))
                colon = dot;
            else
                return Snap(line, KnownLabels) is var whole && KnownLabels.Contains(whole) ? whole : line;
        }
        string head = line[..colon].Trim(), rest = line[(colon + 1)..].Trim();
        string fixedHead = Snap(head, KnownLabels);
        return rest.Length > 0 ? $"{fixedHead}: {rest}" : $"{fixedHead}:";
    }

    /// <summary>Inside figures the OCR reads 0 as O and 1 as I or l; money is "v$" (read "vs"/"vS"/"VS").</summary>
    internal static string Numbers(string s)
    {
        s = Regex.Replace(s, @"(?<![A-Za-z])[0-9OoIl][0-9OoIl,.]*[0-9OoIl](?![A-Za-z])", m =>
            m.Value.Any(char.IsDigit) ? m.Value.Replace('O', '0').Replace('o', '0').Replace('I', '1').Replace('l', '1') : m.Value);
        s = Regex.Replace(s, @"(?<![A-Za-z0-9])[Oo](?=\s*(kg|knots|ft|lbs)\b)", "0");
        s = Regex.Replace(s, @"(?<![A-Za-z0-9])[Il](?=\s*(kg|knots|ft|lbs)\b)", "1");
        s = Regex.Replace(s, @"(\d)\s*[vV][sS$](?=/|\b|$)", "$1 v$");
        return s;
    }

    internal static int Levenshtein(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length];
    }

    private static readonly Dictionary<int, string> KnownNames = new()
    {
        [201] = "Automatic login at startup",
        [205] = "Play sounds",
        [202] = "Flight monitor tracking",
        [203] = "Display text in Flight Simulator",
        [207] = "Disable minor penalties",
        [210] = "Deliver packages",
        [301] = "Flight Simulator interface",
        [302] = "Aircraft fueling method",
        [303] = "Enable autosave (beta)",
        [101] = "FS Airlines username",
        [102] = "FS Airlines password",
        [116] = "Comment for the report",
    };

    private static readonly Dictionary<string, (string desc, string? confirm)> NavButtons = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Exit"] = ("Closes the FS Airlines client.", "Close the FS Airlines client?"),
        ["End flight"] = ("Ends the FS Airlines flight and builds the report.", "End the FS Airlines flight now? Make sure you are parked with the parking brake set."),
        ["Divert!"] = ("Opens the divert page, to land somewhere other than the booked destination.", null),
        ["Confirm Divert"] = ("Confirms the diversion.", "Confirm the diversion?"),
        ["High Speed Approved"] = ("Use only when ATC clears you above 250 knots below 10,000 feet. FS Airlines records it in the report.",
            "Tell FS Airlines that ATC approved high speed below 10,000 feet? It is recorded in the report."),
        ["Delete Report"] = ("Deletes the saved report on this computer. Only do this once the flight shows on the FS Airlines website.", "Delete the saved report?"),
        ["Delete Flight"] = ("Deletes the saved, aborted flight.", "Delete the saved flight?"),
        ["Fuel Up!"] = ("Sets the fuel in the simulator to the figures entered.", null),
        ["Load Initial Fuel!"] = ("Loads the aircraft's initial fuel.", null),
        ["Upload Report"] = ("Sends the saved report to FS Airlines.", null),
        ["Continue Flight"] = ("Continues the saved, aborted flight.", null),
    };

    internal static FsaPageControl Present(FsaControl c, string rowLabel, bool inContent)
    {
        string text = c.Text.Trim();
        if (KnownNames.TryGetValue(c.Id, out var known))
        {
            string desc = c.Id == 207 ? "FS Airlines takes 10 percent off the rating when this is on." : "";
            return new FsaPageControl(c, known, desc, null, inContent);
        }
        if (c.Kind == FsaControlKind.Button && inContent)
        {
            if (text.Equals("Change", StringComparison.OrdinalIgnoreCase))
            {
                if (rowLabel.StartsWith("Passengers", StringComparison.OrdinalIgnoreCase))
                    return new(c, "Offload passengers to fit maximum take-off weight",
                        "Cuts the passengers down to what fits under the maximum take-off weight. Only going Back and pressing Fly! again undoes it.",
                        "Offload passengers to fit the maximum take-off weight? Only Back and Fly! again undoes it.", true);
                if (rowLabel.StartsWith("Cargo", StringComparison.OrdinalIgnoreCase))
                    return new(c, "Offload cargo to fit maximum take-off weight",
                        "Cuts the cargo down to what fits under the maximum take-off weight. Only going Back and pressing Fly! again undoes it.",
                        "Offload cargo to fit the maximum take-off weight? Only Back and Fly! again undoes it.", true);
                return new(c, rowLabel.Length > 0 ? $"Change {rowLabel}" : "Change", "", null, true);
            }
            if (text == "+") return new(c, rowLabel.Length > 0 ? $"Increase {rowLabel}" : "Increase", "", null, true);
            if (text == "-") return new(c, rowLabel.Length > 0 ? $"Decrease {rowLabel}" : "Decrease", "", null, true);
        }
        if (c.Kind is FsaControlKind.Edit or FsaControlKind.ComboBox or FsaControlKind.CheckBox)
            return new(c, rowLabel.Length > 0 ? rowLabel : (text.Length > 0 && c.Kind == FsaControlKind.CheckBox ? text : "Unlabelled field"), "", null, inContent);

        var nav = NavButtons.TryGetValue(text, out var n) ? n : ("", null);
        return new(c, text.Length > 0 ? text : "Unlabelled button", nav.desc, nav.confirm, inContent);
    }
}
