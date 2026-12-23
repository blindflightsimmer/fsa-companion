using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>Tours: progress from filed flights, who is seen on a tour, the aircraft reminder, the featured list,
/// the filters, the pilot's own tours on disk, and the catalogue that ships with the program.</summary>
public class FsaToursTests
{
    private static readonly DateTime Day1 = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
    private static int _id = 1000;

    private static FsaTour Tour(string id, params string[] airports) => new()
    { Id = id, Name = id, Kind = "Geography", Region = "Europe", Class = "narrow", Airports = airports, Nm = 1000 };

    private static FsaAirlineFlight F(int pilot, string dep, string arr, int day, string type = "A320", int aircraft = 7, string name = "Robin Kipp") =>
        new(++_id, pilot, name, "BVI1", dep, arr, Day1.AddDays(day), type, 1, 300, 100, 0, 0, 0, 0, 100, -100) { AircraftId = aircraft };

    private static readonly FsaTour Nordic = Tour("nordic", "EKCH", "ESSA", "EFHK", "ENGM", "EKCH");

    [Fact]
    public void Legs_count_in_order_whatever_is_flown_between()
    {
        var flights = new[]
        {
            F(1, "EKCH", "ESSA", 0), F(1, "ESSA", "EGLL", 1), F(1, "EGLL", "ESSA", 2),   // away and back
            F(1, "ESSA", "EFHK", 3), F(1, "EFHK", "ENGM", 4),
        };
        var p = FsaTours.Progress(Nordic, flights);
        Assert.Equal(3, p.LegsDone);
        Assert.Equal(new[] { flights[0].Id, flights[3].Id, flights[4].Id }, p.FlightIds);
        Assert.Equal(flights[4].When, p.LastLegUtc);
    }

    [Fact]
    public void A_later_leg_flown_first_does_not_count()
    {
        var p = FsaTours.Progress(Nordic, new[] { F(1, "ESSA", "EFHK", 0), F(1, "EKCH", "ESSA", 1) });
        Assert.Equal(1, p.LegsDone);
    }

    [Fact]
    public void A_diverted_flight_is_not_the_leg()
    {
        // the report's arrival is where it landed: not the tour's airport, so not the leg
        var p = FsaTours.Progress(Nordic, new[] { F(1, "EKCH", "ESGG", 0), F(1, "ESSA", "EFHK", 1) });
        Assert.Equal(0, p.LegsDone);
    }

    [Fact]
    public void Flights_before_joining_do_not_count()
    {
        var flights = new[] { F(1, "EKCH", "ESSA", 0), F(1, "ESSA", "EFHK", 5) };
        Assert.Equal(0, FsaTours.Progress(Nordic, flights, since: Day1.AddDays(2)).LegsDone);
        Assert.Equal(2, FsaTours.Progress(Nordic, flights, since: Day1.AddDays(-1)).LegsDone);
    }

    [Fact]
    public void A_tour_flown_in_one_type_counts_only_that_type()
    {
        var t = Tour("a350", "WSSS", "KEWR", "EGLL", "WSSS");
        t.Types = new[] { "A35" };
        var flights = new[] { F(1, "WSSS", "KEWR", 0, "B77W"), F(1, "WSSS", "KEWR", 1, "A359"), F(1, "KEWR", "EGLL", 2, "A35K"), F(1, "EGLL", "WSSS", 3, "") };
        var p = FsaTours.Progress(t, flights);
        Assert.Equal(2, p.LegsDone);
        Assert.True(t.TypeFits("a359"));
        Assert.False(t.TypeFits(null));
        Assert.True(Nordic.TypeFits(null));
    }

    [Fact]
    public void A_tour_that_visits_an_airport_twice_counts_each_visit()
    {
        var spokes = Tour("spokes", "KBOS", "KIND", "KBOS", "KCLT", "KBOS");
        var flights = new[] { F(1, "KBOS", "KIND", 0), F(1, "KIND", "KBOS", 1), F(1, "KBOS", "KCLT", 2), F(1, "KCLT", "KBOS", 3) };
        Assert.Equal(4, FsaTours.Progress(spokes, flights).LegsDone);
        // the same leg flown twice is one leg
        Assert.Equal(1, FsaTours.Progress(spokes, new[] { F(1, "KBOS", "KIND", 0), F(1, "KBOS", "KIND", 1) }).LegsDone);
    }

    [Fact]
    public void Another_pilot_is_on_a_tour_after_two_legs_in_order_not_one()
    {
        var tours = new[] { Nordic };
        var one = new[] { F(1, "EKCH", "ESSA", 0) };
        Assert.Empty(FsaTours.Board(tours, one));
        var two = new[] { F(1, "EKCH", "ESSA", 0), F(1, "ESSA", "EFHK", 1), F(2, "EKCH", "ESSA", 0, name: "Gus Pacleb") };
        var board = FsaTours.Board(tours, two);
        var b = Assert.Single(board);
        Assert.Equal(1, b.PilotId);
        Assert.Equal(2, b.Progress.LegsDone);
        Assert.True(FsaTours.StillFlying(b, Day1.AddDays(10)));
        Assert.False(FsaTours.StillFlying(b, Day1.AddDays(60)));
        // the pilot signed in is left out: their own tours are known exactly
        Assert.Empty(FsaTours.Board(tours, two, exceptPilotId: 1));
    }

    [Fact]
    public void Another_pilots_run_starts_again_after_a_long_gap()
    {
        var flights = new[] { F(1, "EKCH", "ESSA", 0), F(1, "ESSA", "EFHK", 100) };
        // the two legs are a hundred days apart: not one run of the tour
        Assert.Empty(FsaTours.Board(new[] { Nordic }, flights));
        // and a fresh start after the gap counts from its first leg
        var again = new[] { F(1, "EKCH", "ESSA", 0), F(1, "ESSA", "EFHK", 1), F(1, "EKCH", "ESSA", 100), F(1, "ESSA", "EFHK", 101), F(1, "EFHK", "ENGM", 102) };
        var p = FsaTours.Progress(Nordic, again, null, FsaTours.OthersGapDays);
        Assert.Equal(3, p.LegsDone);
        // without a limit (the pilot's own, joined tour) nothing runs out
        Assert.Equal(2, FsaTours.Progress(Nordic, flights).LegsDone);
    }

    [Fact]
    public void A_completed_tour_is_completed_and_named_by_its_last_leg()
    {
        var flights = new[] { F(1, "EKCH", "ESSA", 0), F(1, "ESSA", "EFHK", 1), F(1, "EFHK", "ENGM", 2), F(1, "ENGM", "EKCH", 3), F(1, "EKCH", "ESSA", 4) };
        var b = Assert.Single(FsaTours.Board(new[] { Nordic }, flights));
        Assert.True(b.Completed);
        Assert.Equal("leg 2 of 4 of the nordic tour", FsaTours.LegWords(new[] { b }, 1, flights[1].Id));
        Assert.Equal("the last leg of the nordic tour", FsaTours.LegWords(new[] { b }, 1, flights[3].Id));
        Assert.Null(FsaTours.LegWords(new[] { b }, 1, flights[4].Id));   // after the tour: an ordinary flight
        Assert.Null(FsaTours.LegWords(new[] { b }, 2, flights[1].Id));   // another pilot's id
    }

    [Fact]
    public void The_next_flight_between_the_right_airports_is_named_as_the_next_leg()
    {
        var runs = new[] { (Nordic, 2) };
        Assert.Equal("leg 3 of 4 of the nordic tour", FsaTours.NextLegWords(runs, "EFHK", "ENGM"));
        Assert.Null(FsaTours.NextLegWords(runs, "EKCH", "ESSA"));   // a leg already flown
        Assert.Null(FsaTours.NextLegWords(runs, "ENGM", "EKCH"));   // not the next one
        Assert.Equal("the last leg of the nordic tour", FsaTours.NextLegWords(new[] { (Nordic, 3) }, "engm", "ekch"));
        Assert.Null(FsaTours.NextLegWords(new[] { (Nordic, 4) }, "EKCH", "ESSA"));   // finished
    }

    [Fact]
    public void An_aircraft_last_flown_on_another_pilots_unfinished_tour_is_waiting_for_them()
    {
        var log = new List<FsaAirlineFlight> { F(1, "EKCH", "ESSA", 0, aircraft: 7), F(1, "ESSA", "EFHK", 1, aircraft: 7) };
        var board = FsaTours.Board(new[] { Nordic }, log);
        var now = Day1.AddDays(3);
        Assert.Equal(1, FsaTours.AircraftWaitingFor(7, board, log, myPilotId: 2, now)?.PilotId);
        // not their own aircraft, not another aircraft, not after the days are up
        Assert.Null(FsaTours.AircraftWaitingFor(7, board, log, myPilotId: 1, now));
        Assert.Null(FsaTours.AircraftWaitingFor(8, board, log, 2, now));
        // still where the tour left it: held; moved away since (a transfer is not a flight): not held
        Assert.NotNull(FsaTours.AircraftWaitingFor(7, board, log, 2, now, "efhk"));
        Assert.Null(FsaTours.AircraftWaitingFor(7, board, log, 2, now, "EGLL"));
        Assert.Null(FsaTours.AircraftWaitingFor(0, board, log, 2, now));
        Assert.Null(FsaTours.AircraftWaitingFor(7, board, log, 2, Day1.AddDays(1 + FsaTours.AircraftHeldDays + 1)));
        // somebody flew it since: it is no longer where the tour left it
        log.Add(F(3, "EFHK", "EGLL", 2, aircraft: 7, name: "Gus Pacleb"));
        Assert.Null(FsaTours.AircraftWaitingFor(7, FsaTours.Board(new[] { Nordic }, log), log, 2, now));
    }

    [Fact]
    public void An_aircraft_is_not_held_after_the_tour_is_finished()
    {
        var log = new List<FsaAirlineFlight> { F(1, "EKCH", "ESSA", 0), F(1, "ESSA", "EFHK", 1), F(1, "EFHK", "ENGM", 2), F(1, "ENGM", "EKCH", 3) };
        Assert.Null(FsaTours.AircraftWaitingFor(7, FsaTours.Board(new[] { Nordic }, log), log, 2, Day1.AddDays(4)));
    }

    [Fact]
    public void Joining_updating_finishing_and_flying_again()
    {
        var state = new FsaTourState();
        var e = state.Join(Nordic, Day1);
        var flights = new List<FsaAirlineFlight> { F(1, "EKCH", "ESSA", -1), F(1, "EKCH", "ESSA", 1), F(1, "ESSA", "EFHK", 2) };
        Assert.True(FsaTours.Update(e, flights, out bool done));
        Assert.False(done);
        Assert.Equal(2, e.LegsDone);
        Assert.False(FsaTours.Update(e, flights, out _));   // nothing new
        // a history that comes back shorter never takes flights away
        Assert.False(FsaTours.Update(e, flights.Take(2), out _));
        Assert.Equal(2, e.LegsDone);
        flights.Add(F(1, "EFHK", "ENGM", 3)); flights.Add(F(1, "ENGM", "EKCH", 4));
        Assert.True(FsaTours.Update(e, flights, out done));
        Assert.True(done);
        Assert.False(e.Active);
        Assert.Single(e.Completions);
        Assert.False(FsaTours.Update(e, flights, out _));   // a finished tour stays finished
        // again: counts afresh from the new start, and the first completion is kept
        var again = state.Join(Nordic, Day1.AddDays(10));
        Assert.Same(e, again);
        Assert.True(again.Active);
        Assert.Equal(0, again.LegsDone);
        Assert.False(FsaTours.Update(again, flights, out _));
        Assert.Single(again.Completions);
        // leaving the second run keeps the tour in the completed list
        state.Leave("nordic");
        Assert.False(state.Find("nordic")!.Active);
        // leaving a tour never finished forgets it
        state.Join(Tour("other", "EGLL", "LFPG", "EHAM"), Day1);
        state.Leave("other");
        Assert.Null(state.Find("other"));
    }

    [Fact]
    public void A_joined_tour_keeps_its_own_stops_when_the_catalogue_changes()
    {
        var state = new FsaTourState();
        var cat = Tour("t", "EKCH", "ESSA", "EFHK");
        var e = state.Join(cat, Day1);
        cat.Airports[1] = "ENGM";   // the catalogue changes later
        Assert.Equal("ESSA", e.Tour.Airports[1]);
    }

    [Fact]
    public void The_pilots_tours_are_kept_on_disk_and_a_broken_file_is_not_lost()
    {
        string path = Path.Combine(Path.GetTempPath(), "fsa-tours-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var state = new FsaTourState();
            var e = state.Join(Nordic, Day1);
            e.LegsDone = 2; e.ReportIds = new() { 5, 6 };
            state.Save(path);
            var back = FsaTourState.Load(path);
            var b = Assert.Single(back.Tours);
            Assert.Equal(2, b.LegsDone);
            Assert.Equal(Nordic.Airports, b.Tour.Airports);
            Assert.Equal(Day1, b.JoinedUtc);
            File.WriteAllText(path, "{ not json");
            Assert.Empty(FsaTourState.Load(path).Tours);
            Assert.True(File.Exists(path + ".unreadable"));
            Assert.Empty(FsaTourState.Load(path + ".missing").Tours);
        }
        finally { File.Delete(path); File.Delete(path + ".unreadable"); }
    }

    [Fact]
    public void Featured_is_the_same_for_everyone_in_a_month_and_changes_with_the_month()
    {
        var tours = FsAirlinesService.BuiltInTours();
        var dec = FsaTours.Featured(tours, new DateTime(2026, 12, 4));
        var decAgain = FsaTours.Featured(tours.AsEnumerable().Reverse().ToList(), new DateTime(2026, 12, 28));
        Assert.Equal(FsaTours.FeaturedCount, dec.Count);
        Assert.Equal(dec.Select(t => t.Id), decAgain.Select(t => t.Id));   // not by the list's order, not by the day
        Assert.Equal(dec.Count, dec.Select(t => t.Id).Distinct().Count());
        var jan = FsaTours.Featured(tours, new DateTime(2027, 1, 4));
        Assert.NotEqual(dec.Select(t => t.Id), jan.Select(t => t.Id));
        // the tour of the month is one most pilots can finish, in any aircraft
        Assert.True(dec[0].LengthBand < 2);
        Assert.Null(dec[0].Types);
        // nothing out of season, and something in season when there is any
        Assert.DoesNotContain(dec, t => t.Months is { Length: > 0 } && !t.Months.Contains(12));
        Assert.Contains(dec, t => t.Months is { Length: > 0 });
        Assert.True(dec.Count(t => t.LengthBand == 2) <= 1);
        // every month of the year gives a full list
        for (int m = 1; m <= 12; m++) Assert.Equal(FsaTours.FeaturedCount, FsaTours.Featured(tours, new DateTime(2027, m, 1)).Count);
        Assert.Empty(FsaTours.Featured(new List<FsaTour>(), DateTime.UtcNow));
    }

    [Fact]
    public void A_tour_with_a_hard_approach_is_never_featured_and_says_so()
    {
        // Innsbruck's "ILS" ends in a visual turn and London City's is 5.5 degrees: fine for a pilot who looks for
        // them, wrong as the tour of the month for pilots who fly by ear (reported 5 December 2026)
        var tours = FsAirlinesService.BuiltInTours();
        var hard = tours.Where(t => t.HasHardApproach).ToList();
        Assert.NotEmpty(hard);
        Assert.All(hard, t => Assert.Equal("Skill", t.Kind));
        Assert.All(hard, t => Assert.All(t.Hard!, a => Assert.Contains(a, t.Airports)));
        for (int m = 1; m <= 24; m++)
            Assert.DoesNotContain(FsaTours.Featured(tours, new DateTime(2026, 12, 1).AddMonths(m - 1)), t => t.HasHardApproach);
        // the airports named in the report are in no ordinary tour any more
        foreach (var code in new[] { "LOWI", "LFLB", "EGLC", "KEGE", "LSZA" })
            Assert.DoesNotContain(tours, t => !t.HasHardApproach && t.Airports.Contains(code));
        var ski = tours.Single(t => t.Id == "ski-season");
        Assert.Contains("LOWS", ski.Airports);
        Assert.False(ski.HasHardApproach);
    }

    [Fact]
    public void Hard_airports_are_read_only_when_they_are_stops_of_the_tour_and_copied_with_it()
    {
        var t = FsaTours.Parse("""{"tours":[{"id":"s","name":"S","kind":"Skill","airports":["EGLC","LSZA","LIRQ","EGLC"],"hard":["eglc"," LSZA ","KJFK",""]}]}""").Single();
        Assert.Equal(new[] { "EGLC", "LSZA" }, t.Hard);
        Assert.Equal(t.Hard, FsaTours.Copy(t).Hard);
        var none = FsaTours.Parse("""{"tours":[{"id":"n","name":"N","kind":"Skill","airports":["EGLL","EHAM","EDDF","EGLL"],"hard":["KJFK"]}]}""").Single();
        Assert.Null(none.Hard);
        Assert.False(none.HasHardApproach);
        Assert.Equal("the approach at Innsbruck is a hard one (a steep ILS, or one that ends in a visual turn).", FsaTours.HardWords(new[] { "Innsbruck" }));
        Assert.StartsWith("the approaches at London City, Lugano and Eagle are hard ones", FsaTours.HardWords(new[] { "London City", "Lugano", "Eagle" }));
    }

    [Fact]
    public void Filters_narrow_the_list()
    {
        var a350 = Tour("A350 Long Haul", "WSSS", "KEWR", "EGLL", "WSSS"); a350.Types = new[] { "A35" }; a350.Class = "wide"; a350.Kind = "Aircraft"; a350.Region = "World";
        var cargo = Tour("777 Cargo", "KMEM", "PANC", "VHHH", "KMEM"); cargo.Cargo = true; cargo.Class = "wide"; cargo.Types = new[] { "B77" };
        var longOne = Tour("World", Enumerable.Range(0, 20).Select(i => "E" + i.ToString("000")).ToArray()); longOne.Nm = 15000;
        var all = new[] { Nordic, a350, cargo, longOne };
        Assert.Equal(4, FsaTours.Filter(all, null, null, null, null, null).Count);
        Assert.Equal(new[] { a350 }, FsaTours.Filter(all, "aircraft", null, null, null, ""));
        Assert.Equal(new[] { a350 }, FsaTours.Filter(all, null, "World", null, null, null));
        Assert.Equal(new[] { longOne }, FsaTours.Filter(all, null, null, 2, null, null));
        Assert.Equal(new[] { a350, cargo }, FsaTours.Filter(all, null, null, null, "type", null));
        Assert.Equal(new[] { cargo }, FsaTours.Filter(all, null, null, null, "cargo", null));
        Assert.Equal(new[] { a350, cargo }, FsaTours.Filter(all, null, null, null, "wide", null));
        Assert.Equal(new[] { a350 }, FsaTours.Filter(all, null, null, null, null, "a350"));
        Assert.Equal(new[] { cargo }, FsaTours.Filter(all, null, null, null, null, "panc"));   // by airport code
        Assert.Equal(new[] { cargo }, FsaTours.Filter(all, null, null, null, null, "  777   cargo "));
        Assert.Empty(FsaTours.Filter(all, null, null, null, null, "zzz"));
    }

    [Fact]
    public void A_catalogue_that_does_not_read_gives_no_tours_and_bad_tours_are_left_out()
    {
        Assert.Empty(FsaTours.Parse(null));
        Assert.Empty(FsaTours.Parse("not json"));
        Assert.Empty(FsaTours.Parse("{\"tours\": null}"));
        string json = """
            {"version":1,"tours":[
              {"id":"ok","name":"Ok","kind":"Fun","region":"Europe","class":"NARROW","airports":["ekch","ESSA","EFHK"],"nm":500,"types":[]},
              {"id":"ok","name":"Twice","airports":["EKCH","ESSA","EFHK"]},
              {"id":"short","name":"Short","airports":["EKCH","ESSA"]},
              {"id":"same","name":"Same","airports":["EKCH","EKCH","ESSA"]},
              {"id":"code","name":"Code","airports":["EKCH","ESS","EFHK"]},
              {"id":"","name":"No id","airports":["EKCH","ESSA","EFHK"]},
              null
            ]}
            """;
        var t = Assert.Single(FsaTours.Parse(json));
        Assert.Equal("Ok", t.Name);
        Assert.Equal(new[] { "EKCH", "ESSA", "EFHK" }, t.Airports);
        Assert.Equal("narrow", t.Class);
        Assert.Null(t.Types);
    }

    [Fact]
    public void A_newer_catalogue_is_laid_over_the_built_in_one()
    {
        var builtIn = new List<FsaTour> { Tour("a", "EKCH", "ESSA", "EFHK"), Tour("b", "EGLL", "LFPG", "EHAM") };
        var newer = new List<FsaTour> { Tour("b", "EGLL", "EHAM", "LFPG"), Tour("c", "KJFK", "KBOS", "KORD") };
        var merged = FsaTours.Merge(builtIn, newer);
        Assert.Equal(new[] { "b", "c", "a" }, merged.Select(t => t.Id));
        Assert.Equal("EHAM", merged[0].Airports[1]);
        Assert.Same(builtIn, FsaTours.Merge(builtIn, null));
        Assert.Same(builtIn, FsaTours.Merge(builtIn, new List<FsaTour>()));
    }

    [Fact]
    public void The_shipped_catalogue_is_sound()
    {
        var tours = FsAirlinesService.BuiltInTours();
        Assert.True(tours.Count >= 100, $"{tours.Count} tours");
        Assert.Equal(tours.Count, tours.Select(t => t.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(tours.Count, tours.Select(t => t.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var kinds = new[] { "Geography", "World", "Aircraft", "Real world", "Historic", "Skill", "Seasonal", "Fun", "Airline" };
        var classes = new[] { "regional", "narrow", "wide", "a380", "any" };
        foreach (var t in tours)
        {
            Assert.True(t.Legs >= 3, t.Id);
            Assert.Contains(t.Kind, kinds);
            Assert.Contains(t.Class, classes);
            Assert.True(t.Region.Length > 0 && t.Blurb.Length > 0 && t.Nm > 0, t.Id);
            Assert.All(t.Airports, a => Assert.Matches("^[A-Z]{4}$", a));
            for (int i = 0; i < t.Legs; i++) Assert.NotEqual(t.Airports[i], t.Airports[i + 1]);
            if (t.Months != null) Assert.All(t.Months, m => Assert.InRange(m, 1, 12));
            Assert.False(string.IsNullOrWhiteSpace(t.AircraftWords()));
        }
        // the ones asked for by name
        Assert.Contains(tours, t => t.Id == "a350-long-haul" && t.TypeFits("A359") && !t.TypeFits("B77W"));
        Assert.Contains(tours, t => t.Id == "a380-hubs" && t.TypeFits("A388"));
        Assert.Contains(tours, t => t.Id == "b777-cargo" && t.Cargo && t.TypeFits("B77L"));
        Assert.Contains(tours, t => t.Id == "world-40" && t.Legs >= 38);
        Assert.Contains(tours, t => t.LengthBand == 0);
        Assert.Contains(tours, t => t.LengthBand == 2);
    }

    [Fact]
    public void The_featured_tours_really_change_from_month_to_month()
    {
        var tours = FsAirlinesService.BuiltInTours();
        var months = Enumerable.Range(0, 25).Select(m => FsaTours.Featured(tours, new DateTime(2026, 12, 1).AddMonths(m)).Select(t => t.Id).ToList()).ToList();
        var shared = months.Zip(months.Skip(1), (a, b) => a.Intersect(b).Count()).ToList();
        Assert.True(shared.Max() <= 3 && shared.Average() < 1.5, string.Join(" ", shared));
        Assert.True(months.SelectMany(x => x).Distinct().Count() >= 60);
        // the set December 2026 began with stays until its end
        Assert.Equal(new[] { "Caribbean Island Hop", "Ski Season", "Norway in Depth", "Overland to Kathmandu", "City Breaks", "Express Night Shift" },
            FsaTours.Featured(tours, new DateTime(2026, 12, 31)).Select(t => t.Name));
    }

    [Fact]
    public void The_a350_tours_are_in_the_spotlight_until_the_end_of_january_quickest_first()
    {
        var tours = FsAirlinesService.BuiltInTours();
        var spot = FsaTours.Spotlight(tours, new DateTime(2027, 1, 31, 23, 0, 0, DateTimeKind.Utc));
        Assert.Equal(new[] { "a350-short-hops", "a350-toulouse", "a350-heathrow", "a350-pacific", "a350-long-haul" }, spot.Select(t => t.Id));
        Assert.Equal("Spotlight until 31 January: 5 A350 tours.", FsaTours.SpotlightWords(spot));
        Assert.Empty(FsaTours.Spotlight(tours, new DateTime(2026, 12, 22)));
        Assert.Empty(FsaTours.Spotlight(tours, new DateTime(2027, 2, 1)));
        Assert.Equal("", FsaTours.SpotlightWords(FsaTours.Spotlight(tours, new DateTime(2027, 2, 1))));
        var heathrow = tours.Single(t => t.Id == "a350-heathrow");
        Assert.True(heathrow.TypeFits("A35K") && !heathrow.TypeFits("A359"));
        Assert.Equal("A350-1000 only", heathrow.AircraftWords());
    }

    [Fact]
    public void Length_goes_by_flying_time_and_every_tour_says_it()
    {
        var tours = FsAirlinesService.BuiltInTours();
        var haul = tours.Single(t => t.Id == "a350-long-haul");
        Assert.Equal(4, haul.Legs);
        Assert.Equal(2, haul.LengthBand);   // four flights, but about 50 hours
        Assert.Equal("about 50 hours of flying, longest flight about 19 hours", haul.TimeWords());
        Assert.Equal(0, tours.Single(t => t.Id == "a350-short-hops").LengthBand);
        Assert.All(tours, t => Assert.InRange(t.Longest, 1, t.Nm));
        // a tour joined before the longest flight was kept says the total alone
        var old = FsaTours.Copy(haul); old.Longest = 0;
        Assert.Equal("about 50 hours of flying", old.TimeWords());
    }

    [Theory]
    [InlineData(0.1, "half an hour")]
    [InlineData(1.1, "1 hour")]
    [InlineData(2.4, "2 and a half hours")]
    [InlineData(4.9, "5 hours")]
    [InlineData(18.7, "19 hours")]
    public void Hours_in_words(double hours, string words) => Assert.Equal(words, FsaTours.HoursWords(hours));

    [Fact]
    public void A_hub_and_spoke_tour_needs_more_than_a_return_trip()
    {
        var spokes = Tour("spokes", "EGLL", "GCRR", "EGLL", "LEMD", "EGLL", "EHAM", "EGLL");
        Assert.Equal(FsaTours.LegsToCountOutAndBack, FsaTours.LegsNeeded(spokes));
        Assert.Equal(FsaTours.LegsToCount, FsaTours.LegsNeeded(Nordic));
        Assert.Equal(3, FsaTours.LegsNeeded(Tour("short", "EGLL", "GCRR", "EGLL", "LEMD")));   // never more than the tour has
        // an ordinary return trip is no tour
        var back = new[] { F(1, "EGLL", "GCRR", 0), F(1, "GCRR", "EGLL", 1), F(1, "EGLL", "LEMD", 2) };
        Assert.Empty(FsaTours.Board(new[] { spokes }, back));
        var four = back.Append(F(1, "LEMD", "EGLL", 3)).ToList();
        Assert.Equal(4, Assert.Single(FsaTours.Board(new[] { spokes }, four)).Progress.LegsDone);
        // and its aircraft is not held for a pilot who only flew there and back
        Assert.Null(FsaTours.AircraftWaitingFor(7, FsaTours.Board(new[] { spokes }, back), back, 2, Day1.AddDays(3)));
    }

    [Fact]
    public void Another_pilots_first_leg_flown_again_is_the_start_that_counts()
    {
        // day 0 an ordinary flight; the tour really starts on day 40, and its second leg is 50 days after the first
        var flights = new[] { F(1, "EKCH", "ESSA", 0), F(1, "EKCH", "ESSA", 40), F(1, "ESSA", "EFHK", 50), F(1, "EFHK", "ENGM", 52) };
        var b = Assert.Single(FsaTours.Board(new[] { Nordic }, flights));
        Assert.Equal(3, b.Progress.LegsDone);
        Assert.Equal(flights[1].Id, b.Progress.FlightIds[0]);
    }

    [Fact]
    public void A_counted_report_that_drops_out_of_the_history_does_not_stall_the_tour()
    {
        var state = new FsaTourState();
        var e = state.Join(Nordic, Day1);
        var flights = new List<FsaAirlineFlight> { F(1, "EKCH", "ESSA", 1), F(1, "ESSA", "EFHK", 2), F(1, "EFHK", "ENGM", 3) };
        Assert.True(FsaTours.Update(e, flights, out _));
        Assert.Equal(3, e.LegsDone);
        flights.RemoveAt(1);   // the airline deleted the second report
        flights.Add(F(1, "ENGM", "EKCH", 4));
        Assert.True(FsaTours.Update(e, flights, out bool done));
        Assert.True(done);
        Assert.Equal(4, e.ReportIds.Count);
        // a progress file with no time kept for the last leg: taken from the counted reports, not from the join
        var old = new FsaTourState().Join(Nordic, Day1);
        var hist = new List<FsaAirlineFlight> { F(1, "ESSA", "EFHK", 1), F(1, "EKCH", "ESSA", 2) };
        FsaTours.Update(old, hist, out _);
        old.LastLegUtc = null;
        Assert.False(FsaTours.Update(old, hist, out _));
        Assert.Equal(1, old.LegsDone);
        // a flight flown before the last counted leg is never taken as a later one
        var e2 = new FsaTourState().Join(Nordic, Day1);
        var early = new List<FsaAirlineFlight> { F(1, "ESSA", "EFHK", 1), F(1, "EKCH", "ESSA", 2) };
        FsaTours.Update(e2, early, out _);
        Assert.Equal(1, e2.LegsDone);
        Assert.False(FsaTours.Update(e2, early, out _));
    }

    [Fact]
    public void Leaving_a_second_run_forgets_its_reports()
    {
        var state = new FsaTourState();
        var e = state.Join(Tour("t", "EKCH", "ESSA", "EFHK"), Day1);
        var flights = new List<FsaAirlineFlight> { F(1, "EKCH", "ESSA", 1), F(1, "ESSA", "EFHK", 2) };
        FsaTours.Update(e, flights, out _);
        state.Join(e.Tour, Day1.AddDays(5));
        flights.Add(F(1, "EKCH", "ESSA", 6));
        FsaTours.Update(e, flights, out _);
        Assert.Equal(1, e.LegsDone);
        state.Leave("t");
        Assert.False(e.Active);
        Assert.Equal(2, e.LegsDone);
        Assert.Empty(e.ReportIds);
        Assert.Single(e.Completions);
    }

    [Fact]
    public void Edges_of_the_day_counts_and_blank_types()
    {
        var log = new List<FsaAirlineFlight> { F(1, "EKCH", "ESSA", 0), F(1, "ESSA", "EFHK", 1) };
        var board = FsaTours.Board(new[] { Nordic }, log);
        var last = Day1.AddDays(1);
        Assert.True(FsaTours.StillFlying(board[0], last.AddDays(FsaTours.OthersGapDays)));
        Assert.False(FsaTours.StillFlying(board[0], last.AddDays(FsaTours.OthersGapDays).AddMinutes(1)));
        Assert.NotNull(FsaTours.AircraftWaitingFor(7, board, log, 2, last.AddDays(FsaTours.AircraftHeldDays)));
        Assert.Null(FsaTours.AircraftWaitingFor(7, board, log, 2, last.AddDays(FsaTours.AircraftHeldDays).AddMinutes(1)));
        // a blank type in the file would fit every aircraft: it is dropped
        var t = Assert.Single(FsaTours.Parse("{\"tours\":[{\"id\":\"x\",\"name\":\"X\",\"airports\":[\"EKCH\",\"ESSA\",\"EFHK\"],\"types\":[\"\",\" A35 \"]}]}"));
        Assert.Equal(new[] { "A35" }, t.Types);
        Assert.Null(Assert.Single(FsaTours.Parse("{\"tours\":[{\"id\":\"x\",\"name\":\"X\",\"airports\":[\"EKCH\",\"ESSA\",\"EFHK\"],\"types\":[\"\"]}]}")).Types);
        // the next leg of a typed tour is named only in its type
        var a350 = Tour("a350", "WSSS", "KEWR", "EGLL"); a350.Types = new[] { "A35" };
        Assert.NotNull(FsaTours.NextLegWords(new[] { (a350, 0) }, "WSSS", "KEWR", "A359"));
        Assert.Null(FsaTours.NextLegWords(new[] { (a350, 0) }, "WSSS", "KEWR", "B77W"));
        Assert.Equal("2026-12-04", FsaTours.Generated("{\"generated\":\"2026-12-04\",\"tours\":[]}"));
        Assert.Equal("", FsaTours.Generated("nope"));
        Assert.True(FsAirlinesService.BuiltInTours().Single(x => x.Id == "regional-jet-east").TypeFits("E75L"));
    }

    [Fact]
    public void Type_words()
    {
        Assert.Equal("A350", FsaTours.TypeWords(new[] { "A35" }));
        Assert.Equal("747", FsaTours.TypeWords(new[] { "B74" }));
        Assert.Equal("A320 family", FsaTours.TypeWords(new[] { "A31", "A32", "A20", "A21" }));
        Assert.Equal("737", FsaTours.TypeWords(new[] { "B73", "B38", "B39" }));
        Assert.Equal("ATR 72 or Dash 8", FsaTours.TypeWords(new[] { "AT7", "DH8" }));
        var t = Tour("x", "EKCH", "ESSA", "EFHK"); t.Types = new[] { "B77" }; t.Cargo = true;
        Assert.Equal("777 only, cargo", t.AircraftWords());
        Assert.Equal("narrow-body", Nordic.AircraftWords());
    }
}
