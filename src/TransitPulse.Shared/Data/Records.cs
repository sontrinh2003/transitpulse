namespace TransitPulse.Data;

public sealed record StationInfo(string StationId, string Name, double Lat, double Lon);

public sealed record LineInfo(string RouteId, string Name, IReadOnlyList<StationInfo> Stations);

public sealed record ScheduledStop(string TripId, string RouteId, string Headsign, DateOnly ServiceDate,
    DateTimeOffset ScheduledAt);

public sealed record NearbyRoute(string RouteName, string Mode, int DistanceMetres);

public sealed record Observation(DateOnly ServiceDate, string TripId, string StationId, string RouteId,
    int DelaySeconds, DateTimeOffset ObservedAt);

public sealed record WorkerStatus(DateTimeOffset? LastSuccess, string? LastError, DateTimeOffset? LastErrorAt);
