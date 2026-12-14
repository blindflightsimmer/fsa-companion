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
    private readonly DisplayListBox _pilotsList = List("Pilots", 200);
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
        col.Controls.Add(Heading("Pilots (flying, booked, then by when they were last active)"));
        col.Controls.Add(_pilotsList);
        var refresh = new Button { Text = "&Refresh", AutoSize = true };
        refresh.Click += async (_, _) => { using var fresh = FsaCallGate.Fresh(); await LoadAirlineAsync(refresh: true); };
        var messages = new Button { Text = "Read my &messages", AutoSize = true };
        messages.Click += async (_, _) => await SafelyAsync(ReadMessagesAsync);
        var wrapped = new Button { Text = "&Wrapped", AutoSize = true };
        wrapped.Click += async (_, _) => await SafelyAsync(ChooseWrappedAsync);
        var buttons = Row();
        buttons.Controls.Add(refresh);
        buttons.Controls.Add(messages);
        buttons.Controls.Add(wrapped);
        col.Controls.Add(buttons);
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
        // a flight that was a leg of a tour says which (the pilot's own tours exactly, other pilots' from the logbook)
        var recentLines = view.Recent.ToList();
        try
        {
            _tourBoard = await _svc.TourBoardAsync();
            if (IsDisposed) return;
            var recentFlights = _airlineFlights.OrderByDescending(f => f.When).Take(recentLines.Count).ToList();
            for (int i = 0; i < recentFlights.Count && i < recentLines.Count; i++)
                if (recentLines[i].Contains($"{recentFlights[i].Dep} to {recentFlights[i].Arr}", StringComparison.Ordinal) && ReportTourWords(recentFlights[i]) is { } tw)
                    recentLines[i] += $", {tw}";
        }
        catch (Exception ex) { FsaCompanion.Infrastructure.Log.Warn("tours", ex.Message); }
        _airlineRecentList.SetLines(recentLines);
        _airlineStatus.Text = $"{view.Flights} flight{(view.Flights == 1 ? "" : "s")} {periodName}.";
        await LoadBankAsync(from, to, periodName, refresh);
        await RenderAirlineChallengesAsync();
        await LoadPilotsAsync();
    }

    /// <summary>The airline's pilots from the airline page (a website page), with the flight each is flying and the
    /// hangar flight each booked, from what the Live flights tracker already holds.</summary>
    private async Task LoadPilotsAsync()
    {
        if (!_svc.HasLogin) { _pilotsList.SetLines(new[] { "Sign in to FS Airlines on the Client tab to see the airline's pilots." }); return; }
        var (pilots, error) = await _svc.PilotListAsync();
        if (IsDisposed) return;
        if (pilots == null) { _pilotsList.SetLines(new[] { (error ?? "The pilot list could not be read") + "." }); return; }
        var live = _svc.Live;
        var flights = live.Flights ?? Array.Empty<FsaLiveFlights.Placed>();
        var rows = (live.Booked ?? Array.Empty<FsaBookedLive>()).ToDictionary(FsaBookedPilots.Key, r => r);
        static bool SameName(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
        // the Flight Monitor names pilots, not ids: a flight is given only to a pilot the site marks as flying whose
        // name no other flying pilot shares (BVI has two pilots of one name)
        string? Flying(FsaPilotState p)
        {
            if (!p.Flying || pilots.Count(o => o.Flying && SameName(o.Name, p.Name)) != 1) return null;
            return flights.FirstOrDefault(x => SameName(x.Flight.Pilot, p.Name)) is { } x
                ? string.Join(", ", new[] { x.Flight.Number, $"{x.Flight.From} to {x.Flight.To}", FsaLiveTracker.ShortTypeName(x.Flight.AircraftType), x.Where }.Where(s => s.Length > 0))
                : null;
        }
        string? Booked(FsaPilotState p)
        {
            foreach (var (key, by) in live.BookedBy)
                if (by.PilotId == p.PilotId && rows.TryGetValue(key, out var r))
                    return $"{r.Number}, {r.From} to {r.To}, " + string.Join(" ", new[] { FsaLiveTracker.ShortTypeName(by.AircraftType), by.Registration }.Where(s => s.Length > 0));
            return null;
        }
        var lines = FsaPilotList.Lines(pilots, _svc.Pilot?.PilotId ?? 0, DateTime.UtcNow, Flying, Booked);
        _pilotsList.SetLines(lines.Count > 0 ? lines : new List<string> { "No pilots listed." });
        _pilotsList.AccessibleName = $"Pilots, {pilots.Count}";
    }

    /// <summary>Every crew-centre message, newest first, in a window (reading them marks the new ones read).</summary>
    private async Task ReadMessagesAsync()
    {
        _airlineStatus.Text = "Reading your messages...";
        var (all, error) = await _svc.AllMessagesAsync();
        if (IsDisposed) return;
        if (all == null) { _airlineStatus.Text = (error ?? "The messages could not be read") + "."; SayResult(_airlineStatus.Text); return; }
        int fresh = all.Count(m => m.Unread);
        _airlineStatus.Text = all.Count == 0 ? "You have no messages." : $"{all.Count} messages, {fresh} new.";
        if (all.Count == 0) { SayResult(_airlineStatus.Text); return; }
        var shown = all.Take(60).ToList();
        var lines = shown.SelectMany((m, i) => FsaMessages.Lines(m, i, shown.Count)).ToList();
        if (all.Count > shown.Count) lines.Add($"The {all.Count - shown.Count} older messages are on the crew centre's Messages page.");
        using var dlg = new FsaNoticeDialog(fresh > 0 ? $"Messages, {fresh} new" : "Messages", "Messages", lines);
        dlg.ShowDialog(this);
    }

    /// <summary>New messages arrived (FsAirlinesService.MessagesArrived): a window when FSA Companion is in front,
    /// else spoken now and the window waits until it is brought up — never over the simulator.</summary>
    private void ShowNewMessages(List<FsaMessage> fresh)
    {
        if (fresh.Count == 0 || IsDisposed) return;
        var lines = fresh.SelectMany((m, i) => FsaMessages.Lines(m, i, fresh.Count)).ToList();
        string title = fresh.Count == 1 ? $"Message from {fresh[0].From}" : $"{fresh.Count} new messages";
        if (!PostNotice(title, "Messages", lines))
            _announcer.AnnounceQueued(FsaMessages.Spoken(fresh));
    }

    /// <summary>The bank's net change over the period: gained or lost, money in and out, and each kind of spending
    /// and income. When it cannot be read the section says why: it used to disappear, and a pilot could not tell a page
    /// closed to them from one that failed.</summary>
    private async Task LoadBankAsync(DateTime from, DateTime to, string periodName, bool refresh)
    {
        if (!_svc.HasLogin) { _bankHeading.Visible = _bankList.Visible = false; return; }
        var (tx, error) = await _svc.BankAsync(from, refresh);
        if (IsDisposed) return;
        _bankHeading.Visible = _bankList.Visible = true;
        if (tx == null)
        {
            FsaCompanion.Infrastructure.Log.Info("fsairlines", $"bank not read: {error}");
            _bankList.SetLines(new[] { (error ?? "The bank could not be read") + "." });
            return;
        }
        _bankList.SetLines(FsaBankParser.Summary(tx, from, to, "The airline", periodName));
    }
}
