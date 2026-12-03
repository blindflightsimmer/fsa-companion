using FsaCompanion.Infrastructure;
using FsaCompanion.Services;

namespace FsaCompanion.Forms;

/// <summary>
/// Wrapped (<see cref="FsaWrapped"/>): the pilot's month, and in January their year, in a window. Offered once, on the
/// first start in the first ten days of the next month, from the history the app already keeps (no FS Airlines request), in
/// the same start-up window as the week's competition news; shown when FSA Companion is in front, never over the simulator. The Wrapped button on the Airline tab
/// opens any of this month, last month, this year or last year.
/// </summary>
public sealed partial class FsAirlinesForm
{
    /// <summary>The Wrapped window is offered on starts up to this day of the month.</summary>
    private const int OfferWrappedUntilDay = 10;

    /// <summary>
    /// The Wrapped due at this start, marked as shown: last month's in the first ten days of a month, or last year's
    /// in January (which covers December). Null when none is due, when no history is kept (nothing is asked of FS
    /// Airlines for it), or when the pilot flew nothing then. The start-up shows it in one window with the week's
    /// competition news (CompanionApp), never as a second window.
    /// </summary>
    public (string title, List<string> lines)? TakeDueWrapped()
    {
        if (_svc.Pilot is not { } pilot) return null;
        var now = DateTime.UtcNow;
        if (now.Day > OfferWrappedUntilDay) return null;
        var s = SettingsManager.Current;
        var last = now.AddMonths(-1);
        string monthKey = $"{last.Year:0000}-{last.Month:00}", yearKey = $"{now.Year - 1:0000}";
        bool year = now.Month == 1 && s.WrappedYearShown != yearKey;
        if (!year && s.WrappedMonthShown == monthKey) return null;
        if (_svc.Api.ParseKeptPilotFlights(pilot.PilotId) is not { Count: > 0 } history) return null;
        s.WrappedMonthShown = monthKey;
        if (year) s.WrappedYearShown = yearKey;
        SettingsManager.Save();
        var prev = last.AddMonths(-1);
        var period = year ? FsaWrapped.Year(now.Year - 1) : FsaWrapped.Month(last.Year, last.Month);
        var lines = WrappedLines(history, period, year ? FsaWrapped.Year(now.Year - 2).from : FsaWrapped.Month(prev.Year, prev.Month).from,
            year ? (now.Year - 2).ToString() : FsaWrapped.Month(prev.Year, prev.Month).name);
        return lines.Count == 0 ? null : (WrappedTitle(period.name), lines);
    }

    private async Task ChooseWrappedAsync()
    {
        var now = DateTime.UtcNow;
        var lastMonth = now.AddMonths(-1);
        var options = new List<string>
        {
            $"Last month, {FsaWrapped.Month(lastMonth.Year, lastMonth.Month).name}",
            $"This month so far, {FsaWrapped.Month(now.Year, now.Month).name}",
            $"This year so far, {now.Year}",
            $"Last year, {now.Year - 1}",
        };
        using var pick = new FsaPickDialog("Wrapped", "Which period", options, "&Show");
        if (pick.ShowDialog(this) != DialogResult.OK) return;
        int choice = pick.ChosenIndex;
        if (await _svc.EnsureLoginAsync() is { Ok: false } login) { SayResult(login.Explain() + "."); return; }
        var pilot = _svc.Pilot!;
        // the kept history; only with none kept is it asked for, once (the same list the logbook and passport use)
        var history = _svc.Api.ParseKeptPilotFlights(pilot.PilotId) ?? await _svc.MyFlightsAsync();
        if (history == null) { SayResult("Your flights could not be read from FS Airlines just now."); return; }
        var (period, prevFrom, prevName) = choice switch
        {
            1 => (FsaWrapped.Month(now.Year, now.Month), FsaWrapped.Month(lastMonth.Year, lastMonth.Month).from, FsaWrapped.Month(lastMonth.Year, lastMonth.Month).name),
            2 => (FsaWrapped.Year(now.Year), FsaWrapped.Year(now.Year - 1).from, (now.Year - 1).ToString()),
            3 => (FsaWrapped.Year(now.Year - 1), FsaWrapped.Year(now.Year - 2).from, (now.Year - 2).ToString()),
            _ => (FsaWrapped.Month(lastMonth.Year, lastMonth.Month), FsaWrapped.Month(lastMonth.AddMonths(-1).Year, lastMonth.AddMonths(-1).Month).from,
                  FsaWrapped.Month(lastMonth.AddMonths(-1).Year, lastMonth.AddMonths(-1).Month).name),
        };
        if (!ShowWrapped(history, period, prevFrom, prevName)) SayResult($"No flights in {period.name}.");
    }

    private List<string> WrappedLines(List<FsaAirlineFlight> history, (DateTime from, DateTime to, string name) period, DateTime prevFrom, string prevName)
    {
        var db = _svc.Airports;
        var lines = FsaWrapped.Build(history, period.from, period.to, period.name, prevFrom, prevName,
            _svc.Api.ParseKeptAirlineLog(), _svc.Pilot?.PilotId ?? 0,
            icao => FsAirlinesService.AirportName(db, icao), FsaChallenges.CountryForCount, FsaLiveTracker.ShortTypeName);
        Log.Info("wrapped", $"{period.name}: {lines.Count} lines");
        return lines;
    }

    private string WrappedTitle(string periodName) => $"{(_svc.Live.AirlineName is { Length: > 0 } a ? a : "FS Airlines")} Wrapped: {periodName}";

    /// <summary>Builds and shows one period's Wrapped, from the button. False when the pilot flew nothing in it.</summary>
    private bool ShowWrapped(List<FsaAirlineFlight> history, (DateTime from, DateTime to, string name) period, DateTime prevFrom, string prevName)
    {
        var lines = WrappedLines(history, period, prevFrom, prevName);
        if (lines.Count == 0) return false;
        using var dlg = new FsaNoticeDialog(WrappedTitle(period.name), $"Your {period.name}", lines);
        dlg.ShowDialog(this);
        return true;
    }
}
