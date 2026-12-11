using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaRealAtisTests
{
    private static readonly DateTime Now = new(2026, 12, 11, 21, 30, 0, DateTimeKind.Utc);

    [Fact]
    public void An_FAA_ATIS_gives_its_approach_and_departing_runways_and_nothing_from_the_notams()
    {
        var (l, d) = FsaRealAtis.Runways("JFK ATIS INFO K 2051Z. 33012G21KT 10SM FEW050 09/M01 A2968 (TWO NINER SIX EIGHT). APPROACH IN USE ILS RY 31R, VISUAL APCH RY 31L. DEPG RY 31L. NOTAMS, . TWY W TURNOFF CLSD. ILS RWY 4R OTS. READBACK ALL RWY ASSIGNMENTS.");
        Assert.Equal(new[] { "31R", "31L" }, l);
        Assert.Equal(new[] { "31L" }, d);
    }

    [Fact]
    public void Lists_and_landing_and_departing_together_are_read()
    {
        var (l, d) = FsaRealAtis.Runways("ARRIVALS EXPECT ILS RWY 22L APCH, RWY 22R. DEPG RWYS 22R, 31L. RWY 4L/22R CLSD.");
        Assert.Equal(new[] { "22L", "22R" }, l);
        Assert.Equal(new[] { "22R", "31L" }, d);
        (l, d) = FsaRealAtis.Runways("LNDG AND DEPG RWY 4 LEFT.");
        Assert.Equal(new[] { "4L" }, l);
        Assert.Equal(new[] { "4L" }, d);
    }

    [Fact]
    public void A_datalink_ATIS_without_full_stops_keeps_each_runway_to_its_own_side()
    {
        var (l, d) = FsaRealAtis.Runways("EGLL ARR ATIS G\n2120Z\r\nLANDING RWY 27R\r\nTRANSITION-LEVEL: FL\r\n70\r\nAUTO 31003KT 9999 NCD\r\nSTOPBARS IN H24 USE", "arrival");
        Assert.Equal(new[] { "27R" }, l);
        Assert.Empty(d);
        (l, d) = FsaRealAtis.Runways("EGLL DEP ATIS N\n1820Z\n\tDEPARTURE RWY 27L\n\tAUTO 34005KT", "departure");
        Assert.Empty(l);
        Assert.Equal(new[] { "27L" }, d);
    }

    [Fact]
    public void A_runway_plainly_in_use_serves_both_sides_and_a_closed_one_neither()
    {
        var (l, d) = FsaRealAtis.Runways("THIS IS COPENHAGEN INFORMATION B. RUNWAY 22L IN USE. RUNWAY 12 CLOSED. RWY 04R 5/5/5.");
        Assert.Equal(new[] { "22L" }, l);
        Assert.Equal(new[] { "22L" }, d);
        (l, d) = FsaRealAtis.Runways("LANDING RWY 09L CLSD DUE WIP. LANDING RWY 09R.");
        Assert.Equal(new[] { "9R" }, l);
    }

    [Fact]
    public void The_atis_info_answer_is_read_and_an_old_one_is_left_out()
    {
        string json = "[{\"airport\":\"KJFK\",\"type\":\"combined\",\"code\":\"K\",\"datis\":\"APPROACH IN USE ILS RY 31R. DEPG RY 31L.\",\"updatedAt\":\"2026-12-11T21:17:34.85844Z\"}]";
        var r = FsaRealAtis.ParseDatis(json, Now)!;
        Assert.Equal("K", r.Letter);
        Assert.Equal(new[] { "31R" }, r.Landing);
        Assert.Equal(new[] { "31L" }, r.Departing);
        Assert.Null(FsaRealAtis.ParseDatis(json, Now.AddMinutes(75)));
        Assert.Null(FsaRealAtis.ParseDatis("{\"error\":\"none\"}", Now));
    }

    [Fact]
    public void The_atis_guru_page_gives_each_fresh_card_and_skips_a_stale_one()
    {
        string html = "<h5 class=\"card-title\" data-toggle=\"tooltip\">\n Arrival ATIS\n </h5>\n <h6 class=\"card-subtitle mb-2 text-muted\" title=\"x\">2026-12-11 21:26 UTC</h6>\n <div class=\"atis\">EGLL ARR ATIS G&#xA;2120Z&#xD;&#xA;LANDING RWY 27R&#xD;&#xA;INFORMATION G</div>"
                    + "<h5 class=\"card-title\">\n Departure ATIS\n </h5>\n <h6 class=\"card-subtitle\" title=\"y\">2026-12-11 18:38 UTC</h6>\n <div class=\"atis\">EGLL DEP ATIS N&#xA;DEPARTURE RWY 27L</div>";
        var r = FsaRealAtis.ParseGuru(html, Now)!;
        Assert.Equal(new[] { "27R" }, r.Landing);
        Assert.Empty(r.Departing);   // the departure card is nearly three hours old
        Assert.Equal("G", r.Letter);
    }

    [Fact]
    public void United_States_airports_are_known_by_their_code()
    {
        Assert.True(FsaRealAtis.IsUs("KJFK"));
        Assert.True(FsaRealAtis.IsUs("PANC"));
        Assert.True(FsaRealAtis.IsUs("PHNL"));
        Assert.False(FsaRealAtis.IsUs("EGLL"));
        Assert.False(FsaRealAtis.IsUs("PGUM"));
    }

    [Fact]
    public void Atlantas_separate_ATIS_pair_gives_departing_and_landing_runways_to_the_right_sides()
    {
        var (l, d) = FsaRealAtis.Runways("ATL DEP INFO O 2052Z. 31009KT 10SM CLR 12/M04 A3013 (THREE ZERO ONE THREE). SIMUL DEPS, DEPG RWYS, 26L, 27R. XPECT RNAV OFF THE GROUND DEPTG RWY 26L, XPECT RNAV OFF THE GROUND DEPTG RWY 27R. RWY 27R DEPS TWY W OPERATIONS IN EFFECT. GROUND CONTROL WILL ASSIGN RUNWAY WITH TAXI INSTRUCTIONS. NOTAMS... TWY F CLSD.", "departure");
        Assert.Empty(l);
        Assert.Equal(new[] { "26L", "27R" }, d);
        (l, d) = FsaRealAtis.Runways("ATL ARR INFO B 2052Z. 31009KT 10SM CLR 12/M04 A3013. SIMULTANEOUS APCHS IN USE VIS 26R, VIS 27L, VIS 28. NOTAMS... RWY 28 PAPI OTS. DME PORTION OF ILS RWY 26R OTS.", "arrival");
        Assert.Equal(new[] { "26R", "27L", "28" }, l);
        Assert.Empty(d);
    }

    [Fact]
    public void A_visibility_figure_is_never_read_as_a_runway()
    {
        var (l, d) = FsaRealAtis.Runways("INFORMATION C. VIS 10 KM. ILS APPROACH RUNWAY 22L IN USE.");
        Assert.Equal(new[] { "22L" }, l);
        Assert.Empty(d);
    }
}
