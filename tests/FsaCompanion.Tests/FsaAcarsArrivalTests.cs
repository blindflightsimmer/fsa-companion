using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaAcarsArrivalTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 14, 0, 0, DateTimeKind.Utc);
    private const double LhrLat = 51.47, LhrLon = -0.46;

    private static VatsimPilot P(string cs, double lat, double lon, int alt = 9000, int gs = 280, string arr = "EGLL", string type = "A320") =>
        new(cs, lat, lon, alt, gs, type) { Arrival = arr };

    [Fact]
    public void Inbound_traffic_is_counted_nearest_first_and_busy_is_said()
    {
        var pilots = new List<VatsimPilot>();
        for (int i = 0; i < 9; i++) pilots.Add(P($"BAW{i}", LhrLat + 0.2 + i * 0.1, LhrLon));   // all within 100 nm
        pilots.Add(P("FAR1", LhrLat + 4, LhrLon, alt: 37000));                                       // about 240 nm
        pilots.Add(P("PARKED", LhrLat, LhrLon, alt: 80, gs: 0));                                     // on the ground: not inbound
        pilots.Add(P("ELSE", LhrLat + 0.3, LhrLon, arr: "EGKK"));                                    // going elsewhere
        pilots.Add(P("ME", LhrLat + 0.1, LhrLon));                                                    // our own aircraft
        var m = FsaAcars.ArrivalTraffic(pilots, "EGLL", "Heathrow", LhrLat, LhrLon, "ME", Now)!;
        Assert.Equal("VATSIM traffic heading for Heathrow: 10 aircraft within 300 nautical miles, 9 within 100.", m.Lines[0]);
        Assert.Equal("Busy: expect holding or long vectors.", m.Lines[1]);
        Assert.StartsWith("BAW0, A320: 12 nautical miles out, 9,000 feet.", m.Lines[2]);
        Assert.Equal("And 4 more further out.", m.Lines[^1]);
    }

    [Fact]
    public void Light_traffic_and_nobody_inbound()
    {
        var m = FsaAcars.ArrivalTraffic(new[] { P("BAW1", LhrLat + 0.5, LhrLon, alt: 36000) }, "EGLL", "Heathrow", LhrLat, LhrLon, null, Now)!;
        Assert.Equal("Light traffic.", m.Lines[1]);
        Assert.Equal("BAW1, A320: 30 nautical miles out, flight level 360.", m.Lines[2]);
        Assert.Null(FsaAcars.ArrivalTraffic(new[] { P("X", LhrLat, LhrLon, arr: "KJFK") }, "EGLL", "Heathrow", LhrLat, LhrLon, null, Now));
    }

    private static FsaOfpSummary Plan() => new("", 37000, "", "", 700, 100, 0, "", "", new(), 700, 11985, 1689, 3214, 1326, 0, 23682, 5306, 24382);

    [Fact]
    public void The_fuel_report_compares_the_trip_and_landing_fuel_with_the_plan()
    {
        var l = FsaAcars.FuelReport(24300, 23600, 11400, 11100, Plan());
        Assert.Equal("Trip fuel, take-off to landing: 12,200 kg, plan 11,985 kg: 220 kg more than planned.", l[0]);
        Assert.Equal("Landing fuel: 11,400 kg, plan 5,306 kg: more than planned by 6,090 kg.", l[1]);
        Assert.Equal("Fuel used gate to gate: 13,200 kg.", l[2]);
    }

    [Fact]
    public void The_fuel_report_leaves_out_what_it_cannot_say()
    {
        Assert.Empty(FsaAcars.FuelReport(null, null, null, null, Plan()));
        var noPlan = FsaAcars.FuelReport(null, 20000, 8000, null, null);
        Assert.Equal(new[] { "Trip fuel, take-off to landing: 12,000 kg." }, noPlan);
        Assert.Contains("on plan", FsaAcars.FuelReport(null, 23000, 23000 - 11990, null, Plan())[0]);
    }
}
