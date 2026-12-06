using Google.Protobuf;
using TransitPulse.Time;
using TransitRealtime;

namespace TransitPulse.Worker;

public sealed record FeedFetch(FeedMessage? TripUpdates, FeedMessage? Alerts, string? Error);

public interface IFeedSource
{
    Task<FeedFetch> FetchAsync(CancellationToken ct);
}

/// <summary>Transport Victoria's live metro train feeds. The API key travels in a header, never in a URL or log.</summary>
public sealed class LiveFeedSource(HttpClient http, Settings settings) : IFeedSource
{
    public async Task<FeedFetch> FetchAsync(CancellationToken ct)
    {
        var (trips, tripsError) = await Get("Trip updates feed", settings.FeedTripUpdatesUrl, ct);
        if (tripsError is not null) return new FeedFetch(null, null, tripsError);
        var (alerts, alertsError) = await Get("Service alerts feed", settings.FeedServiceAlertsUrl, ct);
        if (alertsError is not null) return new FeedFetch(null, null, alertsError);
        return new FeedFetch(trips, alerts, null);
    }

    private async Task<(FeedMessage?, string?)> Get(string name, string url, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation(settings.FeedKeyHeader, settings.TransitApiKey);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            using var response = await http.SendAsync(request, timeout.Token);
            if (!response.IsSuccessStatusCode)
                return (null, $"{name}: HTTP {(int)response.StatusCode}");
            var bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token);
            try
            {
                return (FeedMessage.Parser.ParseFrom(bytes), null);
            }
            catch (InvalidProtocolBufferException ex)
            {
                return (null, $"{name}: invalid data ({ex.Message})");
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (null, $"{name}: timed out after 10 s");
        }
        catch (HttpRequestException ex)
        {
            return (null, $"{name}: {ex.Message}");
        }
    }
}

/// <summary>
/// Plays recorded (or generated) feed files in a loop, shifting every timestamp so the data looks
/// current. Lets the whole app run without an API key and without spending the rate limit.
/// </summary>
public sealed class ReplayFeedSource(string directory, TimeProvider clock) : IFeedSource
{
    private int _next;

    public Task<FeedFetch> FetchAsync(CancellationToken ct)
    {
        var trips = Files("trip_updates");
        var alerts = Files("service_alerts");
        if (trips.Length == 0)
            return Task.FromResult(new FeedFetch(null, null,
                $"No replay feeds in {Path.Combine(directory, "trip_updates")}; run the Worker's generate-samples command"));

        var i = _next++ % trips.Length;
        var now = clock.GetUtcNow();
        var tripFeed = FeedTime.ShiftTo(FeedMessage.Parser.ParseFrom(File.ReadAllBytes(trips[i])), now);
        var alertFeed = alerts.Length == 0
            ? new FeedMessage { Header = new FeedHeader { GtfsRealtimeVersion = "2.0" } }
            : FeedTime.ShiftTo(FeedMessage.Parser.ParseFrom(File.ReadAllBytes(alerts[i % alerts.Length])), now);
        return Task.FromResult(new FeedFetch(tripFeed, alertFeed, null));
    }

    private string[] Files(string folder)
    {
        var path = Path.Combine(directory, folder);
        return Directory.Exists(path) ? Directory.GetFiles(path, "*.pb").Order(StringComparer.Ordinal).ToArray() : [];
    }
}

public static class FeedTime
{
    /// <summary>Moves every timestamp in the feed by (now − header timestamp), and trip start dates by whole days.</summary>
    public static FeedMessage ShiftTo(FeedMessage feed, DateTimeOffset now)
    {
        if (!feed.Header.HasTimestamp) return feed;
        var recordedAt = DateTimeOffset.FromUnixTimeSeconds((long)feed.Header.Timestamp);
        var offset = (long)(now - recordedAt).TotalSeconds;
        var days = Melbourne.Today(now).DayNumber - Melbourne.Today(recordedAt).DayNumber;

        feed.Header.Timestamp = (ulong)now.ToUnixTimeSeconds();
        foreach (var entity in feed.Entity)
        {
            if (entity.TripUpdate is { } tu)
            {
                if (tu.HasTimestamp) tu.Timestamp = (ulong)((long)tu.Timestamp + offset);
                if (tu.Trip is { HasStartDate: true } trip)
                    trip.StartDate = Melbourne.ParseGtfsDate(trip.StartDate).AddDays(days).ToString("yyyyMMdd");
                foreach (var stu in tu.StopTimeUpdate)
                {
                    if (stu.Arrival is { HasTime: true } a) a.Time += offset;
                    if (stu.Departure is { HasTime: true } d) d.Time += offset;
                }
            }
            if (entity.Alert is { } alert)
            {
#pragma warning disable CS0612 // producers still send the deprecated active_period
                foreach (var range in alert.ActivePeriod.Concat(alert.ImpactPeriod).Concat(alert.CommunicationPeriod))
#pragma warning restore CS0612
                {
                    if (range.HasStart) range.Start = (ulong)((long)range.Start + offset);
                    if (range.HasEnd) range.End = (ulong)((long)range.End + offset);
                }
            }
        }
        return feed;
    }
}
