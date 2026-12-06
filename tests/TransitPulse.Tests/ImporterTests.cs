using System.IO.Compression;
using TransitPulse.Data;
using TransitPulse.Importer;

namespace TransitPulse.Tests;

public class ImporterTests(TestDb db) : IClassFixture<TestDb>
{
    private static string Mini => Path.Combine(RepoRoot.Path, "samples", "gtfs-mini");

    private async Task<ImportResult> Import(string source)
    {
        using var gtfs = await GtfsSource.OpenAsync(source);
        return await GtfsImporter.ImportAsync(gtfs, db.DataSource);
    }

    [Fact]
    public async Task Import_Mini_LoadsTwoLinesInOrder()
    {
        var result = await Import(Mini);
        result.Lines.ShouldBe(2);
        result.Stations.ShouldBe(19);

        var lines = await new StaticDataRepository(db.DataSource).GetLinesAsync();
        var sandringham = lines.Single(l => l.Name == "Sandringham");
        sandringham.Stations.Count.ShouldBe(14);
        sandringham.Stations[0].Name.ShouldBe("Flinders Street");
        sandringham.Stations[^1].Name.ShouldBe("Sandringham");
    }

    [Fact]
    public async Task Import_PlatformStops_MapToParentStation()
    {
        await Import(Mini);
        var repo = new StaticDataRepository(db.DataSource);
        (await repo.GetPlatformToStationAsync())["vic:rail:FSS:P1"].ShouldBe("vic:rail:FSS");

        // Timetable rows are stored against stations, so a station's departures are found.
        var from = Time.Melbourne.ToInstant(new DateOnly(2026, 12, 7), TimeSpan.FromHours(8));
        var deps = await repo.GetScheduledDeparturesAsync("vic:rail:FSS", from, TimeSpan.FromMinutes(30));
        deps.Count.ShouldBeGreaterThan(0);
        deps.ShouldAllBe(d => d.Headsign == "Sandringham" || d.Headsign == "Caulfield");
    }

    [Fact]
    public async Task Import_TramAndBusRoutesNear()
    {
        await Import(Mini);
        var near = await new StaticDataRepository(db.DataSource).GetRoutesNearAsync(-37.8663, 145.0293, 400);
        near.Select(r => r.RouteName).ShouldContain("72");
        near.Select(r => r.RouteName).ShouldContain("624");
        near.Select(r => r.RouteName).ShouldNotContain("75");
    }

    [Fact]
    public async Task Import_NestedInnerZip_IsRead()
    {
        var dir = Directory.CreateTempSubdirectory("gtfs-nested");
        try
        {
            var outer = Path.Combine(dir.FullName, "gtfs.zip");
            await using (var outerStream = File.Create(outer))
            using (var outerZip = new ZipArchive(outerStream, ZipArchiveMode.Create))
            {
                foreach (var mode in new[] { "2", "3", "4" })
                {
                    var entry = outerZip.CreateEntry($"{mode}/google_transit.zip");
                    await using var entryStream = entry.Open();
                    using var inner = new ZipArchive(entryStream, ZipArchiveMode.Create);
                    foreach (var file in Directory.GetFiles(Path.Combine(Mini, mode)))
                        inner.CreateEntryFromFile(file, Path.GetFileName(file));
                }
            }
            var result = await Import(outer);
            result.Lines.ShouldBe(2);
            result.TramStops.ShouldBe(3);
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public async Task Import_MissingModeFolder_FailsWithMessage()
    {
        var dir = Directory.CreateTempSubdirectory("gtfs-tram-only");
        try
        {
            Directory.CreateDirectory(Path.Combine(dir.FullName, "3"));
            foreach (var file in Directory.GetFiles(Path.Combine(Mini, "3")))
                File.Copy(file, Path.Combine(dir.FullName, "3", Path.GetFileName(file)));
            var ex = await Should.ThrowAsync<GtfsImportException>(() => Import(dir.FullName));
            ex.Message.ShouldContain("GTFS source has no metro train data (folder 2)");
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public async Task Import_MissingTramFolder_WarnsAndContinues()
    {
        var dir = Directory.CreateTempSubdirectory("gtfs-no-tram");
        try
        {
            foreach (var mode in new[] { "2", "4" })
            {
                Directory.CreateDirectory(Path.Combine(dir.FullName, mode));
                foreach (var file in Directory.GetFiles(Path.Combine(Mini, mode)))
                    File.Copy(file, Path.Combine(dir.FullName, mode, Path.GetFileName(file)));
            }
            var result = await Import(dir.FullName);
            result.Lines.ShouldBe(2);
            result.Warnings.ShouldContain("GTFS source has no tram data (folder 3); nearby tram routes will be missing");
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public async Task Import_RunTwice_ReplacesData()
    {
        await Import(Mini);
        await Import(Mini);
        (await new StaticDataRepository(db.DataSource).GetLinesAsync()).Count.ShouldBe(2);
    }
}
