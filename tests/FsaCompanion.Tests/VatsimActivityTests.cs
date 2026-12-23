using System.Text.Json;
using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

public class VatsimActivityTests(ITestOutputHelper output)
{
    private static readonly DateTime Now = new(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc);   // a Monday

    private const string EventsJson = """
    {"data":[
     {"id":1,"type":"Event","name":"Spilled Milk Run Monday","link":"https://my.vatsim.net/events/1","airports":[{"icao":"YBCG"},{"icao":"YSSY"}],
      "routes":[{"departure":"YBCG","arrival":"YSSY","route":"DCT"},{"departure":"YSSY","arrival":"YBCG","route":"DCT"}],
      "start_time":"2026-11-30T08:00:00.000000Z","end_time":"2026-11-30T11:00:00.000000Z","short_description":"Fly the milk run!"},
     {"id":2,"type":"Event","name":"Zurich Night","airports":[{"icao":"LSZH"}],"routes":[],
      "start_time":"2026-12-01T18:00:00.000000Z","end_time":"2026-12-01T21:00:00.000000Z","short_description":""},
     {"id":3,"type":"Controller Examination","name":"[ENBR_TWR] | S2 Exam","airports":[{"icao":"ENBR"}],"routes":[],
      "start_time":"2026-11-30T09:00:00.000000Z","end_time":"2026-11-30T12:00:00.000000Z"},
     {"id":4,"type":"Event","name":"Over","airports":[{"icao":"EGLL"}],"routes":[],
      "start_time":"2026-11-29T08:00:00.000000Z","end_time":"2026-11-29T11:00:00.000000Z"},
     {"id":5,"type":"Event","name":"Next week","airports":[{"icao":"KBOS"}],"routes":[],
      "start_time":"2026-12-09T18:00:00.000000Z","end_time":"2026-12-09T21:00:00.000000Z"}
    ]}
    """;

    [Fact]
    public void Events_are_read_and_filtered_by_time_and_airport()
    {
        var all = VatsimEvents.Parse(EventsJson);
        Assert.Equal(5, all.Count);
        var milk = all.First(e => e.Id == 1);
        Assert.Equal(new[] { "YBCG", "YSSY" }, milk.Airports);
        Assert.Equal(2, milk.Routes.Count);
        Assert.Equal(new[] { 1 }, VatsimEvents.Filter(all, Now, VatsimEventWhen.OnNow).Select(e => e.Id));   // the exam and the past event are left out
        Assert.Equal(new[] { 1 }, VatsimEvents.Filter(all, Now, VatsimEventWhen.Next24Hours).Select(e => e.Id));
        Assert.Equal(new[] { 1, 2 }, VatsimEvents.Filter(all, Now, VatsimEventWhen.Next7Days).Select(e => e.Id));
        Assert.Equal(new[] { 1, 2, 5 }, VatsimEvents.Filter(all, Now, VatsimEventWhen.AllUpcoming).Select(e => e.Id));
        var served = new HashSet<string>(new[] { "LSZH", "EGLL" }, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(new[] { 2 }, VatsimEvents.Filter(all, Now, VatsimEventWhen.AllUpcoming, served).Select(e => e.Id));
    }

    [Fact]
    public void An_event_is_described_and_offers_its_routes_then_in_and_out_of_each_airport()
    {
        var milk = VatsimEvents.Parse(EventsJson).First(e => e.Id == 1);
        Assert.Equal("Spilled Milk Run Monday: YBCG and YSSY. On now until 1100 UTC. Routes: YBCG to YSSY, YSSY to YBCG.", VatsimEvents.Describe(milk, Now, i => i));
        var zurichD = VatsimEvents.Parse(EventsJson).First(e => e.Id == 2);
        Assert.Equal("Zurich Night: LSZH. tomorrow 1800 UTC to 2100 UTC, in 32 hours.", VatsimEvents.Describe(zurichD, Now, i => i));
        var into = VatsimEvents.Legs(milk, i => i, into: true);
        Assert.Equal(new[] { "The event route YBCG to YSSY", "The event route YSSY to YBCG", "Into YBCG", "Into YSSY" }, into.Select(l => l.Label));
        Assert.Equal((null, "YBCG"), (into[2].Dep, into[2].Arr));
        var outOf = VatsimEvents.Legs(milk, i => i, into: false);
        Assert.Equal(new[] { "The event route YBCG to YSSY", "The event route YSSY to YBCG", "Out of YBCG", "Out of YSSY" }, outOf.Select(l => l.Label));
        Assert.Equal(("YSSY", (string?)null), (outOf[3].Dep, outOf[3].Arr));
        var zurich = VatsimEvents.Parse(EventsJson).First(e => e.Id == 2);
        Assert.Equal(new[] { "Into LSZH" }, VatsimEvents.Legs(zurich, i => i, into: true).Select(l => l.Label));
    }

    [Fact]
    public void Busiest_airports_count_waiting_and_inbound_pilots()
    {
        const string feed = """
        {"pilots":[
          {"callsign":"A","groundspeed":0,"flight_plan":{"departure":"EGLL","arrival":"KJFK"}},
          {"callsign":"B","groundspeed":12,"flight_plan":{"departure":"EGLL","arrival":"EDDF"}},
          {"callsign":"C","groundspeed":450,"flight_plan":{"departure":"KJFK","arrival":"EGLL"}},
          {"callsign":"D","groundspeed":300,"flight_plan":{"departure":"EDDF","arrival":"KJFK"}},
          {"callsign":"E","groundspeed":0,"flight_plan":null}
        ],"prefiles":[{"callsign":"F","flight_plan":{"departure":"EDDF","arrival":"EGLL"}}]}
        """;
        using var doc = JsonDocument.Parse(feed);
        var busy = VatsimTraffic.Busiest(doc.RootElement);
        Assert.Equal(("EGLL", 2, 1), (busy[0].Icao, busy[0].Departing, busy[0].Arriving));
        Assert.Contains(busy, b => b.Icao == "EDDF" && b.Departing == 1 && b.Arriving == 0);
        Assert.Contains(busy, b => b.Icao == "KJFK" && b.Departing == 0 && b.Arriving == 1);
        Assert.Equal("EGLL: 2 departing, 1 arriving", VatsimTraffic.Describe(busy[0], i => i));
    }

    [Fact]
    public void Scheduled_flights_for_a_way_put_the_pilots_airport_and_today_first_and_skip_training()
    {
        FsaRoute R(int id, string n, string dep, string arr, string days = "1234567", int type = 0) =>
            new(id, n, dep, "", arr, "", 900, 1100, 16, days, 100, type, 0, "");
        var routes = new[]
        {
            R(1, "BVI1", "EGLL", "YSSY"), R(2, "BVI2", "YBBN", "YSSY", "6"), R(3, "BVI3", "YBBN", "YSSY"),
            R(4, "BVI4", "YSSY", "YBCG"), R(5, "BVI5", "EGLL", "YSSY", type: 1),
        };
        Assert.Equal(new[] { "BVI1", "BVI3", "BVI2" }, VatsimFlights.Scheduled(routes, null, "YSSY", "EGLL", Now).Select(r => r.Number));
        Assert.Equal(new[] { "BVI4" }, VatsimFlights.Scheduled(routes, "YSSY", null, "EGLL", Now).Select(r => r.Number));
        Assert.Empty(VatsimFlights.Scheduled(routes, "YSSY", "EGLL", "EGLL", Now));
        Assert.Empty(VatsimFlights.Scheduled(routes, null, null, "EGLL", Now));
    }

    /// <summary>Manual: FSA_LIVE=1 reads VATSIM's real events and traffic (public, no key) and prints what the tab shows.</summary>
    [Fact]
    public async Task Live_vatsim_lists()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1") return;
        var v = new VatsimActivity();
        var events = await v.EventsAsync();
        Assert.NotNull(events);
        var now = DateTime.UtcNow;
        foreach (var e in VatsimEvents.Filter(events!, now, VatsimEventWhen.Next24Hours).Take(12))
        {
            output.WriteLine(VatsimEvents.Describe(e, now, i => i));
            output.WriteLine("   " + string.Join(" | ", VatsimEvents.Legs(e, i => i, into: true).Select(l => l.Label)));
        }
        var busy = await v.BusyAirportsAsync();
        Assert.NotNull(busy);
        Assert.NotEmpty(busy!);
        foreach (var b in busy!.Take(12)) output.WriteLine(VatsimTraffic.Describe(b, i => i));
    }

    [Fact]
    public void The_transfer_quote_is_read_from_the_website_page()
    {
        // the answer to step 1, read live 2026-11-29 (ZS-BVI, HKJK to FACT)
        const string page = "<h3>Destination</h3><form method='post'><table class='table_filled_sm'><tr><td>ICAO</td><td>FACT</td></tr><tr><td>City</td><td>Cape Town</td></tr>" +
            "<tr><td>Distance</td><td>2217 nm</td></tr><tr><td>Transfer time</td><td>9.8 Hours</td></tr><tr><td>Standard Cost</td><td>18.816v$</tr><tr><td>Instant Transfer</td><td>75.264v$</tr>" +
            "<tr><td>Transfer type</td><td><select name='instant_transfer'><option value='0'>Standard Transfer<option value='2'>Instant Transfer</select></tr></table>" +
            "<input type='hidden' name='airport' value='FACT'><p><input type='submit' name='confirm' value='transfer'></p></form>";
        Assert.Equal(new FsaAircraftTransferQuote("FACT", "Cape Town", 2217, 9.8, 18816, 75264), FsaAircraftTransferParser.Quote(page));
        Assert.Null(FsaAircraftTransferParser.Quote("<p>Please choose destination airport</p>"));
        // no instant transfer on offer: no "Transfer type" box and no instant price at all (9V-SMS, live 2026-12-23)
        var bare = FsaAircraftTransferParser.Quote("<table class='table_filled_sm'><tr><td>ICAO</td><td>CYYZ</td></tr><tr><td>City</td><td>Toronto</td></tr>"
            + "<tr><td>Distance</td><td>1961 nm</td></tr><tr><td>Transfer time</td><td>8.1 Hours</td></tr><tr><td>Standard Cost</td><td>35.775v$</tr></table>"
            + "<input type='hidden' name='airport' value='CYYZ'><p><input type='submit' name='confirm' value='transfer'></p></form>")!;
        Assert.Equal((35775L, true, false), (bare.StandardCost, bare.StandardOffered, bare.InstantOffered));
        // a price that cannot be read is never offered as free: that kind is left out, the other still offered
        var noInstantPrice = FsaAircraftTransferParser.Quote(page.Replace("75.264v$", ""))!;
        Assert.False(noInstantPrice.InstantOffered);
        Assert.True(noInstantPrice.StandardOffered);
        // the page not offering an instant transfer right now: standard only
        var standardOnly = FsaAircraftTransferParser.Quote(page.Replace("<option value='2'>Instant Transfer", ""))!;
        Assert.False(standardOnly.InstantOffered);
        Assert.True(standardOnly.StandardOffered);
        // a standard transfer's wait in words: the real quote of 2026-12-01 (N7382HB, KMDW to EKCH) was 18.4 hours
        Assert.Equal("about 18 hours 24 minutes, around 07:35 UTC tomorrow",
            FsaAircraftTransferParser.ArrivalWords(18.4, new DateTime(2026, 12, 1, 13, 11, 0, DateTimeKind.Utc)));
        Assert.Equal("about 2 hours 30 minutes, around 15:41 UTC today",
            FsaAircraftTransferParser.ArrivalWords(2.5, new DateTime(2026, 12, 1, 13, 11, 0, DateTimeKind.Utc)));
        // neither price readable: no quote at all
        Assert.Null(FsaAircraftTransferParser.Quote(page.Replace("75.264v$", "").Replace("18.816v$", "")));
        Assert.Equal(1234567, FsaAircraftTransferParser.Money("1.234.567 v$"));
        Assert.Equal("Transfer aircraft The transfer costs were 75.264v$.",
            FsaAircraftTransferParser.MainText("<div id=\"MainText\"><h2>Transfer aircraft</h2><p>The transfer costs were 75.264v$.</p><div class='linkarea'>x"));
    }

    [Fact]
    public void Every_shape_of_event_gives_the_right_choices()
    {
        static VatsimEvent E(string[] airports, (string, string)[] routes) =>
            new(9, "Test", "Event", Now, Now.AddHours(3), airports, routes, "", "");
        // one airport: one choice each way, so no airport question
        var one = E(new[] { "EKCH" }, Array.Empty<(string, string)>());
        Assert.Equal(new[] { (null as string, "EKCH") }, VatsimEvents.Legs(one, i => i, into: true).Select(l => (l.Dep, l.Arr)));
        Assert.Equal(new[] { ("EKCH", null as string) }, VatsimEvents.Legs(one, i => i, into: false).Select(l => (l.Dep, l.Arr)));
        // several airports, no routes: each airport is a choice
        var many = E(new[] { "KBOS", "KBDL", "KPVD" }, Array.Empty<(string, string)>());
        Assert.Equal(new[] { "Into KBOS", "Into KBDL", "Into KPVD" }, VatsimEvents.Legs(many, i => i, into: true).Select(l => l.Label));
        // routes only, no airports listed: flying in offers the routes and the airports they end at; out, where they start
        var routes = E(Array.Empty<string>(), new[] { ("EGLL", "EDDF"), ("EGKK", "EDDF"), ("EDDF", "LIRF") });
        Assert.Equal(new[] { "The event route EGLL to EDDF", "The event route EGKK to EDDF", "The event route EDDF to LIRF", "Into EDDF", "Into LIRF" },
            VatsimEvents.Legs(routes, i => i, into: true).Select(l => l.Label));
        Assert.Equal(new[] { "The event route EGLL to EDDF", "The event route EGKK to EDDF", "The event route EDDF to LIRF", "Out of EGLL", "Out of EGKK", "Out of EDDF" },
            VatsimEvents.Legs(routes, i => i, into: false).Select(l => l.Label));
        // an event route always carries both ends
        Assert.All(VatsimEvents.Legs(routes, i => i, into: true).Where(l => l.Label.StartsWith("The event route")), l => Assert.True(l.Dep != null && l.Arr != null));
        // nothing to fly to: no choices (the tab says so)
        Assert.Empty(VatsimEvents.Legs(E(Array.Empty<string>(), Array.Empty<(string, string)>()), i => i, into: true));
    }

    [Fact]
    public void A_public_metar_is_read_without_its_leading_word()
    {
        const string answer = "METAR EGLL 300020Z COR AUTO 19004KT 9999 NCD 07/07 Q1024 NOSIG\nSPECI KATL 300016Z 17017G26KT 4SM -RA BR BKN008 OVC011 15/14 A2977\n";
        Assert.Equal("EGLL 300020Z COR AUTO 19004KT 9999 NCD 07/07 Q1024 NOSIG", PublicMetar.Parse(answer, "EGLL"));
        Assert.StartsWith("KATL 300016Z 17017G26KT", PublicMetar.Parse(answer, "KATL"));
        Assert.Null(PublicMetar.Parse(answer, "EDDF"));
        Assert.Equal((170, 17), FsaRunwayPicker.WindFromMetar(PublicMetar.Parse(answer, "KATL")));
    }
}
