using TransitPulse.Worker;

namespace TransitPulse.Tests.Worker;

public class SingletonLockTests(TestDb db) : IClassFixture<TestDb>
{
    [Fact]
    public async Task Lock_SecondWorkerStandsBy()
    {
        await using var first = new SingletonLock(db.ConnectionString);
        await using var second = new SingletonLock(db.ConnectionString);

        (await first.TryAcquireAsync(CancellationToken.None)).ShouldBeTrue();
        (await second.TryAcquireAsync(CancellationToken.None)).ShouldBeFalse();

        await first.DisposeAsync();
        (await second.TryAcquireAsync(CancellationToken.None)).ShouldBeTrue();
    }

    [Fact]
    public async Task Lock_ReacquireWhileHeld_StaysTrue()
    {
        await using var only = new SingletonLock(db.ConnectionString);
        (await only.TryAcquireAsync(CancellationToken.None)).ShouldBeTrue();
        (await only.TryAcquireAsync(CancellationToken.None)).ShouldBeTrue();
    }
}
