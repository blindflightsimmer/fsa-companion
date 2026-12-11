using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>
/// Manual: FSA_LIVE=1 reads VATSIM's events calendar, controller bookings, live feed and map data, and prints what the
/// briefing room would say for EGLL to KJFK and EDDF to EHAM, each leaving in an hour (a great-circle route at 450
/// knots). No FS Airlines calls. Skipped otherwise, and in CI.
/// </summary>
public class VatsimBriefingLiveProbe(ITestOutputHelper output)
{
    [Fact]
    public async Task Print_the_VATSIM_briefing_for_two_flights()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1") return;
        var vatsim = new VatsimActivity();
        var map = await vatsim.MapDataAsync();
        (double lat, double lon)? Where(string icao) => map != null && map.Airports.TryGetValue(icao, out var p) ? p : null;
        vatsim.AirportAt = Where;
        vatsim.IsAirport = icao => map?.Airports.ContainsKey(icao) == true;
        var events = await vatsim.EventsAsync();
        var bookings = await VatsimBookings.GetAsync();
        var feed = await vatsim.FeedAsync();
        output.WriteLine($"Events: {events?.Count.ToString() ?? "unreachable"}; bookings: {bookings?.Count.ToString() ?? "unreachable"}; " +
                         $"feed: {(feed is { } f ? VatsimArrivalForecast.FeedTime(f)?.ToString("u") ?? "no timestamp" : "unreachable")}; map: {(map == null ? "none" : $"{map.FirBoundaries.Count} outlines")}");
        if (events != null)
        {
            output.WriteLine("\nEvent sizes, the next 7 days:");
            foreach (var e in VatsimEvents.Filter(events, DateTime.UtcNow, VatsimEventWhen.Next7Days))
                output.WriteLine($"  {VatsimEventImpact.SizeOf(e, bookings == null ? 0 : VatsimEventImpact.EventBookings(e, bookings, vatsim.IsAirport)),-8} " +
                                 $"{(VatsimEventImpact.MentionsSlots(e) ? "slots" : "     ")} {e.StartUtc:MM-dd HH:mm} {e.Name} [{string.Join(" ", VatsimEvents.AirportsOf(e).Take(6))}]");
        }

        foreach (var (dep, arr) in new[] { ("EGLL", "KJFK"), ("EDDF", "EHAM") })
        {
            output.WriteLine($"\n=== {dep} to {arr}, leaving in an hour ===");
            if (Where(dep) is not { } from || Where(arr) is not { } to) { output.WriteLine("No position for an airport."); continue; }
            DateTime depUtc = DateTime.UtcNow.AddHours(1);
            double nm = FsaLiveFlights.DistanceNm(from.lat, from.lon, to.lat, to.lon);
            DateTime arrUtc = depUtc.AddMinutes(20 + nm / 450 * 60);
            var route = Enumerable.Range(0, 41).Select(i =>
            {
                var p = Along(from, to, i / 40.0);
                return (p.lat, p.lon, depUtc.AddMinutes(10 + (arrUtc - depUtc).TotalMinutes * i / 40.0 * 0.9));
            }).ToList();
            output.WriteLine($"{nm:N0} nautical miles; leave {depUtc:HH:mm}, land {arrUtc:HH:mm} UTC");

            if (events != null)
            {
                var hits = VatsimEventImpact.Affecting(events, dep, arr, null, depUtc, arrUtc, route, Where,
                    eventBookings: bookings == null ? null : e => VatsimEventImpact.EventBookings(e, bookings, vatsim.IsAirport));
                if (hits.Count == 0) output.WriteLine("No event affects this flight.");
                foreach (var h in hits) output.WriteLine($"[{h.Where}, {h.Size}] {h.Words}");
                foreach (string note in VatsimEventImpact.ExamNotes(events, dep, arr, depUtc, arrUtc)) output.WriteLine(note);
            }
            if (bookings != null)
            {
                output.WriteLine(VatsimBookings.Words(VatsimBookings.ForAirport(bookings, dep, depUtc.AddMinutes(-30), depUtc.AddMinutes(30), vatsim.IsAirport), "your departure"));
                output.WriteLine(VatsimBookings.Words(VatsimBookings.ForAirport(bookings, arr, arrUtc.AddMinutes(-30), arrUtc.AddMinutes(30), vatsim.IsAirport)));
            }
            if (feed is { } root)
            {
                if (VatsimArrivalForecast.Forecast(root, arr, arrUtc, Where) is { } o)
                {
                    output.WriteLine($"[{o.Level}, at landing {o.AtLanding?.ToString() ?? "not counted"}, next hour {o.NextHour}] {o.Words}");
                    output.WriteLine(o.NowWords);
                }
                if (VatsimArrivalForecast.DepartureQueue(root, dep, Where) is { } queue) output.WriteLine(VatsimArrivalForecast.QueueWords(queue));
            }
            var atc = VatsimRouteAtc.Along(route, map, feed, bookings);
            output.WriteLine($"Regions crossed: {string.Join(", ", atc.Regions)}");
            foreach (string line in atc.Lines) output.WriteLine(line);
        }
    }

    /// <summary>A point a fraction of the way along the great circle between two places.</summary>
    private static (double lat, double lon) Along((double lat, double lon) a, (double lat, double lon) b, double fraction)
    {
        const double Rad = Math.PI / 180;
        double la1 = a.lat * Rad, lo1 = a.lon * Rad, la2 = b.lat * Rad, lo2 = b.lon * Rad;
        double d = 2 * Math.Asin(Math.Sqrt(Math.Pow(Math.Sin((la2 - la1) / 2), 2) + Math.Cos(la1) * Math.Cos(la2) * Math.Pow(Math.Sin((lo2 - lo1) / 2), 2)));
        if (d < 1e-9) return a;
        double p = Math.Sin((1 - fraction) * d) / Math.Sin(d), q = Math.Sin(fraction * d) / Math.Sin(d);
        double x = p * Math.Cos(la1) * Math.Cos(lo1) + q * Math.Cos(la2) * Math.Cos(lo2);
        double y = p * Math.Cos(la1) * Math.Sin(lo1) + q * Math.Cos(la2) * Math.Sin(lo2);
        double z = p * Math.Sin(la1) + q * Math.Sin(la2);
        return (Math.Atan2(z, Math.Sqrt(x * x + y * y)) / Rad, Math.Atan2(y, x) / Rad);
    }
}
