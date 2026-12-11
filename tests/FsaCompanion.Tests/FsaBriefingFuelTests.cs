using FsaCompanion.Services;
using Xunit;

namespace FsaCompanion.Tests;

public class FsaBriefingFuelTests
{
    private static readonly FuelReason Storms = new(FuelGroup.Destination, FuelCause.Weather, FsaBriefingMinutes.ThunderstormTemporary,
        "thunderstorms at times at Heathrow around your landing time", "TS TEMPO EGLL");
    private static readonly FuelReason Busy = new(FuelGroup.Destination, FuelCause.Traffic, FsaBriefingMinutes.TrafficBusy,
        "busy VATSIM traffic at your landing time", "VATSIM BUSY");
    private static readonly FuelReason Snow = new(FuelGroup.Destination, FuelCause.Weather, FsaBriefingMinutes.SnowProbable,
        "snow showers possible", "SN PROB EGLL");
    private static readonly FuelReason RouteStorms = new(FuelGroup.EnRoute, FuelCause.Weather, FsaBriefingMinutes.StormsAcrossRoute,
        "thunderstorms across your route over France", "TS ENROUTE");
    private static readonly FuelReason RouteEvent = new(FuelGroup.EnRoute, FuelCause.Traffic, FsaBriefingMinutes.EventOnRoute,
        "a VATSIM event on your route", "EVENT ENROUTE");
    private static readonly FuelReason DepEvent = new(FuelGroup.Departure, FuelCause.Traffic, FsaBriefingMinutes.DepartureEventOrQueue,
        "an event at your departure airport", "EVENT EGCC");
    private static readonly FuelReason DeIce = new(FuelGroup.Departure, FuelCause.Weather, FsaBriefingMinutes.DeIcing,
        "de-icing before departure", "DEICE");

    private static List<string> Kg(FuelAdvice a, string? icao, double? hours = null, double? flow = null, double? est = null, double? max = null) =>
        FsaBriefingFuel.Lines(a, icao, hours, flow, est, max, pounds: false);

    // ---- Work ----

    [Fact]
    public void One_destination_reason_gives_its_own_minutes()
    {
        var a = FsaBriefingFuel.Work(new[] { Storms });
        Assert.Equal(30, a.HoldingMinutes);
        Assert.Equal(30, a.DestinationMinutes);
        Assert.Equal(0, a.EnRouteMinutes);
        Assert.Equal(0, a.TaxiMinutes);
        Assert.False(a.Capped);
        Assert.Same(Storms, a.Largest);
        Assert.Null(a.HalfCounted);
        Assert.Null(a.Departure);
        Assert.Empty(a.EnRoute);
        Assert.Empty(a.NotCounted);
        Assert.False(a.Nothing);
    }

    [Fact]
    public void Half_of_the_largest_reason_of_the_other_cause_is_added()
    {
        var a = FsaBriefingFuel.Work(new[] { Busy, Storms });
        Assert.Equal(40, a.HoldingMinutes);
        Assert.Same(Storms, a.Largest);
        Assert.Same(Busy, a.HalfCounted);
        Assert.Empty(a.NotCounted);
        // the other way round: traffic the largest, half of the weather
        var b = FsaBriefingFuel.Work(new[] { Storms with { Minutes = 20 }, Busy with { Minutes = 45 } });
        Assert.Equal(55, b.HoldingMinutes);
        Assert.Equal(FuelCause.Traffic, b.Largest!.Cause);
        Assert.Equal(FuelCause.Weather, b.HalfCounted!.Cause);
    }

    [Fact]
    public void Two_weather_reasons_are_not_added_together()
    {
        var a = FsaBriefingFuel.Work(new[] { Snow, Storms });
        Assert.Equal(30, a.HoldingMinutes);
        Assert.Same(Storms, a.Largest);
        Assert.Null(a.HalfCounted);
        Assert.Equal(new[] { Snow }, a.NotCounted);
        // with traffic too: the largest weather, half of the traffic, the smaller weather only noted
        var b = FsaBriefingFuel.Work(new[] { Snow, Storms, Busy, Busy with { Minutes = 10, Words = "a VATSIM event near your arrival airport" } });
        Assert.Equal(40, b.HoldingMinutes);
        Assert.Same(Busy, b.HalfCounted);
        Assert.Equal(2, b.NotCounted.Count);
    }

    [Fact]
    public void The_destination_total_is_rounded_up_to_the_next_five_minutes()
    {
        var weather = Storms with { Minutes = FsaBriefingMinutes.ThunderstormProbable30 };
        var a = FsaBriefingFuel.Work(new[] { weather, Busy with { Minutes = FsaBriefingMinutes.TrafficVeryBusy } });
        Assert.Equal(40, a.HoldingMinutes);   // 30 + 7.5 = 37.5
        Assert.False(a.Capped);
        // an exact multiple of 5 stays
        Assert.Equal(20, FsaBriefingFuel.Work(new[] { weather, Busy with { Minutes = 10 } }).HoldingMinutes);
        // a single odd figure is rounded up too
        Assert.Equal(15, FsaBriefingFuel.Work(new[] { Storms with { Minutes = 12 } }).HoldingMinutes);
    }

    [Fact]
    public void The_destination_is_capped_at_sixty_minutes()
    {
        var a = FsaBriefingFuel.Work(new[]
        {
            Busy with { Minutes = FsaBriefingMinutes.EventNetworkNoSlot },
            Storms with { Minutes = FsaBriefingMinutes.ThunderstormPrevailing },
        });
        Assert.Equal(60, a.DestinationMinutes);
        Assert.Equal(60, a.HoldingMinutes);
        Assert.True(a.Capped);
        // exactly 60 is not capped
        var b = FsaBriefingFuel.Work(new[] { Busy with { Minutes = 45 }, Storms });
        Assert.Equal(60, b.HoldingMinutes);
        Assert.False(b.Capped);
    }

    [Fact]
    public void En_route_reasons_are_summed_and_capped_at_twenty()
    {
        var a = FsaBriefingFuel.Work(new[] { RouteStorms, RouteEvent });
        Assert.Equal(15, a.EnRouteMinutes);
        Assert.Equal(15, a.HoldingMinutes);
        Assert.Null(a.Largest);
        Assert.Equal(new[] { RouteStorms, RouteEvent }, a.EnRoute);
        var b = FsaBriefingFuel.Work(new[] { RouteStorms, RouteStorms with { Words = "thunderstorms across your route over Spain" }, RouteEvent, Storms });
        Assert.Equal(20, b.EnRouteMinutes);
        Assert.Equal(50, b.HoldingMinutes);   // 30 at the destination plus 20
        Assert.False(b.Capped);
        Assert.Empty(b.NotCounted);
    }

    [Fact]
    public void The_largest_departure_reason_gives_the_taxi_minutes()
    {
        var a = FsaBriefingFuel.Work(new[] { DepEvent, DeIce });
        Assert.Equal(20, a.TaxiMinutes);
        Assert.Equal(0, a.HoldingMinutes);
        Assert.Same(DeIce, a.Departure);
        Assert.Equal(new[] { DepEvent }, a.NotCounted);
    }

    [Fact]
    public void No_reasons_give_no_extra_fuel()
    {
        var a = FsaBriefingFuel.Work(Array.Empty<FuelReason>());
        Assert.Equal(0, a.HoldingMinutes);
        Assert.Equal(0, a.TaxiMinutes);
        Assert.False(a.Capped);
        Assert.True(a.Nothing);
        Assert.Equal(new[] { "No extra fuel suggested: nothing on this flight calls for it." }, Kg(a, "A320", 3.5));
        Assert.Equal("", FsaBriefingFuel.Remark(a));
        // a reason of no minutes is no reason
        Assert.True(FsaBriefingFuel.Work(new[] { Storms with { Minutes = 0 } }).Nothing);
    }

    // ---- Lines ----

    [Fact]
    public void The_lines_say_how_the_holding_fuel_was_worked_out()
    {
        var a = FsaBriefingFuel.Work(new[] { Storms, Busy, Snow, DepEvent });
        Assert.Equal(new[]
        {
            "Extra fuel suggested: 40 minutes of holding, about 1,520 kg on the A320.",
            "30 minutes for thunderstorms at times at Heathrow around your landing time.",
            "Plus 10 minutes, half of 20, for busy VATSIM traffic at your landing time.",
            "Also noted, not added: snow showers possible (10 minutes). The largest weather reason already covers it.",
            "Extra taxi fuel: 15 minutes, about 170 kg, for an event at your departure airport.",
            "Carrying it costs about 190 kg over this 3 hour 30 minute flight.",
            "That takes the planned landing weight to 64,200 kg, 1,100 kg under the limit.",
        }, Kg(a, " a320 ", 3.5, null, 62680, 65300));
    }

    [Fact]
    public void The_lines_follow_the_pilots_unit()
    {
        var a = FsaBriefingFuel.Work(new[] { Storms, Busy, DepEvent });
        Assert.Equal(new[]
        {
            "Extra fuel suggested: 40 minutes of holding, about 3,351 pounds on the A320.",
            "30 minutes for thunderstorms at times at Heathrow around your landing time.",
            "Plus 10 minutes, half of 20, for busy VATSIM traffic at your landing time.",
            "Extra taxi fuel: 15 minutes, about 375 pounds, for an event at your departure airport.",
        }, FsaBriefingFuel.Lines(a, "A320", null, null, null, null, pounds: true));
    }

    [Fact]
    public void Rounding_and_the_en_route_minutes_are_said()
    {
        var a = FsaBriefingFuel.Work(new[]
        {
            Storms with { Minutes = 15, Words = "a chance of thunderstorms at Heathrow" },
            Busy with { Minutes = 30, Words = "very busy VATSIM traffic at your landing time" },
            RouteStorms, RouteStorms with { Words = "thunderstorms across your route over Spain" }, RouteEvent,
        });
        Assert.Equal(new[]
        {
            "Extra fuel suggested: 60 minutes of holding, about 2,280 kg on the A320.",
            "30 minutes for very busy VATSIM traffic at your landing time.",
            "Plus 7.5 minutes, half of 15, for a chance of thunderstorms at Heathrow.",
            "Rounded up to 40 minutes.",
            "Plus 10 minutes en route for thunderstorms across your route over France.",
            "Plus 10 minutes en route for thunderstorms across your route over Spain.",
            "Plus 5 minutes en route for a VATSIM event on your route.",
            "The en-route reasons are limited to 20 minutes in all.",
        }, Kg(a, "A320"));
    }

    [Fact]
    public void A_capped_total_says_more_fuel_is_the_wrong_answer()
    {
        var a = FsaBriefingFuel.Work(new[]
        {
            Busy with { Minutes = 60, Words = "a network-wide VATSIM event at Heathrow, with no booked slot" },
            Storms with { Minutes = 45, Words = "thunderstorms at Heathrow around your landing time" },
        });
        Assert.Equal(new[]
        {
            "Extra fuel suggested: 60 minutes of holding, about 2,280 kg on the A320.",
            "60 minutes for a network-wide VATSIM event at Heathrow, with no booked slot.",
            "Plus 22.5 minutes, half of 45, for thunderstorms at Heathrow around your landing time.",
            "More than 60 minutes would be needed. A second alternate or a later departure is the better answer than more fuel.",
        }, Kg(a, "A320"));
    }

    [Fact]
    public void Reasons_not_counted_are_listed_with_why()
    {
        var event10 = Busy with { Minutes = 10, Words = "a VATSIM event near your arrival airport" };
        var a = FsaBriefingFuel.Work(new[] { Storms, Busy, Snow, event10, Snow with { Words = "a chance of freezing rain" }, DepEvent, DeIce });
        var lines = Kg(a, null);
        Assert.Contains("Also noted, not added: snow showers possible (10 minutes); a VATSIM event near your arrival airport (10 minutes); a chance of freezing rain (10 minutes). The largest weather and traffic reasons already cover them.", lines);
        Assert.Contains("Also noted, not added: an event at your departure airport (15 minutes). Only the largest departure reason is counted.", lines);
        var b = FsaBriefingFuel.Work(new[] { Storms, Snow, Snow with { Words = "a chance of freezing rain" } });
        Assert.Contains("Also noted, not added: snow showers possible (10 minutes); a chance of freezing rain (10 minutes). The largest weather reason already covers them.", Kg(b, null));
        var c = FsaBriefingFuel.Work(new[] { Busy, event10 });
        Assert.Contains("Also noted, not added: a VATSIM event near your arrival airport (10 minutes). The largest traffic reason already covers it.", Kg(c, null));
    }

    [Fact]
    public void An_unknown_type_gets_minutes_only()
    {
        var a = FsaBriefingFuel.Work(new[] { Storms, Busy, DepEvent });
        Assert.Equal(new[]
        {
            "Extra fuel suggested: 40 minutes of holding.",
            "30 minutes for thunderstorms at times at Heathrow around your landing time.",
            "Plus 10 minutes, half of 20, for busy VATSIM traffic at your landing time.",
            "Extra taxi fuel: 15 minutes, for an event at your departure airport.",
        }, Kg(a, "ZZZZ", 3.5, null, 62680, 65300));   // no weight, so no carrying cost and no landing weight either
        Assert.Equal("Extra fuel suggested: 40 minutes of holding.", Kg(a, null)[0]);
    }

    [Fact]
    public void An_unknown_type_with_a_plan_uses_sixty_percent_of_its_cruise_flow()
    {
        var a = FsaBriefingFuel.Work(new[] { Storms, Busy });
        Assert.Equal("Extra fuel suggested: 40 minutes of holding, about 960 kg, worked from your plan's cruise fuel flow.", Kg(a, "ZZZZ", null, 2400)[0]);
        Assert.Equal(960, FsaBriefingFuel.HoldingKg(40, "ZZZZ", 2400));
        // a known type keeps its own figure whatever the plan says
        Assert.Equal("Extra fuel suggested: 40 minutes of holding, about 1,520 kg on the A320.", Kg(a, "A320", null, 2400)[0]);
        Assert.Null(FsaBriefingFuel.HoldingKg(40, "ZZZZ"));
        Assert.Null(FsaBriefingFuel.HoldingKg(0, "A320"));
        Assert.Equal(172.5, FsaBriefingFuel.TaxiKg(15, "A320"));
        Assert.Null(FsaBriefingFuel.TaxiKg(15, "ZZZZ"));
    }

    [Fact]
    public void The_landing_weight_is_checked_against_the_limit()
    {
        var a = FsaBriefingFuel.Work(new[] { Storms, Busy });
        Assert.Equal("That takes the planned landing weight to 64,200 kg, 1,100 kg under the limit.", Kg(a, "A320", null, null, 62680, 65300)[^1]);
        Assert.Equal("That would put the landing weight 400 kg over the limit: take less, or plan a lighter load.", Kg(a, "A320", null, null, 62680, 63800)[^1]);
        Assert.Equal("That takes the planned landing weight to 64,200 kg, exactly at the limit.", Kg(a, "A320", null, null, 62680, 64200)[^1]);
        // before a plan exists there are no landing weights, and no line
        Assert.Equal(3, Kg(a, "A320", null, null, null, 65300).Count);
        Assert.Equal(3, Kg(a, "A320", null, null, 62680, null).Count);
        Assert.Equal(3, Kg(a, "A320", null, null, 0, 0).Count);
    }

    [Fact]
    public void The_carrying_cost_is_said_only_from_fifty_kilograms()
    {
        var a = FsaBriefingFuel.Work(new[] { Storms });   // 30 minutes, 1,140 kg on the A320
        Assert.Equal(2, Kg(a, "A320", 1).Count);          // 40 kg: not worth a line
        Assert.Equal("Carrying it costs about 80 kg over this 2 hour flight.", Kg(a, "A320", 2)[^1]);
        Assert.Equal("Carrying it costs about 50 kg over this 1 hour 15 minute flight.", Kg(a, "A320", 1.25)[^1]);
        Assert.Equal(2, Kg(a, "A320", null).Count);
        var big = FsaBriefingFuel.Work(new[] { Storms with { Minutes = 60 } });
        Assert.Equal("Carrying it costs about 200 kg over this 45 minute flight.", Kg(big, "B744", 0.75)[^1]);
    }

    [Fact]
    public void Taxi_fuel_alone_has_no_holding_line()
    {
        var a = FsaBriefingFuel.Work(new[] { DeIce });
        Assert.Equal(new[] { "Extra taxi fuel: 20 minutes, about 800 kg, for de-icing before departure." }, Kg(a, "B77W", 8, null, 200000, 251000));
    }

    [Fact]
    public void The_public_lines_use_the_pilots_weight_setting()
    {
        var a = FsaBriefingFuel.Work(new[] { Storms });
        Assert.Equal(FsaBriefingFuel.Lines(a, "A320", null, null, null, null, FsaWeight.Pounds), FsaBriefingFuel.Lines(a, "A320", null));
    }

    // ---- Remark ----

    [Fact]
    public void The_remark_is_built_from_the_reasons_tags()
    {
        Assert.Equal("EXTRA 40 MIN: TS TEMPO EGLL, VATSIM BUSY", FsaBriefingFuel.Remark(FsaBriefingFuel.Work(new[] { Storms, Busy, Snow })));
        Assert.Equal("EXTRA 55 MIN: TS TEMPO EGLL, VATSIM BUSY, TS ENROUTE, EVENT ENROUTE; TAXI +15 MIN: EVENT EGCC",
            FsaBriefingFuel.Remark(FsaBriefingFuel.Work(new[] { Storms, Busy, RouteStorms, RouteEvent, DepEvent })));
        Assert.Equal("TAXI +20 MIN: DEICE", FsaBriefingFuel.Remark(FsaBriefingFuel.Work(new[] { DeIce })));
        // a reason with no tag is left out; with none at all the minutes stand alone
        Assert.Equal("EXTRA 40 MIN: VATSIM BUSY", FsaBriefingFuel.Remark(FsaBriefingFuel.Work(new[] { Storms with { Tag = null }, Busy })));
        Assert.Equal("EXTRA 30 MIN", FsaBriefingFuel.Remark(FsaBriefingFuel.Work(new[] { Storms with { Tag = " " } })));
    }

    [Fact]
    public void The_remark_is_upper_case_ascii_and_at_most_100_characters()
    {
        string odd = FsaBriefingFuel.Remark(FsaBriefingFuel.Work(new[] { Storms with { Tag = "orages à Zürich, ts; +tempo: 18/20z" } }));
        Assert.Equal("EXTRA 30 MIN: ORAGES Z RICH TS +TEMPO 18/20Z", odd);
        var longTags = new[]
        {
            Storms with { Tag = "THUNDERSTORMS TEMPORARY AT LONDON HEATHROW" },
            Busy with { Tag = "VATSIM TRAFFIC BUSY AT THE LANDING TIME" },
            RouteStorms with { Tag = "THUNDERSTORMS ACROSS THE ROUTE" },
            DepEvent with { Tag = "EVENT AT THE DEPARTURE AIRPORT" },
        };
        string r = FsaBriefingFuel.Remark(FsaBriefingFuel.Work(longTags));
        Assert.Equal("EXTRA 50 MIN: THUNDERSTORMS TEMPORARY AT LONDON HEATHROW; TAXI +15 MIN", r);
        Assert.True(r.Length <= 100);
        Assert.All(r, c => Assert.True(c is >= ' ' and <= '~' && !char.IsLower(c)));
        // one tag too long on its own: the minutes are still said
        string huge = FsaBriefingFuel.Remark(FsaBriefingFuel.Work(new[] { Storms with { Tag = new string('X', 150) } }));
        Assert.Equal("EXTRA 30 MIN", huge);
    }

    // ---- FsaHoldingBurn ----

    [Theory]
    [InlineData("A320", 38.0)]
    [InlineData("a20n", 32.0)]
    [InlineData(" B738 ", 37.0)]
    [InlineData("B77W", 101.0)]
    [InlineData("B744", 130.0)]
    [InlineData("A388", 163.0)]
    [InlineData("A21N", 35.0)]
    [InlineData("RJ1H", 31.0)]
    [InlineData("B37M", 32.0)]    // alias: the MAX 7 as the MAX 8
    [InlineData("B77F", 95.0)]    // alias: the 777 freighter as the 777-200LR
    [InlineData("B74F", 130.0)]
    [InlineData("MD1F", 108.0)]
    [InlineData("E75L", 24.0)]
    [InlineData("A220", 28.0)]
    [InlineData("B787", 64.0)]
    public void Holding_burn_is_known_by_type(string icao, double kg) => Assert.Equal(kg, FsaHoldingBurn.KgPerMinute(icao));

    [Theory]
    [InlineData("A319", 10.0)]
    [InlineData("A320", 11.5)]
    [InlineData("A19N", 11.5)]
    [InlineData("A21N", 13.5)]
    [InlineData("B38M", 15.0)]
    [InlineData("B752", 20.0)]
    [InlineData("B763", 25.0)]
    [InlineData("A343", 25.0)]
    [InlineData("B789", 25.0)]
    [InlineData("A346", 35.0)]
    [InlineData("A35K", 28.0)]
    [InlineData("B77W", 40.0)]
    [InlineData("B748", 65.0)]
    [InlineData("A388", 70.0)]
    [InlineData("MD11", 45.0)]
    [InlineData("BCS3", 8.0)]
    [InlineData("CRJ9", 8.0)]
    [InlineData("b736", 15.0)]    // alias
    [InlineData("B48F", 65.0)]    // alias
    public void Taxi_burn_is_known_by_type(string icao, double kg) => Assert.Equal(kg, FsaHoldingBurn.TaxiKgPerMinute(icao));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("C172")]
    [InlineData("ZZZZ")]
    public void An_unknown_type_has_no_burn(string? icao)
    {
        Assert.Null(FsaHoldingBurn.KgPerMinute(icao));
        Assert.Null(FsaHoldingBurn.TaxiKgPerMinute(icao));
    }

    [Fact]
    public void Every_type_with_a_holding_burn_has_a_taxi_burn()
    {
        foreach (string icao in new[] { "A318", "A319", "A320", "A321", "A19N", "A20N", "A21N", "B737", "B738", "B739", "B38M", "B39M",
                     "B752", "B753", "B762", "B763", "B764", "B788", "B789", "B78X", "A332", "A333", "A338", "A339", "A342", "A343", "A345",
                     "A346", "A359", "A35K", "B772", "B77L", "B77W", "B744", "B748", "A388", "MD11", "BCS1", "BCS3", "E170", "E175", "E190",
                     "E195", "CRJ7", "CRJ9", "CRJX", "B712", "A306", "A310", "B463", "RJ85", "RJ1H" })
        {
            Assert.True(FsaHoldingBurn.KgPerMinute(icao) > 0, icao);
            Assert.True(FsaHoldingBurn.TaxiKgPerMinute(icao) > 0, icao);
        }
    }

    // ---- FsaPlanMatch.WithBriefing ----

    private const string Link = "https://www.simbrief.com/system/dispatch.php?airline=BVI&orig=EGLL&dest=EDDF&date=08DEC26&deph=19&depm=0&pax=150";
    private static readonly DateTime Dep = new(2026, 12, 11, 7, 5, 0, DateTimeKind.Utc);

    [Fact]
    public void The_briefing_sets_every_dispatch_parameter()
    {
        Assert.Equal("https://www.simbrief.com/system/dispatch.php?airline=BVI&orig=EGLL&dest=EDDF&date=11DEC26&deph=7&depm=5&pax=150" +
                     "&addedfuel=40&addedfuel_units=min&taxiout=30&altn=EDDK&manualrmk=EXTRA%2040%20MIN%3A%20TS%20TEMPO%20EGLL%2C%20VATSIM%20BUSY",
            FsaPlanMatch.WithBriefing(Link, 40, 15, " eddk ", Dep, "EXTRA 40 MIN: TS TEMPO EGLL, VATSIM BUSY"));
    }

    [Fact]
    public void A_briefing_with_nothing_to_set_leaves_the_link_alone()
    {
        Assert.Equal(Link, FsaPlanMatch.WithBriefing(Link, 0, 0, null, null, null));
        Assert.Equal(Link, FsaPlanMatch.WithBriefing(Link, 0, 0, " ", null, ""));
        string set = Link + "&addedfuel=20&addedfuel_units=min&taxiout=25";
        Assert.Equal(set, FsaPlanMatch.WithBriefing(set, 0, 0, null, null, null));   // existing values stay when minutes are 0
        Assert.Equal("https://x/dispatch.php", FsaPlanMatch.WithBriefing("https://x/dispatch.php", 0, 0, null, null, null));
    }

    [Fact]
    public void Each_briefing_parameter_is_set_on_its_own()
    {
        Assert.Equal(Link + "&addedfuel=30&addedfuel_units=min", FsaPlanMatch.WithBriefing(Link, 30, 0, null, null, null));
        Assert.Equal(Link + "&taxiout=35", FsaPlanMatch.WithBriefing(Link, 0, 20, null, null, null));
        Assert.Equal(Link + "&altn=EDDK", FsaPlanMatch.WithBriefing(Link, 0, 0, "EDDK", null, null));
        Assert.Equal(Link + "&manualrmk=TAXI%20%2B20%20MIN%3A%20DEICE", FsaPlanMatch.WithBriefing(Link, 0, 0, null, null, "TAXI +20 MIN: DEICE"));
        Assert.Equal("https://www.simbrief.com/system/dispatch.php?airline=BVI&orig=EGLL&dest=EDDF&date=11DEC26&deph=7&depm=5&pax=150",
            FsaPlanMatch.WithBriefing(Link, 0, 0, null, Dep, null));
    }

    [Fact]
    public void Existing_briefing_parameters_are_replaced_where_they_stand()
    {
        string old = "https://www.simbrief.com/system/dispatch.php?addedfuel=10&orig=EGLL&ADDEDFUEL_UNITS=wgt&altn=EDDM&dest=EDDF&taxiout=20&manualrmk=OLD%20REMARK&pax=150&altn=EDDS";
        Assert.Equal("https://www.simbrief.com/system/dispatch.php?addedfuel=45&orig=EGLL&addedfuel_units=min&altn=EDDK&dest=EDDF&taxiout=30&manualrmk=NEW&pax=150",
            FsaPlanMatch.WithBriefing(old, 45, 15, "EDDK", null, "NEW"));
    }

    [Fact]
    public void The_briefing_departure_wins_over_the_setup_time()
    {
        var now = new DateTime(2026, 12, 8, 18, 21, 0, DateTimeKind.Utc);
        string setup = FsaPlanMatch.WithSetupTime("https://www.simbrief.com/system/dispatch.php?orig=EGNX&dest=EFRO&deph=18&depm=26&pax=161", now);
        Assert.Equal("https://www.simbrief.com/system/dispatch.php?orig=EGNX&dest=EFRO&pax=161&date=08DEC26&deph=18&depm=55", setup);
        Assert.Equal("https://www.simbrief.com/system/dispatch.php?orig=EGNX&dest=EFRO&pax=161&date=09DEC26&deph=0&depm=30",
            FsaPlanMatch.WithBriefing(setup, 0, 0, null, new DateTime(2026, 12, 9, 0, 30, 0, DateTimeKind.Utc), null));
        // a link with no time gets one
        Assert.Equal("https://x/dispatch.php?orig=EGNX&date=11DEC26&deph=7&depm=5", FsaPlanMatch.WithBriefing("https://x/dispatch.php?orig=EGNX", 0, 0, null, Dep, null));
        Assert.Equal("https://x/dispatch.php?date=11DEC26&deph=7&depm=5", FsaPlanMatch.WithBriefing("https://x/dispatch.php", 0, 0, null, Dep, null));
    }

    [Fact]
    public void The_briefing_works_on_the_new_dispatch_link_too()
    {
        Assert.Equal("https://dispatch.simbrief.com/options/custom?orig=EGLL&dest=KLAX&type=A35K&addedfuel=60&addedfuel_units=min&taxiout=35&altn=KONT&date=11DEC26&deph=7&depm=5&manualrmk=EXTRA%2060%20MIN",
            FsaPlanMatch.WithBriefing("https://dispatch.simbrief.com/options/custom?orig=EGLL&dest=KLAX&type=A35K", 60, 20, "KONT", Dep, "EXTRA 60 MIN"));
    }

    [Fact]
    public void The_remark_is_encoded_and_other_parameters_are_untouched()
    {
        string withRoute = "https://www.simbrief.com/system/dispatch.php?orig=EGLL&route=CPT%20L9%20KENET&dest=EDDF";
        string url = FsaPlanMatch.WithBriefing(withRoute, 0, 0, null, null, "A&B=C #1/2 +5");
        Assert.Equal(withRoute + "&manualrmk=A%26B%3DC%20%231%2F2%20%2B5", url);
        Assert.Equal("CPT L9 KENET", FsaPlanMatch.RouteInLink(url));
    }
}
