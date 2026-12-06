using StackExchange.Redis;
using TransitPulse.Domain;
using TransitPulse.Feeds;
using TransitPulse.Snapshot;
using static TransitPulse.Tests.Lines;

namespace TransitPulse.Tests;

public class SnapshotStoreTests(TestDb db) : IClassFixture<TestDb>
{
    private static NetworkSnapshot Sample()
    {
        var bus = new LineAlert("a1", "Buses replace trains", "Between South Yarra and Windsor", ["SHM"], ["SYR", "WIN"], true,
            DateTimeOffset.Parse("2026-12-06T12:30:00Z"));
        var delay = new StopDelay("t1", "SHM", "RMD", 240, null, null, false);
        return SnapshotBuilder.Build([Sandringham, Frankston], [delay], [bus], 3, DateTimeOffset.Parse("2026-12-06T07:00:00Z"));
    }

    private static void ShouldMatch(NetworkSnapshot? loaded, NetworkSnapshot expected)
    {
        loaded.ShouldNotBeNull();
        loaded.GeneratedAt.ShouldBe(expected.GeneratedAt);
        loaded.Lines.Count.ShouldBe(2);
        var shm = loaded.Lines.Single(l => l.RouteId == "SHM");
        shm.Status.ShouldBe(LineStatus.Disrupted);
        shm.Stations[0].Name.ShouldBe("Flinders Street");
        shm.Sections.Count(s => s.State == SectionState.BusReplacement).ShouldBe(2);
        shm.Alerts.Single().ActiveUntil.ShouldBe(DateTimeOffset.Parse("2026-12-06T12:30:00Z"));
        loaded.StopDelays["t1|RMD"].ShouldBe(240);
    }

    [Fact]
    public async Task Postgres_RoundTrips()
    {
        var store = new PostgresSnapshotStore(db.DataSource);
        (await store.LoadAsync()).ShouldBeNull();
        var snap = Sample();
        await store.SaveAsync(snap);
        ShouldMatch(await store.LoadAsync(), snap);
    }

    [Fact]
    public async Task Redis_RoundTrips()
    {
        await using var redis = await ConnectionMultiplexer.ConnectAsync(TestDb.RedisConnection);
        var store = new RedisSnapshotStore(redis, key: $"test:snapshot:{Guid.NewGuid():N}");
        (await store.LoadAsync()).ShouldBeNull();
        var snap = Sample();
        await store.SaveAsync(snap);
        ShouldMatch(await store.LoadAsync(), snap);
    }
}
