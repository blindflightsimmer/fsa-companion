using FsaCompanion.NavData;
using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>Made-up landings on a runway heading 090 true at 55 N 12 E, elevation 0: the wind, the go-arounds, the
/// light and the pilot's own record of them.</summary>
public class LandingConditionsTests
{
    private const double Lat0 = 55.0, Lon0 = 12.0;
    private static readonly DateTime T0 = new(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);

    private static Runway Rwy => new()
    {
        AirportICAO = "EKCH", RunwayID = "09", Heading = 90, StartLat = Lat0, StartLon = Lon0, Length = 10000, Width = 150,
        GlideslopeAngleDeg = 3,
    };

    private static double LonAt(double alongM) => Lon0 + alongM / (111320.0 * Math.Cos(Lat0 * Math.PI / 180));

    /// <summary>A recording from a height profile: one sample a second, <paramref name="heights"/> in feet above the
    /// runway (0 is on the ground), flown down the runway's line to touch down 400 metres past the threshold, then a
    /// rollout. The wind and the sun are the same all the way. <paramref name="mps"/> is the speed over the ground in
    /// metres a second (it sets how far from the runway each second of the recording was).</summary>
    private static List<FlightSample> Recording(IReadOnlyList<double> heights, double? windDir = null, double? windKts = null,
        double? sun = null, double vsAtTouchdown = -150, double mps = 70)
    {
        var s = new List<FlightSample>();
        int n = heights.Count;
        for (int i = 0; i < n; i++)
        {
            double h = heights[i];
            double along = 400 - (n - i) * mps;
            double vs = i + 1 < n ? (heights[i + 1] - h) * 60 : 0;
            if (i + 1 == n) vs = vsAtTouchdown;
            s.Add(new FlightSample(T0.AddSeconds(i), Lat0, LonAt(along), h, h, 140, 140, vs, 0, 90, 100, true, h <= 0, 1, 2, 1, windDir, windKts, sun));
        }
        for (int i = 0; i < 40; i++)
            s.Add(new FlightSample(T0.AddSeconds(n + i), Lat0, LonAt(400 + i * 40.0), 0, 0, 100 - i * 2, 100 - i * 2, 0, 0, 90, 100, true, true, 1, 2, 1, windDir, windKts, sun));
        return s;
    }

    private static IEnumerable<double> Line(double from, double to, int seconds) =>
        Enumerable.Range(0, seconds).Select(i => from + (to - from) * i / seconds);

    private static List<double> Normal() => Line(6000, 0, 480).ToList();

    private static FlightDebriefResult Debrief(List<FlightSample> s, int? fpm = 180, bool runway = true) =>
        FlightDebrief.Build(new FlightDebriefInput(s, "EKCH", runway ? new[] { Rwy } : Array.Empty<Runway>(),
            new Airport("EKCH", "Kastrup", "Copenhagen", "Denmark", Lat0, Lon0, 0, 0), fpm, Array.Empty<string>(), null, Array.Empty<FsaAirlineFlight>()));

    private static List<string> Section(FlightDebriefResult r, string title) => r.Sections.First(x => x.Title == title).Lines;

    // ---------------- wind ----------------

    [Fact]
    public void Wind_from_the_left_of_the_runway_is_a_crosswind_from_the_left()
    {
        // runway 090, wind from 040: 50 degrees counter-clockwise of the runway, so from the left
        var s = Recording(Normal(), windDir: 40, windKts: 18);
        var w = LandingConditions.Wind(s, FlightDebrief.FindTouchdown(s), 90)!;
        Assert.False(w.FromRight);
        Assert.Equal(13.8, w.CrosswindKts, 1);
        Assert.Equal(11.6, w.HeadwindKts, 1);
        Assert.Equal("Wind at touchdown: 040 at 18 knots, a crosswind of 14 knots from the left and a headwind of 12 knots.", LandingConditions.WindLine(w));
    }

    [Fact]
    public void Wind_from_the_right_with_a_tailwind_is_told_so()
    {
        // runway 090, wind from 230: 140 degrees clockwise, from the right and behind
        var s = Recording(Normal(), windDir: 230, windKts: 20);
        var w = LandingConditions.Wind(s, FlightDebrief.FindTouchdown(s), 90)!;
        Assert.True(w.FromRight);
        Assert.Equal("Wind at touchdown: 230 at 20 knots, a crosswind of 13 knots from the right and a tailwind of 15 knots.", LandingConditions.WindLine(w));
    }

    [Fact]
    public void The_side_is_right_across_north()
    {
        // runway 350, wind from 020: 30 degrees clockwise through north, from the right; runway 010, wind 340: from the left
        var s = Recording(Normal(), windDir: 20, windKts: 20);
        int t = FlightDebrief.FindTouchdown(s);
        Assert.True(LandingConditions.Wind(s, t, 350)!.FromRight);
        var s2 = Recording(Normal(), windDir: 340, windKts: 20);
        Assert.False(LandingConditions.Wind(s2, t, 10)!.FromRight);
        Assert.Equal(10, LandingConditions.Wind(s2, t, 10)!.CrosswindKts, 1);
    }

    [Fact]
    public void A_wind_down_the_runway_and_a_calm_are_plain()
    {
        var s = Recording(Normal(), windDir: 90, windKts: 12);
        Assert.Equal("Wind at touchdown: 090 at 12 knots, a headwind of 12 knots.", LandingConditions.WindLine(LandingConditions.Wind(s, FlightDebrief.FindTouchdown(s), 90)!));
        var calm = Recording(Normal(), windDir: 200, windKts: 2);
        Assert.Equal("Wind at touchdown: calm.", LandingConditions.WindLine(LandingConditions.Wind(calm, FlightDebrief.FindTouchdown(calm), 90)!));
        var north = Recording(Normal(), windDir: 0, windKts: 10);
        Assert.StartsWith("Wind at touchdown: 360 at 10 knots", LandingConditions.WindLine(LandingConditions.Wind(north, FlightDebrief.FindTouchdown(north), 90)!));
    }

    [Fact]
    public void A_stronger_wind_in_the_last_half_minute_is_told()
    {
        var s = Recording(Normal(), windDir: 40, windKts: 18);
        int t = FlightDebrief.FindTouchdown(s);
        s[t - 12] = s[t - 12] with { WindKts = 26 };
        Assert.EndsWith("It reached 26 knots in the last half minute.", LandingConditions.WindLine(LandingConditions.Wind(s, t, 90)!));
        // 4 knots more is not worth a word
        s[t - 12] = s[t - 12] with { WindKts = 22 };
        Assert.DoesNotContain("reached", LandingConditions.WindLine(LandingConditions.Wind(s, t, 90)!));
    }

    [Fact]
    public void An_old_recording_without_wind_says_nothing_about_it()
    {
        var s = Recording(Normal());
        Assert.Null(LandingConditions.Wind(s, FlightDebrief.FindTouchdown(s), 90));
        var r = Debrief(s);
        Assert.DoesNotContain(r.Sections.SelectMany(x => x.Lines), l => l.Contains("Wind at touchdown", StringComparison.Ordinal));
        Assert.Null(r.Landing!.CrosswindKts);
        Assert.Null(r.Landing.Night);
    }

    [Fact]
    public void Without_a_runway_no_wind_line_is_guessed()
    {
        var r = Debrief(Recording(Normal(), windDir: 40, windKts: 18), runway: false);
        Assert.DoesNotContain(r.Sections.SelectMany(x => x.Lines), l => l.Contains("Wind at touchdown", StringComparison.Ordinal));
        Assert.Null(r.Landing!.CrosswindKts);
    }

    [Fact]
    public void A_good_landing_in_a_real_crosswind_is_praised()
    {
        var r = Debrief(Recording(Normal(), windDir: 40, windKts: 18));
        var landing = Section(r, "Landing");
        Assert.Contains("Wind at touchdown: 040 at 18 knots, a crosswind of 14 knots from the left and a headwind of 12 knots.", landing);
        Assert.Contains("A great crosswind landing: 14 knots across, touched down at 180 feet per minute on the centreline.", landing);
        Assert.Contains(r.Highlights, h => h.StartsWith("A great crosswind landing", StringComparison.Ordinal));
        Assert.Equal(13.8, r.Landing!.CrosswindKts!.Value, 1);
    }

    [Fact]
    public void No_praise_for_a_light_crosswind_a_firm_landing_or_an_unrecorded_rate()
    {
        bool Praised(FlightDebriefResult r) => r.Sections.SelectMany(x => x.Lines).Any(l => l.StartsWith("A great crosswind landing", StringComparison.Ordinal));
        Assert.False(Praised(Debrief(Recording(Normal(), windDir: 60, windKts: 18))));          // 9 knots across
        Assert.False(Praised(Debrief(Recording(Normal(), windDir: 40, windKts: 18), fpm: 380))); // firm
        // FS Airlines recorded none (0) and the recording's own figure is 0 too: not recorded, never praised
        Assert.False(Praised(Debrief(Recording(Normal(), windDir: 40, windKts: 18, vsAtTouchdown: 0), fpm: 0)));
        Assert.Null(LandingConditions.Praise(new TouchdownWind(40, 18, 14, false, 12, null), 0, 5, 1300, false));
        Assert.Null(LandingConditions.Praise(new TouchdownWind(40, 18, 14, false, 12, null), null, 5, 1300, false));
        Assert.Null(LandingConditions.Praise(new TouchdownWind(40, 18, 14, false, 12, null), 180, 40, 1300, false));   // off the centreline
        Assert.Null(LandingConditions.Praise(new TouchdownWind(40, 18, 14, false, 12, null), 180, 5, 3500, false));    // long
        Assert.Null(LandingConditions.Praise(new TouchdownWind(40, 18, 14, false, 12, null), 180, 5, 1300, true));     // bounced
        Assert.Null(LandingConditions.Praise(new TouchdownWind(40, 18, 14, false, 12, null), 180, null, null, false)); // no runway
        Assert.Equal("A great crosswind landing: 14 knots across, touched down at 180 feet per minute 20 feet from the centreline.",
            LandingConditions.Praise(new TouchdownWind(40, 18, 14, false, 12, null), 180, 20, 1300, false));
    }

    // ---------------- go-arounds ----------------

    private static int GoArounds(IEnumerable<double> heights, double mps = 20)
    {
        var s = Recording(heights.ToList(), mps: mps);
        return LandingConditions.GoArounds(s, FlightDebrief.FindTouchdown(s));
    }

    [Fact]
    public void A_normal_landing_has_no_go_around()
    {
        Assert.Equal(0, GoArounds(Normal()));
        Assert.Null(LandingConditions.GoAroundLine(0));
    }

    [Fact]
    public void One_go_around_is_counted_once()
    {
        // down to 200 feet, up to 3,000 (well past the 800 that counts it), level, then the approach that landed
        var h = Line(5000, 200, 240).Concat(Line(200, 3000, 120)).Concat(Line(3000, 3000, 180)).Concat(Line(3000, 0, 240));
        Assert.Equal(1, GoArounds(h));
        var r = Debrief(Recording(h.ToList(), mps: 20));
        Assert.Equal("One go-around before this landing.", Section(r, "Approach")[0]);
        Assert.Equal(1, r.Landing!.GoArounds);
    }

    [Fact]
    public void Two_go_arounds_are_two()
    {
        var once = Line(3000, 300, 180).Concat(Line(300, 2500, 120)).Concat(Line(2500, 2500, 60));
        Assert.Equal(2, GoArounds(Line(5000, 3000, 60).Concat(once).Concat(once.Select(x => x)).Concat(Line(2500, 0, 200))));
        Assert.Equal("Two go-arounds before this landing.", LandingConditions.GoAroundLine(2));
    }

    [Fact]
    public void A_bounce_is_not_a_go_around()
    {
        var s = Recording(Normal());
        int t = FlightDebrief.FindTouchdown(s);
        // up again to 12 feet for two seconds, then down for good
        s[t + 1] = s[t + 1] with { OnGround = false, AglFt = 12, AltFt = 12 };
        s[t + 2] = s[t + 2] with { OnGround = false, AglFt = 5, AltFt = 5 };
        int td = FlightDebrief.FindTouchdown(s);
        Assert.Equal(t, td);
        Assert.Equal(0, LandingConditions.GoArounds(s, td));
    }

    [Fact]
    public void A_step_down_approach_with_a_level_segment_is_not_a_go_around()
    {
        // level at 1,400 feet for two minutes with the height wandering 150 feet, then on down
        var level = Enumerable.Range(0, 120).Select(i => 1400 + 150 * Math.Sin(i / 8.0));
        Assert.Equal(0, GoArounds(Line(5000, 1400, 200).Concat(level).Concat(Line(1400, 0, 150))));
    }

    [Fact]
    public void A_take_off_and_circuit_or_a_touch_and_go_is_not_a_go_around()
    {
        // a circuit: on the ground, up to 1,000 feet, level, down to land
        var circuit = Line(0, 0, 30).Concat(Line(10, 1000, 60)).Concat(Line(1000, 1000, 120)).Concat(Line(1000, 0, 90));
        Assert.Equal(0, GoArounds(circuit));
        // a touch-and-go, then a circuit to 1,500 feet: the wheels touched, so it was a landing, not a go-around
        var touchAndGo = Line(4000, 0, 240).Concat(Line(0, 0, 10)).Concat(Line(10, 1500, 90)).Concat(Line(1500, 1500, 90)).Concat(Line(1500, 0, 120));
        Assert.Equal(0, GoArounds(touchAndGo));
    }

    [Fact]
    public void A_recording_that_starts_in_a_climb_near_the_airport_counts_nothing()
    {
        // FSA Companion restarted just after take-off: the climb from 300 feet is the departure, not a go-around
        Assert.Equal(0, GoArounds(Line(300, 4000, 150).Concat(Line(4000, 0, 300))));
    }

    [Fact]
    public void A_low_pass_far_from_the_airport_is_not_a_go_around()
    {
        // 600 seconds at 70 metres a second: the dip to 1,000 feet is over 20 miles from the touchdown
        var h = Line(5000, 1000, 100).Concat(Line(1000, 4000, 100)).Concat(Line(4000, 4000, 100)).Concat(Line(4000, 0, 300));
        Assert.Equal(0, GoArounds(h, mps: 70));
        // the same heights flown close in are one
        Assert.Equal(1, GoArounds(h, mps: 20));
    }

    // ---------------- the light ----------------

    [Fact]
    public void The_sun_is_high_at_noon_and_well_down_at_midnight()
    {
        // Copenhagen, 21 June (day 172): about 58 degrees up at local noon (11:10 UTC), a few degrees below at 23:10 UTC
        Assert.Equal(57.8, LandingConditions.SunElevationDeg(172, 11 * 3600 + 600, 55.6, 12.6), 0);
        Assert.InRange(LandingConditions.SunElevationDeg(172, 23 * 3600 + 600, 55.6, 12.6), -12, -9);
        // the equator at the March equinox (day 80): overhead at noon on the Greenwich meridian, straight below at midnight
        Assert.InRange(LandingConditions.SunElevationDeg(80, 12 * 3600, 0, 0), 86, 90);
        Assert.InRange(LandingConditions.SunElevationDeg(80, 0, 0, 0), -90, -86);
        // noon in Sydney (151 E) is about 02:00 UTC; midnight UTC in December is mid-morning there
        Assert.True(LandingConditions.SunElevationDeg(355, 2 * 3600, -33.9, 151.2) > 70);
        Assert.True(LandingConditions.SunElevationDeg(355, 14 * 3600, -33.9, 151.2) < -20);
    }

    [Fact]
    public void Night_is_the_sun_more_than_six_degrees_down_and_unknown_without_it()
    {
        var x = Recording(Normal())[0];
        Assert.Null(LandingConditions.IsNight(x));
        Assert.True(LandingConditions.IsNight(x with { SunDeg = -7 }));
        Assert.False(LandingConditions.IsNight(x with { SunDeg = -3 }));   // twilight
        Assert.False(LandingConditions.IsNight(x with { SunDeg = 30 }));
        Assert.True(Debrief(Recording(Normal(), sun: -20)).Landing!.Night);
    }

    // ---------------- the recording file ----------------

    [Fact]
    public void A_sample_keeps_its_wind_and_sun_through_the_file_and_an_old_line_still_loads()
    {
        var x = new FlightSample(T0, 55.123456, 12.5, 1200, 1100, 140.5, 150.2, -700, 2.5, 91.2, 100, true, false, 1.02, 2.5, 1, 243, 17.6, -8.4);
        var back = FlightSample.FromCsv(x.ToCsv())!;
        Assert.Equal(243, back.WindDirDeg);
        Assert.Equal(17.6, back.WindKts);
        Assert.Equal(-8.4, back.SunDeg);
        // a sample with nothing known writes empty fields and reads them back as unknown
        var bare = FlightSample.FromCsv((x with { WindDirDeg = null, WindKts = null, SunDeg = null }).ToCsv())!;
        Assert.Null(bare.WindDirDeg);
        Assert.Null(bare.WindKts);
        Assert.Null(bare.SunDeg);
        // a line from before the three were kept: 16 fields
        string old = string.Join(",", x.ToCsv().Split(',').Take(16));
        var o = FlightSample.FromCsv(old)!;
        Assert.Equal(1200, o.AltFt);
        Assert.Null(o.WindKts);
        Assert.Null(o.SunDeg);
        // any other length is a damaged line
        Assert.Null(FlightSample.FromCsv(old + ",1"));
        Assert.Null(FlightSample.FromCsv(x.ToCsv() + "," + old));
    }

    // ---------------- the record ----------------

    [Fact]
    public void A_stronger_crosswind_is_a_new_record_and_a_weaker_one_is_not()
    {
        var (r1, n1) = FsaLandingRecord.Add(new FsaLandingRecord(), new LandingFacts(T0, 11.6, false, 0), "Kastrup (EKCH)");
        Assert.Equal(new[] { "Your first crosswind landing on record: 12 knots, at Kastrup (EKCH)." }, n1);
        var (r2, n2) = FsaLandingRecord.Add(r1, new LandingFacts(T0.AddDays(1), 9, false, 0), "Heathrow (EGLL)");
        Assert.Empty(n2);
        Assert.Equal(12, r2.StrongestCrosswindKts);
        var (r3, n3) = FsaLandingRecord.Add(r2, new LandingFacts(T0.AddDays(2), 17.2, false, 0), "Keflavik (BIKF)");
        Assert.Equal(new[] { "Your strongest crosswind landing yet: 17 knots, at Keflavik (BIKF)." }, n3);
        Assert.Equal(3, r3.WindLandings);
        Assert.Contains("Strongest crosswind landed: 17 knots, at Keflavik (BIKF) on 7 December 2026", r3.CareerLines());
        Assert.Contains("Night landings: 0 of 3 landings recorded", r3.CareerLines());
        // the same 17 knots again is not a new record
        Assert.Empty(FsaLandingRecord.Add(r3, new LandingFacts(T0.AddDays(3), 17.4, false, 0), "Kastrup (EKCH)").news);
    }

    [Fact]
    public void A_light_crosswind_is_no_record_and_one_landing_is_counted_once()
    {
        var (r, news) = FsaLandingRecord.Add(new FsaLandingRecord(), new LandingFacts(T0, 3.2, null, 0), "Kastrup (EKCH)");
        Assert.Empty(news);
        Assert.Equal(0, r.StrongestCrosswindKts);
        Assert.Equal(new[] { "Strongest crosswind landed: none of 5 knots or more yet" }, r.CareerLines());
        // the debrief opened again for the same landing
        var (again, _) = FsaLandingRecord.Add(r, new LandingFacts(T0, 3.2, null, 0), "Kastrup (EKCH)");
        Assert.Same(r, again);
        // a landing the recording knew nothing about is not counted
        var (same, _) = FsaLandingRecord.Add(r, new LandingFacts(T0.AddHours(3), null, null, 0), "Kastrup (EKCH)");
        Assert.Same(r, same);
    }

    [Fact]
    public void Night_landings_are_counted_and_the_first_and_tenth_are_told()
    {
        var r = new FsaLandingRecord();
        var told = new List<string>();
        for (int i = 0; i < 12; i++)
        {
            (r, var news) = FsaLandingRecord.Add(r, new LandingFacts(T0.AddDays(i), null, i != 5, 0), "Kastrup (EKCH)");
            told.AddRange(news);
        }
        Assert.Equal(11, r.NightLandings);
        Assert.Equal(12, r.LightLandings);
        Assert.Equal(new[] { "Your first night landing on record.", "That is 10 night landings." }, told);
        Assert.Equal(new[] { "Night landings: 11 of 12 landings recorded" }, r.CareerLines());
    }

    [Fact]
    public void The_record_survives_the_file_and_an_unreadable_file_is_an_empty_record()
    {
        string dir = Path.Combine(Path.GetTempPath(), "fsa-landing-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "landing-record.json");
            Assert.StartsWith("Landing conditions: none recorded yet.", FsaLandingRecord.Load(path).CareerLines()[0]);
            var (r, _) = FsaLandingRecord.Add(new FsaLandingRecord(), new LandingFacts(T0, 14, true, 1), "Kastrup (EKCH)");
            FsaLandingRecord.Save(path, r);
            Assert.Equal(r, FsaLandingRecord.Load(path));
            File.WriteAllText(path, "{ not json");
            Assert.Equal(new FsaLandingRecord(), FsaLandingRecord.Load(path));
        }
        finally { Directory.Delete(dir, true); }
    }
}
