using Dapper;
using Npgsql;

namespace TransitPulse.Data;

public sealed class WorkerStatusRepository(NpgsqlDataSource db)
{
    public async Task RecordSuccessAsync(DateTimeOffset at, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition("""
            insert into worker_status (id, last_success) values (1, @at)
            on conflict (id) do update set last_success = excluded.last_success
            """, new { at = at.UtcDateTime }, cancellationToken: ct));
    }

    public async Task RecordErrorAsync(string message, DateTimeOffset at, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition("""
            insert into worker_status (id, last_error, last_error_at) values (1, @message, @at)
            on conflict (id) do update set last_error = excluded.last_error, last_error_at = excluded.last_error_at
            """, new { message, at = at.UtcDateTime }, cancellationToken: ct));
    }

    public async Task<WorkerStatus> GetAsync(CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<(DateTime? LastSuccess, string? LastError, DateTime? LastErrorAt)>(
            new CommandDefinition("select last_success, last_error, last_error_at from worker_status where id = 1",
                cancellationToken: ct));
        static DateTimeOffset? Utc(DateTime? t) => t is { } v ? new DateTimeOffset(DateTime.SpecifyKind(v, DateTimeKind.Utc)) : null;
        return new WorkerStatus(Utc(row.LastSuccess), row.LastError, Utc(row.LastErrorAt));
    }
}
