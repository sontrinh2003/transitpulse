using Dapper;
using Npgsql;
using TransitPulse.Domain;

namespace TransitPulse.Data;

public sealed class ObservationRepository(NpgsqlDataSource db)
{
    public async Task<int> RecordAsync(IEnumerable<Observation> observations, CancellationToken ct = default)
    {
        var list = observations.ToList();
        if (list.Count == 0) return 0;
        await using var conn = await db.OpenConnectionAsync(ct);
        return await conn.ExecuteAsync(new CommandDefinition("""
            insert into observations (service_date, trip_id, stop_id, route_id, delay_seconds, observed_at)
            select * from unnest(@dates, @trips, @stops, @routes, @delays, @times)
            on conflict (service_date, trip_id, stop_id) do nothing
            """, new
        {
            dates = list.Select(o => o.ServiceDate).ToArray(),
            trips = list.Select(o => o.TripId).ToArray(),
            stops = list.Select(o => o.StationId).ToArray(),
            routes = list.Select(o => o.RouteId).ToArray(),
            delays = list.Select(o => o.DelaySeconds).ToArray(),
            times = list.Select(o => o.ObservedAt.UtcDateTime).ToArray(),
        }, cancellationToken: ct));
    }

    public async Task<(int OnTime, int Total)> CountAsync(string routeId, DateOnly fromServiceDate,
        DateOnly toServiceDate, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleAsync<(long OnTime, long Total)>(new CommandDefinition($"""
            select count(*) filter (where delay_seconds <= {OnTime.MaxOnTimeDelaySeconds}), count(*)
            from observations
            where route_id = @routeId and service_date between @fromServiceDate and @toServiceDate
            """, new { routeId, fromServiceDate, toServiceDate }, cancellationToken: ct));
        return ((int)row.OnTime, (int)row.Total);
    }

    public async Task<int> DeleteOlderThanAsync(DateOnly serviceDate, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        return await conn.ExecuteAsync(new CommandDefinition(
            "delete from observations where service_date < @serviceDate", new { serviceDate }, cancellationToken: ct));
    }
}
