using System.Net.Http.Json;
using System.Text.Json;
using TransitPulse.Worker;

namespace TransitPulse.Tests.Worker;

public class WorkerHealthTests
{
    [Fact]
    public async Task Health_LiveAndStatus()
    {
        var state = new WorkerState { HoldsLock = true, LastSuccess = DateTimeOffset.Parse("2026-12-06T07:00:00Z") };
        await using var app = HealthEndpoint.Build(port: 0, state);
        await app.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            // The Worker listens on 0.0.0.0 (all addresses); a client connects to a real one.
            var port = new Uri(app.Urls.First()).Port;
            using var http = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}") };
            (await http.GetAsync("/health/live")).StatusCode.ShouldBe(System.Net.HttpStatusCode.OK);
            var status = await http.GetFromJsonAsync<JsonElement>("/health/status");
            status.GetProperty("holdsLock").GetBoolean().ShouldBeTrue();
            status.GetProperty("lastSuccess").GetDateTimeOffset().ShouldBe(state.LastSuccess.Value);
        }
        finally { await app.StopAsync(); }
    }
}
