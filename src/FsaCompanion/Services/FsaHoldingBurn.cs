namespace FsaCompanion.Services;

/// <summary>
/// Pure: roughly how much fuel each airliner type burns a minute in a holding pattern, and a minute taxiing on all
/// engines, in kilograms. Only for the briefing room, to turn "40 minutes of holding" into a weight before a SimBrief
/// plan exists. An unknown type gives null, and the caller then shows minutes only.
/// </summary>
public static class FsaHoldingBurn
{
    /// <summary>Holding flow, kg per minute. S = from an investigation report or operator document; E = an estimate
    /// scaled from those.</summary>
    private static readonly Dictionary<string, double> Holding = new(StringComparer.OrdinalIgnoreCase)
    {
        ["A318"] = 31,   // E
        ["A319"] = 33,   // E
        ["A320"] = 38,   // S
        ["A321"] = 45,   // E
        ["A19N"] = 30,   // E
        ["A20N"] = 32,   // E
        ["A21N"] = 35,   // S
        ["B737"] = 33,   // E
        ["B738"] = 37,   // S
        ["B739"] = 39,   // E
        ["B38M"] = 32,   // E
        ["B39M"] = 34,   // E
        ["B752"] = 50,   // E
        ["B753"] = 54,   // E
        ["B762"] = 62,   // E
        ["B763"] = 67,   // E
        ["B764"] = 70,   // E
        ["B788"] = 64,   // S
        ["B789"] = 68,   // E
        ["B78X"] = 73,   // E
        ["A332"] = 77,   // S
        ["A333"] = 77,   // S
        ["A338"] = 70,   // E
        ["A339"] = 72,   // E
        ["A342"] = 88,   // E
        ["A343"] = 90,   // E
        ["A345"] = 120,  // E
        ["A346"] = 125,  // E
        ["A359"] = 80,   // E
        ["A35K"] = 93,   // E
        ["B772"] = 90,   // E
        ["B77L"] = 95,   // E
        ["B77W"] = 101,  // S
        ["B744"] = 130,  // S
        ["B748"] = 133,  // E
        ["A388"] = 163,  // E
        ["MD11"] = 108,  // E
        ["BCS1"] = 26,   // E
        ["BCS3"] = 28,   // E
        ["E170"] = 24,   // E
        ["E175"] = 24,   // E
        ["E190"] = 27,   // E
        ["E195"] = 28,   // E
        ["CRJ7"] = 20,   // E
        ["CRJ9"] = 22,   // E
        ["CRJX"] = 23,   // E
        ["B712"] = 30,   // E
        ["A306"] = 75,   // E
        ["A310"] = 65,   // E
        ["B463"] = 30,   // E
        ["RJ85"] = 30,   // E
        ["RJ1H"] = 31,   // E
    };

    /// <summary>Taxi flow on all engines, kg per minute, by the same type codes.</summary>
    private static readonly Dictionary<string, double> Taxi = new(StringComparer.OrdinalIgnoreCase)
    {
        ["A318"] = 10, ["A319"] = 10,
        ["A320"] = 11.5, ["A20N"] = 11.5, ["A19N"] = 11.5,
        ["A321"] = 13.5, ["A21N"] = 13.5,
        ["B737"] = 15, ["B738"] = 15, ["B739"] = 15, ["B38M"] = 15, ["B39M"] = 15,
        ["B752"] = 20, ["B753"] = 20,
        ["B762"] = 25, ["B763"] = 25, ["B764"] = 25,
        ["A332"] = 25, ["A333"] = 25, ["A338"] = 25, ["A339"] = 25, ["A342"] = 25, ["A343"] = 25,
        ["A306"] = 25, ["A310"] = 25, ["B788"] = 25, ["B789"] = 25, ["B78X"] = 25,
        ["A345"] = 35, ["A346"] = 35,
        ["A359"] = 28, ["A35K"] = 28,
        ["B772"] = 40, ["B77L"] = 40, ["B77W"] = 40,
        ["B744"] = 65, ["B748"] = 65,
        ["A388"] = 70,
        ["MD11"] = 45,
        // regional jets and the A220
        ["BCS1"] = 8, ["BCS3"] = 8, ["E170"] = 8, ["E175"] = 8, ["E190"] = 8, ["E195"] = 8,
        ["CRJ7"] = 8, ["CRJ9"] = 8, ["CRJX"] = 8, ["B463"] = 8, ["RJ85"] = 8, ["RJ1H"] = 8,
        // the 717: between the regional jets and the A320 family
        ["B712"] = 10,
    };

    /// <summary>Other codes for the same aircraft: freighters, sub-variants, and the family names pilots type.</summary>
    private static readonly Dictionary<string, string> Alias = new(StringComparer.OrdinalIgnoreCase)
    {
        ["B736"] = "B737", ["B37M"] = "B38M", ["B3XM"] = "B39M",
        ["B77F"] = "B77L", ["B773"] = "B772",
        ["B74F"] = "B744", ["B74D"] = "B744", ["B48F"] = "B748",
        ["MD1F"] = "MD11", ["A30B"] = "A306",
        ["E75L"] = "E175", ["E75S"] = "E175", ["E290"] = "E190", ["E295"] = "E195",
        ["B461"] = "B463", ["B462"] = "B463", ["RJ70"] = "RJ85",
        ["A220"] = "BCS3", ["A330"] = "A333", ["A340"] = "A343", ["A350"] = "A359", ["A380"] = "A388",
        ["B757"] = "B752", ["B767"] = "B763", ["B777"] = "B772", ["B787"] = "B788", ["B747"] = "B744",
    };

    /// <summary>The type's fuel burn in a holding pattern, kg per minute; null when the type is not known.</summary>
    public static double? KgPerMinute(string? aircraftIcao) => Find(Holding, aircraftIcao);

    /// <summary>The type's fuel burn taxiing on all engines, kg per minute; null when the type is not known.</summary>
    public static double? TaxiKgPerMinute(string? aircraftIcao) => Find(Taxi, aircraftIcao);

    private static double? Find(Dictionary<string, double> table, string? aircraftIcao)
    {
        string code = (aircraftIcao ?? "").Trim();
        if (code.Length == 0) return null;
        if (table.TryGetValue(code, out double kg)) return kg;
        return Alias.TryGetValue(code, out string? same) && table.TryGetValue(same, out kg) ? kg : null;
    }
}
