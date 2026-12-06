using System.Text.RegularExpressions;
using TransitPulse.Data;
using TransitPulse.Domain;
using TransitPulse.Feeds;
using TransitPulse.Snapshot;
using static TransitPulse.Tests.Lines;

namespace TransitPulse.Tests;

public class AlternativesTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-06T07:00:00Z");
    private const string Planner = "https://www.ptv.vic.gov.au/journey";

    private static (LineSnapshot Shm, IReadOnlyList<LineSnapshot> All) Disrupted()
    {
        var bus = new LineAlert("a1", "Buses replace trains", "", ["SHM"], ["SYR", "WIN"], true, null);
        var snap = SnapshotBuilder.Build([Sandringham, Frankston], [], [bus], 3, Now);
        return (snap.Lines.Single(l => l.RouteId == "SHM"), snap.Lines);
    }

    private static readonly IReadOnlyList<NearbyOption> Nearby =
    [
        new("Prahran", new NearbyRoute("6", "tram", 310)),
        new("Windsor", new NearbyRoute("6", "tram", 380)),
        new("Prahran", new NearbyRoute("216", "bus", 120)),
    ];

    [Fact]
    public void Alternatives_OrderAndWording()
    {
        var (shm, all) = Disrupted();
        var alts = Alternatives.For(shm, "SYR", "WIN", all, Nearby, 400, Planner);

        alts.Select(a => a.Kind).ShouldBe(["bus-replacement", "train", "nearby", "nearby", "planner"]);
        alts[0].Text.ShouldBe("Replacement buses run between South Yarra and Windsor");
        alts[1].Text.ShouldBe("Take the Frankston line from South Yarra");
        alts[2].Text.ShouldBe("Bus route 216 stops about 100 m from Prahran");
        alts[3].Text.ShouldBe("Tram route 6 stops about 300 m from Prahran");
        alts[4].Url.ShouldBe(Planner);
    }

    [Fact]
    public void Alternatives_OtherLineStatusShownWhenNotNormal()
    {
        var bus = new LineAlert("a1", "Buses replace trains", "", ["SHM"], ["SYR", "WIN"], true, null);
        var late = new StopDelay("f1", "FKN", "SYR", 0, null, null, false);
        var later = new StopDelay("f1", "FKN", "HKN", 600, null, null, false);
        var snap = SnapshotBuilder.Build([Sandringham, Frankston], [late, later], [bus], 3, Now);
        var alts = Alternatives.For(snap.Lines.Single(l => l.RouteId == "SHM"), "SYR", "WIN", snap.Lines, [], 400, Planner);
        alts.Single(a => a.Kind == "train").Text.ShouldBe("Take the Frankston line from South Yarra (currently delayed)");
    }

    [Fact]
    public void Alternatives_NoBusReplacement_NoBusLine()
    {
        var snap = SnapshotBuilder.Build([Sandringham, Frankston], [], [], 3, Now);
        var alts = Alternatives.For(snap.Lines.Single(l => l.RouteId == "SHM"), "PRA", "WIN", snap.Lines, [], 400, Planner);
        alts.ShouldNotContain(a => a.Kind == "bus-replacement");
    }

    [Fact]
    public void Alternatives_NeverIncludesTimes()
    {
        var (shm, all) = Disrupted();
        Alternatives.For(shm, "SYR", "WIN", all, Nearby, 400, Planner)
            .ShouldAllBe(a => !Regex.IsMatch(a.Text, @"\d{1,2}:\d{2}"));
    }

    [Fact]
    public void Alternatives_ExcludesAffectedLine()
    {
        var (shm, all) = Disrupted();
        Alternatives.For(shm, "SYR", "WIN", all, Nearby, 400, Planner)
            .ShouldNotContain(a => a.Text.Contains("Sandringham line"));
    }

    [Fact]
    public void Alternatives_CapsNearbyAtEight()
    {
        var (shm, all) = Disrupted();
        var many = Enumerable.Range(1, 12).Select(i => new NearbyOption("Prahran", new NearbyRoute($"{i}", "bus", 100 + i))).ToList();
        Alternatives.For(shm, "SYR", "WIN", all, many, 400, Planner).Count(a => a.Kind == "nearby").ShouldBe(8);
    }
}
