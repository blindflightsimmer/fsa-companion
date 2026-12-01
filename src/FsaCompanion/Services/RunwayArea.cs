using FsaCompanion.NavData;

namespace FsaCompanion.Services;

/// <summary>
/// Pure: whether a position is on a runway's pavement, from the navigation database's runway ends (each end's
/// position, true heading, length and width in feet; one end alone covers the whole runway). <see cref="On"/> is
/// inside the pavement; <see cref="Clear"/> is more than <see cref="ClearMarginM"/> beyond every runway's edge and
/// ends, so an aircraft turning off along the edge is not called clear and back again from one sample to the next.
/// </summary>
public static class RunwayArea
{
    /// <summary>How far beyond a runway's edge counts as clear of it, metres.</summary>
    public const double ClearMarginM = 15;

    /// <summary>The width assumed when the database gives none (a typical airliner runway), metres.</summary>
    public const double DefaultWidthM = 45;

    private const double FeetToMetres = 0.3048, MetresPerDegree = 111_320;

    public static bool On(IEnumerable<Runway> runways, double lat, double lon) => runways.Any(r => Within(r, lat, lon, 0));

    public static bool Clear(IEnumerable<Runway> runways, double lat, double lon) => !runways.Any(r => Within(r, lat, lon, ClearMarginM));

    /// <summary>Inside the runway's rectangle grown by <paramref name="marginM"/> on every side.</summary>
    private static bool Within(Runway r, double lat, double lon, double marginM)
    {
        double lengthM = r.Length * FeetToMetres;
        if (lengthM <= 0 || (r.StartLat == 0 && r.StartLon == 0)) return false;
        double halfWidthM = (r.Width > 0 ? r.Width * FeetToMetres : DefaultWidthM) / 2;
        double north = (lat - r.StartLat) * MetresPerDegree;
        double east = (lon - r.StartLon) * MetresPerDegree * Math.Cos(r.StartLat * Math.PI / 180);
        double h = r.Heading * Math.PI / 180;
        double along = north * Math.Cos(h) + east * Math.Sin(h);
        double cross = east * Math.Cos(h) - north * Math.Sin(h);
        return along >= -marginM && along <= lengthM + marginM && Math.Abs(cross) <= halfWidthM + marginM;
    }
}
