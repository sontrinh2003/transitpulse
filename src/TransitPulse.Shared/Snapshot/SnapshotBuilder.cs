using TransitPulse.Data;
using TransitPulse.Domain;
using TransitPulse.Feeds;

namespace TransitPulse.Snapshot;

public static class SnapshotBuilder
{
    public static NetworkSnapshot Build(
        IReadOnlyList<LineInfo> lines,
        IReadOnlyList<StopDelay> delays,
        IReadOnlyList<LineAlert> alerts,
        int delayedThresholdMinutes,
        DateTimeOffset now)
    {
        var lineSnapshots = new List<LineSnapshot>();
        foreach (var line in lines)
        {
            var stationIds = line.Stations.Select(s => s.StationId).ToList();
            var stationNames = line.Stations.Select(s => s.Name).ToList();
            var onLine = stationIds.ToHashSet();

            var sectionDelays = FeedAnalyzer.SectionDelays(stationIds, delays.Where(d => d.RouteId == line.RouteId));

            // An alert that names routes applies to those routes only; one that names only stops
            // applies to every line through them (a lift outage at Richmond affects both lines).
            var lineAlerts = alerts.Where(a => a.RouteIds.Count > 0
                    ? a.RouteIds.Contains(line.RouteId)
                    : a.StationIds.Any(onLine.Contains))
                .ToList();

            var busSections = lineAlerts.Where(a => a.IsBusReplacement)
                .SelectMany(a => FeedAnalyzer.BusSections(stationIds, a, stationNames))
                .ToHashSet();

            var sections = new List<SectionSnapshot>();
            for (var i = 0; i + 1 < stationIds.Count; i++)
            {
                var key = new SectionKey(stationIds[i], stationIds[i + 1]);
                double? avg = sectionDelays.TryGetValue(key, out var v) ? v : null;
                sections.Add(new SectionSnapshot(key.FromStation, key.ToStation,
                    Sections.Classify(busSections.Contains(key), avg, delayedThresholdMinutes), avg));
            }

            lineSnapshots.Add(new LineSnapshot(line.RouteId, line.Name,
                Sections.LineStatusOf(sections.Select(s => s.State)), line.Stations, sections, lineAlerts));
        }

        var stopDelays = new Dictionary<string, int>();
        foreach (var d in delays.Where(d => !d.Cancelled && d.StopId.Length > 0))
            stopDelays[NetworkSnapshot.StopDelayKey(d.TripId, d.StopId)] = d.DelaySeconds;

        var cancelled = delays.Where(d => d.Cancelled).Select(d => d.TripId).Distinct().ToList();

        return new NetworkSnapshot(now, lineSnapshots, stopDelays, cancelled);
    }
}
