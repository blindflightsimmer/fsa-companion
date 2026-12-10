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

    // A pilot set to pounds, 2026-12-10: "12,809 pounds, plan 13,014 pounds: 220 pounds less" — each difference is
    // now the two figures said, subtracted, in the unit they are said in.
    [Fact]
    public void In_pounds_each_difference_is_the_two_figures_said_subtracted()
    {
        var plan = new FsaOfpSummary("", 37000, "", "", 700, 100, 0, "", "", new(), 700, 13014 / FsaWeight.PoundsPerKg, 1689, 3214, 1326, 0, 23682,
            6561 / FsaWeight.PoundsPerKg, 24382);
        var l = FsaAcars.FuelReport(null, 9000, 9000 - 5810, null, plan, lb: true);
        Assert.Equal("Trip fuel, take-off to landing: 12,810 pounds, plan 13,014 pounds: 204 pounds less than planned.", l[0]);
        var land = FsaAcars.FuelReport(null, null, 2920, null, plan, lb: true);
        Assert.Equal("Landing fuel: 6,440 pounds, plan 6,561 pounds: 121 pounds less than planned.", land[0]);
    }

    [Fact]
    public void The_fuel_report_compares_the_trip_and_landing_fuel_with_the_plan()
    {
        var l = FsaAcars.FuelReport(24300, 23600, 11400, 11100, Plan());
        Assert.Equal("Trip fuel, take-off to landing: 12,200 kg, plan 11,985 kg: 215 kg more than planned.", l[0]);
        Assert.Equal("Landing fuel: 11,400 kg, plan 5,306 kg: 6,094 kg more than planned.", l[1]);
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

    [Fact]
    public void The_airborne_report_says_where_the_fuel_stands_against_the_plan()
    {
        // plan: taxi 700, trip 11,985, take-off 23,682, landing 5,306 (kg)
        var l = FsaAcars.AirborneFuel(24500, 23300, Plan());
        Assert.Equal(new[]
        {
            "Take-off fuel: 23,300 kg, plan 23,682 kg: 382 kg less than planned.",
            "Taxi fuel used: 1,200 kg, plan 700 kg: 500 kg more than planned.",
            "Landing fuel if the trip burns as planned: about 11,300 kg, plan 5,306 kg.",
        }, l);
        Assert.Contains("on plan", FsaAcars.AirborneFuel(null, 23700, Plan())[0]);
        Assert.Single(FsaAcars.AirborneFuel(null, 23700, Plan()).Where(x => x.StartsWith("Taxi")).DefaultIfEmpty("none"), "none");
        Assert.Empty(FsaAcars.AirborneFuel(24500, 23300, null));   // no plan for this flight: only the fuel on board line stays
        Assert.Empty(FsaAcars.AirborneFuel(24500, null, Plan()));
    }
}
