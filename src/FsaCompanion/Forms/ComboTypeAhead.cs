namespace FsaCompanion.Forms;

/// <summary>
/// Typing in a closed list box of choices jumps to the choice that matches what was typed so far: "lp" goes to the
/// first airport starting LP, "lppt" lands on LPPT. Windows does this itself, but forgets the letters after about a
/// second, which is too short for a pilot typing a code while a screen reader echoes each key; here the letters are
/// kept for <see cref="KeepFor"/> after the last key. A choice that starts with the letters wins; otherwise one with a
/// word that starts with them ("At my airport (EGNX)" for "egnx", "Boeing 777-300ER" for "777").
/// </summary>
public static class ComboTypeAhead
{
    public static readonly TimeSpan KeepFor = TimeSpan.FromSeconds(2);

    /// <summary>The index of the choice the typed letters lead to, or -1 when none matches (pure).</summary>
    public static int Find(IReadOnlyList<string> items, string typed)
    {
        typed = typed.Trim();
        if (typed.Length == 0) return -1;
        // a type's ICAO code in brackets wins outright: "b738" is "Boeing 737-800 (B738)", and "a320" is the A320
        // even where "Airbus A320neo (A20N)" would be the first choice with a word starting A320
        string code = $"({typed})";
        for (int i = 0; i < items.Count; i++)
            if (items[i].EndsWith(code, StringComparison.OrdinalIgnoreCase)) return i;
        for (int i = 0; i < items.Count; i++)
            if (items[i].StartsWith(typed, StringComparison.OrdinalIgnoreCase)) return i;
        for (int i = 0; i < items.Count; i++)
        {
            string s = items[i];
            for (int at = s.IndexOf(typed, StringComparison.OrdinalIgnoreCase); at >= 0; at = s.IndexOf(typed, at + 1, StringComparison.OrdinalIgnoreCase))
                if (at == 0 || !char.IsLetterOrDigit(s[at - 1])) return i;
        }
        return -1;
    }

    /// <summary>
    /// The choice a key leads to from the one selected now (pure). One letter, or the same letter pressed again and
    /// again, steps through the choices that start with it and wraps, as Windows does: "b", "b", "b" walks every
    /// choice beginning with B. A run of different letters is <see cref="Find"/>. -1 when nothing matches.
    /// </summary>
    public static int Next(IReadOnlyList<string> items, string typed, int current)
    {
        typed = typed.Trim();
        if (typed.Length == 0) return -1;
        bool oneLetter = typed.All(c => char.ToUpperInvariant(c) == char.ToUpperInvariant(typed[0]));
        if (!oneLetter) return Find(items, typed);
        // "bb" is first a choice that really starts "BB"; with none, the next one starting with B
        if (typed.Length > 1)
            for (int i = 0; i < items.Count; i++)
                if (items[i].StartsWith(typed, StringComparison.OrdinalIgnoreCase)) return i;
        string letter = typed[..1];
        for (int step = 1; step <= items.Count; step++)
        {
            int i = ((current < 0 ? -1 : current) + step) % items.Count;
            if (items[i].StartsWith(letter, StringComparison.OrdinalIgnoreCase)) return i;
        }
        return Find(items, letter);
    }

    /// <summary>Gives a list box of choices the longer memory. Keys that are not letters, digits or a space (arrows,
    /// Enter, Escape, F4) are left to Windows.</summary>
    public static ComboBox Attach(ComboBox box)
    {
        string typed = "";
        DateTime last = DateTime.MinValue;
        box.KeyPress += (_, e) =>
        {
            if (char.IsControl(e.KeyChar)) return;
            var now = DateTime.UtcNow;
            if (now - last > KeepFor) typed = "";
            last = now;
            typed += e.KeyChar;
            e.Handled = true;
            var items = new List<string>(box.Items.Count);
            foreach (var it in box.Items) items.Add(box.GetItemText(it) ?? "");
            int i = Next(items, typed, box.SelectedIndex);
            if (i < 0 && typed.Length > 1)
            {
                // nothing matches the run of letters: start again from this key, as Windows does
                typed = e.KeyChar.ToString();
                i = Next(items, typed, box.SelectedIndex);
            }
            if (i >= 0 && i != box.SelectedIndex) box.SelectedIndex = i;
        };
        box.Leave += (_, _) => typed = "";
        return box;
    }
}
