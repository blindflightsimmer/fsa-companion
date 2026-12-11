using FsaCompanion.NavData;
using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>The whole briefing room against the live public services and the real navigation database, printed.
/// Runs only with FSA_LIVE=1. FSA_BRIEF="EGLL-EKCH-A320-30;EGLL-KJFK-B77W-60" replaces the flights
/// (departure, arrival, type, minutes from now).</summary>
public class BriefingRoomLiveProbe
{
    private readonly ITestOutputHelper _out;
    public BriefingRoomLiveProbe(ITestOutputHelper output) => _out = output;

    [Fact]
    public async Task The_briefing_room_for_real_flights()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1") return;
        var db = NavDatabase.Find(null);
        Assert.NotNull(db);
        var vatsim = new VatsimActivity
        {
            AirportAt = icao => db!.GetAirport(icao) is { } a ? (a.Latitude, a.Longitude) : null,
            IsAirport = icao => db!.GetAirport(icao) != null,
        };
        var gatherer = new FsaBriefingGatherer(() => db, vatsim, () => null);
        string flights = Environment.GetEnvironmentVariable("FSA_BRIEF") ?? "EGLL-EKCH-A320-30;EGLL-KJFK-B77W-60;EDDF-EHAM-A320-30;YSSY-NZAA-B738-240";
        foreach (string f in flights.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = f.Split('-');
            var booked = new FsaBookedFlight("BVI123", p[0], p[1], 150, 150, 0, 0, 2000, 1, null,
                new FsaAircraft(1, p[2], "G-TEST", p[2], p[0], 100, 1, 5000, 0, null));
            var started = DateTime.UtcNow;
            var view = await gatherer.BriefingRoomAsync(booked, BriefingLeaving.At(int.Parse(p[3]), DateTime.UtcNow), fresh: false, onVatsim: Environment.GetEnvironmentVariable("FSA_NO_VATSIM") != "1");
            _out.WriteLine($"=== {f} ({(DateTime.UtcNow - started).TotalSeconds:0.0} s)");
            foreach (string line in view.Lines()) _out.WriteLine(line);
            _out.WriteLine($"[extra {view.ExtraFuelMinutes} min, taxi {view.ExtraTaxiMinutes} min, alternate {view.Alternate}, kg/min {view.HoldingKgPerMinute}, remark {view.Remark}]");
            Assert.NotEmpty(view.Verdict);
        }
    }

    [Fact]
    public async Task The_no_ILS_note_for_real_airports()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1") return;
        var db = NavDatabase.Find(null);
        Assert.NotNull(db);
        var gatherer = new FsaBriefingGatherer(() => db, new VatsimActivity(), () => null);
        foreach (string pair in (Environment.GetEnvironmentVariable("FSA_ILS") ?? "LGAV-LGKR;KJFK-KBOS;KBOS-KLGA;EGLL-EGLC;EDDM-LOWI;EGLL-EKCH").Split(';'))
        {
            var p = pair.Split('-');
            _out.WriteLine($"{pair}: {await gatherer.NoIlsNoteAsync(p[0], p[1], "A320", onVatsim: false) ?? "(no note)"}");
        }
    }
}
