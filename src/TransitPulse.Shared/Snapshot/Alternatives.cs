using TransitPulse.Data;
using TransitPulse.Domain;

namespace TransitPulse.Snapshot;

public sealed record Alternative(string Kind, string Text, string? Url);

/// <summary>A tram or bus route near one of the affected stations.</summary>
public sealed record NearbyOption(string StationName, NearbyRoute Route);

/// <summary>
/// What to do instead when a stretch is replaced by buses or badly delayed. Never states a time:
/// we have no live tram or bus data, so suggestions say what is nearby, not when it comes.
/// </summary>
public static class Alternatives
{
    public const int MaxNearby = 8;

    public static IReadOnlyList<Alternative> For(
        LineSnapshot line, string fromStation, string toStation,
        IReadOnlyList<LineSnapshot> allLines, IReadOnlyList<NearbyOption> nearby,
        int radiusMetres, string plannerUrl)
    {
        var ids = line.Stations.Select(s => s.StationId).ToList();
        int a = ids.IndexOf(fromStation), b = ids.IndexOf(toStation);
        if (a < 0 || b < 0) throw new ArgumentException("Both stations must be on the line");
        (a, b) = (Math.Min(a, b), Math.Max(a, b));
        var from = line.Stations[a];
        var to = line.Stations[b];

        var result = new List<Alternative>();

        var stretch = ids.GetRange(a, b - a + 1).ToHashSet();
        if (line.Sections.Any(s => s.State == SectionState.BusReplacement &&
                                   stretch.Contains(s.FromStation) && stretch.Contains(s.ToStation)))
            result.Add(new Alternative("bus-replacement", $"Replacement buses run between {from.Name} and {to.Name}", null));

        foreach (var other in allLines.Where(l => l.RouteId != line.RouteId))
        {
            var best = other.Stations
                .SelectMany(s => new[] { from, to }.Select(end => (Station: s,
                    Distance: s.StationId == end.StationId ? 0 : Geo.DistanceMetres(s.Lat, s.Lon, end.Lat, end.Lon))))
                .Where(x => x.Distance <= radiusMetres)
                .OrderBy(x => x.Distance)
                .FirstOrDefault();
            if (best.Station is null) continue;

            var status = other.Status switch
            {
                LineStatus.Delayed => " (currently delayed)",
                LineStatus.Disrupted => " (currently disrupted)",
                _ => "",
            };
            result.Add(new Alternative("train", $"Take the {other.Name} line from {best.Station.Name}{status}", null));
        }

        foreach (var option in nearby
                     .GroupBy(n => (n.Route.RouteName, n.Route.Mode))
                     .Select(g => g.MinBy(n => n.Route.DistanceMetres)!)
                     .OrderBy(n => n.Route.DistanceMetres)
                     .Take(MaxNearby))
        {
            var mode = option.Route.Mode == "tram" ? "Tram" : "Bus";
            var metres = Math.Max(50, (int)Math.Round(option.Route.DistanceMetres / 50.0) * 50);
            result.Add(new Alternative("nearby",
                $"{mode} route {option.Route.RouteName} stops about {metres} m from {option.StationName}", null));
        }

        result.Add(new Alternative("planner", "Plan a door-to-door trip with the official journey planner", plannerUrl));
        return result;
    }
}
