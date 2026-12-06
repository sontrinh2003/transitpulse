using Microsoft.Extensions.Logging;
using Npgsql;
using TransitPulse.Data;
using TransitPulse.Feeds;
using TransitPulse.Snapshot;
using TransitPulse.Time;

namespace TransitPulse.Worker;

public sealed record PollResult(bool Success, string? Error, int Observations);

/// <summary>
/// One poll: fetch the feeds, build the dashboard snapshot, store it (Postgres always, Redis when
/// available) and record arrivals for the on-time history. A failed fetch keeps the last snapshot.
/// </summary>
public sealed class PollingService(
    IFeedSource feed,
    NpgsqlDataSource db,
    ISnapshotStore cache,
    Settings settings,
    TimeProvider clock,
    WorkerState state,
    ILogger<PollingService> log)
{
    private readonly StaticDataRepository _static = new(db);
    private readonly ObservationRepository _observations = new(db);
    private readonly WorkerStatusRepository _status = new(db);
    private readonly PostgresSnapshotStore _durable = new(db);
    private DateTimeOffset _lastCleanup = DateTimeOffset.MinValue;

    public async Task<PollResult> PollOnceAsync(CancellationToken ct)
    {
        var fetch = await feed.FetchAsync(ct);
        var now = clock.GetUtcNow();

        if (fetch.Error is not null || fetch.TripUpdates is null)
        {
            var error = fetch.Error ?? "Trip updates feed returned nothing";
            log.LogWarning("Poll failed, keeping the last snapshot: {Error}", error);
            state.LastError = error;
            state.LastErrorAt = now;
            await _status.RecordErrorAsync(error, now, ct);
            return new PollResult(false, error, 0);
        }

        var platforms = await _static.GetPlatformToStationAsync(ct);
        string ToStation(string stopId) => platforms.GetValueOrDefault(stopId, stopId);

        var delays = FeedAnalyzer.StopDelays(fetch.TripUpdates, ToStation);
        var alerts = fetch.Alerts is null ? [] : FeedAnalyzer.Alerts(fetch.Alerts, ToStation, now);
        var lines = await _static.GetLinesAsync(ct);
        var snapshot = SnapshotBuilder.Build(lines, delays, alerts, settings.DelayedSectionMinutes, now)
            with { IsSample = settings.FeedMode == FeedMode.Replay };

        await _durable.SaveAsync(snapshot, ct);
        try
        {
            await cache.SaveAsync(snapshot, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning("Could not write the snapshot to Redis ({Error}); the API will read it from Postgres", ex.Message);
        }

        var today = Melbourne.Today(now);
        var arrived = delays
            .Where(d => !d.Cancelled && d.StopId.Length > 0 && d.ArrivalTime is { } at && at <= now)
            .Select(d => new Observation(d.StartDate ?? today, d.TripId, d.StopId, d.RouteId, d.DelaySeconds, now))
            .ToList();
        var recorded = await _observations.RecordAsync(arrived, ct);

        if (now - _lastCleanup >= TimeSpan.FromHours(1))
        {
            var deleted = await _observations.DeleteOlderThanAsync(today.AddDays(-settings.HistoryRetentionDays), ct);
            if (deleted > 0) log.LogInformation("Deleted {Count} observations older than {Days} days", deleted, settings.HistoryRetentionDays);
            _lastCleanup = now;
        }

        state.LastSuccess = now;
        await _status.RecordSuccessAsync(now, ct);
        log.LogInformation("Poll ok: {Lines} lines, {Delays} stop updates, {Alerts} active alerts, {Recorded} new arrivals",
            snapshot.Lines.Count, delays.Count, alerts.Count, recorded);
        return new PollResult(true, null, recorded);
    }
}
