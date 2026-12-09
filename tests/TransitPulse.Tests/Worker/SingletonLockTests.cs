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
    public async Task Lock_DeadConnection_NoLongerCountsAsHeld()
    {
        await using var first = new SingletonLock(db.ConnectionString);
        await using var second = new SingletonLock(db.ConnectionString);
        (await first.TryAcquireAsync(CancellationToken.None)).ShouldBeTrue();

        // Simulate a Postgres restart: every other session on the database is killed, releasing the lock.
        await db.ExecuteAsync("select pg_terminate_backend(pid) from pg_stat_activity where datname = current_database() and pid <> pg_backend_pid()");

        // Terminating a session is asynchronous: retry briefly, as the real Worker does every 30 s.
        var acquired = false;
        for (var attempt = 0; attempt < 50 && !acquired; attempt++)
        {
            acquired = await second.TryAcquireAsync(CancellationToken.None);
            if (!acquired) await Task.Delay(100);
        }
        acquired.ShouldBeTrue();

        // The first worker must notice it lost the lock rather than keep polling alongside the second.
        (await first.TryAcquireAsync(CancellationToken.None)).ShouldBeFalse();
    }

    [Fact]
    public async Task Lock_ReacquireWhileHeld_StaysTrue()
    {
        await using var only = new SingletonLock(db.ConnectionString);
        (await only.TryAcquireAsync(CancellationToken.None)).ShouldBeTrue();
        (await only.TryAcquireAsync(CancellationToken.None)).ShouldBeTrue();
    }
}
