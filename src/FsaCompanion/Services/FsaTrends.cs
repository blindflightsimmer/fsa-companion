using System.Globalization;

namespace FsaCompanion.Services;

/// <summary>
/// Pure: whether the pilot's flying has materially changed, from their own FS Airlines flight reports. The last five
/// flights against the five before them: the average landing (feet per minute at touchdown) and the average FS
/// Airlines rating. A line is given only on the flight where a change first shows (it did not show one flight
/// earlier), so the debrief says it once, not after every flight.
/// </summary>
public static class FsaTrends
{
    public const int Window = 5;
    /// <summary>A landing average must move by this many feet per minute, and by a quarter, to count.</summary>
    public const double LandingFpm = 50, LandingShare = 0.25;
    /// <summary>A rating average must move by this many points to count.</summary>
    public const double RatingPoints = 5;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The lines for the debrief of <paramref name="mine"/>; empty when nothing has materially changed.</summary>
    public static List<string> News(IEnumerable<FsaAirlineFlight> myFlights, FsaAirlineFlight mine)
    {
        var flights = myFlights.Where(f => f.When != null && f.PilotId == mine.PilotId && f.When <= (mine.When ?? DateTime.MaxValue))
            .OrderBy(f => f.When).ThenBy(f => f.Id).ToList();
        var news = new List<string>();
        var now = Landing(flights);
        if (now.Direction != 0 && Landing(flights.Take(flights.Count - 1).ToList()).Direction != now.Direction)
            news.Add(now.Direction > 0
                ? $"Your landings are getting softer: an average of {now.Recent.ToString("0", Inv)} feet per minute over your last {Window}, from {now.Before.ToString("0", Inv)} over the {Window} before."
                : $"Your landings have been getting firmer: an average of {now.Recent.ToString("0", Inv)} feet per minute over your last {Window}, from {now.Before.ToString("0", Inv)} over the {Window} before.");
        var rating = Rating(flights);
        if (rating.Direction != 0 && Rating(flights.Take(flights.Count - 1).ToList()).Direction != rating.Direction)
            news.Add(rating.Direction > 0
                ? $"Your FS Airlines ratings are improving: an average of {rating.Recent.ToString("0", Inv)} percent over your last {Window} flights, from {rating.Before.ToString("0", Inv)}."
                : $"Your FS Airlines ratings have slipped: an average of {rating.Recent.ToString("0", Inv)} percent over your last {Window} flights, from {rating.Before.ToString("0", Inv)}.");
        return news;
    }

    /// <summary>Direction 1 = better (softer), -1 = worse, 0 = no material change or too few landings.</summary>
    private static (int Direction, double Recent, double Before) Landing(List<FsaAirlineFlight> oldestFirst)
    {
        var v = oldestFirst.Where(f => f.LandingVs != 0).Select(f => (double)Math.Abs(f.LandingVs)).ToList();
        if (v.Count < Window * 2) return (0, 0, 0);
        double recent = v.Skip(v.Count - Window).Average(), before = v.Skip(v.Count - Window * 2).Take(Window).Average();
        double diff = before - recent;
        return Math.Abs(diff) >= LandingFpm && Math.Abs(diff) >= before * LandingShare ? (Math.Sign(diff), recent, before) : (0, recent, before);
    }

    private static (int Direction, double Recent, double Before) Rating(List<FsaAirlineFlight> oldestFirst)
    {
        var v = oldestFirst.Where(f => f.Rating > 0).Select(f => f.Rating).ToList();
        if (v.Count < Window * 2) return (0, 0, 0);
        double recent = v.Skip(v.Count - Window).Average(), before = v.Skip(v.Count - Window * 2).Take(Window).Average();
        double diff = recent - before;
        return Math.Abs(diff) >= RatingPoints ? (Math.Sign(diff), recent, before) : (0, recent, before);
    }
}
