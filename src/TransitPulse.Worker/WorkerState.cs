namespace TransitPulse.Worker;

/// <summary>What the health endpoint reports. Kept in memory so it answers even when Postgres is down.</summary>
public sealed class WorkerState
{
    public volatile bool HoldsLock;
    public DateTimeOffset? LastSuccess { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset? LastErrorAt { get; set; }
}
