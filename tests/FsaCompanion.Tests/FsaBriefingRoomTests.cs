using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaBriefingRoomTests
{
    private static readonly DateTime Dep = new(2026, 12, 12, 14, 30, 0, DateTimeKind.Utc);

    private static WeatherAtTime Wx(bool ils = true, bool deIce = false, WeatherAtTimeSource source = WeatherAtTimeSource.Forecast, params WeatherFinding[] findings) =>
        new(source, Dep, null, findings, new[] { "Forecast for 16:20 UTC: wind 240 degrees at 10 knots." }, "27L", ils, 4, deIce);

    private static BriefingInput Input(WeatherAtTime? dep = null, WeatherAtTime? arr = null) =>
        new("BVI123, Heathrow to Copenhagen", "EGLL", "Heathrow", "EKCH", "Copenhagen", "A320", Dep, Dep.AddMinutes(110), Dep.AddMinutes(-30), 530)
        {
            DepartureWeather = dep ?? Wx(),
            ArrivalWeather = arr ?? Wx(),
        };

    private static WeatherFinding F(WeatherFindingKind k, WeatherCertainty c) => new(k, c, k + " words.");

    [Fact]
    public void A_flight_with_nothing_found_is_good_to_go_with_no_extra_fuel()
    {
        var v = FsaBriefingRoom.Compose(Input());
        Assert.Equal("Good to go.", v.Verdict[0]);
        Assert.Equal("BVI123, Heathrow to Copenhagen: leaving 14:30 UTC, landing about 16:20 UTC.", v.Verdict[1]);
        Assert.Equal("Dispatch suggests no extra fuel.", v.Verdict[2]);
        Assert.Equal(0, v.ExtraFuelMinutes);
        Assert.Empty(v.Suggestions);
        Assert.Equal(new[] { "Departure, Heathrow", "Arrival, Copenhagen, about 16:20 UTC", "En route", "How the fuel was worked out" }, v.Sections.Select(s => s.Title));
        Assert.Equal("Nothing found on the way.", v.Sections[2].Lines.Single());
    }

    [Fact]
    public void Thunderstorms_at_times_at_the_landing_time_are_thirty_minutes_and_a_thing_to_know()
    {
        var v = FsaBriefingRoom.Compose(Input(arr: Wx(findings: F(WeatherFindingKind.Thunderstorm, WeatherCertainty.Temporary))));
        Assert.Equal("Go, with one thing to know.", v.Verdict[0]);
        Assert.Equal("Thunderstorms at times at Copenhagen when you land.", v.Verdict[1]);
        Assert.Equal(30, v.ExtraFuelMinutes);
        Assert.Equal("thunderstorms at times at Copenhagen around your landing time", v.FuelReason);
        Assert.Contains("Dispatch suggests 30 minutes of extra fuel.", v.Verdict);
        Assert.Contains("Thunderstorm words.", v.Sections[1].Lines);
        Assert.Equal(38, v.HoldingKgPerMinute!.Value, 3);
    }

    [Fact]
    public void Low_visibility_adds_no_fuel_and_does_not_weigh_in_the_verdict()
    {
        var v = FsaBriefingRoom.Compose(Input(arr: Wx(findings: new WeatherFinding(WeatherFindingKind.AutolandNeeded, WeatherCertainty.Prevailing, "Visibility 300 metres: an autoland will be needed."))));
        Assert.Equal("Good to go.", v.Verdict[0]);
        Assert.Equal(0, v.ExtraFuelMinutes);
        Assert.Contains("Visibility 300 metres: an autoland will be needed.", v.Sections[1].Lines);
    }

    [Fact]
    public void A_crosswind_over_the_limit_or_prevailing_thunderstorms_mean_think_twice()
    {
        var v = FsaBriefingRoom.Compose(Input(arr: Wx(findings: F(WeatherFindingKind.CrosswindOverLimit, WeatherCertainty.Prevailing))));
        Assert.Equal("Think twice.", v.Verdict[0]);
        Assert.Equal("A crosswind over the limit at Copenhagen when you land.", v.Verdict[1]);
        v = FsaBriefingRoom.Compose(Input(arr: Wx(findings: F(WeatherFindingKind.Thunderstorm, WeatherCertainty.Prevailing))));
        Assert.Equal("Think twice.", v.Verdict[0]);
        Assert.Equal(45, v.ExtraFuelMinutes);
    }

    [Fact]
    public void A_likely_runway_without_an_ils_is_a_thing_to_know_and_brings_the_alternate()
    {
        var input = Input(arr: Wx(ils: false)) with { Alternate = new BriefingAlternate("ESMS", "Malmo", 18.4, "its forecast for then has nothing against it.") };
        var v = FsaBriefingRoom.Compose(input);
        Assert.Equal("Go, with one thing to know.", v.Verdict[0]);
        Assert.Equal("The likely runway at Copenhagen, 27 left, has no ILS.", v.Verdict[1]);
        Assert.Equal("ESMS", v.Alternate);
        Assert.Equal("Plan Malmo, ESMS, as your alternate, because of the likely runway at Copenhagen, 27 left, having no ILS. It is 18 miles from Copenhagen and its forecast for then has nothing against it. Unticked, SimBrief picks the alternate itself.", v.Suggestions.Single().Words);
    }

    [Fact]
    public void An_alternate_is_not_offered_when_the_destination_gives_no_reason()
    {
        var v = FsaBriefingRoom.Compose(Input() with { Alternate = new BriefingAlternate("ESMS", "Malmo", 18, "good.") });
        Assert.Null(v.Alternate);
        Assert.Empty(v.Suggestions);
    }

    [Fact]
    public void De_icing_is_extra_taxi_fuel_not_holding_fuel()
    {
        var v = FsaBriefingRoom.Compose(Input(dep: Wx(deIce: true)));
        Assert.Equal(0, v.ExtraFuelMinutes);
        Assert.Equal(20, v.ExtraTaxiMinutes);
        Assert.Equal(BriefingSuggestionKind.TaxiFuel, v.Suggestions.Single().Kind);
        Assert.StartsWith("Extra taxi fuel: 20 minutes, about ", v.Suggestions.Single().Words);
        Assert.EndsWith(", for de-icing before departure", v.Suggestions.Single().Words);
        Assert.Contains("Dispatch suggests 20 minutes of extra taxi fuel, and no extra holding fuel.", v.Verdict);
        Assert.Contains("De-icing is likely before departure.", v.Sections[0].Lines);
    }

    [Fact]
    public void A_traffic_note_adds_half_on_top_of_the_weather_and_goes_to_its_section()
    {
        var note = new BriefingNote(BriefingPart.Arrival, "VATSIM event at Copenhagen when you land: Copenhagen Overload, a regional event.", BriefingWeight.Know,
            new FuelReason(FuelGroup.Destination, FuelCause.Traffic, 30, "a regional VATSIM event at Copenhagen at your landing time", "EVENT"), "a VATSIM event at Copenhagen when you land");
        var v = FsaBriefingRoom.Compose(Input(arr: Wx(findings: F(WeatherFindingKind.Thunderstorm, WeatherCertainty.Temporary))) with { Notes = new[] { note } });
        Assert.Equal(45, v.ExtraFuelMinutes);   // 30 + half of 30
        Assert.Equal("Go, with two things to know.", v.Verdict[0]);
        Assert.Contains("A VATSIM event at Copenhagen when you land.", v.Verdict);
        Assert.Contains(note.Words, v.Sections[1].Lines);
    }

    [Fact]
    public void Leaving_later_is_suggested_when_it_saves_twenty_minutes_or_more()
    {
        var input = Input(arr: Wx(findings: F(WeatherFindingKind.Thunderstorm, WeatherCertainty.Temporary))) with
        {
            DestinationMinutesAt = t => t >= Dep.AddMinutes(120) ? 0 : 30,
        };
        var v = FsaBriefingRoom.Compose(input);
        Assert.Equal(Dep.AddMinutes(120), v.BetterDepartureUtc);
        var s = v.Suggestions.Single(x => x.Kind == BriefingSuggestionKind.DepartureTime);
        Assert.Equal("Leave at 16:30 UTC instead, 2 hours later: nothing at the destination then calls for extra fuel. Choose it in Leaving to see that briefing.", s.Words);
    }

    [Fact]
    public void The_cost_to_the_airline_is_in_the_fuel_section_when_a_price_is_known()
    {
        var v = FsaBriefingRoom.Compose(Input(arr: Wx(findings: F(WeatherFindingKind.Thunderstorm, WeatherCertainty.Temporary))) with
        {
            FuelPricePerKg = 2.0, FuelPriceAirport = "EGLL", FuelPriceAirportName = "Heathrow",
        });
        Assert.Contains(v.Sections[3].Lines, l => l.StartsWith("Buying it costs the airline about 2,280 v$, at the last fuel price at Heathrow."));
        Assert.Equal(2.0, v.FuelPricePerKg);
    }

    [Fact]
    public void A_source_that_could_not_be_reached_is_said_in_the_verdict()
    {
        var v = FsaBriefingRoom.Compose(Input() with { Unreachable = new[] { "VATSIM" } });
        Assert.Equal("Not checked, because VATSIM could not be reached: Refresh tries again.", v.Verdict[^1]);
    }

    [Fact]
    public void The_choice_carries_the_fuel_figure_taken_and_whose_decision_it_was()
    {
        var v = FsaBriefingRoom.Compose(Input(arr: Wx(findings: F(WeatherFindingKind.Thunderstorm, WeatherCertainty.Temporary))));
        var none = new HashSet<BriefingSuggestionKind>();
        var taken = BriefingChoice.From(v, none, 30);
        Assert.Equal(30, taken.ExtraFuelMinutes);
        Assert.StartsWith("DISPATCH SIGNED OFF. EXTRA 30 MIN", taken.Remark);
        var more = BriefingChoice.From(v, none, 60);
        Assert.Equal("CAPTAINS DECISION. EXTRA 60 MIN", more.Remark);
        var less = BriefingChoice.From(v, none, 0);
        Assert.Equal("CAPTAINS DECISION. NO EXTRA FUEL", less.Remark);
        Assert.Equal(30, less.SuggestedFuelMinutes);
        Assert.Null(BriefingChoice.From(FsaBriefingRoom.Compose(Input()), none, 0).Remark);
    }

    [Fact]
    public void A_runway_an_ATIS_has_in_use_is_a_suggestion_that_reaches_the_link()
    {
        var v = FsaBriefingRoom.Compose(Input() with { DepartureRunway = new BriefingRunway("27L", "in use for departures now, from VATSIM's ATIS, information N") });
        var s = v.Suggestions.Single();
        Assert.Equal(BriefingSuggestionKind.DepartureRunway, s.Kind);
        Assert.Equal("Plan runway 27 left for departure at Heathrow: in use for departures now, from VATSIM's ATIS, information N. Unticked, SimBrief picks the runway itself.", s.Words);
        var choice = BriefingChoice.From(v, new HashSet<BriefingSuggestionKind> { BriefingSuggestionKind.DepartureRunway }, 0);
        Assert.Equal("27L", choice.DepartureRunway);
        Assert.Null(BriefingChoice.From(v, new HashSet<BriefingSuggestionKind>(), 0).DepartureRunway);
        Assert.Equal("https://x/?orig=EGLL&origrwy=27L", FsaPlanMatch.WithRunways("https://x/?orig=EGLL&origrwy=09R", "27l", null));
        Assert.Equal("https://x/?orig=EGLL", FsaPlanMatch.WithRunways("https://x/?orig=EGLL", null, " "));
    }

    [Fact]
    public void Between_parallel_departure_runways_the_one_on_the_side_the_route_turns_to_is_picked()
    {
        // two runways heading west, the "L" one to the south (left when departing west)
        var north = new NavData.Runway { RunwayID = "26L", Heading = 270, StartLat = 33.65, StartLon = -84.40, Length = 9000 };
        var south = new NavData.Runway { RunwayID = "27R", Heading = 270, StartLat = 33.63, StartLon = -84.40, Length = 12000 };
        var atis = new FsaAtisRunways("the airport's own ATIS", "O", Array.Empty<string>(), new[] { "26L", "27R" });
        var runways = new[] { north, south };
        // going north-west: a right turn off a westerly departure, so the northern runway
        var pick = FsaBriefingGatherer.AtisRunwayPick(atis, atis.Departing, runways, "27R", false, "departures", 330, "B738")!;
        Assert.Equal("26L", pick.Id);
        Assert.Equal("in use for departures now (with 27 right), from the airport's own ATIS, information O: it is on the right, the side your route turns to, though ground may assign another", pick.Why);
        // going south: a left turn, so the southern runway
        Assert.Equal("27R", FsaBriefingGatherer.AtisRunwayPick(atis, atis.Departing, runways, "26L", false, "departures", 180, "B738")!.Id);
        // straight ahead: no side to prefer, so the wind's runway
        Assert.Equal("27R", FsaBriefingGatherer.AtisRunwayPick(atis, atis.Departing, runways, "27R", false, "departures", 270, "B738")!.Id);
    }

    [Fact]
    public void Leaving_choices_are_rounded_up_to_five_minutes()
    {
        var now = new DateTime(2026, 12, 12, 14, 2, 40, DateTimeKind.Utc);
        Assert.Equal(new DateTime(2026, 12, 12, 14, 35, 0, DateTimeKind.Utc), BriefingLeaving.At(30, now));
        Assert.Equal("In 30 minutes, at 14:35 UTC", BriefingLeaving.Words(30, now));
        Assert.Equal("In 90 minutes, at 15:35 UTC", BriefingLeaving.Words(90, now));
        Assert.Equal("In 1 hour, at 15:05 UTC", BriefingLeaving.Words(60, now));
        Assert.Equal(new[] { 15, 30, 45, 60, 75, 90 }, BriefingLeaving.Minutes.Take(6));
        Assert.Equal("In 12 hours, at 02:05 UTC tomorrow", BriefingLeaving.Words(720, now));
    }
}
