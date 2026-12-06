using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;
using TransitPulse.Api;
using TransitPulse.Data;
using TransitPulse.Feeds;
using TransitPulse.Importer;
using TransitPulse.Snapshot;

namespace TransitPulse.Tests.Api;

public class ApiTests(TestDb db) : IClassFixture<TestDb>, IAsyncLifetime
{
    // 8:55am Melbourne on Monday 7 December.
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-06T21:55:00Z");
    private readonly TestClock _clock = new(Now);

    public async ValueTask InitializeAsync()
    {
        using (var source = await GtfsSource.OpenAsync(Path.Combine(RepoRoot.Path, "samples", "gtfs-mini")))
            await GtfsImporter.ImportAsync(source, db.DataSource);
        await db.ExecuteAsync("truncate observations, snapshot");

        var lines = await new StaticDataRepository(db.DataSource).GetLinesAsync();
        var bus = new LineAlert("bus", "Buses replace trains between South Yarra and Elsternwick", "", ["2-SHM"],
            ["vic:rail:SYR", "vic:rail:PRA", "vic:rail:WIN", "vic:rail:BCV", "vic:rail:RIP", "vic:rail:ELS"], true, null);
        var delays = new List<StopDelay>
        {
            new("2-SHM-0-090000", "2-SHM", "vic:rail:FSS", 240, null, null, false),
            new("2-FKN-0-090000", "2-FKN", "vic:rail:FSS", 0, null, null, true),
        };
        var snapshot = SnapshotBuilder.Build(lines, delays, [bus], 3, Now) with { IsSample = true };
        await new PostgresSnapshotStore(db.DataSource).SaveAsync(snapshot);
        await using var redis = await ConnectionMultiplexer.ConnectAsync(TestDb.RedisConnection);
        await new RedisSnapshotStore(redis).SaveAsync(snapshot);

        var today = new DateOnly(2026, 12, 7);
        await new ObservationRepository(db.DataSource).RecordAsync([
            new Observation(today, "a", "vic:rail:FSS", "2-SHM", 0, Now),
            new Observation(today, "b", "vic:rail:FSS", "2-SHM", 120, Now),
            new Observation(today, "c", "vic:rail:FSS", "2-SHM", 290, Now),
            new Observation(today, "d", "vic:rail:FSS", "2-SHM", 600, Now),
            new Observation(today.AddDays(-3), "e", "vic:rail:FSS", "2-SHM", 0, Now),
        ]);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private HttpClient Client(params (string Key, string Value)[] overrides)
    {
        var settings = new Dictionary<string, string>
        {
            ["POSTGRES_CONNECTION"] = db.ConnectionString,
            ["REDIS_CONNECTION"] = TestDb.RedisConnection,
        };
        foreach (var (k, v) in overrides) settings[k] = v;

        var factory = new WebApplicationFactory<ApiMarker>().WithWebHostBuilder(b =>
        {
            foreach (var (k, v) in settings) b.UseSetting(k, v);
            b.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(_clock));
        });
        return factory.CreateClient();
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    [Fact]
    public async Task Lines_ReturnsStatusAndOnTime()
    {
        var response = await Client().GetAsync("/api/lines");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var shm = (await Json(response)).EnumerateArray().Single(l => l.GetProperty("name").GetString() == "Sandringham");
        shm.GetProperty("status").GetString().ShouldBe("disrupted");
        shm.GetProperty("onTimeToday").GetDouble().ShouldBe(75.0);
        shm.GetProperty("onTime7Days").GetDouble().ShouldBe(80.0);
    }

    [Fact]
    public async Task Line_ReturnsSectionsAndSettings()
    {
        var body = await Json(await Client().GetAsync("/api/lines/2-SHM"));
        body.GetProperty("stations").GetArrayLength().ShouldBe(14);
        body.GetProperty("sections")[2].GetProperty("state").GetString().ShouldBe("busReplacement");
        body.GetProperty("alternativesThresholdMinutes").GetInt32().ShouldBe(15);
        body.GetProperty("stale").GetBoolean().ShouldBeFalse();
        body.GetProperty("generatedAt").GetDateTimeOffset().ShouldBe(Now);
        body.GetProperty("sampleData").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Line_UnknownReturns404() =>
        (await Client().GetAsync("/api/lines/nope")).StatusCode.ShouldBe(HttpStatusCode.NotFound);

    [Fact]
    public async Task Line_StaleFlag()
    {
        var client = Client();
        _clock.Now = Now.AddMinutes(10);
        (await Json(await client.GetAsync("/api/lines/2-SHM"))).GetProperty("stale").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Alternatives_BadStations400()
    {
        var response = await Client().GetAsync("/api/lines/2-SHM/alternatives?from=vic:rail:SYR&to=vic:rail:MAL");
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Alternatives_BusFirstThenNearby()
    {
        var response = await Client().GetAsync("/api/lines/2-SHM/alternatives?from=vic:rail:SYR&to=vic:rail:ELS");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var alts = (await Json(response)).EnumerateArray().ToList();
        alts[0].GetProperty("kind").GetString().ShouldBe("bus-replacement");
        alts.ShouldContain(a => a.GetProperty("text").GetString() == "Take the Frankston line from South Yarra");
        alts.ShouldContain(a => a.GetProperty("text").GetString()!.StartsWith("Tram route 6 stops about"));
        alts[^1].GetProperty("url").GetString().ShouldBe("https://www.ptv.vic.gov.au/journey");
    }

    [Fact]
    public async Task Departures_MergesDelays()
    {
        var response = await Client().GetAsync("/api/stops/vic:rail:FSS/departures");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var deps = (await Json(response)).EnumerateArray().ToList();
        var shm = deps.Single(d => d.GetProperty("tripId").GetString() == "2-SHM-0-090000");
        shm.GetProperty("lineName").GetString().ShouldBe("Sandringham");
        shm.GetProperty("headsign").GetString().ShouldBe("Sandringham");
        shm.GetProperty("delayMinutes").GetInt32().ShouldBe(4);
        shm.GetProperty("expectedAt").GetDateTimeOffset().ShouldBe(DateTimeOffset.Parse("2026-12-06T22:04:00Z"));
        deps.Single(d => d.GetProperty("tripId").GetString() == "2-FKN-0-090000").GetProperty("cancelled").GetBoolean().ShouldBeTrue();
        deps.First(d => d.GetProperty("tripId").GetString() == "2-SHM-0-091500").GetProperty("delayMinutes").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Departures_SortedByExpectedTime()
    {
        // The 9:00 Sandringham train is 4 minutes late; trains a platform board shows after it must not leave before it.
        var deps = (await Json(await Client().GetAsync("/api/stops/vic:rail:FSS/departures"))).EnumerateArray()
            .Select(d => (d.GetProperty("expectedAt").ValueKind == JsonValueKind.Null ? d.GetProperty("scheduledAt") : d.GetProperty("expectedAt")).GetDateTimeOffset())
            .ToList();
        deps.ShouldBe(deps.Order().ToList());
    }

    [Fact]
    public async Task Departures_UnknownStation404() =>
        (await Client().GetAsync("/api/stops/nowhere/departures")).StatusCode.ShouldBe(HttpStatusCode.NotFound);

    [Fact]
    public async Task Lines_RedisDown_FallsBackToPostgres()
    {
        var response = await Client(("REDIS_CONNECTION", "localhost:1")).GetAsync("/api/lines");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Json(response)).GetArrayLength().ShouldBe(2);
    }

    [Fact]
    public async Task Lines_NoSnapshot_Returns503()
    {
        await db.ExecuteAsync("truncate snapshot");
        var response = await Client(("REDIS_CONNECTION", "localhost:1")).GetAsync("/api/lines");
        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await Json(response)).GetProperty("error").GetString().ShouldBe("no data yet");
    }

    [Fact]
    public async Task Ready_AllUp_Ok()
    {
        var response = await Client().GetAsync("/health/ready");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await Json(response);
        body.GetProperty("status").GetString().ShouldBe("ok");
        body.GetProperty("snapshotAgeSeconds").GetInt32().ShouldBe(0);
    }

    [Fact]
    public async Task Ready_RedisDown_Degraded()
    {
        var response = await Client(("REDIS_CONNECTION", "localhost:1")).GetAsync("/health/ready");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Json(response)).GetProperty("status").GetString().ShouldBe("degraded");
    }

    [Fact]
    public async Task Ready_PostgresDown_503()
    {
        var response = await Client(("POSTGRES_CONNECTION", "Host=localhost;Port=1;Database=x;Username=x;Password=x;Timeout=2"))
            .GetAsync("/health/ready");
        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task Live_AlwaysOk() =>
        (await Client(("POSTGRES_CONNECTION", "Host=localhost;Port=1;Database=x;Username=x;Password=x;Timeout=2"))
            .GetAsync("/health/live")).StatusCode.ShouldBe(HttpStatusCode.OK);
}
