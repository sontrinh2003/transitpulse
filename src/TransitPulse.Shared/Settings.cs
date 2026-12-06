using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace TransitPulse;

public enum FeedMode { Live, Replay }

public sealed class SettingsException(string message) : Exception(message);

/// <summary>
/// Every setting TransitPulse reads, all from environment variables (see .env.example).
/// The API key is redacted from ToString/ToSafeString so it can never reach a log.
/// </summary>
public sealed record Settings
{
    public required string PostgresConnection { get; init; }
    public required string RedisConnection { get; init; }
    public string? TransitApiKey { get; init; }
    public required FeedMode FeedMode { get; init; }
    public required string ReplayDir { get; init; }
    public required string FeedTripUpdatesUrl { get; init; }
    public required string FeedServiceAlertsUrl { get; init; }
    public required string FeedKeyHeader { get; init; }
    public required int PollIntervalSeconds { get; init; }
    public required int HistoryRetentionDays { get; init; }
    public required int WorkerHealthPort { get; init; }
    public required int DelayedSectionMinutes { get; init; }
    public required int AlternativesThresholdMinutes { get; init; }
    public required int NearbyRadiusMetres { get; init; }
    public required int StaleAfterSeconds { get; init; }
    public required string JourneyPlannerUrl { get; init; }
    public required string GtfsSource { get; init; }

    private const string MetroFeedBase =
        "https://api.opendata.transport.vic.gov.au/opendata/public-transport/gtfs/realtime/v1/metro";

    public const string DefaultPostgres =
        "Host=localhost;Database=transitpulse;Username=transitpulse;Password=transitpulse";

    public static Settings Load(IConfiguration config)
    {
        var errors = new List<string>();

        string Text(string name, string fallback) =>
            string.IsNullOrWhiteSpace(config[name]) ? fallback : config[name]!.Trim();

        string? Optional(string name) =>
            string.IsNullOrWhiteSpace(config[name]) ? null : config[name]!.Trim();

        int Positive(string name, int fallback)
        {
            var raw = config[name];
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0)
                return value;
            errors.Add($"{name} must be a positive whole number (got '{raw}')");
            return fallback;
        }

        var mode = FeedMode.Replay;
        var modeRaw = config["FEED_MODE"];
        if (!string.IsNullOrWhiteSpace(modeRaw) && !Enum.TryParse(modeRaw.Trim(), ignoreCase: true, out mode))
        {
            errors.Add($"FEED_MODE must be 'live' or 'replay' (got '{modeRaw}')");
            mode = FeedMode.Replay;
        }

        var settings = new Settings
        {
            PostgresConnection = Text("POSTGRES_CONNECTION", DefaultPostgres),
            RedisConnection = Text("REDIS_CONNECTION", "localhost:6379"),
            TransitApiKey = Optional("TRANSIT_API_KEY"),
            FeedMode = mode,
            ReplayDir = Text("REPLAY_DIR", "samples/feeds"),
            FeedTripUpdatesUrl = Text("FEED_TRIP_UPDATES_URL", $"{MetroFeedBase}/trip-updates"),
            FeedServiceAlertsUrl = Text("FEED_SERVICE_ALERTS_URL", $"{MetroFeedBase}/service-alerts"),
            // The dataset page says "KeyID"; its OpenAPI file says "Ocp-Apim-Subscription-Key".
            FeedKeyHeader = Text("FEED_KEY_HEADER", "KeyID"),
            PollIntervalSeconds = Positive("POLL_INTERVAL_SECONDS", 30),
            HistoryRetentionDays = Positive("HISTORY_RETENTION_DAYS", 14),
            WorkerHealthPort = Positive("WORKER_HEALTH_PORT", 8081),
            DelayedSectionMinutes = Positive("DELAYED_SECTION_MINUTES", 3),
            AlternativesThresholdMinutes = Positive("ALTERNATIVES_THRESHOLD_MINUTES", 15),
            NearbyRadiusMetres = Positive("NEARBY_RADIUS_METRES", 400),
            StaleAfterSeconds = Positive("STALE_AFTER_SECONDS", 120),
            JourneyPlannerUrl = Text("JOURNEY_PLANNER_URL", "https://www.ptv.vic.gov.au/journey"),
            GtfsSource = Text("GTFS_SOURCE", "samples/gtfs-mini"),
        };

        if (settings.FeedMode == FeedMode.Live && settings.TransitApiKey is null)
            errors.Add("TRANSIT_API_KEY is required when FEED_MODE=live");

        if (errors.Count > 0)
            throw new SettingsException("Invalid configuration: " + string.Join("; ", errors));

        return settings;
    }

    /// <summary>Settings as text for a startup log line, with the API key masked.</summary>
    public string ToSafeString() =>
        $"FEED_MODE={FeedMode.ToString().ToLowerInvariant()}, TRANSIT_API_KEY={(TransitApiKey is null ? "(not set)" : "***")}, " +
        $"POLL_INTERVAL_SECONDS={PollIntervalSeconds}, REPLAY_DIR={ReplayDir}, DELAYED_SECTION_MINUTES={DelayedSectionMinutes}, " +
        $"ALTERNATIVES_THRESHOLD_MINUTES={AlternativesThresholdMinutes}, NEARBY_RADIUS_METRES={NearbyRadiusMetres}, " +
        $"HISTORY_RETENTION_DAYS={HistoryRetentionDays}, WORKER_HEALTH_PORT={WorkerHealthPort}, STALE_AFTER_SECONDS={StaleAfterSeconds}";

    public override string ToString() => ToSafeString();
}
