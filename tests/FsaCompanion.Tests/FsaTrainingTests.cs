using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaTrainingTests
{
    // the export's real header and rows shaped like the live ones (2026-11-29), trimmed
    private const string Csv =
        "﻿id,manufacturer,type,acdb_id,icao,registration,name,fleet,location,value,status,fuel,state,last flight,total flights,total hours,last maintenance,leased from,lease expire\n" +
        "1,Boeing,737-800,9,B738,N0245PG,,training fleet,EGLL,1000,Free For Booking,5000,99.4,2025-11-06 00:00:22,192,400,2026-01-01 10:00:00,,\n" +
        "2,Airbus,A320-200,16,A320,RA-ELL,,training fleet,EGLL,1000,Transfer In Progress,5000,98.8,2026-11-14 22:14:43,220,500,,,\n" +
        "3,Mooney,M20M Bravo,500,M20T,N0278CH,,training fleet,EGLL,100,Free For Booking,100,94.3,2023-05-08 21:56:09,3,4,,,\n" +
        "4,Boeing,757-200,8,B752,N0343EZ,\"Vision, One\",European regional,EGLL,1000,Free For Booking,6000,97.0,2026-11-29 19:10:00,300,700,,,\n" +
        "5,Boeing,737-700ER,7,B737,N705WN,,training fleet,KATL,1000,Free For Booking,4000,99.8,2024-08-05 16:42:57,49,90,,,\n" +
        "6,Boeing,747-400D,337,B744,AP-GXP,لیہ,US domestic,KATL,1000,Mothballed,13256,100.0,,0,0,,,\n";

    private static FsaRoute Training(int id, string number, string dep, string arr) =>
        new(id, number, dep, "", arr, "", 930, 1020, 16, "1234567", 126, 1, 0, "-1");

    private static readonly List<FsaRoute> Routes = new()
    {
        Training(1, "BVI0103", "EGLL", "EDDF"), Training(2, "BVI0104", "EDDF", "EGLL"), Training(3, "BVI1572", "KDFW", "KATL"),
        new(4, "BVI0001", "EGLL", "", "KJFK", "", 900, 1500, 16, "1234567", 300, 0, 0, "-1"),
    };

    [Fact]
    public void The_export_is_read_with_status_fleet_and_last_flight()
    {
        var list = FsaAircraftCsv.Parse(Csv);
        Assert.Equal(6, list.Count);
        var a = list[0];
        Assert.Equal(("N0245PG", "B738", "EGLL", "training fleet", "Free For Booking", 9), (a.Registration, a.Icao, a.Location, a.FleetName, a.StatusText, a.TypeId));
        Assert.Equal(99.4, a.Condition);
        Assert.Equal(new DateTime(2025, 11, 6, 0, 0, 22, DateTimeKind.Utc), a.LastFlightUtc);
        Assert.True(a.FreeForBooking);
        Assert.False(list[1].FreeForBooking);
        Assert.Equal("Vision, One", list[3].Name);            // a quoted comma
        Assert.Equal("لیہ", list[5].Name);
        Assert.Null(list[5].LastFlightUtc);                    // never flown
    }

    [Fact]
    public void Training_choices_offer_the_training_fleets_jet_first()
    {
        var choices = FsaTraining.Choices(Routes, FsaAircraftCsv.Parse(Csv), "KMEM");
        Assert.Equal(new[] { "BVI0103", "BVI0104", "BVI1572" }, choices.Select(c => c.Route.Number));   // the schedule route is not training
        Assert.Equal("N0245PG", choices[0].Aircraft!.Registration);   // not the A320 mid-transfer, nor the Mooney, nor the 757
        Assert.Null(choices[1].Aircraft);                               // nothing at Frankfurt
        Assert.Null(choices[2].Aircraft);                               // nothing at Dallas
        Assert.Equal("BVI0103, EGLL to EDDF: N0245PG, 737-800 from the training fleet, is waiting there. You would move there first.",
            FsaTraining.Describe(choices[0]));
        Assert.Equal("BVI0104, EDDF to EGLL: no training aircraft is waiting there now; the aircraft list shows what can fly it. You would move there first.",
            FsaTraining.Describe(choices[1]));
    }

    [Fact]
    public void A_pilot_already_there_is_told_so()
    {
        var choices = FsaTraining.Choices(Routes, FsaAircraftCsv.Parse(Csv), "EGLL");
        Assert.True(choices[0].AtPilotAirport);
        Assert.EndsWith("It leaves from where you are.", FsaTraining.Describe(choices[0]));
    }

    [Fact]
    public void The_welcome_says_what_training_is()
    {
        var intro = FsaTraining.Intro("Sam", "BVI virtual", 3, "Memphis");
        Assert.Equal("Welcome to BVI virtual, Sam!", intro[0]);
        Assert.Contains("New pilots fly two training flights and need a 100 percent rating on both to be promoted.", intro);
        Assert.Contains(intro, l => l.Contains("moves you there from Memphis", StringComparison.Ordinal));
        Assert.Contains(FsaTraining.Intro("Sam", "BVI virtual", 0, "Memphis"), l => l.StartsWith("The airline's schedule has no training flights", StringComparison.Ordinal));
    }

    [Fact]
    public void Where_to_fly_next_puts_training_first_for_a_new_pilot()
    {
        var input = new FlyNextInput("KMEM", Routes, FsaAircraftCsv.Parse(Csv), new List<FsaAirlineFlight>(), new List<FsaAirlineFlight>(),
            new DateTime(2026, 11, 29, 18, 0, 0, DateTimeKind.Utc), icao => icao switch
            {
                "EGLL" => (51.47, -0.45), "EDDF" => (50.03, 8.57), "KDFW" => (32.90, -97.04), "KATL" => (33.64, -84.43), "KJFK" => (40.64, -73.78), _ => null,
            });
        var opts = FsaFlyNext.Suggest(input);
        var first = opts[0];
        Assert.Equal("BVI0103", first.Route.Number);
        Assert.Equal(FlyNextKind.Training, first.Reasons[0].Kind);
        Assert.Equal("N0245PG", first.Aircraft.Registration);
        Assert.True(first.NeedsMove);
    }
}
