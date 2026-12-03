namespace FsaCompanion.Services;

/// <summary>An airport's longest runway: length and width in feet, surface code from the navigation database
/// ("A" asphalt, "C" concrete, "G" grass…; empty when not known).</summary>
public sealed record FsaRunwayInfo(double LengthFt, double WidthFt, string Surface);

/// <summary>
/// Pure: whether an airport suits an aircraft type, by its longest runway. A roster never takes an A380 to a regional
/// field or an A321 into London City (4,951 ft). The lengths are what the type typically needs to land and take off
/// again at airline weights, rounded: London City's 4,951 ft admits the types that really fly there (A220-100,
/// E190, A318, Dash 8, ATR, BAe 146) and nothing larger. A type not listed is not judged; an airport with no runway
/// data is not judged either.
/// </summary>
public static class FsaAirportFit
{
    private static readonly Dictionary<string, int> MinFt = new(StringComparer.OrdinalIgnoreCase)
    {
        ["A388"] = 9000, ["B748"] = 9000, ["B744"] = 8500, ["B74F"] = 8500, ["B74D"] = 8000,
        ["B77W"] = 8500, ["B77L"] = 8500, ["B773"] = 8500, ["B772"] = 8000, ["A35K"] = 8500, ["A359"] = 8000,
        ["A346"] = 9000, ["A345"] = 9000, ["A343"] = 8500, ["A342"] = 8500, ["A339"] = 8000, ["A338"] = 8000,
        ["A333"] = 7500, ["A332"] = 7500, ["B78X"] = 8500, ["B789"] = 8000, ["B788"] = 7500,
        ["MD11"] = 8500, ["DC10"] = 8500, ["L101"] = 8500, ["DC86"] = 9000,
        ["B764"] = 7000, ["B763"] = 7000, ["B762"] = 6500, ["B753"] = 7000, ["B752"] = 6000, ["A306"] = 7000, ["A310"] = 6500,
        ["A321"] = 7000, ["A21N"] = 7000, ["A320"] = 6000, ["A20N"] = 6000, ["A319"] = 5500, ["A19N"] = 5500, ["A318"] = 4500,
        ["B739"] = 7000, ["B39M"] = 7000, ["B738"] = 6500, ["B38M"] = 6500, ["B37M"] = 6000, ["B737"] = 5500, ["B736"] = 5500,
        ["B733"] = 5500, ["B734"] = 6000, ["B735"] = 5500, ["B73Q"] = 5500, ["MD88"] = 6500, ["MD82"] = 6500, ["DC95"] = 6500,
        ["BCS3"] = 6000, ["BCS1"] = 4900, ["E195"] = 5500, ["E190"] = 4900, ["E175"] = 5000, ["E170"] = 5000, ["E45X"] = 5500,
        ["CRJ2"] = 5500, ["CRJ7"] = 5500, ["CRJ9"] = 6000, ["CRJX"] = 6000, ["RJ1H"] = 4500, ["RJ85"] = 4500, ["B461"] = 4500,
        ["DH8D"] = 4500, ["AT75"] = 4000, ["AT76"] = 4000,
        ["GLEX"] = 6000, ["GL5T"] = 6000, ["GL7T"] = 6000, ["C700"] = 5000, ["F7X"] = 4500, ["FA7X"] = 4500, ["FA8X"] = 4500,
        ["C56X"] = 4000, ["C25C"] = 3500, ["C25B"] = 3500, ["C25A"] = 3500,
    };

    /// <summary>The longest runway the type needs, in feet; null when the type is not judged.</summary>
    public static int? MinRunwayFt(string icao) => MinFt.TryGetValue(icao.Trim(), out int ft) ? ft : null;

    /// <summary>Soft or water surfaces, where no jet in this list operates.</summary>
    private static readonly HashSet<string> Soft = new(StringComparer.OrdinalIgnoreCase) { "G", "W", "D", "GR", "S", "SN", "I", "CL", "CR", "SH", "PL", "SM" };

    /// <summary>The airport suits the type: its longest runway long enough, hard, and (for an A380 or 747-8) at least
    /// 140 feet wide. Not judged (true) when the type or the runway is not known.</summary>
    public static bool Suits(string icao, FsaRunwayInfo? rwy)
    {
        if (rwy == null || MinRunwayFt(icao) is not int need) return true;
        if (rwy.LengthFt > 0 && rwy.LengthFt < need) return false;
        if (Soft.Contains(rwy.Surface.Trim())) return false;
        if ((icao.Equals("A388", StringComparison.OrdinalIgnoreCase) || icao.Equals("B748", StringComparison.OrdinalIgnoreCase))
            && rwy.WidthFt > 0 && rwy.WidthFt < 140) return false;
        return true;
    }
}
