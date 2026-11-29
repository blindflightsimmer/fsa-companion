namespace FsaCompanion.Services;

/// <summary>
/// Wingspans by ICAO type designator, in metres, for picking a stand the booked aircraft fits before it is loaded
/// in the simulator (once it is, the sim's own WING SPAN is used when its type matches the booking). Values are the
/// manufacturers' published spans, with winglets/sharklets where the type normally has them; a type whose wingtips
/// fold on the ground (777-8/-9) has its folded span, which is what a stand must take. An unknown type returns null
/// and the stand is chosen without a size check (and the pilot is told so).
/// </summary>
public static class AircraftSizes
{
    private static readonly Dictionary<string, double> Spans = new(StringComparer.OrdinalIgnoreCase)
    {
        // Airbus
        ["A318"] = 34.10, ["A319"] = 35.80, ["A320"] = 35.80, ["A321"] = 35.80,
        ["A19N"] = 35.80, ["A20N"] = 35.80, ["A21N"] = 35.80,
        ["A306"] = 44.84, ["A30B"] = 44.84, ["A3ST"] = 44.84, ["A310"] = 43.90,
        ["A332"] = 60.30, ["A333"] = 60.30, ["A337"] = 60.30, ["A338"] = 64.00, ["A339"] = 64.00,
        ["A342"] = 60.30, ["A343"] = 60.30, ["A345"] = 63.45, ["A346"] = 63.45,
        ["A359"] = 64.75, ["A35K"] = 64.75, ["A388"] = 79.75,
        ["BCS1"] = 35.10, ["BCS3"] = 35.10,
        // Boeing
        ["B712"] = 28.45, ["B721"] = 32.92, ["B722"] = 32.92,
        ["B731"] = 28.35, ["B732"] = 28.35, ["B733"] = 28.88, ["B734"] = 28.88, ["B735"] = 28.88,
        ["B736"] = 35.79, ["B737"] = 35.79, ["B738"] = 35.79, ["B739"] = 35.79,
        ["B37M"] = 35.92, ["B38M"] = 35.92, ["B39M"] = 35.92, ["B3XM"] = 35.92,
        ["B752"] = 41.10, ["B753"] = 41.10,
        ["B762"] = 47.57, ["B763"] = 51.92, ["B764"] = 51.92,
        ["B741"] = 59.64, ["B742"] = 59.64, ["B743"] = 59.64, ["B74S"] = 59.64,
        ["B744"] = 64.44, ["BLCF"] = 64.44, ["B748"] = 68.40,
        ["B772"] = 60.93, ["B77L"] = 64.80, ["B773"] = 60.93, ["B77W"] = 64.80,
        ["B778"] = 64.85, ["B779"] = 64.85,
        ["B788"] = 60.12, ["B789"] = 60.12, ["B78X"] = 60.12,
        // McDonnell Douglas
        ["DC10"] = 50.40, ["MD11"] = 51.97, ["MD81"] = 32.87, ["MD82"] = 32.87, ["MD83"] = 32.87,
        ["MD87"] = 32.87, ["MD88"] = 32.87, ["MD90"] = 32.87, ["DC93"] = 28.47, ["DC95"] = 28.47,
        // Embraer, Bombardier, regional
        ["E135"] = 20.04, ["E145"] = 20.04, ["E170"] = 26.00, ["E175"] = 26.00, ["E75L"] = 26.00, ["E75S"] = 26.00,
        ["E190"] = 28.72, ["E195"] = 28.72, ["E290"] = 33.72, ["E295"] = 35.12,
        ["CRJ1"] = 21.21, ["CRJ2"] = 21.21, ["CRJ7"] = 23.24, ["CRJ9"] = 24.85, ["CRJX"] = 26.18,
        ["DH8A"] = 25.91, ["DH8B"] = 25.91, ["DH8C"] = 27.43, ["DH8D"] = 28.42,
        ["AT43"] = 24.57, ["AT45"] = 24.57, ["AT72"] = 27.05, ["AT75"] = 27.05, ["AT76"] = 27.05,
        ["F70"] = 28.08, ["F100"] = 28.08, ["B461"] = 26.34, ["B462"] = 26.34, ["B463"] = 26.34,
        ["RJ70"] = 26.34, ["RJ85"] = 26.34, ["RJ1H"] = 26.34, ["SB20"] = 24.76, ["SF34"] = 21.44,
        ["SU95"] = 27.80, ["JS41"] = 18.29, ["J328"] = 20.98,
        // freighters and others seen at airline stands
        ["A124"] = 73.30, ["IL76"] = 50.50, ["C130"] = 40.41, ["AN12"] = 38.00,
        // business and GA
        ["C208"] = 15.88, ["PC12"] = 16.28, ["B350"] = 17.65, ["BE20"] = 16.61, ["TBM9"] = 12.83,
        ["C25A"] = 15.49, ["C25B"] = 15.49, ["C560"] = 15.91, ["C68A"] = 22.05, ["C700"] = 22.05,
        ["CL35"] = 21.00, ["CL60"] = 19.61, ["GLEX"] = 28.65, ["GL5T"] = 28.65, ["GL7T"] = 31.70,
        ["GLF5"] = 28.50, ["GLF6"] = 30.36, ["E55P"] = 16.20, ["LJ45"] = 14.58, ["C172"] = 11.00,
    };

    /// <summary>The type's span in metres, or null when it is not in the table.</summary>
    public static double? WingspanM(string? icao)
    {
        if (string.IsNullOrWhiteSpace(icao)) return null;
        return Spans.TryGetValue(icao.Trim(), out double m) ? m : null;
    }

    /// <summary>The ICAO aerodrome reference code letter for a span: A (under 15 m) to F (under 80 m).</summary>
    public static char CodeLetter(double spanM) => spanM switch
    {
        < 15 => 'A',
        < 24 => 'B',
        < 36 => 'C',
        < 52 => 'D',
        < 65 => 'E',
        _ => 'F',
    };
}
