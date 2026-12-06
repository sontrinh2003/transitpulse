using TransitPulse.Feeds;
using static TransitPulse.Tests.FeedBuilder;

namespace TransitPulse.Tests;

public class FeedAnalyzerTests
{
    private static readonly string[] Line = ["FSS", "RMD", "SYR", "PRA", "WIN", "BAL"];
    private static string Same(string id) => id;

    [Fact]
    public void StopDelays_UsesArrivalThenDepartureThenPrevious()
    {
        var feed = Feed(Trip("t1", "r1",
            new StopUpdate("FSS", ArrivalDelay: 60),
            new StopUpdate("RMD", DepartureDelay: 120),
            new StopUpdate("SYR")));
        var delays = FeedAnalyzer.StopDelays(feed, Same);
        delays.Select(d => d.DelaySeconds).ShouldBe([60, 120, 120]);
    }

    [Fact]
    public void StopDelays_FirstStopWithoutDelay_IsZero()
    {
        var delays = FeedAnalyzer.StopDelays(Feed(Trip("t1", "r1", new StopUpdate("FSS"))), Same);
        delays.Single().DelaySeconds.ShouldBe(0);
    }

    [Fact]
    public void StopDelays_MapsPlatformToStation()
    {
        var feed = Feed(Trip("t1", "r1", new StopUpdate("FSS-P1", ArrivalDelay: 30)));
        var delays = FeedAnalyzer.StopDelays(feed, id => id == "FSS-P1" ? "FSS" : id);
        delays.Single().StopId.ShouldBe("FSS");
    }

    [Fact]
    public void StopDelays_CarriesTripDetails()
    {
        var feed = Feed(Trip("t1", "r1", cancelled: false, startDate: "20261206",
            new StopUpdate("FSS", ArrivalDelay: 30, ArrivalTime: 1_765_000_100)));
        var d = FeedAnalyzer.StopDelays(feed, Same).Single();
        d.TripId.ShouldBe("t1");
        d.RouteId.ShouldBe("r1");
        d.StartDate.ShouldBe(new DateOnly(2026, 12, 6));
        d.ArrivalTime.ShouldBe(DateTimeOffset.FromUnixTimeSeconds(1_765_000_100));
    }

    [Fact]
    public void StopDelays_CancelledTripFlagged()
    {
        var feed = Feed(Trip("t1", "r1", cancelled: true, startDate: null, new StopUpdate("FSS")));
        FeedAnalyzer.StopDelays(feed, Same).Single().Cancelled.ShouldBeTrue();
    }

    [Fact]
    public void StopDelays_CancelledTripWithoutStops_StillReported()
    {
        var feed = Feed(Trip("t1", "r1", cancelled: true, startDate: null));
        var d = FeedAnalyzer.StopDelays(feed, Same).Single();
        d.Cancelled.ShouldBeTrue();
        d.StopId.ShouldBe("");
    }

    [Fact]
    public void SectionDelays_AveragesAcrossTrips()
    {
        var feed = Feed(
            Trip("t1", "r1", new StopUpdate("FSS", ArrivalDelay: 0), new StopUpdate("RMD", ArrivalDelay: 120)),
            Trip("t2", "r1", new StopUpdate("FSS", ArrivalDelay: 0), new StopUpdate("RMD", ArrivalDelay: 240)));
        var sections = FeedAnalyzer.SectionDelays(Line, FeedAnalyzer.StopDelays(feed, Same));
        sections[new SectionKey("FSS", "RMD")].ShouldBe(3.0);
    }

    [Fact]
    public void SectionDelays_ReverseDirectionCountsSameSection()
    {
        var feed = Feed(Trip("t1", "r1", new StopUpdate("RMD", ArrivalDelay: 0), new StopUpdate("FSS", ArrivalDelay: 300)));
        var sections = FeedAnalyzer.SectionDelays(Line, FeedAnalyzer.StopDelays(feed, Same));
        sections[new SectionKey("FSS", "RMD")].ShouldBe(5.0);
    }

    [Fact]
    public void SectionDelays_NonAdjacentPairIgnored()
    {
        var feed = Feed(Trip("t1", "r1", new StopUpdate("FSS", ArrivalDelay: 0), new StopUpdate("SYR", ArrivalDelay: 600)));
        FeedAnalyzer.SectionDelays(Line, FeedAnalyzer.StopDelays(feed, Same)).ShouldBeEmpty();
    }

    [Fact]
    public void SectionDelays_CancelledTripExcluded()
    {
        var feed = Feed(Trip("t1", "r1", cancelled: true, startDate: null,
            new StopUpdate("FSS", ArrivalDelay: 0), new StopUpdate("RMD", ArrivalDelay: 600)));
        FeedAnalyzer.SectionDelays(Line, FeedAnalyzer.StopDelays(feed, Same)).ShouldBeEmpty();
    }

    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-06T07:00:00Z");

    [Fact]
    public void Alerts_ExpiredExcluded()
    {
        var feed = Feed(
            Alert("a1", "Old works", "", ["r1"], [], Now.AddHours(-5), Now.AddHours(-1)),
            Alert("a2", "Current works", "", ["r1"], [], Now.AddHours(-1), Now.AddHours(3)),
            Alert("a3", "Open-ended", "", ["r1"], []));
        FeedAnalyzer.Alerts(feed, Same, Now).Select(a => a.Id).ShouldBe(["a2", "a3"]);
    }

    [Fact]
    public void Alerts_ImpactPeriodUsedWhenNoActivePeriod()
    {
        var entity = Alert("a1", "Old works", "", ["r1"], []);
        entity.Alert.ImpactPeriod.Add(new TransitRealtime.TimeRange
        {
            Start = (ulong)Now.AddHours(-5).ToUnixTimeSeconds(),
            End = (ulong)Now.AddHours(-1).ToUnixTimeSeconds(),
        });
        FeedAnalyzer.Alerts(Feed(entity), Same, Now).ShouldBeEmpty();
    }

    [Fact]
    public void Alerts_ActiveUntilIsLatestEnd()
    {
        var feed = Feed(Alert("a1", "Works", "", ["r1"], [], Now.AddHours(-1), Now.AddHours(3)));
        FeedAnalyzer.Alerts(feed, Same, Now).Single().ActiveUntil.ShouldBe(Now.AddHours(3));
    }

    [Theory]
    [InlineData("Buses replace trains between South Yarra and Elsternwick", "", true)]
    [InlineData("Sandringham line disruption", "Trains are replaced by buses from 8pm", true)]
    [InlineData("Lift out of service", "Use the ramp", false)]
    [InlineData("Bus stop moved", "The bus stop has moved 50m", false)]
    public void Alerts_BusReplacementDetected(string header, string description, bool expected)
    {
        var feed = Feed(Alert("a1", header, description, ["r1"], []));
        FeedAnalyzer.Alerts(feed, Same, Now).Single().IsBusReplacement.ShouldBe(expected);
    }

    [Fact]
    public void Alerts_StopsMappedToStations()
    {
        var feed = Feed(Alert("a1", "Works", "", [], ["SYR-P1", "PRA-P2"]));
        var alert = FeedAnalyzer.Alerts(feed, id => id[..3], Now).Single();
        alert.StationIds.ShouldBe(["SYR", "PRA"]);
    }

    [Fact]
    public void BusSections_SpanBetweenOuterStations()
    {
        var alert = new LineAlert("a1", "Buses replace trains", "", ["r1"], ["WIN", "SYR"], true, null);
        FeedAnalyzer.BusSections(Line, alert).ShouldBe(
            [new SectionKey("SYR", "PRA"), new SectionKey("PRA", "WIN")], ignoreOrder: true);
    }

    [Fact]
    public void BusSections_SingleStation_Empty()
    {
        var alert = new LineAlert("a1", "Buses replace trains", "", ["r1"], ["SYR"], true, null);
        FeedAnalyzer.BusSections(Line, alert).ShouldBeEmpty();
    }
}
