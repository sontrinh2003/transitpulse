using Npgsql;

namespace TransitPulse.Worker;

/// <summary>
/// Postgres advisory lock that keeps the Worker a singleton: the feed's rate limit means two pollers
/// would get the API key throttled. A second Worker stands by until the first goes away.
/// The lock lives as long as this connection, so a crashed Worker releases it automatically.
/// </summary>
public sealed class SingletonLock(string connectionString) : IAsyncDisposable
{
    private const long LockKey = 7_042_026;
    private NpgsqlConnection? _conn;

    public bool Held { get; private set; }

    public async Task<bool> TryAcquireAsync(CancellationToken ct)
    {
        if (Held && _conn is not null && await StillConnectedAsync(_conn, ct)) return true;

        Held = false;
        if (_conn is not null) await _conn.DisposeAsync();
        _conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await _conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand($"select pg_try_advisory_lock({LockKey})", _conn);
        Held = (bool)(await cmd.ExecuteScalarAsync(ct))!;
        if (!Held)
        {
            await _conn.DisposeAsync();
            _conn = null;
        }
        return Held;
    }

    // A connection can report itself open after Postgres has dropped it (a restart, a failover);
    // only a round trip proves the session, and so the lock, still exists.
    private static async Task<bool> StillConnectedAsync(NpgsqlConnection conn, CancellationToken ct)
    {
        try
        {
            await using var ping = new NpgsqlCommand("select 1", conn);
            await ping.ExecuteScalarAsync(ct);
            return true;
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException)
        {
            return false;
        }
    }

    public async ValueTask DisposeAsync()
    {
        Held = false;
        if (_conn is not null) await _conn.DisposeAsync();
        _conn = null;
    }
}
