using TransitPulse.Data;
using TransitPulse.Importer;

namespace TransitPulse.Tests;

/// <summary>
/// Shapes found in Transport Victoria's real timetable that the sample data didn't have:
/// replacement-bus routes, a loop route, and "X Line" long names.
/// </summary>
public class RealGtfsShapeTests(TestDb db) : IClassFixture<TestDb>
{
    private static readonly string[] Stations = ["FSS", "RMD", "SYR", "PRA"];

    private static void Write(string dir, string file, params string[] lines) =>
        File.WriteAllLines(Path.Combine(dir, file), lines);

    /// <summary>A metro folder with: a normal line, its replacement-bus route, and a loop route.</summary>
    private static DirectoryInfo RealShapedGtfs()
    {
        var root = Directory.CreateTempSubdirectory("gtfs-real-shape");
        var metro = Directory.CreateDirectory(Path.Combine(root.FullName, "2")).FullName;
        Write(metro, "stops.txt",
            ["stop_id,stop_name,stop_lat,stop_lon,location_type,parent_station",
             .. Stations.Select((s, i) => $"vic:rail:{s},{s} Station,-37.8{i},144.9{i},1,"),
             .. Stations.Select((s, i) => $"{1000 + i},{s} Station,-37.8{i},144.9{i},,vic:rail:{s}")]);
        Write(metro, "routes.txt",
            "route_id,route_short_name,route_long_name,route_type",
            "aus:vic:vic-02-SHM:,Sandringham,Sandringham Line,400",
            "aus:vic:vic-02-SHM-R:,Replacement Bus,Sandringham Line,400",
            "aus:vic:vic-02-CCL:,City Circle,,400");
        Write(metro, "calendar.txt",
            "service_id,monday,tuesday,wednesday,thursday,friday,saturday,sunday,start_date,end_date",
            "ALL,1,1,1,1,1,1,1,20260101,20271231");
        Write(metro, "trips.txt",
            "route_id,service_id,trip_id,trip_headsign,direction_id",
            "aus:vic:vic-02-SHM:,ALL,shm-1,Prahran,0",
            "aus:vic:vic-02-SHM-R:,ALL,bus-1,Prahran,0",
            "aus:vic:vic-02-CCL:,ALL,ccl-1,Flinders Street,0");
        Write(metro, "stop_times.txt",
            ["trip_id,arrival_time,departure_time,stop_id,stop_sequence",
             .. Stations.Select((s, i) => $"shm-1,08:0{i}:00,08:0{i}:00,{1000 + i},{i + 1}"),
             .. Stations.Select((s, i) => $"bus-1,09:0{i}:00,09:0{i}:00,{1000 + i},{i + 1}"),
             "ccl-1,10:00:00,10:00:00,1000,1", "ccl-1,10:03:00,10:03:00,1001,2", "ccl-1,10:06:00,10:06:00,1000,3"]);
        return root;
    }

    private async Task<(ImportResult Result, IReadOnlyList<LineInfo> Lines)> Import()
    {
        var dir = RealShapedGtfs();
        try
        {
            using var gtfs = await GtfsSource.OpenAsync(dir.FullName);
            var result = await GtfsImporter.ImportAsync(gtfs, db.DataSource);
            return (result, await new StaticDataRepository(db.DataSource).GetLinesAsync());
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public async Task Import_ReplacementBusRoutes_AreNotLines()
    {
        var (_, lines) = await Import();
        lines.ShouldNotContain(l => l.RouteId == "aus:vic:vic-02-SHM-R:");
    }

    [Fact]
    public async Task Import_LoopRoute_SkippedWithWarning()
    {
        var (result, lines) = await Import();
        lines.ShouldNotContain(l => l.RouteId == "aus:vic:vic-02-CCL:");
        result.Warnings.ShouldContain(w => w.Contains("City Circle") && w.Contains("visits a station more than once"));
    }

    [Fact]
    public async Task Import_LineName_PrefersShortName()
    {
        var (result, lines) = await Import();
        lines.Single().Name.ShouldBe("Sandringham");
        result.Lines.ShouldBe(1);
    }
}
