using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>Crew-centre messages, shaped exactly as captured from the website on 2026-12-03 (names changed).</summary>
public class FsaMessagesTests
{
    private const string MenuUnread = "<li>\n    <div class=\"menuButton \"><a href=\"index.php?status=messages&status2=logged&va=47011&p=107385\"><b>Messages (3)</b></a></div>                </li>";
    private const string MenuNone = "<li>\n    <div class=\"menuButton \"><a href=\"index.php?status=messages&status2=logged&va=47011&p=107385\">Messages</a></div>    ";

    private const string Page =
        "<h2>Messages</h2>\n<div class='contentContainer'>\n<div class='mainContent'>\n<form id='deletemessage' action='index.php?status=messages&status2=logged&p=107385&va=47011' method='post' >\n" +
        "<div class='message' id='message0'><div class='message_checkbox'><input type=\"checkbox\" id=\"check0\" name=\"check[]\" value=\"3601153\" unchecked></div><div class='message_header' id='header0'><b>From</b>: (Unknown)     <b>To</b>: Ann Example</div><div class='message_date' id='date0'> Dec 03, 00:29</div><br><div class='message_content' id='content0'><p />There is an update to the maintenance on your aircraft<br><br>Boeing 747-8F D-PRLT<br><br><br><br>Maintenance has started<br><br></div><center><a title=\"delete message\" href=\"index.php?status=messages&&status2=logged&va=47011&p=107385&id=3601153\">Delete</a></center></div>" +
        "<div class='message message_read' id='message3'><div class='message_checkbox'><input type=\"checkbox\" id=\"check3\" name=\"check[]\" value=\"3601107\" unchecked></div><div class='message_header' id='header3'><b>From</b>: (Unknown)     <b>To</b>: Ann Example</div><div class='message_date' id='date3'> Dec 02, 23:11</div><br><div class='message_content' id='content3'><p />An aircraft you put on the market has been purchased by ANDALJET: B772(N0324SA)</div><center><a title=\"delete message\" href=\"x\">Delete</a></center></div>" +
        "<div class='message message_from' id='message30'><div class='message_checkbox'><input type=\"checkbox\" id=\"check30\" name=\"check[]\" value=\"3586270\" unchecked></div><div class='message_header' id='header30'><b>From</b>: Ann Example     <b>To</b>: Bob Sample</div><div class='message_date' id='date30'> Nov 02, 14:37</div><br><div class='message_content' id='content30'><p />Hi. Yes for sure. Just put up for sale now.</div><center><a title=\"delete message\" href=\"x\">Delete</a></center></div>" +
        "</form></div></div>";

    [Fact]
    public void The_menu_says_how_many_are_unread() => Assert.Equal(3, FsaMessages.UnreadCount(MenuUnread));

    [Fact]
    public void A_menu_without_a_count_is_none_unread() => Assert.Equal(0, FsaMessages.UnreadCount(MenuNone));

    [Fact]
    public void A_page_without_the_menu_says_nothing() => Assert.Null(FsaMessages.UnreadCount("<html>Please sign in</html>"));

    [Fact]
    public void The_messages_page_gives_each_message_newest_first()
    {
        var all = FsaMessages.Parse(Page)!;
        Assert.Equal(3, all.Count);
        Assert.Equal(new[] { 3601153, 3601107, 3586270 }, all.Select(m => m.Id));
        var first = all[0];
        Assert.Equal(("FS Airlines", "Ann Example", "Dec 03, 00:29", true, false), (first.From, first.To, first.Date, first.Unread, first.Sent));
        Assert.Equal(new[] { "There is an update to the maintenance on your aircraft", "Boeing 747-8F D-PRLT", "Maintenance has started" }, first.Body);
        Assert.False(all[1].Unread);
        Assert.True(all[2].Sent);
        Assert.False(all[2].Unread);
        Assert.Equal("Bob Sample", all[2].To);
    }

    [Fact]
    public void An_empty_inbox_is_empty_and_a_strange_page_is_null()
    {
        Assert.Empty(FsaMessages.Parse("<h2>Messages</h2><div class='mainContent'>No messages</div>")!);
        Assert.Null(FsaMessages.Parse("<html>Please sign in</html>"));
    }

    [Fact]
    public void Lines_and_speech()
    {
        var all = FsaMessages.Parse(Page)!;
        Assert.Equal(new[] { "1 of 2. New. From FS Airlines, Dec 03, 00:29.", "There is an update to the maintenance on your aircraft", "Boeing 747-8F D-PRLT", "Maintenance has started" },
            FsaMessages.Lines(all[0], 0, 2));
        Assert.Equal("You to Bob Sample, Nov 02, 14:37.", FsaMessages.Lines(all[2])[0]);
        Assert.Equal("New message from FS Airlines: There is an update to the maintenance on your aircraft Boeing 747-8F D-PRLT Maintenance has started",
            FsaMessages.Spoken(new[] { all[0] }));
        Assert.StartsWith("2 new messages, from FS Airlines.", FsaMessages.Spoken(new[] { all[0], all[1] }));
    }
}
