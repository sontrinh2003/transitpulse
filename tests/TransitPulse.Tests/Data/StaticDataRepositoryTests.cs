using TransitPulse.Data;

namespace TransitPulse.Tests.Data;

public class StaticDataRepositoryTests(TestDb db) : IClassFixture<TestDb>, IAsyncLifetime
{
    public async ValueTask InitializeAsync()
    {
        await db.ExecuteAsync("""
            truncate stops, lines, line_stations, trips, stop_times, calendar, calendar_dates, stop_routes;
            insert into stops values
              ('FSS','Flinders Street',-37.8183,144.9671,null,'train'),
              ('FSS-P1','Flinders Street Platform 1',-37.8183,144.9671,'FSS','train'),
              ('RMD','Richmond',-37.8240,144.9900,null,'train'),
              ('MAL','Malvern',-37.8663,145.0293,null,'train'),
              ('T-MAL','Glenferrie Rd/Malvern Rd',-37.8665,145.0310,null,'tram'),
              ('T-FAR','Far away stop',-37.9000,145.2000,null,'tram'),
              ('B-MAL','Malvern Station/Glenferrie Rd',-37.8668,145.0280,null,'bus');
            insert into stop_routes values
              ('T-MAL','tram-72','72','tram'), ('T-FAR','tram-6','6','tram'), ('B-MAL','bus-216','216','bus');
            insert into lines values ('r1','Sandringham');
            insert into line_stations values ('r1',0,'FSS'),('r1',1,'RMD');
            insert into calendar values
              ('ALL', '{t,t,t,t,t,t,t}', '2026-01-01', '2027-12-31'),
              ('WKD', '{t,t,t,t,t,f,f}', '2026-01-01', '2027-12-31');
            insert into calendar_dates values ('WKD','2026-12-12',1), ('WKD','2026-12-08',2);
            insert into trips values ('late','r1','ALL','Sandringham'), ('wk','r1','WKD','Sandringham');
            insert into stop_times values
              ('late',0,'FSS','25:10:00'), ('late',1,'RMD','25:14:00'),
              ('wk',0,'FSS','10:00:00'),   ('wk',1,'RMD','10:04:00');
            """);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Lines_ReturnStationsInOrder()
    {
        var lines = await new StaticDataRepository(db.DataSource).GetLinesAsync();
        var line = lines.Single();
        line.Name.ShouldBe("Sandringham");
        line.Stations.Select(s => s.StationId).ShouldBe(["FSS", "RMD"]);
        line.Stations[0].Name.ShouldBe("Flinders Street");
    }

    [Fact]
    public async Task PlatformToStation_MapsPlatformsAndStations()
    {
        var map = await new StaticDataRepository(db.DataSource).GetPlatformToStationAsync();
        map["FSS-P1"].ShouldBe("FSS");
        map["FSS"].ShouldBe("FSS");
        map.ContainsKey("T-MAL").ShouldBeFalse();
    }

    [Fact]
    public async Task Departures_After24h_UsePreviousServiceDate()
    {
        // 01:05 on 7 Dec in Melbourne = 14:05Z on 6 Dec.
        var from = DateTimeOffset.Parse("2026-12-06T14:05:00Z");
        var deps = await new StaticDataRepository(db.DataSource).GetScheduledDeparturesAsync("FSS", from, TimeSpan.FromMinutes(60));
        var dep = deps.Single();
        dep.TripId.ShouldBe("late");
        dep.ServiceDate.ShouldBe(new DateOnly(2026, 12, 6));
        dep.ScheduledAt.ShouldBe(DateTimeOffset.Parse("2026-12-06T14:10:00Z"));
    }

    [Fact]
    public async Task Departures_RespectsCalendarAndExceptions()
    {
        var repo = new StaticDataRepository(db.DataSource);
        async Task<bool> WeekdayTripOn(string date)
        {
            var from = Time.Melbourne.ToInstant(DateOnly.Parse(date), TimeSpan.FromHours(9.5));
            return (await repo.GetScheduledDeparturesAsync("FSS", from, TimeSpan.FromMinutes(60))).Any(d => d.TripId == "wk");
        }
        (await WeekdayTripOn("2026-12-07")).ShouldBeTrue();   // Monday
        (await WeekdayTripOn("2026-12-08")).ShouldBeFalse();  // Tuesday, removed by exception
        (await WeekdayTripOn("2026-12-12")).ShouldBeTrue();   // Saturday, added by exception
        (await WeekdayTripOn("2026-12-13")).ShouldBeFalse();  // Sunday
    }

    [Fact]
    public async Task Departures_FinalStopExcluded()
    {
        var from = DateTimeOffset.Parse("2026-12-06T14:05:00Z");
        var deps = await new StaticDataRepository(db.DataSource).GetScheduledDeparturesAsync("RMD", from, TimeSpan.FromMinutes(60));
        deps.ShouldBeEmpty();
    }

    [Fact]
    public async Task RoutesNear_ReturnsWithinRadiusSortedByDistance()
    {
        var routes = await new StaticDataRepository(db.DataSource).GetRoutesNearAsync(-37.8663, 145.0293, 400);
        routes.Select(r => r.RouteName).ShouldBe(["216", "72"]);
        routes[0].Mode.ShouldBe("bus");
        routes.ShouldAllBe(r => r.DistanceMetres <= 400);
    }
}
