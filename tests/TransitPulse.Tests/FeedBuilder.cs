using TransitRealtime;

namespace TransitPulse.Tests;

/// <summary>Builds GTFS Realtime messages for tests.</summary>
public static class FeedBuilder
{
    public record StopUpdate(string StopId, int? ArrivalDelay = null, int? DepartureDelay = null, long? ArrivalTime = null);

    public static FeedMessage Feed(params FeedEntity[] entities)
    {
        var feed = new FeedMessage
        {
            Header = new FeedHeader { GtfsRealtimeVersion = "2.0", Timestamp = 1_765_000_000 },
        };
        feed.Entity.AddRange(entities);
        return feed;
    }

    public static FeedEntity Trip(string tripId, string routeId, params StopUpdate[] stops) =>
        Trip(tripId, routeId, cancelled: false, startDate: null, stops);

    public static FeedEntity Trip(string tripId, string routeId, bool cancelled, string? startDate, params StopUpdate[] stops)
    {
        var descriptor = new TripDescriptor { TripId = tripId, RouteId = routeId };
        if (cancelled) descriptor.ScheduleRelationship = TripDescriptor.Types.ScheduleRelationship.Canceled;
        if (startDate is not null) descriptor.StartDate = startDate;
        var update = new TripUpdate { Trip = descriptor };
        foreach (var s in stops)
        {
            var stu = new TripUpdate.Types.StopTimeUpdate { StopId = s.StopId };
            if (s.ArrivalDelay is not null || s.ArrivalTime is not null)
            {
                stu.Arrival = new TripUpdate.Types.StopTimeEvent();
                if (s.ArrivalDelay is { } d) stu.Arrival.Delay = d;
                if (s.ArrivalTime is { } t) stu.Arrival.Time = t;
            }
            if (s.DepartureDelay is { } dd) stu.Departure = new TripUpdate.Types.StopTimeEvent { Delay = dd };
            update.StopTimeUpdate.Add(stu);
        }
        return new FeedEntity { Id = tripId, TripUpdate = update };
    }

    public static FeedEntity Alert(string id, string header, string description, string[] routeIds, string[] stopIds,
        DateTimeOffset? start = null, DateTimeOffset? end = null)
    {
        var alert = new Alert
        {
            HeaderText = Text(header),
            DescriptionText = Text(description),
        };
        foreach (var r in routeIds) alert.InformedEntity.Add(new EntitySelector { RouteId = r });
        foreach (var s in stopIds) alert.InformedEntity.Add(new EntitySelector { StopId = s });
        if (start is not null || end is not null)
        {
            var range = new TimeRange();
            if (start is { } st) range.Start = (ulong)st.ToUnixTimeSeconds();
            if (end is { } en) range.End = (ulong)en.ToUnixTimeSeconds();
            AddPeriod(alert, range);
        }
        return new FeedEntity { Id = id, Alert = alert };
    }

#pragma warning disable CS0612 // producers still send the deprecated active_period
    private static void AddPeriod(Alert alert, TimeRange range) => alert.ActivePeriod.Add(range);
#pragma warning restore CS0612

    private static TranslatedString Text(string value)
    {
        var t = new TranslatedString();
        t.Translation.Add(new TranslatedString.Types.Translation { Text = value, Language = "en" });
        return t;
    }
}
