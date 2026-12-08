namespace FsaCompanion.Services;

/// <summary>
/// Pure: roughly how far each type the airline flies can go, in nautical miles, with a typical airline load
/// (manufacturer ranges, rounded down). Only for "Flight suggestions", so a 757 is never offered Copenhagen to Bangkok;
/// an unknown type is sent no further than UnknownTypeMaxNm.
/// </summary>
public static class FsaAircraftRange
{
    private static readonly Dictionary<string, int> Nm = new(StringComparer.OrdinalIgnoreCase)
    {
        ["A318"] = 3100, ["A319"] = 3700, ["A320"] = 3300, ["A321"] = 3000, ["A19N"] = 3700, ["A20N"] = 3400, ["A21N"] = 3500,
        ["BCS1"] = 3400, ["BCS3"] = 3300, ["A306"] = 4000, ["A310"] = 5000,
        ["A332"] = 7200, ["A333"] = 6300, ["A338"] = 8100, ["A339"] = 7200, ["A342"] = 7400, ["A343"] = 7300, ["A345"] = 9000, ["A346"] = 7900,
        ["A359"] = 8100, ["A35K"] = 8700, ["A388"] = 8000,
        ["B736"] = 3200, ["B737"] = 3000, ["B738"] = 2900, ["B739"] = 2900, ["B37M"] = 3800, ["B38M"] = 3500, ["B39M"] = 3500,
        ["B752"] = 3900, ["B753"] = 3400, ["B762"] = 5600, ["B763"] = 5900, ["B764"] = 5600,
        ["B772"] = 5200, ["B77L"] = 8500, ["B77W"] = 7300, ["B788"] = 7300, ["B789"] = 7600, ["B78X"] = 6300,
        ["B744"] = 7200, ["B74D"] = 3000, ["B748"] = 7700, ["B74F"] = 4500, ["MD11"] = 6700,
        ["CRJ7"] = 1400, ["CRJ9"] = 1500, ["CRJX"] = 1600, ["E170"] = 2100, ["E175"] = 2000, ["E190"] = 2400, ["E195"] = 2200,
        ["DH8D"] = 1100, ["AT75"] = 800, ["AT76"] = 800,
        ["GLEX"] = 6000, ["GL5T"] = 5200, ["GL7T"] = 7700, ["C700"] = 3500,
        ["C25A"] = 1500, ["C25B"] = 1600, ["C25C"] = 2000, ["C510"] = 1100, ["C56X"] = 3200, ["C68A"] = 3300, ["C750"] = 3200,
        ["E55P"] = 2000, ["LJ35"] = 2000, ["LJ45"] = 2000, ["H25B"] = 2500, ["CL35"] = 3200, ["CL60"] = 3000, ["F900"] = 4000,
        ["FA7X"] = 5900, ["FA8X"] = 6400, ["GLF5"] = 6500, ["GLF6"] = 7000, ["G280"] = 3600, ["PC24"] = 2000,
        ["B190"] = 1300, ["SF34"] = 900, ["JS41"] = 700, ["DHC6"] = 700,
        // light aircraft: what they fly with people aboard and reserves, not the brochure's ferry range (a Baron
        // or a Mooney was offered for 1,150 miles)
        ["C150"] = 300, ["C152"] = 300, ["C162"] = 300, ["C172"] = 450, ["C177"] = 450, ["C182"] = 600, ["C82R"] = 600,
        ["C206"] = 550, ["C210"] = 650, ["C208"] = 700, ["PA18"] = 300, ["PA28"] = 450, ["P28A"] = 450, ["P28R"] = 550,
        ["PA32"] = 600, ["PA34"] = 600, ["PA44"] = 550, ["PA46"] = 800, ["SR20"] = 550, ["SR22"] = 750, ["DA20"] = 400,
        ["DA40"] = 600, ["DA42"] = 750, ["DA62"] = 900, ["BE33"] = 600, ["BE35"] = 600, ["BE36"] = 650, ["BE55"] = 700,
        ["BE58"] = 800, ["M20P"] = 600, ["M20T"] = 750, ["TBM7"] = 1000, ["TBM8"] = 1000, ["TBM9"] = 1050, ["PC6"] = 400,
        ["PC12"] = 1200, ["BE9L"] = 900, ["BE20"] = 1200, ["B350"] = 1400, ["KODI"] = 800, ["EPIC"] = 1200,
    };

    /// <summary>How far a type not in the table may be sent: far enough for most airliners' routes, not an ocean.</summary>
    public const int UnknownTypeMaxNm = 3000;

    /// <summary>The type's range in nautical miles, or null when not known.</summary>
    public static int? Of(string icao) => Nm.TryGetValue(icao.Trim(), out int nm) ? nm : null;

    /// <summary>Typical cruise speeds (knots, true) of the types slower than an airliner: pistons, turboprops. The
    /// schedule's times are written for airliners, so a Cessna 182 was given 50 minutes for Newcastle to Frankfurt.</summary>
    private static readonly Dictionary<string, int> SlowKts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["C152"] = 95, ["C172"] = 115, ["PA28"] = 120, ["C182"] = 140, ["SR22"] = 175, ["DA42"] = 160, ["DA62"] = 180,
        ["BE58"] = 195, ["C208"] = 170, ["DHC6"] = 160, ["PC12"] = 275, ["TBM8"] = 310, ["TBM9"] = 320, ["B350"] = 300,
        ["B190"] = 270, ["SF34"] = 270, ["JS41"] = 270, ["AT75"] = 275, ["AT76"] = 275, ["DH8D"] = 330,
    };

    /// <summary>The type's cruise speed when it is slower than an airliner; null for an airliner or an unknown type.</summary>
    public static int? SlowCruiseKts(string icao) => SlowKts.TryGetValue(icao.Trim(), out int kt) ? kt : null;

    /// <summary>The type can fly this far: within 95 percent of its range (reserves), or its range is not known.</summary>
    public static bool CanFly(string icao, double distanceNm) => distanceNm <= 0 || distanceNm <= (Of(icao) ?? UnknownTypeMaxNm) * 0.95;
}
