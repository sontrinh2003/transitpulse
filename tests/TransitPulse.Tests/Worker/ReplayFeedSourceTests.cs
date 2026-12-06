using Google.Protobuf;
using TransitPulse.Worker;
using TransitRealtime;
using static TransitPulse.Tests.FeedBuilder;

namespace TransitPulse.Tests.Worker;

public class ReplayFeedSourceTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-12-06T07:00:00Z");

    private static DirectoryInfo WriteFeeds(params (FeedMessage Trips, FeedMessage Alerts)[] files)
    {
        var dir = Directory.CreateTempSubdirectory("replay");
        Directory.CreateDirectory(Path.Combine(dir.FullName, "trip_updates"));
        Directory.CreateDirectory(Path.Combine(dir.FullName, "service_alerts"));
        for (var i = 0; i < files.Length; i++)
        {
            File.WriteAllBytes(Path.Combine(dir.FullName, "trip_updates", $"{i:000}.pb"), files[i].Trips.ToByteArray());
            File.WriteAllBytes(Path.Combine(dir.FullName, "service_alerts", $"{i:000}.pb"), files[i].Alerts.ToByteArray());
        }
        return dir;
    }

    private static FeedMessage At(DateTimeOffset t, params FeedEntity[] entities)
    {
        var feed = Feed(entities);
        feed.Header.Timestamp = (ulong)t.ToUnixTimeSeconds();
        return feed;
    }

    [Fact]
    public async Task Replay_ShiftsTimesToNow()
    {
        var trips = At(T0, Trip("t1", "r1", cancelled: false, startDate: "20261206",
            new StopUpdate("FSS", ArrivalDelay: 60, ArrivalTime: T0.AddSeconds(120).ToUnixTimeSeconds())));
        var alerts = At(T0, Alert("a1", "Works", "", ["r1"], [], T0.AddHours(-1), T0.AddHours(2)));
        var dir = WriteFeeds((trips, alerts));
        try
        {
            var now = T0.AddDays(2).AddHours(1);
            var fetch = await new ReplayFeedSource(dir.FullName, new TestClock(now)).FetchAsync(CancellationToken.None);

            fetch.Error.ShouldBeNull();
            fetch.TripUpdates!.Header.Timestamp.ShouldBe((ulong)now.ToUnixTimeSeconds());
            var stu = fetch.TripUpdates.Entity[0].TripUpdate.StopTimeUpdate[0];
            stu.Arrival.Time.ShouldBe(now.AddSeconds(120).ToUnixTimeSeconds());
            stu.Arrival.Delay.ShouldBe(60);
            fetch.TripUpdates.Entity[0].TripUpdate.Trip.StartDate.ShouldBe("20261208");
            var period = TransitPulse.Feeds.FeedAnalyzer.Alerts(fetch.Alerts!, s => s, now).Single();
            period.ActiveUntil.ShouldBe(now.AddHours(2));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task Replay_CyclesThroughFiles()
    {
        var dir = WriteFeeds(
            (At(T0, Trip("first", "r1", new StopUpdate("FSS"))), At(T0)),
            (At(T0.AddMinutes(1), Trip("second", "r1", new StopUpdate("FSS"))), At(T0.AddMinutes(1))));
        try
        {
            var source = new ReplayFeedSource(dir.FullName, new TestClock(T0));
            var ids = new List<string>();
            for (var i = 0; i < 3; i++)
                ids.Add((await source.FetchAsync(CancellationToken.None)).TripUpdates!.Entity[0].Id);
            ids.ShouldBe(["first", "second", "first"]);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task Replay_EmptyDirectory_ReturnsError()
    {
        var dir = Directory.CreateTempSubdirectory("replay-empty");
        try
        {
            var fetch = await new ReplayFeedSource(dir.FullName, new TestClock(T0)).FetchAsync(CancellationToken.None);
            fetch.Error.ShouldNotBeNull();
            fetch.Error.ShouldContain("No replay feeds");
        }
        finally { dir.Delete(true); }
    }
}
