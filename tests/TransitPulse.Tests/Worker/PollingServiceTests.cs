using Microsoft.Extensions.Logging.Abstractions;
using TransitPulse.Data;
using TransitPulse.Importer;
using TransitPulse.Snapshot;
using TransitPulse.Worker;
using TransitRealtime;
using static TransitPulse.Tests.FeedBuilder;

namespace TransitPulse.Tests.Worker;

public class PollingServiceTests(TestDb db) : IClassFixture<TestDb>, IAsyncLifetime
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-06T22:00:00Z"); // 9am Melbourne, 7 Dec

    public async ValueTask InitializeAsync()
    {
        using var source = await GtfsSource.OpenAsync(Path.Combine(RepoRoot.Path, "samples", "gtfs-mini"));
        await GtfsImporter.ImportAsync(source, db.DataSource);
        await db.ExecuteAsync("truncate observations, snapshot, worker_status");
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private sealed class FixedFeed(FeedFetch fetch) : IFeedSource
    {
        public Task<FeedFetch> FetchAsync(CancellationToken ct) => Task.FromResult(fetch);
    }

    private sealed class BrokenStore : ISnapshotStore
    {
        public Task SaveAsync(NetworkSnapshot snapshot, CancellationToken ct = default) => throw new InvalidOperationException("Redis down");
        public Task<NetworkSnapshot?> LoadAsync(CancellationToken ct = default) => throw new InvalidOperationException("Redis down");
    }

    private sealed class MemoryStore : ISnapshotStore
    {
        public NetworkSnapshot? Saved;
        public Task SaveAsync(NetworkSnapshot snapshot, CancellationToken ct = default) { Saved = snapshot; return Task.CompletedTask; }
        public Task<NetworkSnapshot?> LoadAsync(CancellationToken ct = default) => Task.FromResult(Saved);
    }

    private PollingService Service(IFeedSource feed, ISnapshotStore? cache = null, Settings? settings = null) => new(
        feed, db.DataSource, cache ?? new MemoryStore(), settings ?? TestSettings.Load(), new TestClock(Now), new WorkerState(),
        NullLogger<PollingService>.Instance);

    private static FeedFetch Good() => new(
        Feed(Trip("2-SHM-0-090000", "2-SHM", cancelled: false, startDate: "20261207",
            new StopUpdate("vic:rail:FSS:P1", ArrivalDelay: 120, ArrivalTime: Now.AddMinutes(-1).ToUnixTimeSeconds()),
            new StopUpdate("vic:rail:RMD:P1", ArrivalDelay: 420, ArrivalTime: Now.AddMinutes(2).ToUnixTimeSeconds()))),
        Feed(), null);

    [Fact]
    public async Task Poll_Success_SavesSnapshotToBothStores()
    {
        var cache = new MemoryStore();
        var result = await Service(new FixedFeed(Good()), cache).PollOnceAsync(CancellationToken.None);

        result.Success.ShouldBeTrue();
        var stored = await new PostgresSnapshotStore(db.DataSource).LoadAsync();
        stored.ShouldNotBeNull();
        cache.Saved.ShouldNotBeNull();
        var shm = stored.Lines.Single(l => l.Name == "Sandringham");
        shm.Sections[0].AvgDelayMinutes.ShouldBe(7.0); // platform stop IDs mapped to stations
        (await new WorkerStatusRepository(db.DataSource).GetAsync()).LastSuccess.ShouldBe(Now);
    }

    [Fact]
    public async Task Poll_FeedReturns429_KeepsSnapshotAndRecordsError()
    {
        await Service(new FixedFeed(Good())).PollOnceAsync(CancellationToken.None);
        var before = await new PostgresSnapshotStore(db.DataSource).LoadAsync();

        var result = await Service(new FixedFeed(new FeedFetch(null, null, "Trip updates feed: HTTP 429")))
            .PollOnceAsync(CancellationToken.None);

        result.Success.ShouldBeFalse();
        (await new PostgresSnapshotStore(db.DataSource).LoadAsync())!.GeneratedAt.ShouldBe(before!.GeneratedAt);
        (await new WorkerStatusRepository(db.DataSource).GetAsync()).LastError.ShouldBe("Trip updates feed: HTTP 429");
    }

    [Fact]
    public async Task Poll_RecordsArrivedStopsOnce()
    {
        var service = Service(new FixedFeed(Good()));
        (await service.PollOnceAsync(CancellationToken.None)).Observations.ShouldBe(1);
        (await service.PollOnceAsync(CancellationToken.None)).Observations.ShouldBe(0);
        (await new ObservationRepository(db.DataSource).CountAsync("2-SHM", new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 7)))
            .ShouldBe((1, 1));
    }

    [Fact]
    public async Task Poll_ReplayMode_MarksSnapshotAsSample()
    {
        await Service(new FixedFeed(Good())).PollOnceAsync(CancellationToken.None);
        (await new PostgresSnapshotStore(db.DataSource).LoadAsync())!.IsSample.ShouldBeTrue();
    }

    [Fact]
    public async Task Poll_LiveMode_NotSample()
    {
        var live = TestSettings.Load(("FEED_MODE", "live"), ("TRANSIT_API_KEY", "k"));
        await Service(new FixedFeed(Good()), settings: live).PollOnceAsync(CancellationToken.None);
        (await new PostgresSnapshotStore(db.DataSource).LoadAsync())!.IsSample.ShouldBeFalse();
    }

    [Fact]
    public async Task Poll_RedisDown_StillWritesPostgres()
    {
        var result = await Service(new FixedFeed(Good()), new BrokenStore()).PollOnceAsync(CancellationToken.None);
        result.Success.ShouldBeTrue();
        (await new PostgresSnapshotStore(db.DataSource).LoadAsync()).ShouldNotBeNull();
    }
}
