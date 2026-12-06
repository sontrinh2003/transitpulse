using TransitPulse.Data;

namespace TransitPulse.Tests.Data;

public class ObservationRepositoryTests(TestDb db) : IClassFixture<TestDb>
{
    private static readonly DateTimeOffset At = DateTimeOffset.Parse("2026-12-06T07:00:00Z");
    private static Observation Obs(string trip, string route, int delay, DateOnly? date = null) =>
        new(date ?? new DateOnly(2026, 12, 6), trip, "FSS", route, delay, At);

    [Fact]
    public async Task Observations_DuplicateIgnored()
    {
        var repo = new ObservationRepository(db.DataSource);
        (await repo.RecordAsync([Obs("dup", "r-dup", 30)])).ShouldBe(1);
        (await repo.RecordAsync([Obs("dup", "r-dup", 90)])).ShouldBe(0);
        (await repo.CountAsync("r-dup", new DateOnly(2026, 12, 6), new DateOnly(2026, 12, 6))).ShouldBe((1, 1));
    }

    [Fact]
    public async Task Observations_CountsOnTime()
    {
        var repo = new ObservationRepository(db.DataSource);
        await repo.RecordAsync([Obs("a", "r-ot", 0), Obs("b", "r-ot", 299), Obs("c", "r-ot", 300)]);
        (await repo.CountAsync("r-ot", new DateOnly(2026, 12, 6), new DateOnly(2026, 12, 6))).ShouldBe((2, 3));
    }

    [Fact]
    public async Task Observations_RetentionDeletesOld()
    {
        var repo = new ObservationRepository(db.DataSource);
        await repo.RecordAsync([
            Obs("old", "r-ret", 0, new DateOnly(2026, 11, 1)),
            Obs("new", "r-ret", 0, new DateOnly(2026, 12, 6)),
        ]);
        (await repo.DeleteOlderThanAsync(new DateOnly(2026, 11, 22))).ShouldBe(1);
        (await repo.CountAsync("r-ret", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31))).ShouldBe((1, 1));
    }
}
