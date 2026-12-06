using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace TransitPulse.Worker;

/// <summary>Holds the singleton lock, then polls on the configured interval with backoff on failures.</summary>
public sealed class WorkerLoop(
    PollingService polling,
    SingletonLock singleton,
    WorkerState state,
    Settings settings,
    ILogger<WorkerLoop> log) : BackgroundService
{
    private static readonly TimeSpan StandbyRetry = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        log.LogInformation("Worker starting: {Settings}", settings.ToSafeString());
        var backoff = new Backoff(TimeSpan.FromSeconds(settings.PollIntervalSeconds));
        var standingBy = false;

        while (!stoppingToken.IsCancellationRequested)
        {
            TimeSpan wait;
            try
            {
                state.HoldsLock = await singleton.TryAcquireAsync(stoppingToken);
                if (!state.HoldsLock)
                {
                    if (!standingBy) log.LogWarning("Another worker holds the lock; standing by");
                    standingBy = true;
                    wait = StandbyRetry;
                }
                else
                {
                    if (standingBy) log.LogInformation("Lock acquired; this worker is now polling");
                    standingBy = false;
                    // Let a poll in progress finish on shutdown rather than abandoning it half-written.
                    using var pollTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                    var result = await polling.PollOnceAsync(pollTimeout.Token);
                    wait = backoff.Next(result.Success);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                log.LogError(ex, "Poll crashed");
                state.LastError = ex.Message;
                state.LastErrorAt = DateTimeOffset.UtcNow;
                wait = backoff.Next(success: false);
            }

            try { await Task.Delay(wait, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
        log.LogInformation("Worker stopping");
    }
}
