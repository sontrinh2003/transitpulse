using System.Text.Json;
using System.Text.Json.Serialization;
using StackExchange.Redis;
using TransitPulse;
using TransitPulse.Api;
using TransitPulse.Api.Endpoints;
using TransitPulse.Data;
using TransitPulse.Snapshot;

// TransitPulse API: read-only JSON for the dashboard. Listens where ASPNETCORE_URLS / ASPNETCORE_HTTP_PORTS say.
var builder = WebApplication.CreateSlimBuilder(args);
builder.Logging.ClearProviders().AddJsonConsole().AddFilter("Microsoft.AspNetCore", LogLevel.Warning);

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
    o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
});

builder.Services.AddSingleton(sp => Settings.Load(sp.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(sp => Db.Create(sp.GetRequiredService<Settings>().PostgresConnection));
builder.Services.AddSingleton<IConnectionMultiplexer>(sp =>
{
    // Start even when Redis is down, and fail fast per request so the Postgres fallback is quick.
    var options = ConfigurationOptions.Parse(sp.GetRequiredService<Settings>().RedisConnection);
    options.AbortOnConnectFail = false;
    options.ConnectTimeout = 1000;
    options.AsyncTimeout = 1000;
    options.SyncTimeout = 1000;
    options.BacklogPolicy = BacklogPolicy.FailFast;
    return ConnectionMultiplexer.Connect(options);
});
builder.Services.AddSingleton(sp => new PostgresSnapshotStore(sp.GetRequiredService<Npgsql.NpgsqlDataSource>()));
builder.Services.AddSingleton<SnapshotReader>();
builder.Services.AddSingleton(sp => new StaticDataRepository(sp.GetRequiredService<Npgsql.NpgsqlDataSource>()));
builder.Services.AddSingleton(sp => new ObservationRepository(sp.GetRequiredService<Npgsql.NpgsqlDataSource>()));

var app = builder.Build();

// Fail at startup, not on the first request, if configuration is invalid.
var settings = app.Services.GetRequiredService<Settings>();
app.Logger.LogInformation("API starting: {Settings}", settings.ToSafeString());

app.MapHealth();
app.MapLines();
app.MapStops();

app.Run();
