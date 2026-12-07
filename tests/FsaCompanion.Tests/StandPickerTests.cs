using FsaCompanion.NavData;
using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class StandPickerTests
{
    // a row of stands along a line of latitude; 1 degree of longitude at 53N is about 66.9 km
    private const double Lat = 53.0, Lon0 = -6.0;
    private static double LonAt(double metresEast) => Lon0 + metresEast / (111320 * Math.Cos(Lat * Math.PI / 180));

    private static NavStand Stand(int number, double eastM, string type = "GM", double radiusM = 20, bool jetway = false,
        string suffix = "", string airlines = "") =>
        new("G", number, suffix, type, Lat, LonAt(eastM), 0, radiusM / 0.3048, jetway, airlines);

    private static readonly Airport Field = new("EXXX", "Test", "", "", Lat, Lon0, 200, 0);

    // an A320 unless a test says otherwise: an aircraft of unknown type is sized as a wide-body (StandFixes2Tests)
    private static VatsimPilot Parked(string cs, double eastM, string type = "A320", int gs = 0, int alt = 200) =>
        new(cs, Lat, LonAt(eastM), alt, gs, type);

    [Fact]
    public void A_stand_fits_when_its_radius_holds_half_the_span_with_the_2_percent_tolerance()
    {
        Assert.True(StandPicker.Fits(Stand(1, 0, radiusM: 18), 35.8));    // 18 m x 1.02 = 18.36 >= 17.9
        Assert.False(StandPicker.Fits(Stand(1, 0, radiusM: 18), 60.3));
        Assert.True(StandPicker.Fits(Stand(1, 0, radiusM: 32), 64.44));   // the 747-400 on a 32 m bucket (BA's measured case)
        Assert.True(StandPicker.Fits(Stand(1, 0, radiusM: 5), null));      // unknown size: no size check
    }

    [Fact]
    public void A_parked_pilot_blocks_the_stand_they_are_on()
    {
        var stands = new[] { Stand(1, 0), Stand(2, 50), Stand(3, 100) };
        var blocked = StandPicker.Blocked(stands, Field, new[] { Parked("EIN123", 52) }, null, null);
        Assert.Equal(new[] { 2 }, blocked.Keys.Select(s => s.Number));
        Assert.Equal("EIN123", blocked[stands[1]].Callsign);
    }

    [Fact]
    public void A_pilot_20_metres_off_a_small_stand_still_blocks_it()
    {
        // another simulator or scenery puts the aircraft outside the stand's own 12 m radius: still taken
        var stands = new[] { Stand(1, 0, radiusM: 12), Stand(2, 80, radiusM: 12) };
        var blocked = StandPicker.Blocked(stands, Field, new[] { Parked("SAS1", 20) }, null, null);
        Assert.Contains(stands[0], blocked.Keys);
        Assert.DoesNotContain(stands[1], blocked.Keys);
    }

    [Fact]
    public void Overlapping_versions_of_one_stand_are_all_blocked()
    {
        var stands = new[] { Stand(70, 0, radiusM: 19), Stand(70, 12, suffix: "L", radiusM: 19), Stand(70, -12, suffix: "R", radiusM: 19), Stand(71, 45, radiusM: 25) };
        var blocked = StandPicker.Blocked(stands, Field, new[] { Parked("RYR9", 0) }, null, null);
        Assert.Equal(3, blocked.Count);
        Assert.DoesNotContain(stands[3], blocked.Keys);
    }

    [Fact]
    public void A_wide_aircraft_blocks_the_stand_its_wings_overhang()
    {
        // a 777-300ER (64.8 m) parked 40 m from a 20 m stand: 40 < 20 + 32.4 - 3
        var stands = new[] { Stand(1, 0, radiusM: 33), Stand(2, 40, radiusM: 20), Stand(3, 90, radiusM: 20) };
        var blocked = StandPicker.Blocked(stands, Field, new[] { Parked("UAE1", 0, "B77W") }, null, null);
        Assert.Contains(stands[1], blocked.Keys);
        Assert.DoesNotContain(stands[2], blocked.Keys);
        // the same spot with an A320 does not reach it
        blocked = StandPicker.Blocked(stands, Field, new[] { Parked("EZY1", 0, "A320") }, null, null);
        Assert.DoesNotContain(stands[1], blocked.Keys);
    }

    [Fact]
    public void Moving_and_airborne_traffic_and_our_own_callsign_block_nothing()
    {
        var stands = new[] { Stand(1, 0) };
        Assert.Empty(StandPicker.Blocked(stands, Field, new[] { Parked("TAXI1", 0, gs: 15) }, null, null));
        Assert.Empty(StandPicker.Blocked(stands, Field, new[] { Parked("OVER1", 0, alt: 3000) }, null, null));
        Assert.Empty(StandPicker.Blocked(stands, Field, new[] { Parked("BVI2DW", 0) }, null, "BVI2DW"));
        // pushing back (3 kt) still holds the stand
        Assert.Single(StandPicker.Blocked(stands, Field, new[] { Parked("PUSH1", 0, gs: 3) }, null, null));
    }

    [Fact]
    public void Our_own_aircraft_is_found_only_when_it_is_the_one_pilot_on_our_spot()
    {
        var pilots = new[] { Parked("ME1", 0), Parked("NEXT1", 40) };
        Assert.Equal("ME1", StandPicker.OwnCallsign(pilots, Lat, LonAt(3), 200, onGround: true));
        // 30 m away is a neighbour, not us
        Assert.Null(StandPicker.OwnCallsign(pilots, Lat, LonAt(70), 200, onGround: true));
    }

    [Fact]
    public void VATSIM_UK_status_blocks_every_stand_it_does_not_call_available_except_our_own_assignment()
    {
        var stands = new[] { Stand(1, 0), Stand(2, 50), Stand(3, 100), Stand(4, 150) };
        var uk = new[]
        {
            new UkStand("1", Lat, LonAt(0), 'C', null, null, "available", null),
            new UkStand("2", Lat, LonAt(50), 'C', null, null, "assigned", "BAW1"),
            new UkStand("3", Lat, LonAt(100), 'C', null, null, "unavailable", null),
            new UkStand("4", Lat, LonAt(150), 'C', null, null, "assigned", "BVI2DW"),
        };
        var blocked = StandPicker.Blocked(stands, Field, null, uk, "BVI2DW");
        Assert.Equal(new[] { 2, 3 }, blocked.Keys.Select(s => s.Number).OrderBy(n => n));
        Assert.Equal("assigned", blocked[stands[1]].Reason);
    }

    [Fact]
    public void The_pick_is_the_tightest_free_fit_and_skips_taken_and_too_small_stands()
    {
        var small = Stand(1, 0, radiusM: 12);
        var heavy = Stand(2, 100, "GH", radiusM: 40);
        var medium = Stand(3, 200, radiusM: 20);
        var mediumTaken = Stand(4, 300, radiusM: 19);
        var stands = new[] { small, heavy, medium, mediumTaken };
        var blocked = new Dictionary<NavStand, StandBlock> { [mediumTaken] = new("occupied", "X") };
        var pick = StandPicker.Pick(stands, 35.8, cargo: false, "BVI1", blocked, null);
        Assert.Same(medium, pick!.Stand);
    }

    [Fact]
    public void Passengers_prefer_a_jetway_gate_and_cargo_prefers_a_cargo_ramp()
    {
        var ramp = Stand(1, 0, "RGAL", 20);
        var gate = Stand(2, 100, "GM", 20);
        var jetway = Stand(3, 200, "GM", 22, jetway: true);
        var cargoRamp = Stand(4, 300, "RC", 20);
        var stands = new[] { ramp, gate, jetway, cargoRamp };
        var none = new Dictionary<NavStand, StandBlock>();
        Assert.Same(jetway, StandPicker.Pick(stands, 35.8, false, "s", none, null)!.Stand);
        Assert.Same(cargoRamp, StandPicker.Pick(stands, 35.8, true, "s", none, null)!.Stand);
    }

    [Fact]
    public void Fuel_boxes_military_ramps_and_airline_reserved_stands_come_last_or_never()
    {
        var fuel = Stand(1, 0, "FUEL", 30);
        var mil = Stand(2, 100, "RMC", 30);
        var reserved = Stand(3, 200, "GM", 20, airlines: "SAS");
        var open = Stand(4, 300, "GM", 20);
        var none = new Dictionary<NavStand, StandBlock>();
        Assert.Same(open, StandPicker.Pick(new[] { fuel, mil, reserved, open }, 35.8, false, "s", none, null)!.Stand);
        Assert.Same(reserved, StandPicker.Pick(new[] { fuel, mil, reserved }, 35.8, false, "s", none, null)!.Stand);
        Assert.Null(StandPicker.Pick(new[] { fuel, mil }, 35.8, false, "s", none, null));
    }

    [Fact]
    public void A_kept_stand_stays_while_free_and_is_replaced_once_taken()
    {
        var a = Stand(1, 0); var b = Stand(2, 100);
        var stands = new[] { a, b };
        var none = new Dictionary<NavStand, StandBlock>();
        Assert.Same(b, StandPicker.Pick(stands, 35.8, false, "s", none, null, keep: b)!.Stand);
        var taken = new Dictionary<NavStand, StandBlock> { [b] = new("occupied", "X") };
        Assert.Same(a, StandPicker.Pick(stands, 35.8, false, "s", taken, null, keep: b)!.Stand);
    }

    [Fact]
    public void The_same_flight_gets_the_same_stand_and_different_flights_spread_out()
    {
        var stands = Enumerable.Range(1, 20).Select(n => Stand(n, n * 60)).ToArray();
        var none = new Dictionary<NavStand, StandBlock>();
        var first = StandPicker.Pick(stands, 35.8, false, "BVI100EIDW", none, null)!.Stand;
        Assert.Same(first, StandPicker.Pick(stands, 35.8, false, "BVI100EIDW", none, null)!.Stand);
        var picks = Enumerable.Range(100, 10).Select(n => StandPicker.Pick(stands, 35.8, false, $"BVI{n}EIDW", none, null)!.Stand.Number).Distinct();
        Assert.True(picks.Count() > 3);
    }

    [Fact]
    public void A_VATSIM_UK_stand_too_small_for_the_aircraft_is_not_picked_even_if_navdata_says_it_fits()
    {
        var a = Stand(1, 0, radiusM: 33); var b = Stand(2, 100, radiusM: 33);
        var uk = new[] { new UkStand("1", Lat, LonAt(0), 'C', null, null, "available", null), new UkStand("2", Lat, LonAt(100), 'E', null, null, "available", null) };
        var pick = StandPicker.Pick(new[] { a, b }, 60.3, false, "s", new Dictionary<NavStand, StandBlock>(), uk);
        Assert.Same(b, pick!.Stand);
        Assert.Equal("2", pick.UkIdentifier);
    }

    [Fact]
    public void The_stand_an_aircraft_is_standing_on()
    {
        var stands = new[] { Stand(1, 0, radiusM: 20), Stand(2, 50, radiusM: 20) };
        Assert.Equal(2, StandPicker.StandAt(stands, Lat, LonAt(46))!.Number);
        Assert.Null(StandPicker.StandAt(stands, Lat, LonAt(200)));
    }

    [Theory]
    [InlineData("G", 5, "", "GM", "Gate 5")]
    [InlineData("G", 5, "", "RGAL", "Spot 5")]
    [InlineData("EP", 70, "R", "RC", "East 70R")]
    [InlineData("GA", 12, "", "GM", "A 12")]
    [InlineData("P", 3, "", "RGAS", "Parking 3")]
    public void Stands_are_named_as_MSFS_Blind_Assist_names_them(string raw, int number, string suffix, string type, string expected) =>
        Assert.Equal(expected, new NavStand(raw, number, suffix, type, 0, 0, 0, 60, false, "").Identity);

    [Fact]
    public void Wingspans_and_code_letters()
    {
        Assert.Equal(35.8, AircraftSizes.WingspanM("a20n"));
        Assert.Equal(64.85, AircraftSizes.WingspanM("B779"));   // folded wingtips on the ground
        Assert.Null(AircraftSizes.WingspanM("ZZZZ"));
        Assert.Equal('C', AircraftSizes.CodeLetter(35.8));
        Assert.Equal('E', AircraftSizes.CodeLetter(64.75));
        Assert.Equal('F', AircraftSizes.CodeLetter(79.75));
    }

    [Fact]
    public void The_VATSIM_feed_and_VATSIM_UK_answers_are_read()
    {
        var pilots = VatsimStandData.ParsePilots("""
            {"general":{"version":3},"pilots":[{"cid":1,"callsign":"QTR53W","latitude":36.4,"longitude":74.8,"altitude":41466,
             "groundspeed":521,"flight_plan":{"aircraft_short":"A388","departure":"OTHH"}},
             {"callsign":"EIN1","latitude":53.42,"longitude":-6.25,"altitude":240,"groundspeed":0,"flight_plan":null}],"prefiles":[]}
            """)!;
        Assert.Equal(2, pilots.Count);
        Assert.Equal(new VatsimPilot("QTR53W", 36.4, 74.8, 41466, 521, "A388"), pilots[0]);
        Assert.Equal("", pilots[1].AircraftType);

        var uk = VatsimStandData.ParseUkStands("""
            {"stands":[{"identifier":"217","type":null,"latitude":"51.46987528","longitude":"-0.44698806","airlines":{"AUA":[]},
             "aerodrome_reference_code":"C","max_aircraft":{"wingspan":null,"length":null},"status":"occupied","callsign":"AEE1SC"},
             {"identifier":"241","type":"CARGO","latitude":"51.46850944","longitude":"-0.44188167","airlines":[],
             "aerodrome_reference_code":"E","max_aircraft":{"wingspan":61,"length":null},"status":"available"}],"generated_at":"x"}
            """);
        Assert.Equal(new UkStand("217", 51.46987528, -0.44698806, 'C', null, null, "occupied", "AEE1SC"), uk[0]);
        Assert.Equal(61, uk[1].MaxWingspanM);
        Assert.True(uk[1].Free);

        var a = VatsimStandData.ParseUkAssignment("""{"callsign":"BAW21N","id":866,"airfield":"EGLL","identifier":"509","assignment_source":"system_auto"}""");
        Assert.Equal(new UkAssignment("BAW21N", "EGLL", "509"), a);
    }

    [Fact]
    public void The_arrival_stand_leads_in_the_air_and_follows_the_touchdown_once_landed()
    {
        var input = new FsaInFlightInput("BVI100", "EIDW", "EKCH", "Cruise", Array.Empty<string>(), Array.Empty<(DateTime, string)>(),
            "EKCH", "Copenhagen", 150, 90, null, null, null, null, false, null, DateTime.UtcNow, Stand: "Arrival stand at EKCH: Gate C 32, Gate Medium.");
        var lines = FsaInFlight.Lines(input);
        Assert.Equal("Arrival stand at EKCH: Gate C 32, Gate Medium.", lines[0]);
        Assert.StartsWith("Phase: ", lines[1]);
        Assert.StartsWith("Destination Copenhagen", lines[2]);
        var landed = FsaInFlight.Lines(input with { Phase = "Landed", TouchdownFpm = -300 });
        Assert.StartsWith("Touchdown 300", landed[0]);
        Assert.Equal("Arrival stand at EKCH: Gate C 32, Gate Medium.", landed[1]);
    }
}
