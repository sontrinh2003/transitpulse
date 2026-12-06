using Microsoft.Extensions.Configuration;

namespace TransitPulse.Tests;

public class SettingsTests
{
    private static Settings Load(params (string Key, string Value)[] values) =>
        Settings.Load(new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build());

    [Fact]
    public void Load_Empty_UsesDefaults()
    {
        var s = Load();
        s.PostgresConnection.ShouldBe("Host=localhost;Database=transitpulse;Username=transitpulse;Password=transitpulse");
        s.RedisConnection.ShouldBe("localhost:6379");
        s.TransitApiKey.ShouldBeNull();
        s.FeedMode.ShouldBe(FeedMode.Replay);
        s.ReplayDir.ShouldBe("samples/feeds");
        s.PollIntervalSeconds.ShouldBe(30);
        s.HistoryRetentionDays.ShouldBe(14);
        s.WorkerHealthPort.ShouldBe(8081);
        s.DelayedSectionMinutes.ShouldBe(3);
        s.AlternativesThresholdMinutes.ShouldBe(15);
        s.NearbyRadiusMetres.ShouldBe(400);
        s.StaleAfterSeconds.ShouldBe(120);
        s.JourneyPlannerUrl.ShouldBe("https://www.ptv.vic.gov.au/journey");
        s.GtfsSource.ShouldBe("samples/gtfs-mini");
        s.FeedTripUpdatesUrl.ShouldBe("https://api.opendata.transport.vic.gov.au/opendata/public-transport/gtfs/realtime/v1/metro/trip-updates");
        s.FeedServiceAlertsUrl.ShouldBe("https://api.opendata.transport.vic.gov.au/opendata/public-transport/gtfs/realtime/v1/metro/service-alerts");
        s.FeedKeyHeader.ShouldBe("KeyID");
    }

    [Fact]
    public void Load_LiveWithoutKey_Throws()
    {
        var ex = Should.Throw<SettingsException>(() => Load(("FEED_MODE", "live")));
        ex.Message.ShouldContain("TRANSIT_API_KEY is required when FEED_MODE=live");
    }

    [Fact]
    public void Load_NonPositiveInterval_Throws()
    {
        var ex = Should.Throw<SettingsException>(() => Load(("POLL_INTERVAL_SECONDS", "0")));
        ex.Message.ShouldContain("POLL_INTERVAL_SECONDS");
    }

    [Fact]
    public void Load_TwoInvalid_ReportsBoth()
    {
        var ex = Should.Throw<SettingsException>(() =>
            Load(("NEARBY_RADIUS_METRES", "abc"), ("FEED_MODE", "sometimes")));
        ex.Message.ShouldContain("NEARBY_RADIUS_METRES");
        ex.Message.ShouldContain("FEED_MODE");
    }

    [Fact]
    public void ToSafeString_NeverContainsKey()
    {
        var s = Load(("FEED_MODE", "live"), ("TRANSIT_API_KEY", "abc123secret"));
        var text = s.ToSafeString();
        text.ShouldNotContain("abc123secret");
        text.ShouldContain("***");
    }

    [Fact]
    public void ToString_NeverContainsKey()
    {
        var s = Load(("TRANSIT_API_KEY", "abc123secret"));
        s.ToString().ShouldNotContain("abc123secret");
    }
}
