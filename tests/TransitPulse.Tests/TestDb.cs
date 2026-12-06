using Npgsql;
using TransitPulse.Data;

namespace TransitPulse.Tests;

/// <summary>A fresh, migrated Postgres database per test class, dropped afterwards.</summary>
public sealed class TestDb : IAsyncLifetime
{
    public string ConnectionString { get; private set; } = "";
    public NpgsqlDataSource DataSource { get; private set; } = null!;
    private string _name = "";

    public static string BaseConnection =>
        Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION") ?? Settings.DefaultPostgres;

    public static string RedisConnection =>
        (Environment.GetEnvironmentVariable("TEST_REDIS_CONNECTION") ?? "localhost:6379") + ",defaultDatabase=15";

    public async ValueTask InitializeAsync()
    {
        _name = "transitpulse_test_" + Guid.NewGuid().ToString("N")[..10];
        await Admin($"create database {_name}");
        ConnectionString = new NpgsqlConnectionStringBuilder(BaseConnection) { Database = _name }.ConnectionString;
        await Migrator.ApplyAsync(ConnectionString);
        DataSource = Db.Create(ConnectionString);
    }

    public async ValueTask DisposeAsync()
    {
        await DataSource.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await Admin($"drop database if exists {_name} with (force)");
    }

    public async Task ExecuteAsync(string sql)
    {
        await using var cmd = DataSource.CreateCommand(sql);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task Admin(string sql)
    {
        var cs = new NpgsqlConnectionStringBuilder(BaseConnection) { Database = "postgres", Pooling = false };
        await using var conn = new NpgsqlConnection(cs.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }
}
