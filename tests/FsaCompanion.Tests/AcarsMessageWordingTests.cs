using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>ACARS messages that said nothing, said it twice, or read wrongly through a screen reader.</summary>
public class AcarsMessageWordingTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 14, 0, 0, DateTimeKind.Utc);

    private static FsaNotam N(string text, string subject = "", string status = "", string q = "", string icao = "EKCH") =>
        new(icao, Guid.NewGuid().ToString("N"), q, subject, status, text, null, null, false, "", false);

    [Fact]
    public void A_sayintentions_atis_is_read_once_and_an_update_is_not_announced_inside_the_message()
    {
        var atis = new FsaAtis("SayIntentions", "EIDW", "Y", "", "DUBLIN ARPT, INFO YANKEE. WIND 210 AT 12.", "departure");
        var m = FsaAcars.Atis("dep-atis", "Departure", "Dublin", atis, updated: true, Now);
        Assert.Equal("Departure ATIS updated, information Yankee", m.Title);
        Assert.Equal(2, m.Lines.Count);
        Assert.DoesNotContain(m.Lines, l => l.StartsWith("As broadcast", StringComparison.Ordinal));
        Assert.DoesNotContain(m.Lines, l => l.Contains("replaced"));
    }

    [Fact]
    public void A_vatsim_atis_whose_words_read_the_same_as_the_broadcast_is_read_once()
    {
        var plain = new FsaAtis("VATSIM", "EGLL", "A", "121.935", "Heathrow information Alfa", "");
        Assert.DoesNotContain(FsaAcars.Atis("arr-atis", "Arrival", "Heathrow", plain, false, Now).Lines, l => l.StartsWith("As broadcast", StringComparison.Ordinal));
        var coded = new FsaAtis("VATSIM", "EGLL", "A", "121.935", "RWY 27L IN USE. QNH 1014.", "");
        Assert.Contains(FsaAcars.Atis("arr-atis", "Arrival", "Heathrow", coded, false, Now).Lines, l => l.StartsWith("As broadcast", StringComparison.Ordinal));
        Assert.True(FsaAcars.SameWords("Runway 27L, in use.", "RUNWAY 27L IN USE"));
        Assert.False(FsaAcars.SameWords("Runway 27L in use.", "RWY 27L IN USE"));
    }

    [Fact]
    public void Notams_that_say_nothing_matters_anywhere_are_no_message_at_all()
    {
        var parking = new List<FsaNotam> { N("ACFT STAND 12 CLSD FOR MAINT.", "Stand", "Closed", "QMNLC") };
        var only = new[] { ("EKCH", "Copenhagen", (string?)"22R", NotamUse.Departure) };
        var m = FsaAcars.Notams("dep-notam", "Departure NOTAMs", parking, only, Now, Now.AddHours(2), Now);
        if (m != null) Assert.True(m.Lines.Count > 1);   // the stand notice may count; if it does not, there is no message
        var obstacles = new List<FsaNotam> { N("OBST CRANE ERECTED 2NM N OF ARP.", "Obstacle", "Erected", "QOBCE") };
        Assert.Null(FsaAcars.Notams("dep-notam", "Departure NOTAMs", obstacles, only, Now, Now.AddHours(2), Now));
    }

    [Fact]
    public void A_us_visibility_of_a_mile_and_a_half_is_not_read_as_half_a_mile()
    {
        var l = FsaMetarWords.Metar("KJFK 011351Z 22010KT 1 1/2SM BR OVC005 08/07 A2992");
        Assert.Contains("Visibility 1.5 statute miles", l);
        Assert.DoesNotContain("Visibility 0.5 statute miles", l);
        Assert.Contains("Visibility 0.5 statute miles", FsaMetarWords.Metar("KJFK 011351Z 22010KT 1/2SM FG OVC002 08/07 A2992"));
    }

    [Fact]
    public void A_forecast_ending_at_hour_24_ends_at_the_end_of_that_day()
    {
        string all = string.Join(" ", FsaMetarWords.Taf("TAF EGLL 120500Z 1206/1224 24010KT 9999 SCT030"));
        Assert.Contains("to the 12th at 24:00 UTC", all);
        Assert.DoesNotContain("12th at 00:00", all);
    }

    [Fact]
    public void Landing_fuel_close_to_the_plan_is_on_plan()
    {
        var plan = new FsaOfpSummary("", 37000, "", "", 700, 100, 0, "", "", new(), 700, 11985, 1689, 3214, 1326, 0, 23682, 5306, 24382);
        var l = FsaAcars.FuelReport(null, null, 5310, null, plan);
        Assert.Equal("Landing fuel: 5,310 kg, plan 5,306 kg: on plan.", l[0]);
    }

    [Fact]
    public void The_hold_promises_the_five_minute_call_only_when_it_can_come()
    {
        var known = FsaHoldFuelSums.Work(6000, 600, 30, 220, 1400, 1100, 2400)!;
        Assert.Contains(FsaHoldFuelSums.Lines(known, "Dublin", "Shannon", 5, 30, Now), l => l.Contains("when you are 5 minutes from it"));
        // the burn not known: no minutes, so no 5-minute call; only the call at the minimum is promised
        var unknown = FsaHoldFuelSums.Work(6000, 600, 30, 220, 1400, 1100, null)!;
        var lines = FsaHoldFuelSums.Lines(unknown, "Dublin", "Shannon", 5, 30, Now);
        Assert.DoesNotContain(lines, l => l.Contains("5 minutes from it"));
        Assert.Contains(lines, l => l.EndsWith("FSA Companion tells you when you reach it.", StringComparison.Ordinal));
    }

    private static FsaSigmet S(string hazard, string region, DateTime from, DateTime until, string key = "k") =>
        new(key, hazard, "EMBD", region, 0, 40000, from, until, new(), true, "");

    [Fact]
    public void A_reissued_sigmet_for_the_same_storm_is_not_a_new_warning()
    {
        var first = S("TS", "Shanwick", Now, Now.AddHours(4), "EGGX/1");
        var warned = new List<string> { FsaSigmets.Warned(first) };
        Assert.True(FsaSigmets.IsReissue(S("TS", "Shanwick", Now.AddHours(3.8), Now.AddHours(8), "EGGX/2"), warned));
        Assert.False(FsaSigmets.IsReissue(S("TURB", "Shanwick", Now.AddHours(3.8), Now.AddHours(8)), warned));
        Assert.False(FsaSigmets.IsReissue(S("TS", "Gander", Now.AddHours(3.8), Now.AddHours(8)), warned));
        // long after the first one ended: a new storm
        Assert.False(FsaSigmets.IsReissue(S("TS", "Shanwick", Now.AddHours(6), Now.AddHours(10)), warned));
    }

    [Fact]
    public void The_atis_memory_is_kept_per_airport()
    {
        Assert.Equal("arrival:LFPG", FsaAcarsLog.AtisKey("arrival", " lfpg "));
        Assert.NotEqual(FsaAcarsLog.AtisKey("arrival", "EGLL"), FsaAcarsLog.AtisKey("arrival", "EGKK"));
    }

    [Fact]
    public void Aftn_is_not_read_as_afternoon()
    {
        Assert.DoesNotContain("afternoon", FsaNotams.Words("NOTAM SENT VIA AFTN"), StringComparison.OrdinalIgnoreCase);
    }
}
