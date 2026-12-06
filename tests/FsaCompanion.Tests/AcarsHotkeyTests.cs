using FsaCompanion.Services;

namespace FsaCompanion.Tests;

/// <summary>The ACARS hotkey: the oldest unread first, then stepping back through the read ones.</summary>
public class AcarsHotkeyTests
{
    private static FsaAcarsMessage M(string id, string title, int minute, bool read, params string[] lines) =>
        new() { Id = id, Title = title, Utc = new DateTime(2026, 12, 1, 14, minute, 0, DateTimeKind.Utc), Read = read, Lines = lines.ToList() };

    [Fact]
    public void Unread_messages_come_oldest_first_with_how_many_more()
    {
        var newestFirst = new List<FsaAcarsMessage>
        {
            M("c", "Landing data", 30, false, "Runway 22L"),
            M("b", "Arrival weather", 20, false, "Wind 220 at 10"),
            M("a", "Final load sheet", 10, true, "Passengers 150"),
        };
        var (m, said) = FsaAcars.ReadNext(newestFirst, null, noFlight: false);
        Assert.Equal("b", m!.Id);
        Assert.Equal("Arrival weather, 14:20 UTC. Wind 220 at 10. 1 more new message.", said);
    }

    [Fact]
    public void Of_a_package_that_came_together_the_one_highest_in_the_list_is_read_first()
    {
        // the departure package: one moment, the load sheet at the top of the list and the NOTAMs at the bottom
        var newestFirst = new List<FsaAcarsMessage>
        {
            M("sheet", "Final load sheet", 10, false, "Passengers 150"),
            M("takeoff", "Takeoff data", 10, false, "Runway 22L"),
            M("notam", "Departure NOTAMs", 10, false, "None"),
        };
        var (m, said) = FsaAcars.ReadNext(newestFirst, null, noFlight: false);
        Assert.Equal("sheet", m!.Id);
        Assert.EndsWith("2 more new messages.", said);
        m.Read = true;
        Assert.Equal("takeoff", FsaAcars.ReadNext(newestFirst, null, false).message!.Id);
        // an older unread message still comes before the package
        newestFirst.Add(M("old", "Schedule report", 5, false, "On time"));
        Assert.Equal("old", FsaAcars.ReadNext(newestFirst, null, false).message!.Id);
    }

    [Fact]
    public void With_nothing_new_it_reads_the_newest_then_steps_back()
    {
        var newestFirst = new List<FsaAcarsMessage> { M("b", "Landing data", 30, true, "Runway 22L."), M("a", "Final load sheet", 10, true, "Passengers 150") };
        var (first, said) = FsaAcars.ReadNext(newestFirst, null, false);
        Assert.Equal("b", first!.Id);
        Assert.Equal("Landing data, 14:30 UTC. Runway 22L.", said);
        Assert.Equal("a", FsaAcars.ReadNext(newestFirst, "b", false).message!.Id);
        Assert.Equal((null, "No older ACARS messages."), (FsaAcars.ReadNext(newestFirst, "a", false).message, FsaAcars.ReadNext(newestFirst, "a", false).said));
    }

    [Fact]
    public void None_at_all()
    {
        Assert.Equal("No ACARS messages yet.", FsaAcars.ReadNext(new List<FsaAcarsMessage>(), null, false).said);
        Assert.Equal("No ACARS messages: they come once a flight starts.", FsaAcars.ReadNext(new List<FsaAcarsMessage>(), null, true).said);
    }
}
