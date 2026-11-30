using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>In flight the client's window is pictured only with a reason, plus one look every five minutes.</summary>
public class CapturePolicyTests
{
    private static readonly DateTime T0 = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Outside_a_flight_every_capture_is_allowed()
    {
        var p = new FsaCapturePolicy();
        p.Captured(T0);
        p.Captured(T0.AddSeconds(2));
        Assert.True(p.Allowed(T0.AddSeconds(3), flightActive: false));
    }

    [Fact]
    public void In_flight_a_capture_needs_a_reason_or_the_five_minute_look()
    {
        var p = new FsaCapturePolicy();
        Assert.True(p.Allowed(T0, flightActive: true));          // the first look at a page never read
        p.Captured(T0);
        Assert.False(p.Allowed(T0.AddSeconds(15), true));
        Assert.False(p.Allowed(T0.AddMinutes(4), true));
        Assert.True(p.Allowed(T0.AddMinutes(5), true));          // the safety net
        p.Captured(T0.AddMinutes(5));
        Assert.False(p.Allowed(T0.AddMinutes(5.5), true));
        p.Want(T0.AddMinutes(6));                                // a penalty in the log
        Assert.True(p.Allowed(T0.AddMinutes(6), true));
    }

    [Fact]
    public void A_capture_taken_before_the_client_has_repainted_leaves_the_reason_open()
    {
        var p = new FsaCapturePolicy();
        p.Captured(T0);
        p.Want(T0.AddSeconds(60));
        p.Captured(T0.AddSeconds(60.3));                         // may still show the old page
        Assert.True(p.Due(T0.AddSeconds(61)));
        p.Captured(T0.AddSeconds(61.6));
        Assert.False(p.Due(T0.AddSeconds(63)));
        // one more look ten seconds after the reason, for a page filled in late
        Assert.True(p.Due(T0.AddSeconds(70)));
        p.Captured(T0.AddSeconds(70.5));
        Assert.False(p.Due(T0.AddSeconds(80)));
    }

    [Theory]
    [InlineData("2026-11-29 - 17:41:35 Debug: [CBlackbox] Event logged: Landing Lights on", false)]
    [InlineData("2026-11-29 - 17:41:35 Debug: [CBlackbox] Event logged: Flaps 50%", false)]
    [InlineData("2026-11-29 - 17:41:35 Debug: [CBlackbox] Event logged: Gear down", false)]
    [InlineData("2026-11-29 - 17:41:35 Debug: [CBlackbox] Event logged: Altitude above 500ft", false)]
    [InlineData("2026-11-29 - 17:41:35 Debug: [CBlackbox] Event logged: Penalty - Hard landing", true)]
    [InlineData("2026-11-29 - 17:41:35 Debug: [CBlackbox] Event logged: Engine Failure", true)]
    [InlineData("2026-11-29 - 17:41:35 Debug: [CBlackbox] Event logged: Restored Flight", true)]
    [InlineData("2026-11-29 - 17:42:28 Debug: [CCheatDetector] nFuelDiff = -5, nMinFuel = 3178", false)]
    public void Log_lines_that_change_the_page_are_reasons(string line, bool reason) =>
        Assert.Equal(reason, FsaCapturePolicy.IsReason(FsaLogParser.Parse(line), line, "Cruise"));

    [Fact]
    public void The_phase_the_client_repeats_every_minute_is_a_reason_only_when_it_changes()
    {
        const string line = "2026-11-29 - 17:32:25 Debug: [CReport] Upload Tracker Data! (Descent)";
        var e = FsaLogParser.Parse(line);
        Assert.True(FsaCapturePolicy.IsReason(e, line, "Cruise"));
        Assert.False(FsaCapturePolicy.IsReason(e, line, e.Text));
    }
}

public class TransferQuoteNumberTests
{
    [Theory]
    [InlineData("2217 nm", 2217)]
    [InlineData("2.217 nm", 2217)]      // the website writes thousands with a dot in places
    [InlineData("12,340 nm", 12340)]
    [InlineData("85 nm", 85)]
    [InlineData("", 0)]
    public void A_distance_is_read_whole(string text, int nm) => Assert.Equal(nm, FsaAircraftTransferParser.WholeNumber(text));
}
