using System.Globalization;
using Npgsql;
using NpgsqlTypes;
using TransitPulse.Domain;
using TransitPulse.Time;

namespace TransitPulse.Importer;

public sealed record ImportResult(int Lines, int Stations, int Trips, int StopTimes, int TramStops, int BusStops,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Loads the static timetable: metro trains in full (lines, stations, timetable, calendar), trams and
/// buses as stop locations and the routes serving them only. Replaces all static data in one transaction.
/// </summary>
public static class GtfsImporter
{
    public const int MetroTrain = 2, Tram = 3, Bus = 4;

    private sealed record Stop(string Id, string Name, double Lat, double Lon, string? Parent);
    private sealed record Trip(string Id, string RouteId, string ServiceId, string Headsign, int Direction);
    private sealed record StopTime(string TripId, int Seq, string StationId, string Arrival);
    private sealed record SurfaceStop(string Id, string Name, double Lat, double Lon);

    public static async Task<ImportResult> ImportAsync(IGtfsSource source, NpgsqlDataSource db,
        CancellationToken ct = default)
    {
        if (!source.HasMode(MetroTrain))
            throw new GtfsImportException("GTFS source has no metro train data (folder 2)");

        var warnings = new List<string>();

        // ---- Metro train ----
        var stops = ReadAll(source, MetroTrain, "stops.txt", required: true, csv => new Stop(
            csv["stop_id"], Names.StationDisplayName(csv["stop_name"]),
            Num(csv["stop_lat"]), Num(csv["stop_lon"]),
            string.IsNullOrEmpty(csv["parent_station"]) ? null : csv["parent_station"])).ToList();
        var stationOf = stops.ToDictionary(s => s.Id, s => s.Parent ?? s.Id);
        string Station(string stopId) => stationOf.GetValueOrDefault(stopId, stopId);

        // Transport Victoria publishes each line as "Sandringham" / "Sandringham Line", plus a second
        // route per line for planned replacement buses (short name "Replacement Bus"). Lines use the
        // short name; replacement-bus routes are not lines.
        var routes = ReadAll(source, MetroTrain, "routes.txt", required: true, csv => (
                Id: csv["route_id"],
                Short: csv["route_short_name"],
                Long: csv["route_long_name"]))
            .Where(r => !r.Short.Equals("Replacement Bus", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(r => r.Id, r => string.IsNullOrEmpty(r.Short) ? r.Long : r.Short);

        var trips = ReadAll(source, MetroTrain, "trips.txt", required: true, csv => new Trip(
            csv["trip_id"], csv["route_id"], csv["service_id"], csv["trip_headsign"],
            int.TryParse(csv["direction_id"], out var d) ? d : 0)).ToDictionary(t => t.Id);

        var stopTimes = ReadAll(source, MetroTrain, "stop_times.txt", required: true, csv => new StopTime(
                csv["trip_id"], int.Parse(csv["stop_sequence"], CultureInfo.InvariantCulture),
                Station(csv["stop_id"]),
                string.IsNullOrEmpty(csv["arrival_time"]) ? csv["departure_time"] : csv["arrival_time"]))
            .Where(st => trips.ContainsKey(st.TripId) && st.Arrival.Length > 0)
            .ToList();

        var byTrip = stopTimes.GroupBy(st => st.TripId)
            .ToDictionary(g => g.Key, g => g.OrderBy(st => st.Seq).ToList());

        var calendar = ReadAll(source, MetroTrain, "calendar.txt", required: false, csv => (
            ServiceId: csv["service_id"],
            Days: new[] { "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday" }
                .Select(day => csv[day] == "1").ToArray(),
            Start: Melbourne.ParseGtfsDate(csv["start_date"]),
            End: Melbourne.ParseGtfsDate(csv["end_date"]))).ToList();

        var calendarDates = ReadAll(source, MetroTrain, "calendar_dates.txt", required: false, csv => (
            ServiceId: csv["service_id"],
            Date: Melbourne.ParseGtfsDate(csv["date"]),
            Type: short.Parse(csv["exception_type"], CultureInfo.InvariantCulture))).ToList();

        if (calendar.Count == 0 && calendarDates.Count == 0)
            throw new GtfsImportException("GTFS metro train data has neither calendar.txt nor calendar_dates.txt");

        var stopName = stops.ToDictionary(s => s.Id, s => s.Name);
        var lines = new List<(string RouteId, string Name, List<string> Stations)>();
        foreach (var (routeId, name) in routes)
        {
            var order = LineOrder(trips.Values.Where(t => t.RouteId == routeId), byTrip);
            if (order.Count < 2) continue;
            // A loop (the City Circle) can't be drawn as a line from one end to the other.
            if (order.Distinct().Count() != order.Count)
            {
                warnings.Add($"Skipped route {name} ({routeId}): its stopping pattern visits a station more than once");
                continue;
            }
            lines.Add((routeId, name, order));
        }
        if (lines.Count == 0)
            throw new GtfsImportException("GTFS metro train data produced no lines (no trips with stop times)");

        // ---- Trams and buses: stop locations and the routes that serve them ----
        var surface = new List<(string Mode, List<SurfaceStop> Stops, HashSet<(string StopId, string RouteId)> Pairs, Dictionary<string, string> RouteNames)>();
        foreach (var (folder, mode) in new[] { (Tram, "tram"), (Bus, "bus") })
        {
            if (!source.HasMode(folder))
            {
                warnings.Add($"GTFS source has no {mode} data (folder {folder}); nearby {mode} routes will be missing");
                continue;
            }
            surface.Add(ReadSurface(source, folder, mode));
        }

        // ---- Write everything in one transaction ----
        await using var conn = await db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await using (var truncate = new NpgsqlCommand(
                         "truncate stops, lines, line_stations, trips, stop_times, calendar, calendar_dates, stop_routes",
                         conn, tx))
            await truncate.ExecuteNonQueryAsync(ct);

        await Copy(conn, "copy stops (stop_id, name, lat, lon, parent_station, mode) from stdin (format binary)",
            stops, (w, s) =>
            {
                w.Write(s.Id); w.Write(s.Name); w.Write(s.Lat); w.Write(s.Lon);
                if (s.Parent is null) w.WriteNull(); else w.Write(s.Parent);
                w.Write("train");
            }, ct);

        foreach (var (mode, surfaceStops, pairs, routeNames) in surface)
        {
            // Prefix tram and bus stop IDs: they are not guaranteed to be unique across modes.
            await Copy(conn, "copy stops (stop_id, name, lat, lon, parent_station, mode) from stdin (format binary)",
                surfaceStops, (w, s) =>
                {
                    w.Write($"{mode}:{s.Id}"); w.Write(s.Name); w.Write(s.Lat); w.Write(s.Lon); w.WriteNull(); w.Write(mode);
                }, ct);
            await Copy(conn, "copy stop_routes (stop_id, route_id, route_name, mode) from stdin (format binary)",
                pairs, (w, p) =>
                {
                    w.Write($"{mode}:{p.StopId}"); w.Write(p.RouteId);
                    w.Write(routeNames.GetValueOrDefault(p.RouteId, p.RouteId)); w.Write(mode);
                }, ct);
        }

        await Copy(conn, "copy lines (route_id, name) from stdin (format binary)",
            lines, (w, l) => { w.Write(l.RouteId); w.Write(l.Name); }, ct);
        await Copy(conn, "copy line_stations (route_id, seq, station_id) from stdin (format binary)",
            lines.SelectMany(l => l.Stations.Select((s, i) => (l.RouteId, Seq: i, Station: s))),
            (w, x) => { w.Write(x.RouteId); w.Write(x.Seq); w.Write(x.Station); }, ct);

        var lineRoutes = lines.Select(l => l.RouteId).ToHashSet();
        var keptTrips = trips.Values.Where(t => lineRoutes.Contains(t.RouteId) && byTrip.ContainsKey(t.Id)).ToList();
        await Copy(conn, "copy trips (trip_id, route_id, service_id, headsign) from stdin (format binary)",
            keptTrips, (w, t) =>
            {
                var headsign = t.Headsign.Length > 0 ? t.Headsign : stopName.GetValueOrDefault(byTrip[t.Id][^1].StationId, "");
                w.Write(t.Id); w.Write(t.RouteId); w.Write(t.ServiceId); w.Write(Names.StationDisplayName(headsign));
            }, ct);
        var keptTripIds = keptTrips.Select(t => t.Id).ToHashSet();
        var keptStopTimes = stopTimes.Where(st => keptTripIds.Contains(st.TripId)).ToList();
        await Copy(conn, "copy stop_times (trip_id, stop_seq, station_id, arrival) from stdin (format binary)",
            keptStopTimes, (w, st) => { w.Write(st.TripId); w.Write(st.Seq); w.Write(st.StationId); w.Write(st.Arrival); }, ct);

        await Copy(conn, "copy calendar (service_id, days, start_date, end_date) from stdin (format binary)",
            calendar, (w, c) =>
            {
                w.Write(c.ServiceId); w.Write(c.Days, NpgsqlDbType.Array | NpgsqlDbType.Boolean);
                w.Write(c.Start, NpgsqlDbType.Date); w.Write(c.End, NpgsqlDbType.Date);
            }, ct);
        await Copy(conn, "copy calendar_dates (service_id, date, exception_type) from stdin (format binary)",
            calendarDates.DistinctBy(c => (c.ServiceId, c.Date)), (w, c) =>
            {
                w.Write(c.ServiceId); w.Write(c.Date, NpgsqlDbType.Date); w.Write(c.Type, NpgsqlDbType.Smallint);
            }, ct);

        await tx.CommitAsync(ct);

        return new ImportResult(
            Lines: lines.Count,
            Stations: lines.SelectMany(l => l.Stations).Distinct().Count(),
            Trips: keptTrips.Count,
            StopTimes: keptStopTimes.Count,
            TramStops: surface.Where(s => s.Mode == "tram").Sum(s => s.Stops.Count),
            BusStops: surface.Where(s => s.Mode == "bus").Sum(s => s.Stops.Count),
            Warnings: warnings);
    }

    /// <summary>
    /// A line's station order: the most common station sequence among its outbound (direction 0)
    /// trips, the longer one on a tie. Falls back to inbound trips, reversed.
    /// </summary>
    private static List<string> LineOrder(IEnumerable<Trip> routeTrips, Dictionary<string, List<StopTime>> byTrip)
    {
        var trips = routeTrips.Where(t => byTrip.ContainsKey(t.Id)).ToList();
        var outbound = trips.Where(t => t.Direction == 0).ToList();
        var reverse = outbound.Count == 0;
        var chosen = reverse ? trips : outbound;
        if (chosen.Count == 0) return [];

        var best = chosen
            .Select(t => Collapse(byTrip[t.Id].Select(st => st.StationId)))
            .GroupBy(p => string.Join('|', p))
            .OrderByDescending(g => g.Count())
            .ThenByDescending(g => g.First().Count)
            .First().First();
        if (reverse) best.Reverse();
        return best;
    }

    private static List<string> Collapse(IEnumerable<string> stations)
    {
        var result = new List<string>();
        foreach (var s in stations)
            if (result.Count == 0 || result[^1] != s) result.Add(s);
        return result;
    }

    private static (string Mode, List<SurfaceStop> Stops, HashSet<(string StopId, string RouteId)> Pairs, Dictionary<string, string> RouteNames)
        ReadSurface(IGtfsSource source, int folder, string mode)
    {
        var stops = ReadAll(source, folder, "stops.txt", required: true, csv => new SurfaceStop(
            csv["stop_id"], csv["stop_name"], Num(csv["stop_lat"]), Num(csv["stop_lon"]))).ToList();
        var routeNames = ReadAll(source, folder, "routes.txt", required: true, csv => (
                Id: csv["route_id"],
                Name: string.IsNullOrEmpty(csv["route_short_name"]) ? csv["route_long_name"] : csv["route_short_name"]))
            .ToDictionary(r => r.Id, r => r.Name);
        var tripRoute = ReadAll(source, folder, "trips.txt", required: true, csv => (Trip: csv["trip_id"], Route: csv["route_id"]))
            .ToDictionary(t => t.Trip, t => t.Route);

        // Stream stop_times once to learn which routes serve which stop; the times are never kept.
        var pairs = new HashSet<(string, string)>();
        foreach (var (trip, stop) in ReadAll(source, folder, "stop_times.txt", required: true,
                     csv => (Trip: csv["trip_id"], Stop: csv["stop_id"])))
            if (tripRoute.TryGetValue(trip, out var route)) pairs.Add((stop, route));

        var known = stops.Select(s => s.Id).ToHashSet();
        pairs.RemoveWhere(p => !known.Contains(p.Item1));
        return (mode, stops, pairs, routeNames);
    }

    private static IEnumerable<T> ReadAll<T>(IGtfsSource source, int folder, string file, bool required, Func<Csv, T> map)
    {
        using var reader = source.OpenFile(folder, file);
        if (reader is null)
        {
            if (required) throw new GtfsImportException($"GTFS folder {folder} is missing {file}");
            yield break;
        }
        var csv = new Csv(reader);
        while (csv.Read()) yield return map(csv);
    }

    private static double Num(string value) =>
        double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);

    private static async Task Copy<T>(NpgsqlConnection conn, string sql, IEnumerable<T> rows,
        Action<NpgsqlBinaryImporter, T> write, CancellationToken ct)
    {
        await using var importer = await conn.BeginBinaryImportAsync(sql, ct);
        foreach (var row in rows)
        {
            await importer.StartRowAsync(ct);
            write(importer, row);
        }
        await importer.CompleteAsync(ct);
    }
}
