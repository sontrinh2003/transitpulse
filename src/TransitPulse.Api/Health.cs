using Npgsql;
using StackExchange.Redis;

namespace TransitPulse.Api;

/// <summary>
/// /health/live: the process is up (restart me if not).
/// /health/ready: can I serve traffic? Postgres is required; Redis only makes it faster (degraded, still 200).
/// </summary>
public static class Health
{
    public static void MapHealth(this IEndpointRouteBuilder app)
    {
        app.MapGet("/health/live", () => Results.Ok(new { status = "ok" }));

        app.MapGet("/health/ready", async (NpgsqlDataSource db, IConnectionMultiplexer redis, SnapshotReader reader,
            TimeProvider clock, CancellationToken ct) =>
        {
            var postgres = await Check(async () =>
            {
                await using var cmd = db.CreateCommand("select 1");
                await cmd.ExecuteScalarAsync(ct);
            });
            var redisOk = await Check(async () => await redis.GetDatabase().PingAsync());

            int? age = null;
            if (postgres)
            {
                var snapshot = await reader.LoadAsync(ct);
                if (snapshot is not null) age = (int)(clock.GetUtcNow() - snapshot.GeneratedAt).TotalSeconds;
            }

            var status = !postgres ? "unavailable" : redisOk ? "ok" : "degraded";
            var body = new
            {
                status,
                postgres = postgres ? "ok" : "down",
                redis = redisOk ? "ok" : "down",
                snapshotAgeSeconds = age,
            };
            return postgres ? Results.Ok(body) : Results.Json(body, statusCode: StatusCodes.Status503ServiceUnavailable);
        });
    }

    private static async Task<bool> Check(Func<Task> probe)
    {
        try
        {
            await probe();
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }
}
