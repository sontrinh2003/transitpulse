using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace TransitPulse.Worker;

/// <summary>A small HTTP port so an orchestrator can check the Worker like any other service.</summary>
public static class HealthEndpoint
{
    public static WebApplication Build(int port, WorkerState state)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
        var app = builder.Build();
        Map(app, state);
        return app;
    }

    public static void Map(WebApplication app, WorkerState state)
    {
        app.MapGet("/health/live", () => Results.Ok(new { status = "ok" }));
        app.MapGet("/health/status", () => Results.Ok(new
        {
            holdsLock = state.HoldsLock,
            lastSuccess = state.LastSuccess,
            lastError = state.LastError,
            lastErrorAt = state.LastErrorAt,
        }));
    }
}
