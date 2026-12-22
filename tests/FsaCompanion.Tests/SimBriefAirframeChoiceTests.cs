using System.Text.Json;
using FsaCompanion.Services;
using Xunit;

namespace FsaCompanion.Tests;

public class SimBriefAirframeChoiceTests
{
    private const string List = """
    {"A320":{"aircraft_icao":"A320","airframes":[
      {"airframe_internal_id":"A320","airframe_icao":"A320","airframe_name":"A320-200","airframe_passengers":180,"airframe_comments":"Default","airframe_options":{"wgtunits":"LBS","oew":96518,"mzfw":137789,"paxwgt":175,"bagwgt":55}},
      {"airframe_internal_id":"80_2","airframe_icao":"A320","airframe_name":"A320-214","airframe_passengers":180,"airframe_comments":"Fenix Simulations (MSFS) - A320 CFM (SL)","airframe_options":{"wgtunits":"KGS","oew":43862,"mzfw":61000,"paxwgt":80,"bagwgt":15}},
      {"airframe_internal_id":"9_1","airframe_icao":"A320","airframe_name":"A320-214","airframe_passengers":188,"airframe_comments":"ToLiss (X-Plane) - CFM56-5B4","airframe_options":{"wgtunits":"KGS","oew":43220,"mzfw":62500,"paxwgt":80,"bagwgt":15}}]},
     "B737":{"aircraft_icao":"B737","airframes":[
      {"airframe_internal_id":"B737","airframe_icao":"B737","airframe_name":"B737-700","airframe_passengers":149,"airframe_comments":"Default","airframe_options":{"wgtunits":"KGS","oew":37648,"mzfw":55202,"paxwgt":80,"bagwgt":15}},
      {"airframe_internal_id":"5_1","airframe_icao":"B737","airframe_name":"B737-700 BBJ","airframe_passengers":19,"airframe_comments":"PMDG (MSFS) - 737-700 BBJ","airframe_options":{"wgtunits":"KGS","oew":42000,"mzfw":57000,"paxwgt":80,"bagwgt":15}},
      {"airframe_internal_id":"5_2","airframe_icao":"B737","airframe_name":"B737-700BDSF","airframe_passengers":0,"airframe_comments":"PMDG (MSFS) - 737-700 BDSF","airframe_options":{"wgtunits":"KGS","oew":36000,"mzfw":55202,"paxwgt":0,"bagwgt":0}}]}}
    """;

    private static List<SimBriefAirframeChoice> Choices(string icao)
    {
        using var doc = JsonDocument.Parse(List);
        return SimBriefAirframes.ParseChoices(doc.RootElement, icao);
    }

    [Fact]
    public void Every_airframe_of_the_type_is_offered_default_first_with_its_weights_in_kg()
    {
        var c = Choices("A320");
        Assert.Equal(new[] { "A320", "80_2", "9_1" }, c.Select(x => x.Id));
        Assert.True(c[0].IsDefault);
        Assert.Equal(62500, c[0].Weights!.MzfwKg);
        Assert.Equal(61000, c[1].Weights!.MzfwKg);
        Assert.Equal(95, c[1].Weights!.PaxKg);
        Assert.Equal("Fenix Simulations (MSFS) - A320 CFM (SL)", c[1].Label);
    }

    [Fact]
    public void The_choice_starts_on_the_last_one_for_this_aircraft_then_the_types_then_a_guess()
    {
        var c = Choices("B737");
        Assert.Equal(1, SimBriefAirframeGuess.Index(c, "5_1", "B737", "Boeing 737-700", 55202, null, false));   // this aircraft's last
        Assert.Equal(0, SimBriefAirframeGuess.Index(c, null, "B737", "Boeing 737-700 BBJ", 55202, null, false)); // the type's kept one
        Assert.Equal(1, SimBriefAirframeGuess.Index(c, null, null, "Boeing 737-700 BBJ", 55202, null, false));   // the name says BBJ
        Assert.Equal(0, SimBriefAirframeGuess.Index(c, null, null, "Boeing 737-700", 55202, null, false));       // nearest maximum
        Assert.Equal(2, SimBriefAirframeGuess.Index(c, null, null, "Boeing 737-700", 55202, null, true));        // a freight booking: the freighter
        // the aircraft is fitted with an add-on's seat count: that add-on's airframe, before the nearest maximum
        Assert.Equal(2, SimBriefAirframeGuess.Index(Choices("A320"), null, null, "Airbus A320-200", 61000, 188, false));
        Assert.Equal(1, SimBriefAirframeGuess.Index(Choices("A320"), null, null, "Airbus A320-200", 61000, 161, false));
    }

    [Fact]
    public void A_freighter_is_asked_again_when_a_passenger_airframe_was_kept_for_it()
    {
        var c = Choices("B737");
        Assert.Null(SimBriefAirframeGuess.KeptForFreighter(c, "5_1"));          // a passenger airframe, and a freighter is listed
        Assert.Equal("5_2", SimBriefAirframeGuess.KeptForFreighter(c, "5_2"));  // the freighter stays
        Assert.Equal("7_7", SimBriefAirframeGuess.KeptForFreighter(c, "7_7"));  // the pilot's own, not in the list
        Assert.Equal("80_2", SimBriefAirframeGuess.KeptForFreighter(Choices("A320"), "80_2"));   // no freighter listed
        Assert.Null(SimBriefAirframeGuess.KeptForFreighter(c, null));
    }

    [Fact]
    public void A_freighters_cargo_room_needs_no_passenger_weight_and_its_words_name_no_cabin()
    {
        var w = Choices("B737")[2].Weights! with { PaxKg = 0 };
        Assert.Equal(55202 - 36000 - 50, FsaPayloadRoom.AirframeCargoRoom(w, 0));
        Assert.Null(FsaPayloadRoom.AirframeCargoRoom(w, 100));
        Assert.StartsWith("FS Airlines can load about", FsaPayloadRoom.ScheduledOverWords(w, 60000, 36000, 24000, 0));
    }

    [Fact]
    public void A_passenger_booking_never_starts_on_a_freighter()
        => Assert.NotEqual(2, SimBriefAirframeGuess.Index(Choices("B737"), null, null, "Boeing 737-700BDSF", 55202, null, false));

    [Fact]
    public void The_airframe_limits_the_cargo_beside_the_passengers()
    {
        var fenix = Choices("A320")[1].Weights!;
        // 61,000 - 43,862 - 150 x 95 - 50 margin
        Assert.Equal(2838, FsaPayloadRoom.AirframeCargoRoom(fenix, 150));
        Assert.True(FsaPayloadRoom.AirframeCargoRoom(fenix, 180) < 0);
        Assert.Null(FsaPayloadRoom.AirframeCargoRoom(null, 150));
        // never more packages than the airframe can carry, whatever FS Airlines' figures leave
        Assert.Equal(2838, FsaPayloadRoom.PreBookingRoom(62500, 61000, 41244, 150, null, 2838));
        Assert.Equal(0, FsaPayloadRoom.PreBookingRoom(62500, 61000, 41244, 180, null, -12));
    }

    [Fact]
    public void Freight_that_does_not_fit_is_left_off_the_plan_and_said()
    {
        var fenix = Choices("A320")[1].Weights!;
        Assert.Null(FsaPayloadRoom.TrimmedCargoWords(fenix, 150, 2000, out double all));
        Assert.Equal(2000, all);
        string? words = FsaPayloadRoom.TrimmedCargoWords(fenix, 150, 5000, out double send);
        Assert.Equal(2838, send);
        Assert.Contains("is left off", words);
        Assert.Contains("passengers alone", FsaPayloadRoom.TrimmedCargoWords(fenix, 180, 500, out double none));
        Assert.Equal(0, none);
    }

    [Fact]
    public void The_link_takes_the_trimmed_freight_in_the_pilots_unit()
    {
        string url = "https://www.simbrief.com/system/dispatch.php?orig=EGLL&pax=150&cargo=5.815&units=KGS";
        Assert.Equal(5815, FsaPlanMatch.LinkCargoKg(url));
        string cut = FsaPlanMatch.WithCargo(url, 2838);
        Assert.Contains("cargo=2.838&units=KGS", cut);
        Assert.Contains("units=LBS", FsaPlanMatch.WithPilotSetup(cut, "80_2", true));
    }

    [Fact]
    public void A_chosen_airframe_stands_until_a_later_plan_uses_another()
    {
        var mine = new SimBriefMyAirframes();
        mine.ByType["A320"] = "80_2";
        mine.ChosenUtc["A320"] = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
        var plan = new SimBriefPlan("BVI", "1", "EGLL", "EDDF", "", "A320", "", "", 0, 0, 0, 150, 0, 0, 0, new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc)) { AirframeId = "9_1", MzfwKg = 62500 };
        mine.Learn(plan);
        Assert.Equal("80_2", mine.ByType["A320"]);
        mine.Learn(plan with { GeneratedUtc = new DateTime(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc) });
        Assert.Equal("9_1", mine.ByType["A320"]);
        Assert.Equal(62500, mine.WeightsFor("A320")!.MzfwKg);
    }

    [Fact]
    public void A_scheduled_booking_warns_when_fs_airlines_will_load_more_than_the_airframe_carries()
    {
        var fenix = Choices("A320")[1].Weights!;
        // FS Airlines: 62,500 - 41,244 - 180 x 102 - 4 x 85 = 2,556 kg of cargo; the Fenix has none to spare
        string? words = FsaPayloadRoom.ScheduledOverWords(fenix, 62500, 41244, 11022, 180);
        Assert.Contains("can load about", words);
        Assert.Contains("cannot be limited", words);
        // an airframe as strong as FS Airlines' own: nothing said
        Assert.Null(FsaPayloadRoom.ScheduledOverWords(fenix with { OewKg = 41244, MzfwKg = 62500, PaxKg = 102 }, 62500, 41244, 11022, 180));
        Assert.Null(FsaPayloadRoom.ScheduledOverWords(fenix, null, 41244, 11022, 180));
    }

    [Fact]
    public void Plan_in_SimBrief_names_the_chosen_airframe_and_uses_its_limit()
    {
        var mine = new SimBriefMyAirframes();
        var fenix = Choices("A320")[1];
        // what Choose keeps (without the file)
        mine.ByType["A320"] = fenix.Id;
        mine.Weights["A320"] = new SimBriefKeptWeights(fenix.Id, fenix.Label, fenix.Weights!.OewKg, fenix.Weights.MzfwKg, fenix.Weights.PaxKg);
        mine.ChosenUtc["A320"] = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
        // the latest plan is older and for another airframe: the link still names the chosen one
        mine.Learn(new SimBriefPlan("BVI", "1", "EGLL", "EDDF", "", "A320", "", "", 0, 0, 0, 150, 0, 0, 0, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc)) { AirframeId = "9_1", MzfwKg = 62500 });
        Assert.Equal("80_2", SimBriefMyAirframes.Pick("A320", mine, Array.Empty<SimBriefAirframeRef>()));
        Assert.Equal(61000, mine.WeightsFor("A320")!.MzfwKg);
        // weights kept for another airframe than the link names are not used as the limit
        mine.ByType["A320"] = "9_1";
        Assert.Null(mine.WeightsFor("A320"));
    }

    [Fact]
    public void A_plan_made_with_the_excess_left_off_is_not_called_a_mismatch()
    {
        var plan = new SimBriefPlan("BVI", "1", "EGLL", "EDDF", "", "A320", "", "", 0, 0, 0, 150, 2838, 0, 0, null) { OewKg = 43862, MzfwKg = 61000, PaxKg = 95 };
        var booked = new FsaBookedFlight("BVI1", "EGLL", "EDDF", 150, 150, 0, 0, 5000, 1, null, null);
        Assert.Empty(FsaPlanMatch.Differences(plan, booked, "A320"));
        Assert.NotNull(FsaPlanMatch.LoadNote(plan, booked));
        // a plan simply made with less freight, with room to spare, still is
        Assert.NotEmpty(FsaPlanMatch.Differences(plan with { CargoKg = 1000 }, booked, "A320"));
    }

    private static FsaReadyInputs Ready(double simZfw, double? fsaZfw) =>
        new("A320", "Airbus A320-200", "A320", 0, "EGLL", 9000, 8000, simZfw, fsaZfw, simZfw + 9000, 78000) { SimEmptyKg = 43862, ExpectedDowKg = 41244 };

    [Fact]
    public void At_Fly_the_aircraft_is_checked_against_the_plan_not_fs_airlines_figure()
    {
        // FS Airlines expects 62,400 kg; the plan (and the Fenix) are at 60,900: loaded to the plan is right
        Assert.Empty(FsaReadyCheck.Evaluate(Ready(60800, 62400) with { PlanZfwKg = 60900, AirframeMzfwKg = 61000 }));
        string off = Assert.Single(FsaReadyCheck.Evaluate(Ready(52000, 62400) with { PlanZfwKg = 60900 }));
        Assert.Contains("Load the aircraft to the plan", off);
        // no plan: FS Airlines' figure is over the airframe's maximum, so the maximum is the target
        Assert.Empty(FsaReadyCheck.Evaluate(Ready(60500, 62400) with { AirframeMzfwKg = 61000 }));
        Assert.Contains("not to FS Airlines' figure", Assert.Single(FsaReadyCheck.Evaluate(Ready(50000, 62400) with { AirframeMzfwKg = 61000 })));
    }

    [Fact]
    public void The_cabin_crew_come_off_the_cargo_and_a_plan_at_its_airframes_seats_matches()
    {
        Assert.Equal(340, FsaPayloadRoom.CrewKg(180));
        var fenix = Choices("A320")[1].Weights!;
        Assert.Equal(176, FsaPayloadRoom.AirframeMaxPassengers(fenix, 180));   // (61,000 - 43,862 - 340 - 50) / 95
        var plan = new SimBriefPlan("BVI", "1", "EGLL", "EDDF", "", "A20N", "", "", 0, 0, 0, 174, 0, 0, 0, null) { AirframePassengers = 174 };
        var booked = new FsaBookedFlight("BVI1", "EGLL", "EDDF", 190, 190, 0, 0, 0, 1, null, null);
        Assert.Empty(FsaPlanMatch.Differences(plan, booked, "A20N"));
        Assert.NotEmpty(FsaPlanMatch.Differences(plan with { Passengers = 150 }, booked, "A20N"));
    }
}
