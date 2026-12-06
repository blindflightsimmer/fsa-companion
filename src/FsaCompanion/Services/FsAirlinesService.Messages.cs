using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>
/// New crew-centre messages. Every website page FSA Companion reads already carries the menu, whose "Messages (3)"
/// says there is something unread, so most checks cost nothing; when no page has been read for five minutes the
/// airline page is read (a website page, none of the API). Only when the menu shows unread messages is the Messages
/// page opened — that marks them read on the site — and the ones not shown before are raised in
/// <see cref="MessagesArrived"/>. Never during a take-off or landing: the check waits until it is over.
/// </summary>
public sealed partial class FsAirlinesService
{
    /// <summary>New messages, newest first. Raised off the window's thread.</summary>
    public event Action<List<FsaMessage>>? MessagesArrived;

    private readonly FsaMessagesSeen _messagesSeen = FsaMessagesSeen.Load();
    private System.Threading.Timer? _messageTimer;
    private DateTime _menuSeenUtc = DateTime.MinValue;
    private int _messagesChecking, _messagesHeld;

    /// <summary>Unread messages the menu showed last (0 after they were read here).</summary>
    public int UnreadMessages { get; private set; }

    private void StartMessageWatch()
    {
        Web.PageRead += OnWebPageRead;
        _messageTimer = new System.Threading.Timer(_ => _ = MessageTickAsync(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5));
    }

    private void OnWebPageRead(int pilotId, string query, string html)
    {
        if (Pilot is not { } p || pilotId != p.PilotId) return;   // another pilot's profile: the menu is still ours, but keep it simple
        if (query.StartsWith("status=messages", StringComparison.Ordinal)) return;
        if (query == "status=va") { _airlinePage = html; _airlinePageAt = DateTime.UtcNow; }
        if (FsaMessages.UnreadCount(html) is not int n) return;
        _menuSeenUtc = DateTime.UtcNow;
        UnreadMessages = n;
        if (n > 0) _ = CheckMessagesAsync();
    }

    private async Task MessageTickAsync()
    {
        try
        {
            if (!S.ShowCrewCentreMessages || !HasLogin || Pilot is not { } p) return;
            if (DateTime.UtcNow - _menuSeenUtc < TimeSpan.FromMinutes(4.5)) return;
            await Web.GetAirlinePageAsync(Credentials().vaId, p.PilotId, WebSignIn).ConfigureAwait(false);   // OnWebPageRead does the rest
        }
        catch (Exception ex) { Log.Warn("messages", $"tick: {ex.Message}"); }
    }

    /// <summary>Opens the Messages page when the menu showed unread ones and raises those not shown before.</summary>
    private async Task CheckMessagesAsync()
    {
        if (!S.ShowCrewCentreMessages || !HasLogin || Pilot is not { } p) return;
        if (AcarsPivotalNow)
        {
            // take-off or landing: not now (and the page is not opened, so nothing is marked read); once, a minute on
            if (Interlocked.Exchange(ref _messagesHeld, 1) == 1) return;
            await Task.Delay(TimeSpan.FromMinutes(1)).ConfigureAwait(false);
            Interlocked.Exchange(ref _messagesHeld, 0);
            await CheckMessagesAsync().ConfigureAwait(false);
            return;
        }
        if (Interlocked.Exchange(ref _messagesChecking, 1) == 1) return;
        try
        {
            var (html, error) = await Web.GetMessagesPageAsync(Credentials().vaId, p.PilotId, WebSignIn).ConfigureAwait(false);
            var all = FsaMessages.Parse(html);
            if (all == null) { Log.Info("messages", $"messages page not read: {error ?? "no message list"}"); return; }
            UnreadMessages = 0;
            var fresh = TakeUnshown(all);
            Log.Info("messages", $"{all.Count} messages, {fresh.Count} new");
            if (fresh.Count > 0) MessagesArrived?.Invoke(fresh);
        }
        catch (Exception ex) { Log.Warn("messages", ex.ToString()); }
        finally { Interlocked.Exchange(ref _messagesChecking, 0); }
    }

    /// <summary>The unread messages not shown before, now remembered as shown.</summary>
    private List<FsaMessage> TakeUnshown(List<FsaMessage> all)
    {
        lock (_messagesSeen)
        {
            var fresh = all.Where(m => m.Unread && !_messagesSeen.Ids.Contains(m.Id)).ToList();
            if (fresh.Count == 0) return fresh;
            _messagesSeen.Ids.AddRange(fresh.Select(m => m.Id));
            _messagesSeen.Save();
            return fresh;
        }
    }

    private string? _airlinePage;
    private DateTime _airlinePageAt = DateTime.MinValue;

    /// <summary>The airline's pilots (the Airline tab's Pilots list), from the airline page — the one any feature read
    /// in the last two minutes (the Live flights tracker, the message check), else read now. A website page, none of
    /// the API. Null when it could not be read.</summary>
    public async Task<(List<FsaPilotState>? pilots, string? error)> PilotListAsync()
    {
        if (_airlinePage is { } kept && DateTime.UtcNow - _airlinePageAt < TimeSpan.FromMinutes(2) && FsaBookedPilots.ParsePilotList(kept) is { } fromKept)
            return (fromKept, null);
        var login = await EnsureLoginAsync();
        if (!login.Ok || Pilot is not { } p) return (null, login.Explain());
        var (html, error) = await Web.GetAirlinePageAsync(Credentials().vaId, p.PilotId, WebSignIn);
        return FsaBookedPilots.ParsePilotList(html) is { } list ? (list, null) : (null, error ?? "The airline page has no pilot list");
    }

    /// <summary>Every message (the Airline tab's Messages): opens the Messages page, which marks the unread ones
    /// read, so the watcher does not show them again.</summary>
    public async Task<(List<FsaMessage>? all, string? error)> AllMessagesAsync()
    {
        var login = await EnsureLoginAsync();
        if (!login.Ok || Pilot is not { } p) return (null, login.Explain());
        var (html, error) = await Web.GetMessagesPageAsync(Credentials().vaId, p.PilotId, WebSignIn);
        var all = FsaMessages.Parse(html);
        if (all == null) return (null, error ?? "The messages page could not be read");
        UnreadMessages = 0;
        TakeUnshown(all);
        return (all, null);
    }
}
