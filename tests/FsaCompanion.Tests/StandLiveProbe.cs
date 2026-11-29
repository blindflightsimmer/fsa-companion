using FsaCompanion.NavData;
using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>
/// Manual: FSA_LIVE=1 picks stands for a flight against the real navigation database and the live VATSIM feed
/// (and VATSIM UK at UK airports) and prints what the pilot would hear. FSA_STAND_ROUTE="EIDW EKCH" (default),
/// FSA_STAND_TYPES="A320 B738 A333" (default). No FS Airlines calls. Skipped otherwise, and in CI.
/// </summary>
public class StandLiveProbe(ITestOutputHelper output)
{
    [Fact]
    public async Task Print_stand_suggestions_against_live_VATSIM()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1") return;
        var route = (Environment.GetEnvironmentVariable("FSA_STAND_ROUTE") ?? "EIDW EKCH").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var types = (Environment.GetEnvironmentVariable("FSA_STAND_TYPES") ?? "A320 B738 A333").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var db = NavDatabase.Find(null)!;
        var vatsim = new VatsimStandData();
        var pilots = await vatsim.PilotsAsync();
        output.WriteLine($"VATSIM: {pilots?.Count.ToString() ?? "unreachable"} pilots connected");
        foreach (string icao in route)
        {
            var airport = db.GetAirport(icao)!;
            var stands = db.GetStands(icao);
            var uk = await vatsim.UkStandsAsync(icao);
            var near = pilots?.Where(p => StandPicker.Metres(p.Latitude, p.Longitude, airport.Latitude, airport.Longitude) <= 5 * 1852
                                          && p.GroundSpeedKts <= StandPicker.ParkedMaxGroundSpeedKts && p.AltitudeFt <= airport.Altitude + 1000).ToList();
            var blocked = StandPicker.Blocked(stands, airport, pilots, uk, null);
            output.WriteLine($"\n{icao} {airport.Name}: {stands.Count(s => s.IsParkable)} parkable stands, {uk?.Count ?? 0} VATSIM UK stands, " +
                             $"{near?.Count ?? 0} VATSIM aircraft parked, {blocked.Count} stands taken");
            foreach (var p in near ?? new())
            {
                var on = StandPicker.StandAt(stands, p.Latitude, p.Longitude);
                output.WriteLine($"  parked: {p.Callsign} {p.AircraftType} at {on?.Identity ?? "no stand (within its radius)"}; blocks " +
                                 string.Join(", ", blocked.Where(kv => kv.Value.Callsign == p.Callsign).Select(kv => kv.Key.Identity)));
            }
            foreach (string type in types)
            {
                var pick = StandPicker.Pick(stands, AircraftSizes.WingspanM(type), false, "BVI2DW" + icao, blocked, uk);
                bool clash = pick != null && blocked.ContainsKey(pick.Stand);
                output.WriteLine($"  {type}: {pick?.Stand.Describe() ?? "no free stand fits"}{(pick?.UkIdentifier is { } u ? $" (VATSIM UK {u})" : "")}" +
                                 (pick != null ? $", radius {pick.Stand.RadiusM:0} m" : "") + (clash ? "  <-- TAKEN!" : ""));
                Assert.False(clash);
                // nobody parked within 25 m of the pick
                if (pick != null && near != null)
                    Assert.DoesNotContain(near, p => StandPicker.Metres(p.Latitude, p.Longitude, pick.Stand.Latitude, pick.Stand.Longitude) <= StandPicker.OccupiedMinMetres);
            }
        }
    }
}
