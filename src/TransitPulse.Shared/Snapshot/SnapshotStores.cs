using Dapper;
using Npgsql;
using StackExchange.Redis;

namespace TransitPulse.Snapshot;

public interface ISnapshotStore
{
    Task SaveAsync(NetworkSnapshot snapshot, CancellationToken ct = default);
    Task<NetworkSnapshot?> LoadAsync(CancellationToken ct = default);
}

/// <summary>Fast path: the latest snapshot in Redis.</summary>
public sealed class RedisSnapshotStore(IConnectionMultiplexer redis, string key = RedisSnapshotStore.DefaultKey) : ISnapshotStore
{
    public const string DefaultKey = "transitpulse:snapshot";

    public Task SaveAsync(NetworkSnapshot snapshot, CancellationToken ct = default) =>
        redis.GetDatabase().StringSetAsync(key, snapshot.ToJson());

    public async Task<NetworkSnapshot?> LoadAsync(CancellationToken ct = default)
    {
        var value = await redis.GetDatabase().StringGetAsync(key);
        return value.IsNullOrEmpty ? null : NetworkSnapshot.FromJson(value.ToString());
    }
}

/// <summary>Durable fallback: the latest snapshot in Postgres, used when Redis is unavailable.</summary>
public sealed class PostgresSnapshotStore(NpgsqlDataSource db) : ISnapshotStore
{
    public async Task SaveAsync(NetworkSnapshot snapshot, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition("""
            insert into snapshot (id, json, generated_at) values (1, @json::jsonb, @generatedAt)
            on conflict (id) do update set json = excluded.json, generated_at = excluded.generated_at
            """, new { json = snapshot.ToJson(), generatedAt = snapshot.GeneratedAt.UtcDateTime }, cancellationToken: ct));
    }

    public async Task<NetworkSnapshot?> LoadAsync(CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        var json = await conn.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
            "select json::text from snapshot where id = 1", cancellationToken: ct));
        return json is null ? null : NetworkSnapshot.FromJson(json);
    }
}
