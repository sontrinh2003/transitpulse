using System.Text.RegularExpressions;
using TransitPulse.Time;
using TransitRealtime;

namespace TransitPulse.Feeds;

/// <summary>Turns raw GTFS Realtime messages into the facts the dashboard needs. Pure: no I/O.</summary>
public static partial class FeedAnalyzer
{
    public static IReadOnlyList<StopDelay> StopDelays(FeedMessage tripUpdates, Func<string, string> toStation)
    {
        var result = new List<StopDelay>();
        foreach (var entity in tripUpdates.Entity)
        {
            if (entity.TripUpdate is not { } update || update.Trip is not { } trip) continue;

            var cancelled = trip.HasScheduleRelationship &&
                            trip.ScheduleRelationship == TripDescriptor.Types.ScheduleRelationship.Canceled;
            DateOnly? startDate = trip.HasStartDate ? Melbourne.ParseGtfsDate(trip.StartDate) : null;

            if (update.StopTimeUpdate.Count == 0)
            {
                if (cancelled)
                    result.Add(new StopDelay(trip.TripId, trip.RouteId, "", 0, null, startDate, true));
                continue;
            }

            var carried = 0;
            foreach (var stu in update.StopTimeUpdate)
            {
                int delay;
                if (stu.Arrival is { HasDelay: true } arrival) delay = arrival.Delay;
                else if (stu.Departure is { HasDelay: true } departure) delay = departure.Delay;
                else delay = carried;
                carried = delay;

                DateTimeOffset? arrivalTime = stu.Arrival is { HasTime: true } a
                    ? DateTimeOffset.FromUnixTimeSeconds(a.Time)
                    : null;

                result.Add(new StopDelay(trip.TripId, trip.RouteId, toStation(stu.StopId), delay, arrivalTime,
                    startDate, cancelled));
            }
        }
        return result;
    }

    public static IReadOnlyDictionary<SectionKey, double> SectionDelays(
        IReadOnlyList<string> lineStations, IEnumerable<StopDelay> delays)
    {
        var index = new Dictionary<string, int>();
        for (var i = 0; i < lineStations.Count; i++) index.TryAdd(lineStations[i], i);

        var samples = new Dictionary<SectionKey, List<int>>();
        foreach (var trip in delays.Where(d => !d.Cancelled).GroupBy(d => d.TripId))
        {
            var stops = trip.ToList();
            for (var i = 1; i < stops.Count; i++)
            {
                if (!index.TryGetValue(stops[i - 1].StopId, out var a) ||
                    !index.TryGetValue(stops[i].StopId, out var b) ||
                    Math.Abs(a - b) != 1) continue;

                var key = new SectionKey(lineStations[Math.Min(a, b)], lineStations[Math.Max(a, b)]);
                if (!samples.TryGetValue(key, out var list)) samples[key] = list = [];
                list.Add(stops[i].DelaySeconds);
            }
        }

        return samples.ToDictionary(
            kv => kv.Key,
            kv => Math.Round(kv.Value.Average() / 60.0, 1, MidpointRounding.AwayFromZero));
    }

    public static IReadOnlyList<LineAlert> Alerts(FeedMessage serviceAlerts, Func<string, string> toStation,
        DateTimeOffset now)
    {
        var result = new List<LineAlert>();
        var nowSeconds = (ulong)now.ToUnixTimeSeconds();

        foreach (var entity in serviceAlerts.Entity)
        {
            if (entity.Alert is not { } alert) continue;

            DateTimeOffset? activeUntil = null;
            var periods = Periods(alert);
            if (periods.Count > 0)
            {
                var current = periods
                    .Where(p => (!p.HasStart || p.Start <= nowSeconds) && (!p.HasEnd || p.End > nowSeconds))
                    .ToList();
                if (current.Count == 0) continue;
                if (current.All(p => p.HasEnd))
                    activeUntil = DateTimeOffset.FromUnixTimeSeconds((long)current.Max(p => p.End));
            }

            var header = English(alert.HeaderText);
            var description = English(alert.DescriptionText);
            var routes = alert.InformedEntity.Where(e => e.HasRouteId).Select(e => e.RouteId).Distinct().ToList();
            var stations = alert.InformedEntity.Where(e => e.HasStopId).Select(e => toStation(e.StopId))
                .Distinct().ToList();

            result.Add(new LineAlert(entity.Id, header, description, routes, stations,
                IsBusReplacementText(header) || IsBusReplacementText(description), activeUntil));
        }
        return result;
    }

    /// <summary>
    /// The sections a bus-replacement alert covers: every section between its outermost stations on
    /// the line. Uses the alert's stops first. Some real alerts list junk stop IDs ("left", "1"), so
    /// when fewer than two of its stops are on the line, falls back to station names in the alert's
    /// text ("Buses replace trains between Parliament and Reservoir").
    /// </summary>
    public static IReadOnlySet<SectionKey> BusSections(IReadOnlyList<string> lineStations, LineAlert alert,
        IReadOnlyList<string>? stationNames = null)
    {
        var indices = alert.StationIds
            .Select(s => IndexOf(lineStations, s))
            .Where(i => i >= 0)
            .ToList();

        if (indices.Count < 2 && stationNames is not null)
        {
            indices = StationsNamedIn(alert.Header, stationNames);
            if (indices.Count < 2) indices = StationsNamedIn(alert.Description, stationNames);
        }

        var set = new HashSet<SectionKey>();
        if (indices.Count < 2) return set;

        for (var i = indices.Min(); i < indices.Max(); i++)
            set.Add(new SectionKey(lineStations[i], lineStations[i + 1]));
        return set;
    }

    private static int IndexOf(IReadOnlyList<string> list, string value)
    {
        for (var i = 0; i < list.Count; i++)
            if (list[i] == value) return i;
        return -1;
    }

    /// <summary>
    /// Positions on the line of stations named in the sentence of the text that describes the bus
    /// replacement. Other sentences are ignored: a real alert went on to say "A train service will
    /// operate between Flinders Street and Darling", which is where trains still run. Longer names are
    /// matched first and blanked out, so "West Footscray" isn't also counted as "Footscray".
    /// </summary>
    private static List<int> StationsNamedIn(string text, IReadOnlyList<string> stationNames)
    {
        var found = new List<int>();
        var sentence = Sentences().Split(text ?? "").FirstOrDefault(IsBusReplacementText);
        if (sentence is null) return found;

        var remaining = sentence;
        foreach (var (name, index) in stationNames
                     .Select((name, index) => (name, index))
                     .Where(x => !string.IsNullOrWhiteSpace(x.name))
                     .OrderByDescending(x => x.name.Length))
        {
            var pattern = new Regex($@"\b{Regex.Escape(name)}\b", RegexOptions.IgnoreCase);
            if (!pattern.IsMatch(remaining)) continue;
            found.Add(index);
            remaining = pattern.Replace(remaining, m => new string(' ', m.Length));
        }
        return found;
    }

    // active_period is deprecated in the latest schema but is what producers (including
    // Transport Victoria) still send; impact_period is its replacement.
    private static IReadOnlyList<TimeRange> Periods(Alert alert)
    {
#pragma warning disable CS0612
        if (alert.ActivePeriod.Count > 0) return alert.ActivePeriod;
#pragma warning restore CS0612
        return alert.ImpactPeriod;
    }

    // GTFS Realtime has no "bus replacement" effect value, so the alert text is the signal.
    private static bool IsBusReplacementText(string text) =>
        BusThenReplace().IsMatch(text) || ReplaceThenBus().IsMatch(text);

    [GeneratedRegex(@"(?<=[.!?])\s+")]
    private static partial Regex Sentences();

    [GeneratedRegex(@"\bbus(es)?\b.*\breplac", RegexOptions.IgnoreCase)]
    private static partial Regex BusThenReplace();

    [GeneratedRegex(@"\breplac\w*\b.*\bbus(es)?\b", RegexOptions.IgnoreCase)]
    private static partial Regex ReplaceThenBus();

    private static string English(TranslatedString? text)
    {
        if (text is null || text.Translation.Count == 0) return "";
        var match = text.Translation.FirstOrDefault(t => t.Language is "en" or "") ?? text.Translation[0];
        return match.Text.Trim();
    }
}
