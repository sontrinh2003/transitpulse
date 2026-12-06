using TransitPulse.Feeds;
using TransitPulse.Importer;
using TransitPulse.Worker;

namespace TransitPulse.Tests.Worker;

public class SampleGeneratorTests(TestDb db) : IClassFixture<TestDb>
{
    [Fact]
    public async Task GenerateSamples_ProducesReadableFeeds()
    {
        using (var source = await GtfsSource.OpenAsync(Path.Combine(RepoRoot.Path, "samples", "gtfs-mini")))
            await GtfsImporter.ImportAsync(source, db.DataSource);

        var now = DateTimeOffset.Parse("2026-12-06T22:00:00Z"); // 9am Melbourne
        var dir = Directory.CreateTempSubdirectory("samples");
        try
        {
            await SampleGenerator.WriteAsync(db.DataSource, dir.FullName, minutes: 3, now);

            Directory.GetFiles(Path.Combine(dir.FullName, "trip_updates")).Length.ShouldBe(3);
            Directory.GetFiles(Path.Combine(dir.FullName, "service_alerts")).Length.ShouldBe(3);

            var fetch = await new ReplayFeedSource(dir.FullName, new TestClock(now)).FetchAsync(CancellationToken.None);
            fetch.Error.ShouldBeNull();
            FeedAnalyzer.StopDelays(fetch.TripUpdates!, s => s).ShouldNotBeEmpty();
            var alert = FeedAnalyzer.Alerts(fetch.Alerts!, s => s, now).Single();
            alert.IsBusReplacement.ShouldBeTrue();
            alert.Header.ShouldBe("Buses replace trains between South Yarra and Elsternwick");
            alert.RouteIds.ShouldBe(["2-SHM"]);
        }
        finally { dir.Delete(true); }
    }
}
