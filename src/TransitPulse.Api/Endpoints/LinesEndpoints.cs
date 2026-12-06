using TransitPulse.Data;
using TransitPulse.Domain;
using TransitPulse.Snapshot;
using TransitPulse.Time;

namespace TransitPulse.Api.Endpoints;

public static class LinesEndpoints
{
    public static void MapLines(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/lines", async (SnapshotReader reader, ObservationRepository observations,
            TimeProvider clock, CancellationToken ct) =>
        {
            if (await reader.LoadAsync(ct) is not { } snapshot) return Api.NoData();
            var today = Melbourne.Today(clock.GetUtcNow());
            var result = new List<object>();
            foreach (var line in snapshot.Lines)
            {
                var (todayPct, weekPct) = await OnTime(observations, line.RouteId, today, ct);
                result.Add(new { line.RouteId, line.Name, line.Status, onTimeToday = todayPct, onTime7Days = weekPct });
            }
            return Results.Ok(result);
        });

        app.MapGet("/api/lines/{routeId}", async (string routeId, SnapshotReader reader,
            ObservationRepository observations, Settings settings, TimeProvider clock, CancellationToken ct) =>
        {
            if (await reader.LoadAsync(ct) is not { } snapshot) return Api.NoData();
            if (snapshot.Lines.FirstOrDefault(l => l.RouteId == routeId) is not { } line) return Api.NotFound("line");

            var now = clock.GetUtcNow();
            var (todayPct, weekPct) = await OnTime(observations, routeId, Melbourne.Today(now), ct);
            return Results.Ok(new
            {
                line.RouteId,
                line.Name,
                line.Status,
                line.Stations,
                line.Sections,
                line.Alerts,
                snapshot.GeneratedAt,
                stale = (now - snapshot.GeneratedAt).TotalSeconds > settings.StaleAfterSeconds,
                onTimeToday = todayPct,
                onTime7Days = weekPct,
                settings.AlternativesThresholdMinutes,
                sampleData = snapshot.IsSample,
            });
        });

        app.MapGet("/api/lines/{routeId}/alternatives", async (string routeId, string? from, string? to,
            SnapshotReader reader, StaticDataRepository staticData, Settings settings, CancellationToken ct) =>
        {
            if (await reader.LoadAsync(ct) is not { } snapshot) return Api.NoData();
            if (snapshot.Lines.FirstOrDefault(l => l.RouteId == routeId) is not { } line) return Api.NotFound("line");

            var ids = line.Stations.Select(s => s.StationId).ToList();
            if (from is null || to is null || !ids.Contains(from) || !ids.Contains(to))
                return Results.BadRequest(new { error = "from and to must both be stations on this line" });

            int a = Math.Min(ids.IndexOf(from), ids.IndexOf(to)), b = Math.Max(ids.IndexOf(from), ids.IndexOf(to));
            var nearby = new List<NearbyOption>();
            foreach (var station in line.Stations.Skip(a).Take(b - a + 1))
                foreach (var route in await staticData.GetRoutesNearAsync(station.Lat, station.Lon, settings.NearbyRadiusMetres, ct))
                    nearby.Add(new NearbyOption(station.Name, route));

            return Results.Ok(Alternatives.For(line, from, to, snapshot.Lines, nearby,
                settings.NearbyRadiusMetres, settings.JourneyPlannerUrl));
        });
    }

    private static async Task<(double? Today, double? Week)> OnTime(ObservationRepository observations,
        string routeId, DateOnly today, CancellationToken ct)
    {
        var (dayOn, dayTotal) = await observations.CountAsync(routeId, today, today, ct);
        var (weekOn, weekTotal) = await observations.CountAsync(routeId, today.AddDays(-6), today, ct);
        return (Domain.OnTime.Percent(dayOn, dayTotal), Domain.OnTime.Percent(weekOn, weekTotal));
    }
}
