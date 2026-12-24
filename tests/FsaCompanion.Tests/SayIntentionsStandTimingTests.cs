using FsaCompanion.NavData;
using FsaCompanion.Services;
using FsaCompanion.Sim;
using Xunit;

namespace FsaCompanion.Tests;

/// <summary>
/// SayIntentions names an arrival gate while the aircraft is still parked at the departure airport (CYVR's Gate 53
/// was said at Paris on 2026-12-24, nine hours early). The stand is said on arrival, like any other.
/// </summary>
public class SayIntentionsStandTimingTests
{
    private const double VrLat = 49.19, VrLon = -123.18;

    private sealed class Airports : IAirportDataProvider
    {
        public bool DatabaseExists => true;
        public string DatabasePath => "";
        public Airport? GetAirport(string icao) => icao switch
        {
            "LFPG" => new Airport("LFPG", "Charles de Gaulle", "", "", 49.01, 2.55, 392, 0),
            "CYVR" => new Airport("CYVR", "Vancouver", "", "", VrLat, VrLon, 14, 0),
            "CYYC" => new Airport("CYYC", "Calgary", "", "", 51.12, -114.01, 3557, 0),
            _ => null,
        };
        public List<Runway> GetRunways(string icao) => new();
        public List<string> GetNearbyAirportICAOs(double latitude, double longitude, double radiusNm) => new();
        public List<NavStand> GetStands(string icao) => icao == "CYVR"
            ? new() { Gate(53, VrLat), Gate(54, VrLat + 0.002) } : new();
        private static NavStand Gate(int n, double lat) => new("G", n, "", "GH", lat, VrLon, 0, 120, true, "");
    }

    private sealed class Flight
    {
        public readonly List<(string title, string text)> Messages = new();
        public SayIntentionsArrival? Si = new("CYVR", "International Terminal Gate 53", null, null);
        public double PickNm = 200;
        public string Dest = "CYVR";
        public readonly StandAdvisor Stands;
        private readonly FsaBookedFlight _booking = new("BA85", "LFPG", "CYVR", 200, 200, 0, 0, 0, 1, null, null);

        public Flight() => Stands = new StandAdvisor(() => new Airports(), new SimConnectManager(), _ => { }, () => (default, false), () => { },
            (title, text) => Messages.Add((title, text)), () => PickNm, () => Si) { SiReadEvery = TimeSpan.Zero };

        /// <summary>One frame, this many miles south of the destination (or at Paris).</summary>
        public void At(double nm, bool ground = false, double kts = 480) => Frame(VrLat - nm / 60, VrLon, ground, kts);
        public void AtParis(bool ground = true, double kts = 0) => Frame(49.01, 2.55, ground, kts);
        private void Frame(double lat, double lon, bool ground, double kts) => Stands.OnFrame(new SimConnectManager.FsaGuardData
        {
            Latitude = lat, Longitude = lon, OnGround = ground ? 1 : 0, GroundSpeedKts = kts, IndicatedAltitudeFt = ground ? 0 : 38000,
        }, _booking, Dest);
    }

    [Fact]
    public void The_stand_SayIntentions_picks_before_departure_waits_for_the_arrival()
    {
        var f = new Flight();
        f.AtParis();                                   // on the stand
        f.AtParis(kts: 15);                            // taxiing out
        f.AtParis(ground: false, kts: 200);            // climbing
        f.At(2000); f.At(500); f.At(201);
        Assert.Empty(f.Messages);
        Assert.Null(f.Stands.ArrivalLine);

        f.At(199);
        var said = Assert.Single(f.Messages);
        Assert.Equal("Arrival stand allocation", said.title);
        Assert.Contains("SayIntentions has assigned you Gate 53 at Vancouver", said.text);
        Assert.Contains("Gate 53", f.Stands.ArrivalLine);

        f.At(100); f.At(20);
        Assert.Single(f.Messages);                     // once
    }

    [Fact]
    public void A_change_before_the_arrival_is_not_heard_and_one_after_it_is_heard_at_once()
    {
        var f = new Flight();
        f.At(2000);
        f.Si = f.Si! with { Gate = "Gate 54" };
        f.At(1500);
        Assert.Empty(f.Messages);
        f.At(150);
        Assert.Contains("Gate 54", Assert.Single(f.Messages).text);

        f.PickNm = -1;                                 // whatever the arrival point says now
        f.Si = f.Si with { Gate = "Gate 53" };
        f.At(140);
        Assert.Equal(2, f.Messages.Count);
        Assert.Equal("Arrival stand changed", f.Messages[1].title);
        Assert.Contains("Gate 53", f.Messages[1].text);
    }

    [Fact]
    public void It_comes_with_the_arrival_package_when_the_descent_starts_further_out()
    {
        var f = new Flight { PickNm = 260 };
        f.At(270);
        Assert.Empty(f.Messages);
        f.At(255);
        Assert.Single(f.Messages);
    }

    [Fact]
    public void A_gate_first_assigned_late_in_the_approach_or_on_the_ground_is_said_at_once()
    {
        var f = new Flight { Si = new("CYVR", "", null, null) };
        f.At(150); f.At(10);
        Assert.Empty(f.Messages);
        f.At(1, ground: true, kts: 20);
        Assert.Empty(f.Messages);
        f.Si = new("CYVR", "Gate 53", null, null);
        f.At(1, ground: true, kts: 0);
        Assert.Single(f.Messages);
    }

    [Fact]
    public void The_old_destinations_stand_goes_at_a_diversion_and_is_not_said_again()
    {
        var f = new Flight();
        f.At(150);
        Assert.Single(f.Messages);
        f.Si = null;
        f.Dest = "CYYC";
        f.PickNm = 0;
        f.At(150);
        Assert.Null(f.Stands.ArrivalLine);
        Assert.Single(f.Messages);
    }

    [Theory]
    [InlineData(true, 0.5, 0, false, false)]     // parked at the destination without having flown: a circuit's departure
    [InlineData(true, 0.5, 12, false, true)]     // the app was started while taxiing in
    [InlineData(true, 0.5, 0, true, true)]       // landed and stopped
    [InlineData(true, 4300, 12, false, false)]   // taxiing out at the departure
    [InlineData(false, 4300, 480, true, false)]
    [InlineData(false, 200, 480, true, true)]
    public void When_the_stand_is_due(bool ground, double nm, double kts, bool flown, bool due) =>
        Assert.Equal(due, StandAdvisor.ArrivalStandDue(ground, nm, kts, 200, flown));
}
