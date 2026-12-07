namespace FsaCompanion.NavData;

/// <summary>
/// One parking position from the navigation database's <c>parking</c> table. <see cref="RadiusFt"/> is FEET (the
/// navdata radius, a round metre bucket rendered in feet: it holds half the largest wingspan the stand takes).
/// <see cref="Identity"/> names the stand exactly as MSFS Blind Assist's taxi and gate lists do, so a pilot told
/// "Spot 5" finds "Spot 5" there.
/// </summary>
public sealed record NavStand(string RawName, int Number, string Suffix, string Type, double Latitude, double Longitude,
    double HeadingTrue, double RadiusFt, bool HasJetway, string AirlineCodes)
{
    public double RadiusM => RadiusFt * 0.3048;

    public bool IsGate => Type is "GS" or "GM" or "GL" or "GH" or "GE";
    public bool IsCargo => Type == "RC";
    public bool IsGaRamp => Type is "RGA" or "RGAS" or "RGAM" or "RGAL" or "RE";

    /// <summary>The database gave the stand a position. A missing latitude or longitude is read as 0, and a stand
    /// "at" 0, 0 can never be checked against the traffic parked around it, so it is never offered.</summary>
    public bool HasPosition => Latitude != 0 || Longitude != 0;

    /// <summary>Fuel boxes, vehicle parking, military ramps, docks and unknown kinds: never a stand to park an airliner.
    /// Nor is a stand with no position (<see cref="HasPosition"/>).</summary>
    public bool IsParkable => (IsGate || IsCargo || IsGaRamp) && HasPosition;

    /// <summary>BA's <c>ParkingSpot.DescribeIdentity</c>: "Gate A 12", "East 70R", "Spot 5", "Parking 3".</summary>
    public string Identity
    {
        get
        {
            string name = MapName(RawName);
            string number = Number > 0 ? $"{Number}{Suffix}" : !string.IsNullOrEmpty(Suffix) ? $"0{Suffix}" : "";
            if (name.Length > 0 && number.Length > 0) return $"{name} {number}";
            if (name.Length > 0) return name;
            if (number.Length > 0) return IsGate ? $"Gate {number}" : $"Spot {number}";
            return "Parking";
        }
    }

    /// <summary>BA's type words: "Gate Medium", "Ramp GA Large", "Ramp Cargo".</summary>
    public string TypeName => Type switch
    {
        "GS" => "Gate Small",
        "GM" => "Gate Medium",
        "GL" => "Gate Large",
        "GH" => "Gate Heavy",
        "GE" => "Gate Extra",
        "RGA" => "Ramp GA",
        "RGAS" => "Ramp GA Small",
        "RGAM" => "Ramp GA Medium",
        "RGAL" => "Ramp GA Large",
        "RE" => "Ramp GA Extra",
        "RC" => "Ramp Cargo",
        _ => "Parking",
    };

    /// <summary>"Spot 5, Ramp GA Large" or "Gate 12, Gate Medium with jetway".</summary>
    public string Describe() => $"{Identity}, {TypeName}{(HasJetway ? " with jetway" : "")}";

    /// <summary>navdatareader's parking-name codes as BA shows them (LittleNavMapProvider.MapParkingName).</summary>
    public static string MapName(string? raw)
    {
        string n = (raw ?? "").Trim();
        return n.ToUpperInvariant() switch
        {
            "" or "NONE" or "G" => "",
            "P" => "Parking",
            "NP" => "North",
            "NEP" => "Northeast",
            "EP" => "East",
            "SEP" => "Southeast",
            "SP" => "South",
            "SWP" => "Southwest",
            "WP" => "West",
            "NWP" => "Northwest",
            "D" => "Dock",
            _ => n.Length >= 2 && n.StartsWith("G", StringComparison.OrdinalIgnoreCase) ? n[1..] : n,
        };
    }
}
