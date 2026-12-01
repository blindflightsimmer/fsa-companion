namespace FsaCompanion.Services;

/// <summary>
/// The country an airport is in, from its ICAO code — the navigation database MSFS Blind Assist builds leaves its
/// city and country columns empty for MSFS 2024. The two-letter prefix decides where it is specific (UK is Ukraine,
/// not Russia), else the first letter where one country owns it (K, C, Y, Z). Null when the code says nothing
/// reliable; the caller then leaves the country out rather than guess.
/// </summary>
public static class IcaoCountries
{
    private static readonly Dictionary<string, string> Two = new(StringComparer.OrdinalIgnoreCase)
    {
        // Europe
        ["EB"] = "Belgium", ["ED"] = "Germany", ["ET"] = "Germany", ["EE"] = "Estonia", ["EF"] = "Finland", ["EG"] = "the United Kingdom",
        ["EH"] = "the Netherlands", ["EI"] = "Ireland", ["EK"] = "Denmark", ["EL"] = "Luxembourg", ["EN"] = "Norway", ["EP"] = "Poland",
        ["ES"] = "Sweden", ["EV"] = "Latvia", ["EY"] = "Lithuania", ["LA"] = "Albania", ["LB"] = "Bulgaria", ["LC"] = "Cyprus",
        ["LD"] = "Croatia", ["LE"] = "Spain", ["LF"] = "France", ["LG"] = "Greece", ["LH"] = "Hungary", ["LI"] = "Italy",
        ["LJ"] = "Slovenia", ["LK"] = "the Czech Republic", ["LL"] = "Israel", ["LM"] = "Malta", ["LN"] = "Monaco", ["LO"] = "Austria",
        ["LP"] = "Portugal", ["LQ"] = "Bosnia and Herzegovina", ["LR"] = "Romania", ["LS"] = "Switzerland", ["LT"] = "Turkey",
        ["LU"] = "Moldova", ["LW"] = "North Macedonia", ["LX"] = "Gibraltar", ["LY"] = "Serbia", ["LZ"] = "Slovakia",
        ["BI"] = "Iceland", ["BG"] = "Greenland", ["BK"] = "Kosovo",
        // the former Soviet Union
        ["UK"] = "Ukraine", ["UM"] = "Belarus", ["UB"] = "Azerbaijan", ["UD"] = "Armenia", ["UG"] = "Georgia", ["UA"] = "Kazakhstan",
        ["UC"] = "Kyrgyzstan", ["UT"] = "Central Asia",
        // Middle East and Africa
        ["OB"] = "Bahrain", ["OE"] = "Saudi Arabia", ["OI"] = "Iran", ["OJ"] = "Jordan", ["OK"] = "Kuwait", ["OL"] = "Lebanon",
        ["OM"] = "the United Arab Emirates", ["OO"] = "Oman", ["OP"] = "Pakistan", ["OR"] = "Iraq", ["OS"] = "Syria", ["OT"] = "Qatar",
        ["OA"] = "Afghanistan", ["OY"] = "Yemen", ["HE"] = "Egypt", ["HK"] = "Kenya", ["HA"] = "Ethiopia", ["HT"] = "Tanzania",
        ["HU"] = "Uganda", ["HL"] = "Libya", ["HS"] = "Sudan", ["FA"] = "South Africa", ["FM"] = "Madagascar", ["FI"] = "Mauritius",
        ["GM"] = "Morocco", ["DA"] = "Algeria", ["DT"] = "Tunisia", ["DN"] = "Nigeria", ["DG"] = "Ghana", ["GO"] = "Senegal",
        ["GC"] = "the Canary Islands", ["GV"] = "Cape Verde", ["FV"] = "Zimbabwe", ["FL"] = "Zambia", ["FN"] = "Angola",
        ["FY"] = "Namibia", ["FB"] = "Botswana", ["FQ"] = "Mozambique", ["FS"] = "the Seychelles", ["FW"] = "Malawi", ["FX"] = "Lesotho",
        ["FD"] = "Eswatini", ["FK"] = "Cameroon", ["FZ"] = "the Democratic Republic of the Congo", ["FC"] = "the Republic of the Congo",
        ["FO"] = "Gabon", ["FG"] = "Equatorial Guinea", ["FE"] = "the Central African Republic", ["FT"] = "Chad", ["FP"] = "Sao Tome and Principe",
        ["HR"] = "Rwanda", ["HB"] = "Burundi", ["HD"] = "Djibouti", ["HC"] = "Somalia", ["HH"] = "Eritrea", ["HJ"] = "South Sudan",
        ["DI"] = "Ivory Coast", ["DB"] = "Benin", ["DX"] = "Togo", ["DF"] = "Burkina Faso", ["DR"] = "Niger",
        ["GA"] = "Mali", ["GU"] = "Guinea", ["GL"] = "Liberia", ["GF"] = "Sierra Leone", ["GB"] = "the Gambia", ["GQ"] = "Mauritania",
        // Asia and the Pacific
        ["RJ"] = "Japan", ["RO"] = "Japan", ["RK"] = "South Korea", ["RC"] = "Taiwan", ["RP"] = "the Philippines",
        ["VH"] = "Hong Kong", ["VM"] = "Macau", ["VT"] = "Thailand", ["VV"] = "Vietnam", ["VL"] = "Laos", ["VD"] = "Cambodia",
        ["VY"] = "Myanmar", ["VG"] = "Bangladesh", ["VC"] = "Sri Lanka", ["VR"] = "the Maldives", ["VN"] = "Nepal", ["VQ"] = "Bhutan",
        ["VA"] = "India", ["VE"] = "India", ["VI"] = "India", ["VO"] = "India", ["WS"] = "Singapore", ["WM"] = "Malaysia",
        ["WB"] = "Malaysia", ["WI"] = "Indonesia", ["WA"] = "Indonesia", ["WR"] = "Indonesia", ["WQ"] = "Indonesia",
        ["ZK"] = "North Korea", ["ZM"] = "Mongolia", ["NZ"] = "New Zealand", ["NF"] = "Fiji", ["NT"] = "French Polynesia",
        ["NW"] = "New Caledonia", ["PH"] = "Hawaii, United States", ["PA"] = "Alaska, United States", ["PG"] = "Guam",
        // the Americas
        ["MM"] = "Mexico", ["MU"] = "Cuba", ["MK"] = "Jamaica", ["MD"] = "the Dominican Republic", ["MT"] = "Haiti",
        ["MY"] = "the Bahamas", ["MB"] = "the Turks and Caicos Islands", ["MW"] = "the Cayman Islands", ["MR"] = "Costa Rica",
        ["MP"] = "Panama", ["MG"] = "Guatemala", ["MH"] = "Honduras", ["MN"] = "Nicaragua", ["MS"] = "El Salvador", ["MZ"] = "Belize",
        ["TJ"] = "Puerto Rico", ["TI"] = "the US Virgin Islands", ["TU"] = "the British Virgin Islands", ["TN"] = "the Caribbean Netherlands",
        ["TB"] = "Barbados", ["TT"] = "Trinidad and Tobago", ["TF"] = "the French Antilles", ["TQ"] = "Anguilla", ["TA"] = "Antigua",
        ["TK"] = "Saint Kitts and Nevis", ["TL"] = "Saint Lucia", ["TV"] = "Saint Vincent", ["TG"] = "Grenada", ["TX"] = "Bermuda",
        ["SA"] = "Argentina", ["SB"] = "Brazil", ["SD"] = "Brazil", ["SN"] = "Brazil", ["SS"] = "Brazil", ["SW"] = "Brazil",
        ["SC"] = "Chile", ["SE"] = "Ecuador", ["SK"] = "Colombia", ["SP"] = "Peru", ["SL"] = "Bolivia", ["SG"] = "Paraguay",
        ["SU"] = "Uruguay", ["SV"] = "Venezuela", ["SY"] = "Guyana", ["SM"] = "Suriname", ["SO"] = "French Guiana",
    };

    private static readonly Dictionary<char, string> One = new()
    {
        ['K'] = "the United States", ['C'] = "Canada", ['Y'] = "Australia", ['Z'] = "China", ['U'] = "Russia",
    };

    public static string? CountryOf(string? icao)
    {
        if (string.IsNullOrWhiteSpace(icao) || icao.Trim().Length != 4 || !icao.All(char.IsLetter)) return null;
        string code = icao.Trim().ToUpperInvariant();
        if (Two.TryGetValue(code[..2], out var c)) return c;
        return One.TryGetValue(code[0], out var o) ? o : null;
    }
}
