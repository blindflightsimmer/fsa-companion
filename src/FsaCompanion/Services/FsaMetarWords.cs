using System.Globalization;
using System.Text.RegularExpressions;

namespace FsaCompanion.Services;

/// <summary>
/// Pure: a METAR or TAF in plain English, one fact per line, for the ACARS weather messages (a screen reader reads a
/// line at a time, and "BKN013" means nothing read aloud). Wind, visibility and runway visual range, weather,
/// cloud, temperature and dew point, pressure in both units, and the trend; a TAF as its periods ("From 09:00 to
/// 11:00 UTC, becoming: broken cloud at 600 feet"). Anything it does not know is left out rather than guessed.
/// </summary>
public static class FsaMetarWords
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The present weather of a METAR, one line per fact; empty when there is nothing readable.</summary>
    public static List<string> Metar(string? metar)
    {
        if (string.IsNullOrWhiteSpace(metar)) return new();
        var tokens = Tokens(metar);
        // drop the report's own header: METAR/SPECI, the station, the time, AUTO/COR
        int i = 0;
        while (i < tokens.Count && (tokens[i] is "METAR" or "SPECI" or "COR" or "AUTO" || Regex.IsMatch(tokens[i], @"^[A-Z]{4}$") && i < 2 || Regex.IsMatch(tokens[i], @"^\d{6}Z$"))) i++;
        var lines = new List<string>();
        var body = new List<string>();
        string? trend = null;
        for (; i < tokens.Count; i++)
        {
            string t = tokens[i];
            if (t == "RMK") break;
            if (t is "NOSIG") { trend = "No significant change expected in the next two hours."; break; }
            if (t is "TEMPO" or "BECMG")
            {
                var rest = Weather(tokens.Skip(i + 1).TakeWhile(x => x is not ("TEMPO" or "BECMG" or "RMK")).ToList());
                trend = (t == "TEMPO" ? "Temporarily within two hours: " : "Becoming within two hours: ") + (rest.Count > 0 ? string.Join("; ", rest) : "a change") + ".";
                break;
            }
            body.Add(t);
        }
        lines.AddRange(Weather(body, withTemperature: true));
        if (trend != null) lines.Add(trend);
        return lines.Select(Capital).ToList();
    }

    /// <summary>A TAF as its periods, each in words; empty when there is nothing readable.</summary>
    public static List<string> Taf(string? taf)
    {
        if (string.IsNullOrWhiteSpace(taf)) return new();
        var tokens = Tokens(taf);
        int i = 0;
        while (i < tokens.Count && (tokens[i] is "TAF" or "AMD" or "COR" || Regex.IsMatch(tokens[i], @"^[A-Z]{4}$") && i < 3 || Regex.IsMatch(tokens[i], @"^\d{6}Z$"))) i++;
        var lines = new List<string>();
        string label = "";
        var segment = new List<string>();
        void Flush()
        {
            var w = Weather(segment);
            if (w.Count > 0) lines.Add(Capital($"{label}{string.Join("; ", w)}."));
            segment.Clear();
        }
        for (; i < tokens.Count; i++)
        {
            string t = tokens[i];
            if (t == "RMK") break;
            var validity = Regex.Match(t, @"^(\d{2})(\d{2})/(\d{2})(\d{2})$");
            if (validity.Success && segment.Count == 0)
            {
                string period = $"from {Day(validity.Groups[1].Value, validity.Groups[2].Value)} to {Day(validity.Groups[3].Value, validity.Groups[4].Value)}";
                label = label.Length == 0 ? $"Forecast {period}: " : label.Replace("{period}", period);
                continue;
            }
            var fm = Regex.Match(t, @"^FM(\d{2})(\d{2})(\d{2})$");
            if (fm.Success) { Flush(); label = $"From {Day(fm.Groups[1].Value, fm.Groups[2].Value, fm.Groups[3].Value)}: "; continue; }
            if (t is "BECMG" or "TEMPO" || t.StartsWith("PROB", StringComparison.Ordinal))
            {
                Flush();
                string kind = t switch
                {
                    "BECMG" => "becoming",
                    "TEMPO" => "temporarily",
                    _ => $"{t[4..]} percent chance of",
                };
                // PROB30 TEMPO: one label
                if (t.StartsWith("PROB", StringComparison.Ordinal) && i + 1 < tokens.Count && tokens[i + 1] == "TEMPO") { kind = $"{t[4..]} percent chance, temporarily"; i++; }
                label = $"{{period}}, {kind}: ";
                // the period follows the group word
                if (i + 1 < tokens.Count && Regex.Match(tokens[i + 1], @"^(\d{2})(\d{2})/(\d{2})(\d{2})$") is { Success: true } p)
                {
                    label = label.Replace("{period}", $"From {Day(p.Groups[1].Value, p.Groups[2].Value)} to {Day(p.Groups[3].Value, p.Groups[4].Value)}");
                    i++;
                }
                else label = label.Replace("{period}, ", "").Replace("{period}", "");
                continue;
            }
            segment.Add(t);
        }
        Flush();
        return lines;
    }

    /// <summary>The weather groups in words: wind, visibility, runway visual range, weather, cloud (and temperature
    /// and pressure for a METAR).</summary>
    private static List<string> Weather(List<string> tokens, bool withTemperature = false)
    {
        var l = new List<string>();
        var clouds = new List<string>();
        var weather = new List<string>();
        for (int i = 0; i < tokens.Count; i++)
        {
            string t = tokens[i];
            if (Wind(t) is { } wind) { l.Add(wind); continue; }
            var vrb = Regex.Match(t, @"^(\d{3})V(\d{3})$");
            if (vrb.Success) { l.Add($"wind varying between {vrb.Groups[1].Value} and {vrb.Groups[2].Value}"); continue; }
            if (t == "CAVOK") { l.Add("visibility 10 kilometres or more, no cloud below 5,000 feet and no significant weather (CAVOK)"); continue; }
            if (Regex.IsMatch(t, @"^\d{4}(NDV)?$"))
            {
                int m = int.Parse(t[..4], Inv);
                l.Add(m >= 9999 ? "visibility 10 kilometres or more" : m >= 5000 ? $"visibility {m / 1000} kilometres" : $"visibility {m.ToString("N0", Inv)} metres");
                continue;
            }
            var sm = Regex.Match(t, @"^([MP])?(\d+)(?:/(\d+))?SM$");
            if (sm.Success)
            {
                double miles = sm.Groups[3].Success ? double.Parse(sm.Groups[2].Value, Inv) / Math.Max(1, double.Parse(sm.Groups[3].Value, Inv)) : double.Parse(sm.Groups[2].Value, Inv);
                // "1 1/2SM" is two groups: the whole mile before the fraction (it was dropped, reading half a mile)
                if (sm.Groups[3].Success && i > 0 && Regex.IsMatch(tokens[i - 1], @"^\d$")) miles += int.Parse(tokens[i - 1], Inv);
                l.Add($"visibility {(sm.Groups[1].Value == "P" ? "more than " : sm.Groups[1].Value == "M" ? "less than " : "")}{miles.ToString("0.##", Inv)} statute miles");
                continue;
            }
            var rvr = Regex.Match(t, @"^R(\d{2}[LCR]?)/([MP])?(\d{4})(?:V([MP])?(\d{4}))?(FT)?([UDN])?$");
            if (rvr.Success)
            {
                string unit = rvr.Groups[6].Success ? "feet" : "metres";
                string range = rvr.Groups[5].Success ? $"{int.Parse(rvr.Groups[3].Value, Inv).ToString("N0", Inv)} to {int.Parse(rvr.Groups[5].Value, Inv).ToString("N0", Inv)}" : int.Parse(rvr.Groups[3].Value, Inv).ToString("N0", Inv);
                l.Add($"runway {rvr.Groups[1].Value} visual range {range} {unit}");
                continue;
            }
            if (Cloud(t) is { } c) { clouds.Add(c); continue; }
            if (t is "NSC" or "NCD" or "SKC" or "CLR") { clouds.Add("no significant cloud"); continue; }
            if (t == "NSW") { weather.Add("no significant weather"); continue; }
            if (withTemperature && Regex.Match(t, @"^(M?\d{2})/(M?\d{2})?$") is { Success: true } tm)
            {
                l.Add($"temperature {Degrees(tm.Groups[1].Value)}" + (tm.Groups[2].Success && tm.Groups[2].Value.Length > 0 ? $", dew point {Degrees(tm.Groups[2].Value)}" : ""));
                continue;
            }
            if (withTemperature && Regex.Match(t, @"^Q(\d{4})$") is { Success: true } q)
            {
                int hpa = int.Parse(q.Groups[1].Value, Inv);
                l.Add($"pressure {hpa} hectopascals ({(hpa * 0.0295299830714).ToString("0.00", Inv)} inches)");
                continue;
            }
            if (withTemperature && Regex.Match(t, @"^A(\d{4})$") is { Success: true } a)
            {
                double inches = int.Parse(a.Groups[1].Value, Inv) / 100.0;
                l.Add($"pressure {inches.ToString("0.00", Inv)} inches ({Math.Round(inches / 0.0295299830714).ToString(Inv)} hectopascals)");
                continue;
            }
            if (Phenomenon(t) is { } w) weather.Add(w);
        }
        if (weather.Count > 0) l.Add(string.Join(", ", weather));
        if (clouds.Count > 0) l.Add("cloud: " + string.Join(", ", clouds));
        // temperature and pressure last, as a pilot reads a METAR
        return l.OrderBy(x => x.StartsWith("temperature", StringComparison.Ordinal) ? 1 : x.StartsWith("pressure", StringComparison.Ordinal) ? 2 : 0).ToList();
    }

    private static string? Wind(string t)
    {
        var w = Regex.Match(t, @"^(\d{3}|VRB)(\d{2,3})(?:G(\d{2,3}))?(KT|MPS|KMH)$");
        if (!w.Success) return null;
        double k = w.Groups[4].Value switch { "MPS" => 1.94384, "KMH" => 0.539957, _ => 1 };
        int speed = (int)Math.Round(int.Parse(w.Groups[2].Value, Inv) * k);
        if (speed == 0) return "wind calm";
        string dir = w.Groups[1].Value == "VRB" ? "variable" : w.Groups[1].Value;
        string gust = w.Groups[3].Success ? $" gusting {(int)Math.Round(int.Parse(w.Groups[3].Value, Inv) * k)}" : "";
        return $"wind {dir} at {speed} knots{gust}";
    }

    private static string? Cloud(string t)
    {
        var c = Regex.Match(t, @"^(FEW|SCT|BKN|OVC|VV)(\d{3}|///)(CB|TCU|///)?$");
        if (!c.Success) return null;
        string amount = c.Groups[1].Value switch { "FEW" => "few", "SCT" => "scattered", "BKN" => "broken", "OVC" => "overcast", _ => "sky obscured, vertical visibility" };
        string height = c.Groups[2].Value == "///" ? "at an unknown height" : $"at {(int.Parse(c.Groups[2].Value, Inv) * 100).ToString("N0", Inv)} feet";
        string type = c.Groups[3].Value switch { "CB" => " (thunderstorm cloud)", "TCU" => " (towering cumulus)", _ => "" };
        return $"{amount} {height}{type}";
    }

    private static readonly Dictionary<string, string> Codes = new()
    {
        ["MI"] = "shallow", ["BC"] = "patches of", ["PR"] = "partial", ["DR"] = "drifting", ["BL"] = "blowing", ["SH"] = "showers of",
        ["TS"] = "thunderstorm", ["FZ"] = "freezing", ["DZ"] = "drizzle", ["RA"] = "rain", ["SN"] = "snow", ["SG"] = "snow grains",
        ["PL"] = "ice pellets", ["GR"] = "hail", ["GS"] = "small hail", ["UP"] = "unknown precipitation", ["BR"] = "mist", ["FG"] = "fog",
        ["FU"] = "smoke", ["VA"] = "volcanic ash", ["DU"] = "dust", ["SA"] = "sand", ["HZ"] = "haze", ["PY"] = "spray", ["PO"] = "dust whirls",
        ["SQ"] = "squalls", ["FC"] = "funnel cloud", ["SS"] = "sandstorm", ["DS"] = "duststorm",
    };

    private static string? Phenomenon(string t)
    {
        var m = Regex.Match(t, @"^([-+]|VC)?((?:MI|BC|PR|DR|BL|SH|TS|FZ|DZ|RA|SN|SG|PL|GR|GS|UP|BR|FG|FU|VA|DU|SA|HZ|PY|PO|SQ|FC|SS|DS)+)$");
        if (!m.Success) return null;
        var parts = Regex.Matches(m.Groups[2].Value, "..").Select(x => Codes[x.Value]).ToList();
        string words = string.Join(" ", parts);
        if (words == "thunderstorm" || parts.Count > 1 && parts[0] == "thunderstorm") words = parts.Count == 1 ? "thunderstorm" : "thunderstorm with " + string.Join(" ", parts.Skip(1));
        string intensity = m.Groups[1].Value switch { "-" => "light ", "+" => "heavy ", _ => "" };
        string near = m.Groups[1].Value == "VC" ? " in the vicinity" : "";
        return $"{intensity}{words}{near}".Replace("showers of rain", "rain showers").Replace("showers of snow", "snow showers");
    }

    private static List<string> Tokens(string text) =>
        text.ToUpperInvariant().Split(new[] { ' ', '\n', '\r', '\t', '=' }, StringSplitOptions.RemoveEmptyEntries).ToList();

    private static string Degrees(string v) => v.StartsWith('M') ? $"minus {int.Parse(v[1..], Inv)}" : int.Parse(v, Inv).ToString(Inv);

    /// <summary>A day and time: hour 24 is the END of that day ("the 12th at 24:00 UTC"), never 00:00 of the same day,
    /// which made a forecast valid 1206/1224 end before it began.</summary>
    private static string Day(string day, string hour, string minute = "00") =>
        $"the {Ordinal(int.Parse(day, Inv))} at {Math.Min(24, int.Parse(hour, Inv)).ToString("00", Inv)}:{minute} UTC";

    private static string Ordinal(int d) => d + (d % 100 is 11 or 12 or 13 ? "th" : (d % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
