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
        "7,Boeing,737-800,9,B738,N0246PG,,training fleet,EGLL,1000,Free For Booking,5000,97.1,2026-10-01 10:00:00,50,90,,,\n" +
        "8,Boeing,767-300,9,B763,N767BV,,European regional,KATL,1000,Free For Booking,5000,99.0,2026-11-01 10:00:00,50,90,,,\n" +
        "6,Boeing,747-400D,337,B744,AP-GXP,لیہ,US domestic,KATL,1000,Mothballed,13256,100.0,,0,0,,,\n";

    private static FsaRoute Training(int id, string number, string dep, string arr) =>
        new(id, number, dep, "", arr, "", 930, 1020, 16, "1234567", 126, 1, 0, "-1");

    private static readonly List<FsaRoute> Routes = new()
    {
        Training(1, "BVI0103", "EGLL", "EDDF"), Training(2, "BVI0104", "EDDF", "EGLL"),
        Training(3, "BVI0124", "KATL", "KMIA"), Training(5, "BVI0123", "KMIA", "KATL"),
        new(4, "BVI0001", "EGLL", "", "KJFK", "", 900, 1500, 16, "1234567", 300, 0, 0, "-1"),
    };

    [Fact]
    public void The_export_is_read_with_status_fleet_and_last_flight()
    {
        var list = FsaAircraftCsv.Parse(Csv);
        Assert.Equal(8, list.Count);
        var a = list[0];
        Assert.Equal(("N0245PG", "B738", "EGLL", "training fleet", "Free For Booking", 9), (a.Registration, a.Icao, a.Location, a.FleetName, a.StatusText, a.TypeId));
        Assert.Equal(99.4, a.Condition);
        Assert.Equal(new DateTime(2025, 11, 5, 23, 0, 22, DateTimeKind.Utc), a.LastFlightUtc);   // the website's CET, an hour ahead in winter
        Assert.Equal(new DateTime(2026, 11, 29, 19, 10, 40, DateTimeKind.Utc), FsaAircraftCsv.FromWebsiteTime(new DateTime(2026, 11, 29, 20, 10, 40)));
        Assert.Equal(new DateTime(2026, 7, 1, 10, 0, 0, DateTimeKind.Utc), FsaAircraftCsv.FromWebsiteTime(new DateTime(2026, 7, 1, 12, 0, 0)));   // summer: two hours
        Assert.True(a.FreeForBooking);
        Assert.False(list[1].FreeForBooking);
        Assert.Equal("Vision, One", list[3].Name);            // a quoted comma
        Assert.Equal("لیہ", list[7].Name);
        Assert.Null(list[7].LastFlightUtc);                    // never flown
    }

    [Fact]
    public void Training_choices_offer_only_training_aircraft_waiting_at_the_departure()
    {
        var choices = FsaTraining.Choices(Routes, FsaAircraftCsv.Parse(Csv), "KMEM");
        // the four training flights, those with a training aircraft waiting first; the schedule route is not training
        Assert.Equal(new[] { "BVI0103", "BVI0124", "BVI0104", "BVI0123" }, choices.Select(c => c.Route.Number));
        // Heathrow: every free training aircraft, jets first (best condition first), then the Mooney; never the A320
        // mid-transfer or the 757 from another fleet
        Assert.Equal(new[] { "N0245PG", "N0246PG", "N0278CH" }, choices[0].Waiting.Select(a => a.Registration));
        // Atlanta: the training 737-700, never the 767 from another fleet
        Assert.Equal(new[] { "N705WN" }, choices[1].Waiting.Select(a => a.Registration));
        Assert.Empty(choices[2].Waiting);
        Assert.Equal("BVI0103, EGLL to EDDF: training aircraft waiting there: N0245PG (737-800), N0246PG (737-800) and N0278CH (M20T). You would move there first.",
            FsaTraining.Describe(choices[0]));
        Assert.Equal("BVI0124, KATL to KMIA: training aircraft N705WN (737-700) is waiting there. You would move there first.",
            FsaTraining.Describe(choices[1]));
        Assert.Equal("BVI0104, EDDF to EGLL: no training aircraft is free there right now. You would move there first.",
            FsaTraining.Describe(choices[2]));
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
        Assert.Contains("New pilots fly two training flights and need a 100 percent rating on both to be promoted. They are flown in the airline's training aircraft.", intro);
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

    // ---------------- progress ----------------

    private static FsaAirlineFlight Flown(int id, string number, string dep, string arr, double rating, int daysAgo) =>
        new(id, 9, "Sam New", number, dep, arr, new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc).AddDays(-daysAgo), "B738", 1.2, 354, 150, 0, 0, 100, 400_000, rating, -180);

    [Fact]
    public void A_pilot_with_no_flights_needs_training()
    {
        var p = FsaTraining.Progress(new List<FsaAirlineFlight>(), Routes);
        Assert.True(p.NeedsTraining);
        Assert.Equal((0, 0, 2), (p.Flown, p.Passed, p.ToGo));
        Assert.False(p.JustCompleted);
    }

    [Fact]
    public void After_the_first_training_flight_the_way_back_comes_first()
    {
        var history = new List<FsaAirlineFlight> { Flown(1, "BVI0103", "EGLL", "EDDF", 100, 0) };
        var p = FsaTraining.Progress(history, Routes);
        Assert.True(p.NeedsTraining);
        Assert.Equal((1, 1, 1), (p.Flown, p.Passed, p.ToGo));
        // the 737 that flew it is at Frankfurt now
        var fleet = FsaAircraftCsv.Parse(Csv).Select(a => a.Registration == "N0245PG" ? a with { Location = "EDDF" } : a).ToList();
        var choices = FsaTraining.Choices(Routes, fleet, "EDDF", p.LastTraining);
        Assert.Equal("BVI0104", choices[0].Route.Number);
        Assert.Equal("N0245PG", choices[0].Aircraft!.Registration);
        var lines = FsaTraining.Continue("Sam", p, choices[0]);
        Assert.Equal("Well done, Sam: BVI0103, EGLL to EDDF, scored 100 percent. One training flight to go.", lines[0]);
        Assert.Equal("Next, the way back: BVI0104, EDDF to EGLL, is first in the list below. N0245PG is waiting there.", lines[1]);
    }

    [Fact]
    public void A_training_flight_under_100_percent_does_not_count()
    {
        var history = new List<FsaAirlineFlight> { Flown(1, "BVI0103", "EGLL", "EDDF", 92, 0) };
        var p = FsaTraining.Progress(history, Routes);
        Assert.Equal((1, 0, 2), (p.Flown, p.Passed, p.ToGo));
        Assert.StartsWith("BVI0103, EGLL to EDDF, scored 92 percent. Training needs 100 percent, so it does not count; fly another.",
            FsaTraining.Continue("Sam", p, null)[0]);
    }

    [Fact]
    public void The_second_flight_at_100_percent_completes_training()
    {
        var history = new List<FsaAirlineFlight> { Flown(2, "BVI0104", "EDDF", "EGLL", 100, 0), Flown(1, "BVI0103", "EGLL", "EDDF", 100, 1) };
        var p = FsaTraining.Progress(history, Routes);
        Assert.False(p.NeedsTraining);
        Assert.True(p.JustCompleted);
        Assert.StartsWith("Congratulations, Sam! That is your second training flight at 100 percent: you have completed BVI virtual's training in FSA Companion.",
            FsaTraining.Congratulations("Sam", "BVI virtual"));
        // a later flight is no longer "just completed"
        var later = history.Prepend(Flown(3, "BVI0001", "EGLL", "KJFK", 100, -1)).ToList();
        Assert.False(FsaTraining.Progress(later, Routes).JustCompleted);
    }

    [Fact]
    public void A_pilot_with_other_flights_is_past_training()
    {
        var history = new List<FsaAirlineFlight> { Flown(1, "BVI0001", "EGLL", "KJFK", 100, 3) };
        Assert.False(FsaTraining.Progress(history, Routes).NeedsTraining);
    }

    [Fact]
    public void Where_to_fly_next_offers_the_way_back_to_a_pilot_in_training()
    {
        var history = new List<FsaAirlineFlight> { Flown(1, "BVI0124", "KATL", "KMIA", 100, 0) };
        var fleet = FsaAircraftCsv.Parse(Csv).Select(a => a.Registration == "N705WN" ? a with { Location = "KMIA" } : a).ToList();
        var opts = FsaFlyNext.Suggest(new FlyNextInput("KMIA", Routes, fleet, new List<FsaAirlineFlight>(), history,
            new DateTime(2026, 11, 29, 18, 0, 0, DateTimeKind.Utc), icao => icao switch
            {
                "EGLL" => (51.47, -0.45), "EDDF" => (50.03, 8.57), "KATL" => (33.64, -84.43), "KMIA" => (25.79, -80.29), "KJFK" => (40.64, -73.78), _ => null,
            }));
        Assert.Equal("BVI0123", opts[0].Route.Number);
        Assert.Equal("N705WN", opts[0].Aircraft.Registration);
        Assert.False(opts[0].NeedsMove);
        Assert.All(opts, o => Assert.Equal(FlyNextKind.Training, o.Reasons[0].Kind));
    }

    [Fact]
    public void The_training_fleet_flies_training_flights_only()
    {
        var training = new FsaAircraft(1, "A320", "RA-ELL", "", "EGLL", 99, 0, 0, 0, null) { FleetName = "training fleet" };
        var regular = new FsaAircraft(2, "A320", "G-EUUA", "", "EGLL", 99, 0, 0, 0, null) { FleetName = "European domestics " };
        Assert.True(FsaTraining.FitsFlight(training, trainingFlight: true));
        Assert.False(FsaTraining.FitsFlight(training, trainingFlight: false));
        Assert.True(FsaTraining.FitsFlight(regular, trainingFlight: false));
        Assert.False(FsaTraining.FitsFlight(regular, trainingFlight: true));
        Assert.True(FsaTraining.IsTrainingRoute(Routes[0]));
        Assert.False(FsaTraining.IsTrainingRoute(Routes[4]));
        // the no-aircraft reason never names a training aircraft as "free there" for another flight
        var typed = new FsaRoute(9, "BVI0367", "EGLL", "", "GCLP", "", 900, 1300, 16, "1234567", 300, 0, 0, "8");
        string why = FsaFlyNext.NoAircraftWords(typed, "EGLL", new[] { training with { Manufacturer = "Airbus", TypeName = "A320" } });
        Assert.DoesNotContain("A320", why);
    }
}
