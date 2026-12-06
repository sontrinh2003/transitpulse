using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using TransitPulse;
using TransitPulse.Data;
using TransitPulse.Importer;

// TransitPulse Importer: applies database migrations and loads the static timetable.
// Runs once and exits: 0 on success, 1 on failure.
//   TransitPulse.Importer [migrate|import|all]   (default: all)

using var loggerFactory = LoggerFactory.Create(b => b.AddJsonConsole());
var log = loggerFactory.CreateLogger("Importer");

var command = args.FirstOrDefault()?.ToLowerInvariant() ?? "all";
if (command is not ("migrate" or "import" or "all"))
{
    log.LogError("Unknown command {Command}; expected migrate, import or all", command);
    return 1;
}

// Not disposed: the exit handlers below can still fire after Main returns.
var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
AppDomain.CurrentDomain.ProcessExit += (_, _) => cts.Cancel();

try
{
    var settings = Settings.Load(new ConfigurationBuilder().AddEnvironmentVariables().Build());

    if (command is "migrate" or "all")
    {
        var applied = await Migrator.ApplyAsync(settings.PostgresConnection, cts.Token);
        log.LogInformation("Migrations applied: {Applied}", applied.Count == 0 ? "none (up to date)" : string.Join(", ", applied));
    }

    if (command is "import" or "all")
    {
        log.LogInformation("Importing GTFS from {Source}", settings.GtfsSource);
        await using var db = Db.Create(settings.PostgresConnection);
        using var source = await GtfsSource.OpenAsync(settings.GtfsSource, cts.Token);
        var result = await GtfsImporter.ImportAsync(source, db, cts.Token);
        foreach (var warning in result.Warnings) log.LogWarning("{Warning}", warning);
        log.LogInformation(
            "Import complete: {Lines} lines, {Stations} stations, {Trips} trips, {StopTimes} stop times, {TramStops} tram stops, {BusStops} bus stops",
            result.Lines, result.Stations, result.Trips, result.StopTimes, result.TramStops, result.BusStops);
    }
    return 0;
}
catch (Exception ex) when (ex is SettingsException or GtfsImportException)
{
    log.LogError("{Error}", ex.Message);
    return 1;
}
catch (Exception ex)
{
    log.LogError(ex, "Importer failed");
    return 1;
}
