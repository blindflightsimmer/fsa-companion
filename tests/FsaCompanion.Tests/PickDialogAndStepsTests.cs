using FsaCompanion.Forms;
using Xunit;

namespace FsaCompanion.Tests;

/// <summary>The pick dialog's Find box (what it keeps, and that the answer is the line's place in the list as it was
/// given), the note line, and the step line of the booking chains' titles.</summary>
public class PickDialogAndStepsTests
{
    private static readonly string[] Fleet =
    {
        "A320neo, G-AAAA, at Heathrow (EGLL)", "737-800, G-BBBB, at Gatwick (EGKK)", "A320neo, G-CCCC, at Dublin (EIDW)",
        "787-9, G-DDDD, at Heathrow (EGLL)", "A350-900, G-EEEE, at Manchester (EGCC)", "737-800, G-FFFF, at Heathrow (EGLL)",
        "A321, G-GGGG, at Edinburgh (EGPH)", "777-300ER, G-HHHH, at Heathrow (EGLL)", "A320neo, G-IIII, at Cork (EICK)",
    };

    [Fact]
    public void Empty_search_keeps_every_line()
    {
        Assert.Equal(Enumerable.Range(0, Fleet.Length), FsaPickFilter.Matches(Fleet, ""));
        Assert.Equal(Enumerable.Range(0, Fleet.Length), FsaPickFilter.Matches(Fleet, "   "));
        Assert.Equal(Enumerable.Range(0, Fleet.Length), FsaPickFilter.Matches(Fleet, null));
    }

    [Fact]
    public void Every_word_must_be_in_the_line_in_any_order_and_any_case()
    {
        Assert.Equal(new[] { 0, 2, 8 }, FsaPickFilter.Matches(Fleet, "a320"));
        Assert.Equal(new[] { 0 }, FsaPickFilter.Matches(Fleet, "egll A320"));
        Assert.Equal(new[] { 5 }, FsaPickFilter.Matches(Fleet, "737 heathrow"));
        Assert.Empty(FsaPickFilter.Matches(Fleet, "concorde"));
    }

    [Fact]
    public void Step_title_has_a_total_only_when_one_is_given()
    {
        Assert.Equal("Step 2: Aircraft for BVI123", FsaSteps.Title(2, "Aircraft for BVI123"));
        Assert.Equal("Step 2 of 4: Aircraft for BVI123", FsaSteps.Title(2, "Aircraft for BVI123", 4));
        Assert.Equal("Aircraft for BVI123", FsaSteps.Title(0, "Aircraft for BVI123"));
        Assert.Equal("Step 5: Plan in SimBrief", FsaSteps.Title(5, "Plan in SimBrief", 4));   // never a total it has passed
    }

    private static void OnSta(Action work)
    {
        Exception? failed = null;
        var t = new Thread(() => { try { work(); } catch (Exception ex) { failed = ex; } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (failed != null) throw new Xunit.Sdk.XunitException(failed.ToString());
    }

    [Fact]
    public void The_chosen_index_is_the_place_in_the_list_as_given_not_in_the_search()
    {
        OnSta(() =>
        {
            using var dlg = new FsaPickDialog("Aircraft", "Aircraft", Fleet, "&Book", 3);
            Assert.True(dlg.HasFind);
            Assert.Equal(3, dlg.ChosenIndex);
            dlg.FindNow("heathrow");
            Assert.Equal(new[] { Fleet[0], Fleet[3], Fleet[5], Fleet[7] }, dlg.ShownLines);
            Assert.Equal(3, dlg.ChosenIndex);        // the line the cursor was on is still the one chosen
            dlg.SelectShownRow(2);
            Assert.Equal(5, dlg.ChosenIndex);
            dlg.FindNow("cork");
            Assert.Equal(8, dlg.ChosenIndex);        // the one it was on is gone: the first match
            dlg.FindNow("concorde");
            Assert.Equal(new[] { FsaPickDialog.NoMatches }, dlg.ShownLines);
            Assert.Equal(-1, dlg.ChosenIndex);
            dlg.FindNow("");
            Assert.Equal(Fleet.Length, dlg.ShownLines.Count);
            Assert.True(dlg.ChosenIndex >= 0);
        });
    }

    [Fact]
    public void A_short_list_has_no_find_box_and_a_note_is_the_first_line_but_not_a_choice()
    {
        OnSta(() =>
        {
            using var dlg = new FsaPickDialog("Where from?", "Start from", new[] { "Here", "Another airport" }, "&Next", note: "Only a 747 counts.");
            Assert.False(dlg.HasFind);
            Assert.Equal(new[] { "Only a 747 counts.", "Here", "Another airport" }, dlg.ShownLines);
            Assert.Equal(0, dlg.ChosenIndex);        // the cursor opens on the first choice, below the note
            dlg.SelectShownRow(0);
            Assert.Equal(-1, dlg.ChosenIndex);
            dlg.SelectShownRow(2);
            Assert.Equal(1, dlg.ChosenIndex);
        });
    }
}
