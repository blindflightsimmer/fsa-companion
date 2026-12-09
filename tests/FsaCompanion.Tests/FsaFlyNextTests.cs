using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>A made-up airline based around Copenhagen, built so that every kind of suggestion has exactly one
/// flight that earns it.</summary>
public class FsaFlyNextTests
{
    private static readonly DateTime Now = new(2026, 11, 29, 18, 0, 0, DateTimeKind.Utc);   // a Sunday: day "7"
    private const int Me = 107385;

    private static readonly Dictionary<string, (double lat, double lon)> Airports = new()
    {
        ["EKCH"] = (55.62, 12.65), ["EGLL"] = (51.47, -0.45), ["LEBL"] = (41.30, 2.08), ["LFPO"] = (48.72, 2.38),
        ["OTHH"] = (25.27, 51.61), ["VTBS"] = (13.69, 100.75), ["EGKK"] = (51.15, -0.19), ["KJFK"] = (40.64, -73.78),
        ["KBOS"] = (42.36, -71.01), ["KDTW"] = (42.21, -83.35), ["ESSA"] = (59.65, 17.92), ["EDDF"] = (50.03, 8.57),
    };

    private static FsaRoute R(int id, string number, string dep, string arr, string days = "1234567", int state = 0, string types = "-1") =>
        new(id, number, dep, "", arr, "", 900, 1000, 16, days, 200, 0, 0, types) { State = state };

    private static FsaAircraft A(int id, string icao, string reg, string at, double condition = 98) =>
        new(id, icao, reg, "", at, condition, 1, 5000, 0, null);

    private static FsaAirlineFlight F(int id, int pilot, string name, string dep, string arr, int daysAgo, string type = "B752",
        int acId = 0, double earned = 500_000, int vs = -150, int dep0 = 1000, int arr0 = 1200, double dist = 600) =>
        // time in the air a little under the block time, as on a real flight (never more than the 2 hours it was)
        new(id, pilot, name, "BVI0001", dep, arr, Now.AddDays(-daysAgo), type, Math.Min(2, ((arr0 / 100 * 60 + arr0 % 100) - (dep0 / 100 * 60 + dep0 % 100)) * 0.9 / 60), dist, 150, 0, 0, 1000, earned, 100, vs)
        { AircraftId = acId, DepTime = dep0, ArrTime = arr0 };

    private static FlyNextInput Input(IReadOnlyList<FsaRoute>? routes = null, IReadOnlyList<FsaAircraft>? fleet = null,
        IReadOnlyList<FsaAirlineFlight>? log = null, IReadOnlyList<FsaAirlineFlight>? mine = null, int min = 0, int max = 0,
        IReadOnlyList<(string, string)>? flying = null) =>
        new("EKCH", routes ?? Routes, fleet ?? Fleet, log ?? Log, mine ?? Mine, Now,
            icao => Airports.TryGetValue(icao, out var p) ? p : null, icao => icao, "B752", max, min, null, flying);

    private static readonly List<FsaRoute> Routes = new()
    {
        R(1, "BVI0001", "EKCH", "EGLL"), R(2, "BVI0002", "EKCH", "LEBL"), R(3, "BVI0003", "EKCH", "LFPO"),
        R(4, "BVI0004", "EKCH", "OTHH"), R(5, "BVI0005", "EKCH", "VTBS"), R(6, "BVI0006", "EKCH", "EGKK"),
        R(7, "BVI0007", "EKCH", "ESSA"), R(8, "BVI0008", "KDTW", "KBOS"), R(9, "BVI0009", "EKCH", "EDDF"),
        R(10, "BVI0010", "EKCH", "KJFK"), R(11, "BVI0011", "EDDF", "LFPO"),
    };

    private static readonly List<FsaAircraft> Fleet = new()
    {
        A(100, "B752", "N752BV", "EKCH"),                 // the workhorse here (the sim's type)
        A(101, "A359", "N359BV", "EKCH"),                 // long range, here
        A(102, "B738", "N738LO", "EKCH"),                 // lonely: last flew 30 days ago
        A(103, "B752", "N752HM", "KDTW"),                 // homesick: base KBOS
        A(104, "B752", "N752OLD", "EKCH", condition: 50), // too worn to suggest
        A(105, "A320", "D-AIFR", "EDDF"),                 // at the airline's busiest airport
        A(106, "B752", "N752BK", "EKCH") with { StatusText = "Booked" },   // someone else's: never suggested
    };

    private static readonly List<FsaAirlineFlight> Log = BuildLog();

    private static List<FsaAirlineFlight> BuildLog()
    {
        var l = new List<FsaAirlineFlight>();
        int id = 1;
        // EKCH-EGLL pays best on average (2 flights)
        l.Add(F(id++, 2, "Robin Kipp", "EKCH", "EGLL", 2, earned: 3_000_000, acId: 100));
        l.Add(F(id++, 2, "Robin Kipp", "EKCH", "EGLL", 4, earned: 2_800_000, acId: 100));
        l.Add(F(id++, 2, "Robin Kipp", "EGLL", "EKCH", 1, type: "A359", acId: 101));   // the A350 flew in yesterday
        // Gatwick catches pilots out: 5 hard landings
        for (int i = 0; i < 5; i++) l.Add(F(id++, 3, "Gus Pacleb", "EDDF", "EGKK", 5 + i, vs: -320));
        // EKCH-ESSA: Gus holds the record, 3 timed flights
        l.Add(F(id++, 3, "Gus Pacleb", "EKCH", "ESSA", 6, dep0: 1000, arr0: 1105));
        l.Add(F(id++, 2, "Robin Kipp", "EKCH", "ESSA", 7, dep0: 1000, arr0: 1120));
        l.Add(F(id++, 4, "Rodrigo Santos", "EKCH", "ESSA", 8, dep0: 1000, arr0: 1130));
        // the lonely 737 last flew 30 days ago
        l.Add(F(id++, 4, "Rodrigo Santos", "EDDF", "EKCH", 30, type: "B738", acId: 102));
        // the homesick 757: four departures from KBOS, last flew 10 days ago into KDTW
        for (int i = 0; i < 4; i++) l.Add(F(id++, 4, "Rodrigo Santos", "KBOS", "KJFK", 40 + i, acId: 103));
        l.Add(F(id++, 4, "Rodrigo Santos", "KBOS", "KDTW", 10, acId: 103));
        return l;
    }

    // the pilot: eight 757 flights out of the last ten, the last a firm landing, the longest 4 hours, flying every week
    // for three weeks but not yet this one; never landed at LFPO, LEBL, OTHH, VTBS, KJFK
    private static readonly List<FsaAirlineFlight> Mine = new()
    {
        F(900, Me, "Declan Webster", "EIDW", "EKCH", 1, vs: -480, dep0: 1700, arr0: 1903),
        F(901, Me, "Declan Webster", "EGLL", "EIDW", 8), F(902, Me, "Declan Webster", "EKCH", "EGLL", 9),
        F(903, Me, "Declan Webster", "EDDF", "EKCH", 15), F(904, Me, "Declan Webster", "EGKK", "EDDF", 16, dep0: 800, arr0: 1200),
        F(905, Me, "Declan Webster", "ESSA", "EGKK", 22), F(906, Me, "Declan Webster", "EKCH", "ESSA", 23),
        F(907, Me, "Declan Webster", "EIDW", "EKCH", 29, type: "A359"), F(908, Me, "Declan Webster", "EIDW", "EKCH", 30, type: "A359"),
        F(909, Me, "Declan Webster", "EIDW", "EKCH", 31),
    };

    private static Dictionary<FlyNextKind, FlyNextOption> ByKind(List<FlyNextOption> opts) =>
        opts.SelectMany(o => o.Reasons.Select(r => (r.Kind, o))).GroupBy(p => p.Kind).ToDictionary(g => g.Key, g => g.First().o);

    [Fact]
    public void Every_kind_finds_its_flight()
    {
        var opts = FsaFlyNext.Suggest(Input(flying: new[] { ("Robin Kipp", "LFPO") }));
        var k = ByKind(opts);
        string dump = string.Join(" | ", opts.Select(o => FsaFlyNext.Describe(o)));
        // every kind but Keep your streak (this pilot flew yesterday, so the week is already counted)
        // every kind but Keep your streak (this pilot flew yesterday) and Training (this pilot has flown)
        // real-world routes need the nightly file: FsaRealWorldRoutesTests covers them
        foreach (var kind in Enum.GetValues<FlyNextKind>().Where(v => v is not (FlyNextKind.KeepStreak or FlyNextKind.Training or FlyNextKind.RealWorld or FlyNextKind.AtcOnline or FlyNextKind.DustOffType
                     or FlyNextKind.ChallengingWeather or FlyNextKind.CalmWeather)))   // weather needs the weather read: its own tests below
            Assert.True(k.ContainsKey(kind), $"{kind} missing: {dump}");
        Assert.Equal("EDDF", k[FlyNextKind.ChangeOfScenery].Route.Dep);
        Assert.DoesNotContain(opts, o => o.Aircraft.Registration == "N752BK");
        // the pilot's own airport first, then the ones after a move
        int firstAway = opts.FindIndex(o => o.NeedsMove);
        Assert.True(firstAway > 0 && opts.Skip(firstAway).All(o => o.NeedsMove), dump);
        Assert.Contains(opts, o => o.Route.Arr == "EGLL" && o.Reasons.Any(r => r.Kind == FlyNextKind.MoneyMaker));
        Assert.Contains(k[FlyNextKind.SomewhereNew].Route.Arr, new[] { "LFPO", "LEBL", "OTHH", "KJFK", "VTBS" });
        Assert.Equal("N738LO", k[FlyNextKind.LonelyAircraft].Aircraft.Registration);
        Assert.Equal(("KDTW", "KBOS", "N752HM"), (k[FlyNextKind.HomesickAircraft].Route.Dep, k[FlyNextKind.HomesickAircraft].Route.Arr, k[FlyNextKind.HomesickAircraft].Aircraft.Registration));
        Assert.True(k[FlyNextKind.HomesickAircraft].NeedsMove);
        Assert.Equal("B752", k[FlyNextKind.Favourite].Aircraft.Icao);
        Assert.Equal("VTBS", k[FlyNextKind.LongHaulChallenge].Route.Arr);      // only the A350 can, and it is longer than anything flown
        Assert.Equal("EGKK", k[FlyNextKind.LandingChallenge].Route.Arr);
        Assert.Equal("ESSA", k[FlyNextKind.RaceChallenge].Route.Arr);
        Assert.Contains(k, p => p.Key == FlyNextKind.LandingPractice);
        Assert.Equal("LFPO", k[FlyNextKind.FlyTogether].Route.Arr);
        Assert.True(opts.Count <= FsaFlyNext.MaxOptions + FsaFlyNext.MaxElsewhere);
    }

    [Fact]
    public void Atc_online_offers_flights_to_staffed_airports_saying_who_is_on_at_each_end()
    {
        var routes = Routes.Where(r => r.Id is 1 or 3 or 7).ToList();
        var input = Input(routes: routes) with { AtcAt = icao => icao switch { "LFPO" => "ground and tower", "EKCH" => "delivery", _ => null } };
        var atc = FsaFlyNext.Suggest(input).Where(o => o.Reasons.Any(r => r.Kind == FlyNextKind.AtcOnline)).ToList();
        var only = Assert.Single(atc);
        Assert.Equal("LFPO", only.Route.Arr);
        var reason = only.Reasons.First(r => r.Kind == FlyNextKind.AtcOnline);
        Assert.Equal("ATC online", reason.Title);
        Assert.Equal("On VATSIM now: ground and tower at LFPO, and delivery here at EKCH.", reason.Detail);
        // nobody at this end: said plainly, not as a warning
        var quiet = FsaFlyNext.Suggest(Input(routes: routes) with { AtcAt = icao => icao == "LFPO" ? "tower" : null });
        Assert.Contains(quiet.SelectMany(o => o.Reasons), r => r.Detail == "On VATSIM now: tower at LFPO. No tower, ground or approach is online here at EKCH yet.");
        // no VATSIM data: no ATC suggestions
        Assert.DoesNotContain(FsaFlyNext.Suggest(Input(routes: routes)).SelectMany(o => o.Reasons), r => r.Kind == FlyNextKind.AtcOnline);
    }

    [Fact]
    public void Dust_off_a_type_the_pilot_knows_but_has_not_flown_for_two_months()
    {
        // the pilot's A350 flights moved back to 70 days ago, with a third so it counts as a type they know
        var mine = Mine.Select(f => f.AircraftType == "A359" ? f with { When = Now.AddDays(-70) } : f)
            .Append(F(910, Me, "Declan Webster", "EKCH", "EIDW", 72, type: "A359")).ToList();
        var routes = Routes.Where(r => r.Id is 1 or 2 or 4).ToList();
        var k = ByKind(FsaFlyNext.Suggest(Input(routes: routes, mine: mine)));
        Assert.True(k.ContainsKey(FlyNextKind.DustOffType));
        Assert.Equal("A359", k[FlyNextKind.DustOffType].Aircraft.Icao);
        var reason = k[FlyNextKind.DustOffType].Reasons.First(r => r.Kind == FlyNextKind.DustOffType);
        Assert.EndsWith("misses you.", reason.Lead);
        Assert.Contains("You have flown it 3 times", reason.Detail);
        Assert.Contains("but not for 2 months.", reason.Detail);
        // flown a month ago: not rusty yet
        Assert.DoesNotContain(FsaFlyNext.Suggest(Input(routes: routes)).SelectMany(o => o.Reasons), r => r.Kind == FlyNextKind.DustOffType);
    }

    [Fact]
    public void Reasons_lead_lightly_and_then_give_the_facts()
    {
        var k = ByKind(FsaFlyNext.Suggest(Input()));
        var lonely = k[FlyNextKind.LonelyAircraft].Reasons.First(r => r.Kind == FlyNextKind.LonelyAircraft);
        Assert.Matches("^N738LO is (feeling lonely in|bored of being in|ready to get out of) EKCH\\.$", lonely.Lead);
        Assert.Equal("It last flew 30 days ago, the longest of the aircraft parked here.", lonely.Detail);
        var home = k[FlyNextKind.HomesickAircraft].Reasons[0];
        Assert.Equal("Its base is KBOS, where 5 of its 5 logged flights began, and it last flew 10 days ago. This flight takes it home.", home.Detail);
        var race = k[FlyNextKind.RaceChallenge].Reasons.First(r => r.Kind == FlyNextKind.RaceChallenge);
        Assert.Equal("Gus Pacleb holds the record.", race.Lead);
        Assert.StartsWith("1 hour 5 minutes block to block in a 757-200, the fastest of 3 flights on this route.", race.Detail);
        var fav = k[FlyNextKind.Favourite].Reasons.First(r => r.Kind == FlyNextKind.Favourite);
        Assert.Equal("you have been loving the 757-200 lately.", fav.Lead);
        Assert.Equal("8 of your last 10 flights were in one. Here is another for it.", fav.Detail);
        var landing = k[FlyNextKind.LandingChallenge].Reasons.First(r => r.Kind == FlyNextKind.LandingChallenge);
        Assert.Equal("The airline's last 5 landings there averaged 320 feet per minute. Beat it.", landing.Detail);
    }

    [Fact]
    public void Range_condition_days_and_bookings_are_respected()
    {
        var opts = FsaFlyNext.Suggest(Input());
        // nothing here can reach Bangkok from Copenhagen except the A350 (8,100 nm), and it must be the one offered
        foreach (var o in opts.Where(o => o.Route.Arr == "VTBS")) Assert.Equal("A359", o.Aircraft.Icao);
        // the worn 757 is never suggested
        Assert.DoesNotContain(opts, o => o.Aircraft.Registration == "N752OLD");
        // a route not flying today, or booked, is never offered
        var routes = Routes.Select(r => r.Id == 1 ? r with { Days = "123456" } : r.Id == 6 ? r with { State = 1 } : r).ToList();
        var o2 = FsaFlyNext.Suggest(Input(routes: routes));
        Assert.DoesNotContain(o2, o => o.Route.Id is 1 or 6);
    }

    [Fact]
    public void A_757_is_not_sent_beyond_its_range()
    {
        var fleet = new List<FsaAircraft> { A(100, "B752", "N752BV", "EKCH") };
        var opts = FsaFlyNext.Suggest(Input(fleet: fleet));
        Assert.DoesNotContain(opts, o => o.Route.Arr is "VTBS");   // 4,600 nm; the 757 does 3,900 * 0.95, so New York (3,350) is fine
        Assert.True(FsaAircraftRange.CanFly("B752", 3000));
        Assert.False(FsaAircraftRange.CanFly("B752", 3800));
        Assert.False(FsaAircraftRange.CanFly("ZZZZ", 3200));   // an unknown type stops at 3,000 nm
    }

    [Fact]
    public void The_length_choice_filters_by_distance_not_the_schedule()
    {
        // every route above claims a 1 hour schedule; lengths come from the distance instead
        var shortOnes = FsaFlyNext.Suggest(Input(max: 120));
        Assert.NotEmpty(shortOnes);
        Assert.All(shortOnes, o => Assert.True(o.Minutes <= 120, $"{o.Route.Arr} {o.Minutes}"));
        Assert.DoesNotContain(shortOnes, o => o.Route.Arr is "OTHH" or "VTBS" or "KJFK");
        var longOnes = FsaFlyNext.Suggest(Input(min: 300));
        Assert.All(longOnes, o => Assert.True(o.Minutes >= 300));
        Assert.Equal(107, FsaFlyNext.MinutesFor(600));
    }

    [Fact]
    public void Nothing_from_here_still_offers_the_way_home_elsewhere()
    {
        var fleet = new List<FsaAircraft> { A(103, "B752", "N752HM", "KDTW") };
        var opts = FsaFlyNext.Suggest(Input(fleet: fleet));
        var only = Assert.Single(opts);
        Assert.Equal(FlyNextKind.HomesickAircraft, only.Reasons[0].Kind);
        Assert.Contains("It leaves from KDTW, so you would move there first.", FsaFlyNext.Describe(only));
    }

    [Fact]
    public void A_streak_not_yet_kept_this_week_gets_the_quickest_flight()
    {
        // the same pilot, everything a week earlier: three weeks running, nothing yet this week
        var mine = Mine.Select(f => f with { When = f.When!.Value.AddDays(-7) }).ToList();
        var k = ByKind(FsaFlyNext.Suggest(Input(mine: mine)));
        var streak = k[FlyNextKind.KeepStreak];
        Assert.Equal("ESSA", streak.Route.Arr);   // the shortest from here
        var reason = streak.Reasons.First(r => r.Kind == FlyNextKind.KeepStreak);
        Assert.Matches(@"^[0-9]+ weeks in a row so far.$", reason.Lead);
        Assert.StartsWith("You have not flown yet this week; this is the quickest flight from here", reason.Detail);
    }
    // ---- weather as a reason ----

    private static readonly Dictionary<string, FlyNextWeather> WeatherNow = new()
    {
        ["EGLL"] = new(WeatherAppeal.Challenging, "wind 240 at 22 knots gusting 35, about 14 knots across runway 27L"),
        ["LEBL"] = new(WeatherAppeal.Calm, "wind 240 at 3 knots, visibility 10 kilometres or more"),
        ["LFPO"] = new(WeatherAppeal.Neither, ""),
        ["EGKK"] = new(WeatherAppeal.Challenging, "wind 250 at 24 knots"),
    };

    private static FlyNextInput WithWeather(FlyNextInput x) => x with { WeatherAt = icao => WeatherNow.TryGetValue(icao, out var w) ? w : null };

    [Fact]
    public void Weather_gives_one_challenging_and_one_calm_suggestion()
    {
        var options = FsaFlyNext.Suggest(WithWeather(Input()));
        var challenging = options.Where(o => o.Reasons.Any(r => r.Kind == FlyNextKind.ChallengingWeather)).ToList();
        var calm = options.Where(o => o.Reasons.Any(r => r.Kind == FlyNextKind.CalmWeather)).ToList();
        Assert.Single(challenging);
        Assert.Contains(challenging[0].Route.Arr, new[] { "EGLL", "EGKK" });
        Assert.Single(calm);
        Assert.Equal("LEBL", calm[0].Route.Arr);
        string text = calm[0].Reasons.First(r => r.Kind == FlyNextKind.CalmWeather).Text;
        Assert.Equal("Calm weather: at LEBL now, wind 240 at 3 knots, visibility 10 kilometres or more.", text);
    }

    [Fact]
    public void Without_weather_nothing_is_suggested_for_it()
    {
        Assert.DoesNotContain(FsaFlyNext.Suggest(Input()), o => o.Reasons.Any(r => r.Kind is FlyNextKind.ChallengingWeather or FlyNextKind.CalmWeather));
        // an airport with no report, or weather that is neither, is never offered for its weather
        var none = Input() with { WeatherAt = icao => icao == "LFPO" ? WeatherNow["LFPO"] : null };
        Assert.DoesNotContain(FsaFlyNext.Suggest(none), o => o.Reasons.Any(r => r.Kind is FlyNextKind.ChallengingWeather or FlyNextKind.CalmWeather));
    }

    [Fact]
    public void Weather_candidates_are_the_destinations_bookable_from_here()
    {
        var icaos = FsaFlyNext.WeatherCandidates(Input());
        Assert.Contains("EGLL", icaos);
        Assert.Contains("LEBL", icaos);
        Assert.DoesNotContain("KBOS", icaos);     // leaves from Detroit
        Assert.DoesNotContain("EKCH", icaos);
        Assert.Equal(icaos.Count, icaos.Distinct().Count());
        Assert.True(icaos.Count <= FsaFlyNext.WeatherAirportsChecked);
    }

    [Fact]
    public void Weather_candidates_are_capped()
    {
        var routes = Enumerable.Range(0, 200).Select(i => R(1000 + i, $"BVI{1000 + i}", "EKCH", "Z" + i.ToString("000"))).ToList();
        Assert.Equal(FsaFlyNext.WeatherAirportsChecked, FsaFlyNext.WeatherCandidates(Input(routes: routes)).Count);
    }

    [Fact]
    public void The_weather_list_holds_every_destination_of_that_kind_once()
    {
        var x = WithWeather(Input(routes: Routes.Append(R(50, "BVI0050", "EKCH", "EGLL")).ToList()));
        var challenging = FsaFlyNext.WeatherList(x, WeatherAppeal.Challenging);
        Assert.Equal(new[] { "EGKK", "EGLL" }, challenging.Select(o => o.Route.Arr).OrderBy(a => a));
        Assert.All(challenging, o => Assert.False(o.NeedsMove));
        var calm = FsaFlyNext.WeatherList(x, WeatherAppeal.Calm);
        Assert.Equal("LEBL", Assert.Single(calm).Route.Arr);
        Assert.Empty(FsaFlyNext.WeatherList(Input(), WeatherAppeal.Calm));           // no weather read
        Assert.Empty(FsaFlyNext.WeatherList(x, WeatherAppeal.Neither));
    }

    [Fact]
    public void The_weather_list_respects_the_length_asked_for()
    {
        // up to 2 hours: Heathrow and Gatwick are in, nothing farther
        var list = FsaFlyNext.WeatherList(WithWeather(Input(max: 120)), WeatherAppeal.Challenging);
        Assert.All(list, o => Assert.True(o.Minutes <= 120));
        Assert.NotEmpty(list);
    }

    [Fact]
    public void A_weather_line_says_the_reason_the_weather_and_the_flight()
    {
        var o = FsaFlyNext.WeatherList(WithWeather(Input()), WeatherAppeal.Calm).Single();
        string line = FsaFlyNext.DescribeWeather(o, icao => icao == "LEBL" ? "Barcelona" : icao);
        Assert.StartsWith("Calm weather: Barcelona, wind 240 at 3 knots, visibility 10 kilometres or more. BVI0002, about ", line);
        Assert.EndsWith($"with {o.Aircraft.Registration} ({FsaLiveTracker.ShortTypeName(o.Aircraft.Icao)}).", line);
    }

    [Fact]
    public void A_pilot_in_training_gets_no_weather_suggestions()
    {
        var x = WithWeather(Input(mine: new List<FsaAirlineFlight>()));
        Assert.Empty(FsaFlyNext.WeatherCandidates(x));
        Assert.Empty(FsaFlyNext.WeatherList(x, WeatherAppeal.Challenging));
        Assert.DoesNotContain(FsaFlyNext.Suggest(x), o => o.Reasons.Any(r => r.Kind is FlyNextKind.ChallengingWeather or FlyNextKind.CalmWeather));
    }

    [Fact]
    public void A_light_aircraft_is_never_suggested_even_the_loneliest()
    {
        // EI-KQL at EGNX: a TBM parked 1,338 days, the longest idle there — the airline does not fly its GA fleet
        var fleet = Fleet.Append(A(107, "TBM9", "EI-KQL", "EKCH")).Append(A(108, "C172", "N172GA", "KDTW")).ToList();
        var opts = FsaFlyNext.Suggest(Input(fleet: fleet));
        Assert.DoesNotContain(opts, o => o.Aircraft.Icao is "TBM9" or "C172");
        Assert.Equal("N738LO", opts.First(o => o.Reasons.Any(r => r.Kind == FlyNextKind.LonelyAircraft)).Aircraft.Registration);
    }
    [Fact]
    public void A_training_aircraft_is_never_suggested_for_a_regular_flight()
    {
        // RA-ELL, an A320 of the training fleet at EGLL, was offered for EGLL-EDDM: those aircraft wait for trainees
        var fleet = Fleet.Select(a => a with { FleetName = "training fleet" }).ToList();
        Assert.Empty(FsaFlyNext.Suggest(Input(fleet: fleet)));
    }
}
