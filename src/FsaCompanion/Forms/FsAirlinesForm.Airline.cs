using FsaCompanion.Services;

namespace FsaCompanion.Forms;

/// <summary>
/// The Airline tab: the airline's big hitters for the week (or last week, or the month) — awards that each name a
/// pilot, the pilot's own place with what it takes to climb, the airline's totals, the standings and the latest
/// flights. Built from every pilot's flight reports (one API call, kept five minutes).
/// </summary>
public sealed partial class FsAirlinesForm
{
    private readonly TextBox _airlineStatus = StatusBox("Airline status");
    private readonly ComboBox _airlinePeriod = Combo("Period", 200);
    private readonly DisplayListBox _awardsList = List("Big hitters", 180);
    private readonly DisplayListBox _youList = List("Your place", 130);
    private readonly DisplayListBox _airlineTotalsList = List("Airline totals", 170);
    private readonly Label _bankHeading = Heading("The bank (from the airline's Finances page)");
    private readonly DisplayListBox _bankList = List("The bank", 150);
    private readonly DisplayListBox _standingsList = List("Standings", 150);
    private readonly DisplayListBox _airlineRecentList = List("Latest flights", 170);
    private List<FsaAirlineFlight>? _airlineFlights;
    private DateTime _airlineFlightsAt = DateTime.MinValue;

    private TabPage BuildAirlineTab()
    {
        var page = new TabPage("Airline");
        var col = Column();
        col.Controls.Add(Heading("Status"));
        col.Controls.Add(_airlineStatus);
        var row = Row();
        row.Controls.Add(new Label { Text = "Period:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) });
        row.Controls.Add(_airlinePeriod);
        col.Controls.Add(row);
        col.Controls.Add(Heading("Big hitters"));
        col.Controls.Add(_awardsList);
        col.Controls.Add(Heading("Your place"));
        col.Controls.Add(_youList);
        col.Controls.Add(Heading("The airline"));
        col.Controls.Add(_airlineTotalsList);
        col.Controls.Add(_bankHeading);
        col.Controls.Add(_bankList);
        col.Controls.Add(Heading("Standings (time in the air)"));
        col.Controls.Add(_standingsList);
        col.Controls.Add(Heading("Latest flights"));
        col.Controls.Add(_airlineRecentList);
        col.Controls.Add(Heading("Challenges completed (running now)"));
        col.Controls.Add(_airlineChallengesList);
        var refresh = new Button { Text = "&Refresh", AutoSize = true };
        refresh.Click += async (_, _) => { using var fresh = FsaCallGate.Fresh(); await LoadAirlineAsync(refresh: true); };
        col.Controls.Add(refresh);
        page.Controls.Add(col);
        _airlinePeriod.Items.AddRange(new object[] { "This week", "Last week", "This month" });
        _airlinePeriod.SelectedIndex = 0;
        _airlinePeriod.SelectedIndexChanged += async (_, _) => await LoadAirlineAsync();
        return page;
    }

    private async Task LoadAirlineAsync(bool refresh = false)
    {
        if (refresh || _airlineFlights == null || (DateTime.UtcNow - _airlineFlightsAt).TotalMinutes > 5)
        {
            _airlineStatus.Text = "Loading the airline's flights...";
            var r = await _svc.Api.GetAirlineFlightsAsync(500);
            if (IsDisposed) return;
            if (!r.Ok || r.Data == null) { _airlineStatus.Text = r.Explain() + "."; return; }
            _airlineFlights = r.Data;
            _airlineFlightsAt = DateTime.UtcNow;
        }
        if (_svc.Pilot == null && _svc.HasLogin) await _svc.EnsureLoginAsync();
        string periodName = _airlinePeriod.SelectedIndex switch { 1 => "last week", 2 => "this month", _ => "this week" };
        var (from, to) = FsaLeaderboard.Period(_airlinePeriod.SelectedIndex, DateTime.UtcNow);
        var view = FsaLeaderboard.Build(_airlineFlights, from, to, _svc.Pilot?.PilotId ?? 0, periodName);
        _awardsList.SetLines(view.Awards.Count > 0 ? view.Awards : new[] { "No awards yet." });
        _awardsList.AccessibleName = $"Big hitters, {view.Awards.Count}";
        var you = view.You.ToList();
        var totals = view.Totals.ToList();
        var now = DateTime.UtcNow;
        if (_airlinePeriod.SelectedIndex == 0 && FsaCompetition.WeeklyGoal(_airlineFlights, now) is { } goal) totals.Insert(0, goal);
        // the pilot's own streak and records: from their whole history, kept ten minutes
        if (await _svc.MyFlightsAsync() is { Count: > 0 } mine)
        {
            if (IsDisposed) return;
            var (weeks, flown) = FsaCompetition.WeekStreak(mine.Where(f => f.When != null).Select(f => f.When!.Value), now);
            you.Add(weeks >= 2 ? FsaCompetition.StreakLine(weeks, flown)! : weeks == 1 && flown ? "You have flown this week. Fly next week too to start a streak." : "Fly this week to start a streak.");
            you.AddRange(FsaCompetition.Records(mine));
        }
        if (IsDisposed) return;
        _youList.SetLines(you);
        _youList.AccessibleName = $"Your place, {you.Count} lines";
        _airlineTotalsList.SetLines(totals);
        _standingsList.SetLines(view.Standings);
        _standingsList.AccessibleName = $"Standings, {view.Standings.Count} pilots";
        _airlineRecentList.SetLines(view.Recent);
        _airlineStatus.Text = $"{view.Flights} flight{(view.Flights == 1 ? "" : "s")} {periodName}.";
        await RenderAirlineChallengesAsync();
        await LoadBankAsync(from, to, periodName, refresh);
    }

    /// <summary>The bank's net change over the period: gained or lost, money in and out, and each kind of spending
    /// and income. A pilot whose account cannot open the airline's finances does not see the section at all.</summary>
    private async Task LoadBankAsync(DateTime from, DateTime to, string periodName, bool refresh)
    {
        if (!_svc.HasLogin) { _bankHeading.Visible = _bankList.Visible = false; return; }
        var (tx, error) = await _svc.BankAsync(from, refresh);
        if (IsDisposed) return;
        bool shown = tx != null;
        _bankHeading.Visible = _bankList.Visible = shown;
        if (!shown) { FsaCompanion.Infrastructure.Log.Info("fsairlines", $"bank not shown: {error}"); return; }
        _bankList.SetLines(FsaBankParser.Summary(tx!, from, to, "The airline", periodName));
    }
}
