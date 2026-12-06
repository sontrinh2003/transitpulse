using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using TransitPulse;
using TransitPulse.Data;
using TransitPulse.Snapshot;
using TransitPulse.Worker;

// TransitPulse Worker: polls the live (or replayed) feeds and keeps the dashboard snapshot current.
//   TransitPulse.Worker                                   run the poller (health on WORKER_HEALTH_PORT)
//   TransitPulse.Worker generate-samples [--out DIR] [--minutes N]   write synthetic replay feeds

Settings settings;
try
{
    settings = Settings.Load(new ConfigurationBuilder().AddEnvironmentVariables().Build());
}
catch (SettingsException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

if (args.FirstOrDefault() == "generate-samples")
{
    using var loggerFactory = LoggerFactory.Create(b => b.AddJsonConsole());
    var log = loggerFactory.CreateLogger("SampleGenerator");
    var outDir = Option("--out") ?? settings.ReplayDir;
    var minutes = int.TryParse(Option("--minutes"), out var m) && m > 0 ? m : 10;
    try
    {
        await using var db = Db.Create(settings.PostgresConnection);
        await SampleGenerator.WriteAsync(db, outDir, minutes, DateTimeOffset.UtcNow);
        log.LogInformation("Wrote {Minutes} minutes of sample feeds to {Dir}", minutes, outDir);
        return 0;
    }
    catch (Exception ex)
    {
        log.LogError("{Error}", ex.Message);
        return 1;
    }
}

var builder = WebApplication.CreateSlimBuilder(args);
builder.Logging.ClearProviders().AddJsonConsole().AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
builder.WebHost.UseUrls($"http://0.0.0.0:{settings.WorkerHealthPort}");
builder.Services.AddSingleton(settings);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<WorkerState>();
builder.Services.AddSingleton(_ => Db.Create(settings.PostgresConnection));
builder.Services.AddSingleton(_ => new SingletonLock(settings.PostgresConnection));
builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
{
    // Don't fail startup when Redis is down: the snapshot still goes to Postgres.
    var options = ConfigurationOptions.Parse(settings.RedisConnection);
    options.AbortOnConnectFail = false;
    return ConnectionMultiplexer.Connect(options);
});
builder.Services.AddSingleton<ISnapshotStore>(sp => new RedisSnapshotStore(sp.GetRequiredService<IConnectionMultiplexer>()));
builder.Services.AddSingleton<IFeedSource>(sp => settings.FeedMode == FeedMode.Live
    ? new LiveFeedSource(new HttpClient(), settings)
    : new ReplayFeedSource(settings.ReplayDir, sp.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton<PollingService>();
builder.Services.AddHostedService<WorkerLoop>();

var app = builder.Build();
HealthEndpoint.Map(app, app.Services.GetRequiredService<WorkerState>());
await app.RunAsync();
return 0;

string? Option(string name)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}
