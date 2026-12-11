using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaDispatchTests
{
    private static FsaAirlineFlight Flight(string dep, DateTime when, double price) =>
        new(1, 1, "P", "BVI1", dep, "EKCH", when, "A320", 1, 100, 100, 0, 0, 0, 0, 100, 100) { FuelPrice = price };

    [Fact]
    public void The_suggested_figure_and_up_to_ten_minutes_more_are_signed_off()
    {
        Assert.Equal(DispatchAnswer.SignedOff, FsaDispatch.Judge(30, 30));
        Assert.Equal(DispatchAnswer.SignedOff, FsaDispatch.Judge(30, 40));
        Assert.Equal(DispatchAnswer.TooMuch, FsaDispatch.Judge(30, 45));
        Assert.Equal(DispatchAnswer.TooLittle, FsaDispatch.Judge(30, 25));
        Assert.Equal(DispatchAnswer.SignedOff, FsaDispatch.Judge(0, 0));
        Assert.Equal(DispatchAnswer.SignedOff, FsaDispatch.Judge(0, 10));
        Assert.Equal(DispatchAnswer.TooMuch, FsaDispatch.Judge(0, 15));
    }

    [Fact]
    public void The_dispatch_line_says_signed_off_or_why_not()
    {
        Assert.Equal("Signed off by BVI dispatch.", FsaDispatch.Line(30, 30));
        Assert.Equal("Signed off by BVI dispatch: 10 minutes more than suggested is within the captain's allowance.", FsaDispatch.Line(30, 40));
        Assert.Equal("Not signed off by BVI dispatch: 60 minutes is 30 more than the forecast calls for. They will ask if you are sure.", FsaDispatch.Line(30, 60));
        Assert.Equal("Not signed off by BVI dispatch: 10 minutes is 20 minutes less than suggested. They will ask if you are sure.", FsaDispatch.Line(30, 10));
        Assert.Equal("Not signed off by BVI dispatch: no extra fuel is 30 minutes less than suggested. They will ask if you are sure.", FsaDispatch.Line(30, 0));
    }

    [Fact]
    public void Dispatch_asks_only_when_it_has_not_signed_off()
    {
        Assert.Null(FsaDispatch.Question(30, 35, "thunderstorms", 100));
        Assert.Equal("BVI dispatch: you are taking 60 minutes of extra fuel where 30 cover what is forecast. That is about 2,400 v$ more for the airline to buy. Are you sure?",
            FsaDispatch.Question(30, 60, "thunderstorms", 2398));
        Assert.Equal("BVI dispatch: you are taking 20 minutes of extra fuel where nothing on this flight calls for any. Are you sure?",
            FsaDispatch.Question(0, 20, null, null));
        Assert.Equal("BVI dispatch: you are leaving behind all of the 30 minutes suggested for thunderstorms at times at Heathrow. Are you sure?",
            FsaDispatch.Question(30, 0, "thunderstorms at times at Heathrow", null));
        Assert.Equal("BVI dispatch: you are taking only 10 minutes of the 30 minutes suggested. Are you sure?",
            FsaDispatch.Question(30, 10, " ", null));
    }

    [Fact]
    public void The_price_comes_from_the_newest_flight_out_of_the_departure_else_the_newest_anywhere()
    {
        var t = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var log = new[] { Flight("EGLL", t, 1.0), Flight("EGLL", t.AddDays(2), 2.0), Flight("KJFK", t.AddDays(5), 3.0), Flight("EDDF", t.AddDays(9), 0) };
        Assert.Equal(2.0 * 1.234, FsaDispatch.PricePerKg(log, "egll", out var from)!.Value, 6);
        Assert.Equal("EGLL", from);
        Assert.Equal(3.0 * 1.234, FsaDispatch.PricePerKg(log, "LFPG", out from)!.Value, 6);
        Assert.Equal("KJFK", from);
        Assert.Null(FsaDispatch.PricePerKg(new[] { Flight("EGLL", t, 0) }, "EGLL", out from));
        Assert.Null(from);
        Assert.Null(FsaDispatch.PricePerKg(null, "EGLL", out _));
    }

    [Fact]
    public void The_choice_line_gives_minutes_weight_and_price_and_marks_the_suggestion()
    {
        Assert.Equal("30 minutes, about 1,140 kg, about 2,280 v$ to buy: dispatch suggests this", FsaDispatch.ChoiceWords(30, 30, 1140, 2.0));
        Assert.Equal("45 minutes, about 1,710 kg, about 3,420 v$ to buy", FsaDispatch.ChoiceWords(45, 30, 1710, 2.0));
        Assert.Equal("45 minutes, about 1,710 kg", FsaDispatch.ChoiceWords(45, 30, 1710, null));
        Assert.Equal("45 minutes", FsaDispatch.ChoiceWords(45, 30, null, 2.0));
        Assert.Equal("No extra fuel: dispatch suggests none", FsaDispatch.ChoiceWords(0, 0, null, null));
        Assert.Equal("No extra fuel", FsaDispatch.ChoiceWords(0, 30, null, null));
    }

    [Fact]
    public void The_cost_lines_give_the_purchase_and_what_carrying_it_burns()
    {
        var l = FsaDispatch.CostLines(1140, 3.5, 2.0, "Heathrow", true);
        Assert.Equal(new[]
        {
            "Buying it costs the airline about 2,280 v$, at the last fuel price at Heathrow. What is not burned stays in the aircraft for its next flight.",
            "Burned just by carrying it: about 280 v$ that does not come back.",
        }, l);
        Assert.Equal("Buying it costs the airline about 2,280 v$, at the airline's last fuel price, paid at Kennedy. What is not burned stays in the aircraft for its next flight.",
            FsaDispatch.CostLines(1140, null, 2.0, "Kennedy", false).Single());
        Assert.Empty(FsaDispatch.CostLines(1140, 3.5, null, "Heathrow", true));
        Assert.Empty(FsaDispatch.CostLines(null, 3.5, 2.0, "Heathrow", true));
        // a short hop: carrying it burns too little to mention
        Assert.Single(FsaDispatch.CostLines(500, 0.5, 2.0, "Heathrow", true));
    }

    [Fact]
    public void The_remark_says_whose_decision_the_fuel_was()
    {
        Assert.Equal("DISPATCH SIGNED OFF", FsaDispatch.RemarkLead(30, 35));
        Assert.Equal("CAPTAINS DECISION", FsaDispatch.RemarkLead(30, 60));
        Assert.Equal("CAPTAINS DECISION", FsaDispatch.RemarkLead(30, 0));
    }

    [Fact]
    public void The_plan_line_compares_the_planned_extra_with_the_suggestion()
    {
        Assert.Equal("The plan carries about 30 minutes of extra fuel, 1,140 kg: signed off by BVI dispatch.", FsaDispatch.PlanLine(30, 1140, 38));
        Assert.Equal("The plan carries about 60 minutes of extra fuel, 2,280 kg, 30 minutes more than the briefing suggested: not signed off by BVI dispatch.", FsaDispatch.PlanLine(30, 2280, 38));
        Assert.Equal("The plan carries no extra fuel, where the briefing suggested 30 minutes: not signed off by BVI dispatch.", FsaDispatch.PlanLine(30, 0, 38));
        Assert.Null(FsaDispatch.PlanLine(0, 0, 38));
        Assert.Null(FsaDispatch.PlanLine(30, 1140, null));
    }

    [Fact]
    public void The_in_flight_traffic_check_speaks_only_when_holding_fuel_is_called_for()
    {
        Assert.Null(FsaDispatch.TrafficCheckLines("Quiet: 3 arrivals due around your landing time.", null, 0, 38, 500));
        Assert.Equal(new[]
        {
            "Event at your arrival: X.",
            "About 24 arrivals an hour around your landing time: busy.",
            "BVI dispatch: that calls for about 30 minutes of holding fuel, about 1,140 kg.",
            "Your plan carries 1,200 kg of extra fuel: enough for it.",
        }, FsaDispatch.TrafficCheckLines("About 24 arrivals an hour around your landing time: busy.", "Event at your arrival: X.", 30, 38, 1200));
        var shortOf = FsaDispatch.TrafficCheckLines("Busy.", null, 20, 38, 0)!;
        Assert.Equal("Your plan carries no extra fuel, about 760 kg short of that. Expect to hold, check the fuel at the top of descent, and decide early whether you would divert.", shortOf[^1]);
        Assert.Equal(new[] { "Busy.", "BVI dispatch: that calls for about 20 minutes of holding fuel." }, FsaDispatch.TrafficCheckLines("Busy.", null, 20, null, 500));
    }
}
