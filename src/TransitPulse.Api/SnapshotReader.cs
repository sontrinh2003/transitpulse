using StackExchange.Redis;
using TransitPulse.Snapshot;

namespace TransitPulse.Api;

/// <summary>Reads the latest snapshot from Redis, falling back to Postgres when Redis is down or empty.</summary>
public sealed class SnapshotReader(IConnectionMultiplexer redis, PostgresSnapshotStore postgres, ILogger<SnapshotReader> log)
{
    private readonly RedisSnapshotStore _redis = new(redis);

    public async Task<NetworkSnapshot?> LoadAsync(CancellationToken ct)
    {
        try
        {
            if (await _redis.LoadAsync(ct) is { } cached) return cached;
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException or ObjectDisposedException)
        {
            log.LogWarning("Redis unavailable ({Error}); reading the snapshot from Postgres", ex.Message);
        }
        return await postgres.LoadAsync(ct);
    }
}
