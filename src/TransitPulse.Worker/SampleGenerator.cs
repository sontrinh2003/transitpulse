using Dapper;
using Google.Protobuf;
using Npgsql;
using TransitPulse.Data;
using TransitPulse.Time;
using TransitRealtime;

namespace TransitPulse.Worker;

/// <summary>
/// Writes synthetic feed files for replay mode, built from the timetable in Postgres: trains running
/// now with plausible delays (one line noticeably late), plus a bus replacement on the Sandringham line.
/// </summary>
public static class SampleGenerator
{
    public static async Task WriteAsync(NpgsqlDataSource db, string directory, int minutes, DateTimeOffset now,
        CancellationToken ct = default)
    {
        var repo = new StaticDataRepository(db);
        var lines = await repo.GetLinesAsync(ct);
        if (lines.Count == 0)
            throw new InvalidOperationException("No timetable in the database; run the Importer first");

        var trips = await TripsAroundAsync(db, repo, now, ct);
        var lateLine = lines.FirstOrDefault(l => l.Name == "Sandringham") ?? lines[0];
        var random = new Random(20261206);
        var lineBase = lines.ToDictionary(l => l.RouteId, l => l.RouteId == lateLine.RouteId ? 360 : random.Next(0, 150));

        var tripDir = Path.Combine(directory, "trip_updates");
        var alertDir = Path.Combine(directory, "service_alerts");
        foreach (var dir in new[] { tripDir, alertDir })
        {
            Directory.CreateDirectory(dir);
            foreach (var old in Directory.GetFiles(dir, "*.pb")) File.Delete(old);
        }

        var alert = BusReplacement(lateLine, now);
        for (var minute = 0; minute < minutes; minute++)
        {
            var at = now.AddMinutes(minute);
            var feed = NewFeed(at);
            foreach (var trip in trips)
            {
                var update = new TripUpdate
                {
                    Trip = new TripDescriptor
                    {
                        TripId = trip.TripId, RouteId = trip.RouteId, StartDate = trip.ServiceDate.ToString("yyyyMMdd"),
                    },
                };
                var delay = Math.Max(0, lineBase.GetValueOrDefault(trip.RouteId) + random.Next(-60, 90));
                for (var i = 0; i < trip.Stops.Count; i++)
                {
                    var (station, scheduled) = trip.Stops[i];
                    var stopDelay = delay + i * 10;
                    update.StopTimeUpdate.Add(new TripUpdate.Types.StopTimeUpdate
                    {
                        StopId = station,
                        Arrival = new TripUpdate.Types.StopTimeEvent
                        {
                            Delay = stopDelay, Time = scheduled.AddSeconds(stopDelay).ToUnixTimeSeconds(),
                        },
                    });
                }
                feed.Entity.Add(new FeedEntity { Id = trip.TripId, TripUpdate = update });
            }
            await File.WriteAllBytesAsync(Path.Combine(tripDir, $"{minute:000}.pb"), feed.ToByteArray(), ct);

            var alerts = NewFeed(at);
            if (alert is not null) alerts.Entity.Add(alert);
            await File.WriteAllBytesAsync(Path.Combine(alertDir, $"{minute:000}.pb"), alerts.ToByteArray(), ct);
        }
    }

    private sealed record SampleTrip(string TripId, string RouteId, DateOnly ServiceDate,
        List<(string Station, DateTimeOffset Scheduled)> Stops);

    private static async Task<List<SampleTrip>> TripsAroundAsync(NpgsqlDataSource db, StaticDataRepository repo,
        DateTimeOffset now, CancellationToken ct)
    {
        var result = new List<SampleTrip>();
        var today = Melbourne.Today(now);
        await using var conn = await db.OpenConnectionAsync(ct);
        foreach (var serviceDate in new[] { today.AddDays(-1), today })
        {
            var services = (await repo.GetActiveServicesAsync(serviceDate, ct)).ToArray();
            if (services.Length == 0) continue;
            var rows = await conn.QueryAsync<(string TripId, string RouteId, int Seq, string Station, string Arrival)>(
                new CommandDefinition("""
                    select st.trip_id, t.route_id, st.stop_seq, st.station_id, st.arrival
                    from stop_times st join trips t on t.trip_id = st.trip_id
                    where t.service_id = any(@services)
                    order by st.trip_id, st.stop_seq
                    """, new { services }, cancellationToken: ct));
            foreach (var trip in rows.GroupBy(r => (r.TripId, r.RouteId)))
            {
                var stops = trip.Select(r => (r.Station, Melbourne.ToInstant(serviceDate, Melbourne.ParseGtfsTime(r.Arrival)))).ToList();
                // Trains running in the next hour, or that started in the last 30 minutes.
                if (stops[^1].Item2 >= now.AddMinutes(-5) && stops[0].Item2 <= now.AddHours(1) && stops[0].Item2 >= now.AddMinutes(-30))
                    result.Add(new SampleTrip(trip.Key.TripId, trip.Key.RouteId, serviceDate, stops));
            }
        }
        return result;
    }

    private static FeedEntity? BusReplacement(LineInfo line, DateTimeOffset now)
    {
        var names = line.Stations.Select(s => s.Name).ToList();
        int from = names.IndexOf("South Yarra"), to = names.IndexOf("Elsternwick");
        if (from < 0 || to < 0)
        {
            if (line.Stations.Count < 8) return null;
            (from, to) = (2, 7);
        }
        var a = line.Stations[from].Name;
        var b = line.Stations[to].Name;
        var alert = new Alert
        {
            HeaderText = Text($"Buses replace trains between {a} and {b}"),
            DescriptionText = Text($"Buses replace trains between {a} and {b} due to works. Allow up to 20 minutes extra travel time."),
            Effect = Alert.Types.Effect.ReducedService,
        };
        alert.InformedEntity.Add(new EntitySelector { RouteId = line.RouteId });
        foreach (var station in line.Stations.Skip(from).Take(to - from + 1))
            alert.InformedEntity.Add(new EntitySelector { StopId = station.StationId });
#pragma warning disable CS0612 // Transport Victoria still publishes active_period
        alert.ActivePeriod.Add(new TimeRange
        {
            Start = (ulong)now.AddHours(-1).ToUnixTimeSeconds(),
            End = (ulong)now.AddHours(6).ToUnixTimeSeconds(),
        });
#pragma warning restore CS0612
        return new FeedEntity { Id = $"sample-bus-{line.RouteId}", Alert = alert };
    }

    private static FeedMessage NewFeed(DateTimeOffset at) => new()
    {
        Header = new FeedHeader
        {
            GtfsRealtimeVersion = "2.0", Incrementality = FeedHeader.Types.Incrementality.FullDataset,
            Timestamp = (ulong)at.ToUnixTimeSeconds(),
        },
    };

    private static TranslatedString Text(string value)
    {
        var t = new TranslatedString();
        t.Translation.Add(new TranslatedString.Types.Translation { Text = value, Language = "en" });
        return t;
    }
}
