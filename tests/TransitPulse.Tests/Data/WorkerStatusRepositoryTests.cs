using TransitPulse.Data;

namespace TransitPulse.Tests.Data;

public class WorkerStatusRepositoryTests(TestDb db) : IClassFixture<TestDb>
{
    [Fact]
    public async Task Status_RecordsSuccessAndError()
    {
        var repo = new WorkerStatusRepository(db.DataSource);
        (await repo.GetAsync()).LastSuccess.ShouldBeNull();
        var t1 = DateTimeOffset.Parse("2026-12-06T07:00:00Z");
        await repo.RecordSuccessAsync(t1);
        await repo.RecordErrorAsync("HTTP 429", t1.AddSeconds(30));
        var status = await repo.GetAsync();
        status.LastSuccess.ShouldBe(t1);
        status.LastError.ShouldBe("HTTP 429");
        status.LastErrorAt.ShouldBe(t1.AddSeconds(30));
    }
}
