using TransitPulse.Domain;
using TransitPulse.Feeds;
using TransitPulse.Snapshot;
using static TransitPulse.Tests.Lines;

namespace TransitPulse.Tests;

public class SnapshotBuilderTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-06T07:00:00Z");

    private static StopDelay D(string trip, string route, string stop, int delay, bool cancelled = false) =>
        new(trip, route, stop, delay, null, null, cancelled);

    private static LineAlert Bus(string[] routes, params string[] stations) =>
        new("a1", "Buses replace trains", "", routes, stations, true, null);

    private static NetworkSnapshot Build(IReadOnlyList<StopDelay> delays, params LineAlert[] alerts) =>
        SnapshotBuilder.Build([Sandringham, Frankston], delays, alerts, delayedThresholdMinutes: 3, Now);

    [Fact]
    public void Build_SectionsColouredByRules()
    {
        var snap = Build([D("t1", "SHM", "FSS", 0), D("t1", "SHM", "RMD", 360), D("t1", "SHM", "SYR", 360)]);
        var shm = snap.Lines.Single(l => l.RouteId == "SHM");
        shm.Sections.Select(s => (s.FromStation, s.ToStation)).ShouldBe(
            [("FSS", "RMD"), ("RMD", "SYR"), ("SYR", "PRA"), ("PRA", "WIN")]);
        shm.Sections[0].State.ShouldBe(SectionState.Delayed);
        shm.Sections[0].AvgDelayMinutes.ShouldBe(6.0);
        shm.Sections[1].AvgDelayMinutes.ShouldBe(6.0);
        shm.Sections[2].State.ShouldBe(SectionState.Normal);
        shm.Sections[2].AvgDelayMinutes.ShouldBeNull();
        shm.Status.ShouldBe(LineStatus.Delayed);
        snap.GeneratedAt.ShouldBe(Now);
    }

    [Fact]
    public void Build_OtherLinesTripsDoNotColourThisLine()
    {
        var snap = Build([D("f1", "FKN", "FSS", 0), D("f1", "FKN", "RMD", 600)]);
        snap.Lines.Single(l => l.RouteId == "SHM").Sections[0].State.ShouldBe(SectionState.Normal);
        snap.Lines.Single(l => l.RouteId == "FKN").Sections[0].State.ShouldBe(SectionState.Delayed);
    }

    [Fact]
    public void Build_LineDisruptedWhenBusSection()
    {
        var snap = Build([], Bus(["SHM"], "SYR", "WIN"));
        var shm = snap.Lines.Single(l => l.RouteId == "SHM");
        shm.Status.ShouldBe(LineStatus.Disrupted);
        shm.Sections.Where(s => s.State == SectionState.BusReplacement)
            .Select(s => s.FromStation).ShouldBe(["SYR", "PRA"]);
        shm.Alerts.Single().Id.ShouldBe("a1");
    }

    [Fact]
    public void Build_BusAlertWithJunkStops_StillDisruptsLineFromText()
    {
        var bus = new LineAlert("a1", "Planned work: Buses replace trains between South Yarra and Windsor", "",
            ["SHM"], ["left", "1"], true, null);
        var shm = Build([], bus).Lines.Single(l => l.RouteId == "SHM");
        shm.Status.ShouldBe(LineStatus.Disrupted);
        shm.Sections.Where(s => s.State == SectionState.BusReplacement).Select(s => s.FromStation).ShouldBe(["SYR", "PRA"]);
    }

    [Fact]
    public void Build_AlertMatchedByStation()
    {
        var lift = new LineAlert("lift", "Lift out of service at Richmond", "", [], ["RMD"], false, null);
        var snap = Build([], lift);
        snap.Lines.ShouldAllBe(l => l.Alerts.Any(a => a.Id == "lift"));
    }

    [Fact]
    public void Build_AlertWithRoutes_AppliesOnlyToThoseRoutes()
    {
        var snap = Build([], Bus(["SHM"], "SYR", "WIN"));
        snap.Lines.Single(l => l.RouteId == "FKN").Alerts.ShouldBeEmpty();
        snap.Lines.Single(l => l.RouteId == "FKN").Status.ShouldBe(LineStatus.Normal);
    }

    [Fact]
    public void Build_RecordsStopDelaysAndCancelledTrips()
    {
        var snap = Build([D("t1", "SHM", "RMD", 120), D("t2", "SHM", "", 0, cancelled: true)]);
        snap.StopDelays["t1|RMD"].ShouldBe(120);
        snap.CancelledTrips.ShouldBe(["t2"]);
    }
}
