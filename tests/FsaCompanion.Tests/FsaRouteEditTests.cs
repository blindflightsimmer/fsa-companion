using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>The Edit Route form, read 2026-11-29 from the live crew centre (BVI3479 KBOS-CYHZ, route id 27126182),
/// trimmed to a few aircraft and fleets. The post replaces the whole route, so everything but "route" must go back
/// exactly as a browser would send it.</summary>
public class FsaRouteEditTests
{
    private static string Html() => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "route_edit_form.html"));

    private static FsaRoute Bvi3479 => new(27126182, "BVI3479", "KBOS", "US", "CYHZ", "CA", 1500, 1610, 16, "1234567", 97, 0, 0, "");

    [Fact]
    public void Reads_the_form_as_a_browser_would_submit_it()
    {
        var form = FsaRouteEditParser.Parse(Html())!;
        Assert.NotNull(form);
        Assert.Equal("BVI3479", form.Value("number"));
        Assert.Equal("KBOS", form.Value("dep"));
        Assert.Equal("CYHZ", form.Value("arr"));
        Assert.Equal("1500", form.Value("deptime"));
        Assert.Equal("1610", form.Value("arrtime"));
        Assert.Equal("", form.Value("route"));
        Assert.Equal("97", form.Value("price"));
        Assert.Equal("16", form.Value("simrate"));
        Assert.Equal("Edit", form.Value("valider"));
        // all seven days are ticked
        Assert.Equal(new[] { "1", "2", "3", "4", "5", "6", "7" },
            form.Fields.Where(f => f.Key.StartsWith("days_")).Select(f => f.Value).ToArray());
        // "All aircraft" and "All fleets" are ticked; the per-type boxes are disabled and the per-fleet ones unticked,
        // so neither is sent
        Assert.Equal(new[] { "-1" }, form.Fields.Where(f => f.Key == "aircraft[]").Select(f => f.Value).ToArray());
        Assert.Equal(new[] { "-1" }, form.Fields.Where(f => f.Key == "fleets[]").Select(f => f.Value).ToArray());
        // the limit boxes are ticked, their disabled number boxes are not sent
        Assert.Contains(form.Fields, f => f.Key == "limit_pax_ch");
        Assert.DoesNotContain(form.Fields, f => f.Key == "limit_pax");
        Assert.DoesNotContain(form.Fields, f => f.Key == "limit_cargo");
        Assert.True(form.IsRoute(Bvi3479));
        Assert.True(form.SafeToResend);
    }

    [Fact]
    public void Only_the_route_and_times_change()
    {
        var form = FsaRouteEditParser.Parse(Html())!;
        var edit = FsaPlanEdit.FromPlan("  ssoxs7  bonvy  dct   ", 905, 1020);
        var sent = form.With(edit);
        Assert.Equal(form.Fields.Count, sent.Count);
        for (int i = 0; i < sent.Count; i++)
        {
            Assert.Equal(form.Fields[i].Key, sent[i].Key);
            string expected = sent[i].Key switch
            {
                "route" => "SSOXS7 BONVY DCT",
                "deptime" => "0905",
                "arrtime" => "1020",
                _ => form.Fields[i].Value,
            };
            Assert.Equal(expected, sent[i].Value);
        }
        Assert.False(form.Holds(edit));
    }

    [Fact]
    public void A_plan_without_a_route_or_times_keeps_the_schedules()
    {
        var form = FsaRouteEditParser.Parse(Html())!;
        var noRoute = FsaPlanEdit.FromPlan("", 905, 1020);
        Assert.Null(noRoute.Route);
        Assert.Equal("times", noRoute.What);
        Assert.Equal("", form.With(noRoute).First(f => f.Key == "route").Value);
        var noTimes = FsaPlanEdit.FromPlan("SSOXS7 BONVY", -1, -1);
        Assert.Equal("route", noTimes.What);
        Assert.Equal("1500", form.With(noTimes).First(f => f.Key == "deptime").Value);
        Assert.True(FsaPlanEdit.FromPlan("", -1, 2460).IsEmpty);   // no route, and 24:60 is no time
        Assert.Equal("route and times", FsaPlanEdit.FromPlan("SSOXS7", 905, 1020).What);
    }

    [Fact]
    public void The_schedules_own_values_need_no_edit()
    {
        var form = FsaRouteEditParser.Parse(Html())!;
        Assert.True(form.Holds(new FsaPlanEdit("", 1500, 1610)));
        Assert.True(form.Holds(new FsaPlanEdit(null, 1500, null)));
        Assert.False(form.Holds(new FsaPlanEdit(null, 1501, null)));
    }

    [Fact]
    public void A_form_for_another_route_is_refused()
    {
        var form = FsaRouteEditParser.Parse(Html())!;
        Assert.False(form.IsRoute(Bvi3479 with { Arr = "CYUL" }));
        Assert.False(form.IsRoute(Bvi3479 with { Number = "BVI3480" }));
    }

    [Fact]
    public void A_page_without_the_edit_form_has_none()
    {
        Assert.Null(FsaRouteEditParser.Parse("<html><form method='get' action='index.php'><select name='fleet_id'><option>All</option></select><input type='submit' name='submit' value='select'></form></html>"));
    }

    [Fact]
    public void Non_ascii_text_is_not_resent()
    {
        var html = Html().Replace("name=\"remarks\" size=\"40\" maxlength=\"50\" value=\"\"", "name=\"remarks\" size=\"40\" maxlength=\"50\" value=\"Via Zürich\"");
        var form = FsaRouteEditParser.Parse(html)!;
        Assert.Equal("Via Zürich", form.Value("remarks"));
        Assert.False(form.SafeToResend);
    }

    [Theory]
    [InlineData("SSOXS7 BONVY", "ssoxs7  bonvy", true)]
    [InlineData("SSOXS7 BONVY", "SSOXS7 BONVY DCT", false)]
    [InlineData("", "  ", true)]
    public void Routes_compare_by_words_ignoring_case_and_spacing(string a, string b, bool same) =>
        Assert.Equal(same, FsaRouteEditParser.SameRoute(a, b));

    [Fact]
    public void A_chosen_option_written_without_a_space_is_read_as_chosen()
    {
        // the live flight-type list of a training route (BVI0123, 2026-11-29): value="1"selected, no space, and a
        // broken third option the website prints after it
        var html = Html().Replace("<option value=\"0\"selected>scheduled</option>", "<option value=\"0\">scheduled</option>")
                         .Replace("<option value=\"1\">training</option>", "<option value=\"1\"selected>training</option>");
        Assert.Contains("value=\"1\"selected>training", html);
        var form = FsaRouteEditParser.Parse(html)!;
        Assert.Equal("1", form.Value("flighttype"));
        // and a route-and-times update sends it back as training, not scheduled
        Assert.Equal("1", form.With(FsaPlanEdit.FromPlan("SSOXS7", 905, 1020)).First(f => f.Key == "flighttype").Value);
    }

    [Fact]
    public void The_scheduled_route_reads_its_own_flight_type()
    {
        Assert.Equal("0", FsaRouteEditParser.Parse(Html())!.Value("flighttype"));
        Assert.Equal("1", FsaRouteEditParser.Parse(Html())!.WithFields(new Dictionary<string, string> { ["flighttype"] = "1" }).First(f => f.Key == "flighttype").Value);
    }

    [Fact]
    public void A_flag_word_inside_a_value_is_not_the_flag()
    {
        string html = "<form><input type=\"text\" name=\"route\" value=\"\"><input type=\"text\" name=\"remarks\" value=\"Disabled pax\">" +
                      "<input type=\"checkbox\" name=\"x\" value=\"1\" title=\"checked daily\"><select name=\"t\"><option value=\"0\">a<option value=\"1\"selected>b</select>" +
                      "<textarea name=\"notes\">\nkeep</textarea><input type=\"submit\" name=\"valider\" value=\"Edit\"></form>";
        var form = FsaRouteEditParser.Parse(html)!;
        Assert.Equal("Disabled pax", form.Value("remarks"));       // sent back, not taken as disabled
        Assert.DoesNotContain(form.Fields, f => f.Key == "x");      // not ticked: "checked" was only in its title
        Assert.Equal("1", form.Value("t"));                        // value="1"selected still read as chosen
        Assert.Equal("keep", form.Value("notes"));                 // the newline after <textarea> is not part of it
    }

    [Fact]
    public void Times_go_together_or_not_at_all()
    {
        var e = FsaPlanEdit.FromPlan("SSOXS7", 905, -1);
        Assert.Null(e.DepTime);
        Assert.Null(e.ArrTime);
        Assert.Equal("route", e.What);
    }

    [Fact]
    public void Another_field_changing_is_found()
    {
        var before = FsaRouteEditParser.Parse(Html())!;
        var sent = before.With(FsaPlanEdit.FromPlan("SSOXS7", 905, 1020));
        var after = new FsaRouteEditForm(sent.Where(f => f.Key != "limit_pax_ch").ToList());
        Assert.Empty(new FsaRouteEditForm(sent).ChangedFields(new FsaRouteEditForm(sent)));
        var changed = before.ChangedFields(after, "route", "deptime", "arrtime");
        Assert.Single(changed);
        Assert.StartsWith("limit_pax_ch:", changed[0]);
    }

    [Fact]
    public void A_route_with_locked_airports_is_still_recognised_and_its_airports_are_not_sent()
    {
        // BVI0883's form, 2026-11-30: the airports shown but disabled
        string html = Html().Replace("name=\"dep\" size=\"7\" maxlength=\"7\" value=\"KBOS\" >", "name=\"dep\" size=\"7\" maxlength=\"7\" value=\"KBOS\"  disabled >")
                            .Replace("name=\"arr\" size=\"7\" maxlength=\"7\" value=\"CYHZ\" >", "name=\"arr\" size=\"7\" maxlength=\"7\" value=\"CYHZ\"  disabled >");
        var form = FsaRouteEditParser.Parse(html)!;
        Assert.True(form.IsRoute(Bvi3479));
        Assert.DoesNotContain(form.Fields, f => f.Key is "dep" or "arr");
        Assert.False(form.IsRoute(Bvi3479 with { Dep = "KJFK" }));
    }

    [Fact]
    public void A_set_limit_is_posted_even_when_the_markup_disables_its_box()
    {
        const string html = "<form method='post'><input type='text' name='route' value='DCT'>"
            + "<input type='checkbox' name='limit_pax_ch'><input type='text' name='limit_pax' value='180' disabled='true'>"
            + "<input type='checkbox' name='limit_cargo_ch' checked><input type='text' name='limit_cargo' value='' disabled='true'>"
            + "<input type='submit' name='valider' value='Edit'></form>";
        var form = FsaRouteEditParser.Parse(html)!;
        Assert.Equal("180", form.Value("limit_pax"));                  // the limit is kept, not cleared by the edit
        Assert.DoesNotContain(form.Fields, f => f.Key == "limit_cargo");   // no limit: the ticked box says so
    }
}
