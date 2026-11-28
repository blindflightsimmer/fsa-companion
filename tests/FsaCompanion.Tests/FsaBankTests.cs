using FsaCompanion.Services;

namespace FsaCompanion.Tests;

public class FsaBankTests
{
    // the shape of the live Finances, Transactions page (2026-11-28), trimmed
    private const string Page = """
    <h3>Transactions</h3><table class="table_filled"><tr><th>Date<th>Fleet<th>Use<th>Amount<th></tr>
    <tr><td  class="td2" >Nov 28, 03:59<td  class="td2" >Canada domestics<td  class="td2" >Flight revenue<td  class="td2"  align="right">631.425v$<td  class="td2"  width="1"><a title="detailed info" href="index.php?status=finances_receipt&id=10924949"><i class='fa fa-info-circle'></i></a></tr>
    <tr><td  class="td2" >Nov 27, 23:46<td  class="td2" >Canada domestics<td  class="td2" >Aircraft transfer<td  class="td2"  align="right">-10.760v$<td  class="td2"  width="1"></tr>
    <tr><td  class="td2" >Nov 27, 19:07<td  class="td2" >international aircraft<td  class="td2" >Aircraft selling<td  class="td2"  align="right">63.000.000v$<td  class="td2"  width="1"></tr>
    </table><a href="index.php?status=finances_tran&first=30&status2=logged&va=47011&p=107385&fleet_id=0">continue >>></a>
    """;

    [Fact]
    public void The_page_is_read_row_by_row_with_its_full_stop_thousands()
    {
        var (rows, more) = FsaBankParser.ParsePage(Page);
        Assert.True(more);
        Assert.Equal(3, rows!.Count);
        Assert.Equal((11, 28, 3, 59, "Canada domestics", "Flight revenue", 631425d), rows[0]);
        Assert.Equal(-10760, rows[1].amount);
        Assert.Equal(63000000, rows[2].amount);
    }

    [Fact]
    public void A_page_without_the_transactions_table_means_no_access() =>
        Assert.Null(FsaBankParser.ParsePage("<div id=\"MainText\">You have no access to this page.</div>").rows);

    [Fact]
    public void The_year_steps_back_past_new_year()
    {
        var jan = FsaBankParser.WithYear(1, 2, 10, 0, new DateTime(2027, 1, 3, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(new DateTime(2027, 1, 2, 10, 0, 0), jan);
        var dec = FsaBankParser.WithYear(12, 30, 9, 0, jan);
        Assert.Equal(new DateTime(2026, 12, 30, 9, 0, 0), dec);
    }

    [Theory]
    [InlineData("Aircraft Parking RJTT Tokyo - EP-GCF (2026-10-05/2026-10-06)", "Aircraft Parking")]
    [InlineData("Aircraft Parking CYWG Winnipeg (2026-10-01/2026-10-02)", "Aircraft Parking")]
    [InlineData("Aircraft Parking D73 Monroe - N0276PA (2026-10-01/2026-11-01)", "Aircraft Parking")]
    [InlineData("Packages not delivered", "Package not delivered")]
    [InlineData("Aircraft A-Check", "Aircraft A-Check")]
    [InlineData("Flight revenue", "Flight revenue")]
    public void Each_kind_of_transaction_adds_up_on_one_row(string use, string kind) => Assert.Equal(kind, FsaBankParser.Kind(use));

    [Fact]
    public void The_summary_leads_with_gained_or_lost()
    {
        var from = new DateTime(2026, 11, 23, 0, 0, 0, DateTimeKind.Utc);
        var tx = new[]
        {
            new FsaTransaction(from.AddDays(5), "", "Flight revenue", 631425),
            new FsaTransaction(from.AddDays(4), "", "Flight revenue", 739675),
            new FsaTransaction(from.AddDays(4), "", "Aircraft A-Check", -2548260),
            new FsaTransaction(from.AddDays(-1), "", "Aircraft selling", 63000000),   // before the period
        };
        var lines = FsaBankParser.Summary(tx, from, DateTime.MaxValue, "The airline", "this week");
        Assert.Equal("The airline lost 1,177,160 v$ this week.", lines[0]);
        Assert.Equal("Money in: 1,371,100 v$", lines[1]);
        Assert.Equal("Money out: 2,548,260 v$", lines[2]);
        Assert.Equal("Aircraft A-Check: minus 2,548,260 v$", lines[3]);
        Assert.Equal("Flight revenue: plus 1,371,100 v$, 2 times", lines[4]);
    }
}
