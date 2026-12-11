using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>Manual: FSA_LIVE=1 makes ONE Open-Meteo winds-aloft request (13 points) for Heathrow to New York Kennedy at
/// flight level 360 leaving in two hours, and ONE surface request for Kennedy, and prints the briefing lines. No FS
/// Airlines API calls.</summary>
public class RouteWindsLiveProbe(ITestOutputHelper output)
{
    [Fact]
    public async Task Print_the_winds_from_Heathrow_to_Kennedy()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1") return;
        const double lat1 = 51.47, lon1 = -0.46, lat2 = 40.64, lon2 = -73.78;
        double total = FsaFuelCheck.Nm(lat1, lon1, lat2, lon2);
        var cruise = FsaCruiseGuess.For("B77W", total, FsaRouteWinds.Bearing(lat1, lon1, lat2, lon2)) with { CruiseFt = 36000 };
        var samples = FsaRouteWinds.GreatCircle(lat1, lon1, lat2, lon2);
        var off = DateTime.UtcNow.AddHours(2);
        var winds = await OpenMeteoWinds.AloftAsync(FsaRouteWinds.TimedPoints(samples, off, cruise.TasKts, cruise.ClimbDescentMinutes / 2.0), cruise.CruiseFt);
        Assert.NotNull(winds);
        foreach (var w in winds!)
            output.WriteLine($"{FsaRouteWinds.Place(w.Lat, w.Lon)} at {w.WhenUtc:HH:mm}: {w.DirFromTrue:000} at {w.Kts:0} knots, {w.TempC:0} C");
        double tas = FsaRouteWinds.TasKts(cruise.Mach, winds.Average(w => w.TempC));
        var estimate = FsaRouteWinds.Estimate(FsaRouteWinds.WithWinds(samples, winds, total), tas, total);
        Assert.NotNull(estimate);
        output.WriteLine($"{total:0} nautical miles, true airspeed {tas:0} knots");
        foreach (var line in FsaRouteWinds.BriefingLines(estimate!, cruise.CruiseFt, cruise.ClimbDescentMinutes)) output.WriteLine(line);
        output.WriteLine($"Kennedy at landing: {await OpenMeteoWinds.SurfaceAsync(lat2, lon2, off.AddMinutes(estimate!.CruiseMinutes + cruise.ClimbDescentMinutes))}");
        output.WriteLine(OpenMeteoWinds.Attribution);
    }
}
