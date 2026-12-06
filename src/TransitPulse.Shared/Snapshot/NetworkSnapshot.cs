using System.Text.Json;
using System.Text.Json.Serialization;
using TransitPulse.Data;
using TransitPulse.Domain;
using TransitPulse.Feeds;

namespace TransitPulse.Snapshot;

/// <summary>Everything the dashboard shows "right now", computed by the Worker on each poll.</summary>
public sealed record NetworkSnapshot(
    DateTimeOffset GeneratedAt,
    IReadOnlyList<LineSnapshot> Lines,
    IReadOnlyDictionary<string, int> StopDelays, // key: "tripId|stationId"
    IReadOnlyList<string> CancelledTrips)
{
    /// <summary>True when the Worker is replaying sample feeds: the dashboard must say so.</summary>
    public bool IsSample { get; init; }

    public static string StopDelayKey(string tripId, string stationId) => $"{tripId}|{stationId}";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static NetworkSnapshot? FromJson(string json) => JsonSerializer.Deserialize<NetworkSnapshot>(json, Json);
}

public sealed record LineSnapshot(
    string RouteId,
    string Name,
    LineStatus Status,
    IReadOnlyList<StationInfo> Stations,
    IReadOnlyList<SectionSnapshot> Sections,
    IReadOnlyList<LineAlert> Alerts);

public sealed record SectionSnapshot(string FromStation, string ToStation, SectionState State, double? AvgDelayMinutes);
