namespace TransitPulse.Feeds;

/// <summary>One stop of one trip in the latest Trip Updates feed, mapped to its station.</summary>
public sealed record StopDelay(
    string TripId,
    string RouteId,
    string StopId,
    int DelaySeconds,
    DateTimeOffset? ArrivalTime,
    DateOnly? StartDate,
    bool Cancelled);

/// <summary>A section between two adjacent stations, always named in line order.</summary>
public sealed record SectionKey(string FromStation, string ToStation);

public sealed record LineAlert(
    string Id,
    string Header,
    string Description,
    IReadOnlyList<string> RouteIds,
    IReadOnlyList<string> StationIds,
    bool IsBusReplacement,
    DateTimeOffset? ActiveUntil);
