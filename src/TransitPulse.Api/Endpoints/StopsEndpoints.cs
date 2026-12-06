using TransitPulse.Data;
using TransitPulse.Snapshot;

namespace TransitPulse.Api.Endpoints;

public static class StopsEndpoints
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(60);

    public static void MapStops(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/stops/{stationId}/departures", async (string stationId, SnapshotReader reader,
            StaticDataRepository staticData, TimeProvider clock, CancellationToken ct) =>
        {
            if (await reader.LoadAsync(ct) is not { } snapshot) return Api.NoData();
            if (!snapshot.Lines.Any(l => l.Stations.Any(s => s.StationId == stationId))) return Api.NotFound("station");

            var lineNames = snapshot.Lines.ToDictionary(l => l.RouteId, l => l.Name);
            var cancelled = snapshot.CancelledTrips.ToHashSet();
            var scheduled = await staticData.GetScheduledDeparturesAsync(stationId, clock.GetUtcNow(), Window, ct);

            // Ordered by when trains will actually leave, like a platform display.
            return Results.Ok(scheduled.Select(s =>
            {
                // No live data for a trip means it hasn't been reported yet: show it as scheduled.
                int? delayMinutes = snapshot.StopDelays.TryGetValue(NetworkSnapshot.StopDelayKey(s.TripId, stationId), out var seconds)
                    ? (int)Math.Round(seconds / 60.0, MidpointRounding.AwayFromZero)
                    : null;
                return new
                {
                    s.TripId,
                    s.RouteId,
                    lineName = lineNames.GetValueOrDefault(s.RouteId, s.RouteId),
                    s.Headsign,
                    s.ScheduledAt,
                    delayMinutes,
                    expectedAt = delayMinutes is { } d ? s.ScheduledAt.AddMinutes(d) : (DateTimeOffset?)null,
                    cancelled = cancelled.Contains(s.TripId),
                };
            }).OrderBy(d => d.expectedAt ?? d.ScheduledAt));
        });
    }
}
