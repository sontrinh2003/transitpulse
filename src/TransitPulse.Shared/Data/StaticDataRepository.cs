using Dapper;
using Npgsql;
using TransitPulse.Domain;
using TransitPulse.Time;

namespace TransitPulse.Data;

public sealed class StaticDataRepository(NpgsqlDataSource db)
{
    public async Task<IReadOnlyList<LineInfo>> GetLinesAsync(CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<(string RouteId, string LineName, string StationId, string Name, double Lat, double Lon)>(
            new CommandDefinition("""
                select l.route_id, l.name, ls.station_id, coalesce(s.name, ls.station_id), coalesce(s.lat, 0), coalesce(s.lon, 0)
                from lines l
                join line_stations ls on ls.route_id = l.route_id
                left join stops s on s.stop_id = ls.station_id
                order by l.name, l.route_id, ls.seq
                """, cancellationToken: ct));

        return rows
            .GroupBy(r => (r.RouteId, r.LineName))
            .Select(g => new LineInfo(g.Key.RouteId, g.Key.LineName,
                g.Select(r => new StationInfo(r.StationId, r.Name, r.Lat, r.Lon)).ToList()))
            .ToList();
    }

    public async Task<IReadOnlyDictionary<string, string>> GetPlatformToStationAsync(CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<(string StopId, string StationId)>(new CommandDefinition(
            "select stop_id, coalesce(parent_station, stop_id) from stops where mode = 'train'", cancellationToken: ct));
        return rows.ToDictionary(r => r.StopId, r => r.StationId);
    }

    public async Task<IReadOnlyList<ScheduledStop>> GetScheduledDeparturesAsync(
        string stationId, DateTimeOffset from, TimeSpan window, CancellationToken ct = default)
    {
        var to = from + window;
        var today = Melbourne.Today(from);
        var result = new List<ScheduledStop>();

        await using var conn = await db.OpenConnectionAsync(ct);
        // Trips after midnight belong to the previous service date (GTFS times past 24:00:00).
        foreach (var serviceDate in new[] { today.AddDays(-1), today, today.AddDays(1) })
        {
            var services = (await GetActiveServicesAsync(conn, serviceDate, ct)).ToArray();
            if (services.Length == 0) continue;

            var rows = await conn.QueryAsync<(string TripId, string RouteId, string Headsign, string Arrival)>(
                new CommandDefinition("""
                    select st.trip_id, t.route_id, t.headsign, st.arrival
                    from stop_times st
                    join trips t on t.trip_id = st.trip_id
                    where st.station_id = @stationId
                      and t.service_id = any(@services)
                      and st.stop_seq < (select max(x.stop_seq) from stop_times x where x.trip_id = st.trip_id)
                    """, new { stationId, services }, cancellationToken: ct));

            foreach (var r in rows)
            {
                var at = Melbourne.ToInstant(serviceDate, Melbourne.ParseGtfsTime(r.Arrival));
                if (at >= from && at <= to)
                    result.Add(new ScheduledStop(r.TripId, r.RouteId, r.Headsign, serviceDate, at));
            }
        }
        return result.OrderBy(s => s.ScheduledAt).ToList();
    }

    public async Task<IReadOnlyList<NearbyRoute>> GetRoutesNearAsync(double lat, double lon, int radiusMetres,
        CancellationToken ct = default)
    {
        var dLat = radiusMetres / 111_320.0;
        var dLon = radiusMetres / (111_320.0 * Math.Cos(lat * Math.PI / 180));

        await using var conn = await db.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<(double Lat, double Lon, string RouteName, string Mode)>(new CommandDefinition("""
            select s.lat, s.lon, sr.route_name, sr.mode
            from stops s
            join stop_routes sr on sr.stop_id = s.stop_id
            where s.mode in ('tram', 'bus')
              and s.lat between @minLat and @maxLat
              and s.lon between @minLon and @maxLon
            """, new { minLat = lat - dLat, maxLat = lat + dLat, minLon = lon - dLon, maxLon = lon + dLon },
            cancellationToken: ct));

        return rows
            .Select(r => (r.RouteName, r.Mode, Distance: Geo.DistanceMetres(lat, lon, r.Lat, r.Lon)))
            .Where(r => r.Distance <= radiusMetres)
            .GroupBy(r => (r.RouteName, r.Mode))
            .Select(g => new NearbyRoute(g.Key.RouteName, g.Key.Mode, (int)Math.Round(g.Min(r => r.Distance))))
            .OrderBy(r => r.DistanceMetres)
            .ThenBy(r => r.RouteName, StringComparer.Ordinal)
            .ToList();
    }

    public async Task<IReadOnlyList<string>> GetActiveServicesAsync(DateOnly date, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        return (await GetActiveServicesAsync(conn, date, ct)).ToList();
    }

    private static async Task<IEnumerable<string>> GetActiveServicesAsync(NpgsqlConnection conn, DateOnly date,
        CancellationToken ct)
    {
        var dayIndex = ((int)date.DayOfWeek + 6) % 7 + 1; // Postgres arrays are 1-based; Monday = 1
        return await conn.QueryAsync<string>(new CommandDefinition($"""
            select service_id from calendar
            where @date between start_date and end_date and days[{dayIndex}]
              and service_id not in (select service_id from calendar_dates where date = @date and exception_type = 2)
            union
            select service_id from calendar_dates where date = @date and exception_type = 1
            """, new { date }, cancellationToken: ct));
    }
}
