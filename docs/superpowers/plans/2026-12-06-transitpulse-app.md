# TransitPulse App Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build the TransitPulse app (Importer, Worker, API, web dashboard) as specified, ready for Son to containerise on Night 2.

**Architecture:** Four deployables in one repo sharing a .NET class library. The Importer loads static GTFS data and applies migrations; the Worker polls (or replays) GTFS Realtime feeds and writes a computed snapshot to Redis and Postgres; the API serves the snapshot and history; the React app renders it. Domain rules are pure functions in Shared, tested without I/O.

**Tech Stack:** .NET 10 (LTS), Npgsql + Dapper, StackExchange.Redis, GtfsRealtimeBindings, xunit.v3 + Shouldly; React + Vite + TypeScript, Vitest + Testing Library; Postgres 16, Redis.

**Spec:** `docs/superpowers/specs/2026-12-06-transitpulse-design.md`

## Global Constraints

- Target `net10.0` everywhere; package versions pinned centrally in `Directory.Packages.props`. `Microsoft.AspNetCore.Mvc.Testing` pinned to the 10.0.x line (11.x does not support net10.0).
- **No Dockerfile, docker-compose, CI workflow, Kubernetes or Terraform file is committed.** Those are Son's.
- No secret in the repo or its history. `.env` is git-ignored; `.env.example` documents every variable with safe defaults.
- `TRANSIT_API_KEY` is read only from the environment and never logged (redacted in any settings dump).
- All configuration via environment variables (names below). No machine-specific paths.
- Logs: structured JSON to stdout (`AddJsonConsole`). No log files.
- Graceful shutdown on SIGTERM (generic host default; Worker finishes the current poll).
- `.gitattributes`: `* text=auto eol=lf`; scripts marked executable in Git.
- Time zone for "today" and service dates: `Australia/Melbourne`.
- On time: arrival delay ≤ 299 s (4 min 59 s); early arrivals are on time.
- Defaults: `POLL_INTERVAL_SECONDS=30`, `DELAYED_SECTION_MINUTES=3`, `ALTERNATIVES_THRESHOLD_MINUTES=15`, `NEARBY_RADIUS_METRES=400`, `HISTORY_RETENTION_DAYS=14`, `WORKER_HEALTH_PORT=8081`, `STALE_AFTER_SECONDS=120`, `FEED_MODE=replay`.
- Web calls the API only on the relative path `/api`.
- Footer attribution: "Data: Transport Victoria, licensed under CC BY 4.0." No PTV logos.
- Work on branch `feat/initial-app`; nothing is pushed without Son's go-ahead.

### Environment variables (the full set)

| Variable | Used by | Default |
|---|---|---|
| `POSTGRES_CONNECTION` | all .NET | `Host=localhost;Database=transitpulse;Username=transitpulse;Password=transitpulse` |
| `REDIS_CONNECTION` | Worker, API | `localhost:6379` |
| `TRANSIT_API_KEY` | Worker (live) | none; required when `FEED_MODE=live` |
| `FEED_MODE` | Worker | `replay` |
| `REPLAY_DIR` | Worker | `samples/feeds` |
| `FEED_TRIP_UPDATES_URL`, `FEED_SERVICE_ALERTS_URL` | Worker (live) | metro train URLs from the open data portal (Task 8 verifies) |
| `POLL_INTERVAL_SECONDS`, `HISTORY_RETENTION_DAYS`, `WORKER_HEALTH_PORT` | Worker | see above |
| `DELAYED_SECTION_MINUTES`, `ALTERNATIVES_THRESHOLD_MINUTES`, `NEARBY_RADIUS_METRES` | Worker, API | see above |
| `STALE_AFTER_SECONDS`, `JOURNEY_PLANNER_URL` | API | `120`, `https://www.ptv.vic.gov.au/journey` |
| `GTFS_SOURCE` | Importer | `samples/gtfs-mini` (a folder or `.zip` path, or an `https://` URL) |

The API listens where ASP.NET's standard variables say (`ASPNETCORE_URLS` / `ASPNETCORE_HTTP_PORTS`); `launchSettings.json` uses `http://localhost:5080` for local runs.

## Review Focus

1. **Real GTFS differs from the sample** (nested `google_transit.zip` per mode, platform stops with `parent_station`, several route_ids per line). The Importer must fail loudly, not import nothing. → Task 6: `Import_MissingModeFolder_FailsWithMessage`, `Import_NestedInnerZip_IsRead`, `Import_PlatformStops_MapToParentStation`.
2. **Live feed errors** (401 bad key, 429 rate limit, timeout, malformed protobuf). Worker keeps the last snapshot, records the error, backs off, never crashes. → Task 8: `Poll_FeedReturns429_KeepsSnapshotAndRecordsError`.
3. **Redis unavailable.** API serves from Postgres and `/health/ready` reports `degraded` (HTTP 200), not failed. → Task 9: `Lines_RedisDown_FallsBackToPostgres`.
4. **After midnight.** GTFS times past `24:00:00` belong to the previous service date; "today" is Melbourne time. → Task 5: `Departures_After24h_UsePreviousServiceDate`.
5. **No data yet** (before first import or poll). API returns 503 with `{"error":"no data yet"}`, never 500; web shows "Waiting for data". → Task 9: `Lines_NoSnapshot_Returns503`; Task 10: `NetworkView_NoData_ShowsWaiting`.

---

## File Structure

```
TransitPulse.slnx
Directory.Build.props            net10.0, nullable, warnings as errors
Directory.Packages.props         central package versions
.gitignore .gitattributes .env.example README.md
samples/make_gtfs_mini.py        dev helper (stdlib Python) → samples/gtfs-mini/
samples/gtfs-mini/{2,3,4}/*.txt  committed sample static data
samples/feeds/                   replay feeds (written by Worker generate-samples)
src/TransitPulse.Shared/
  Settings.cs                    env-var settings + validation
  Domain/OnTime.cs, Sections.cs, Geo.cs, Names.cs, Alternatives.cs
  Feeds/FeedAnalyzer.cs          GTFS-R → stop delays, section delays, bus sections
  Snapshot/NetworkSnapshot.cs, SnapshotBuilder.cs, ISnapshotStore.cs,
           RedisSnapshotStore.cs, PostgresSnapshotStore.cs
  Data/Migrations/*.sql, Migrator.cs, Db.cs,
       StaticDataRepository.cs, ObservationRepository.cs, WorkerStatusRepository.cs
  Time/Melbourne.cs              tz helpers, GTFS time parsing, service dates
src/TransitPulse.Importer/       Program.cs (migrate|import), GtfsSource.cs, GtfsImporter.cs
src/TransitPulse.Worker/         Program.cs, PollingService.cs, FeedSource.cs (live|replay),
                                 SingletonLock.cs, HealthEndpoint.cs, SampleGenerator.cs
src/TransitPulse.Api/            Program.cs, Endpoints/*.cs, Health.cs
tests/TransitPulse.Tests/        one xunit.v3 project, folders mirror src; TestDb.cs fixture
web/                             Vite React TS; src/{api.ts,App.tsx,views/,components/}
```

Integration tests use real Postgres and Redis from `TEST_POSTGRES_CONNECTION` (default: the `POSTGRES_CONNECTION` default with database `transitpulse_test`) and `TEST_REDIS_CONNECTION` (default `localhost:6379`, db 15). `TestDb` creates the test database fresh per test class and runs the Migrator.

---

### Task 1: Repository scaffold

**Files:** Create `TransitPulse.slnx`, `Directory.Build.props`, `Directory.Packages.props`, `.gitignore`, `.gitattributes`, `.env.example` (all variables from the table, `TRANSIT_API_KEY=` empty), `README.md` (title + one paragraph; finished in Task 11), the five .NET projects, `tests/TransitPulse.Tests/ScaffoldTests.cs`.

**Interfaces:** Produces the solution all later tasks add to.

- [ ] **Step 1:** `git init -b main`, empty commit "chore: initial commit", then `git switch -c feat/initial-app`.
- [ ] **Step 2:** Create projects: `classlib` Shared, `console` Importer, `worker` Worker, `web` Api, `xunit3` Tests (references all four). Add to `TransitPulse.slnx`.
- [ ] **Step 3: Write the failing test** `ScaffoldTests.Gitignore_ExcludesEnvFile`: reads repo-root `.gitignore`, asserts a line equals `.env`. Run `dotnet test` → Expected: FAIL (file missing).
- [ ] **Step 4:** Write `.gitignore` (`bin/ obj/ .env node_modules/ dist/ .superpowers/`), `.gitattributes`, `.env.example`, `README.md`, props files.
- [ ] **Step 5:** `dotnet build -warnaserror && dotnet test` → Expected: build succeeds, 1 passed.
- [ ] **Step 6:** Commit `chore: scaffold solution and repo hygiene`.

### Task 2: Settings

**Files:** Create `src/TransitPulse.Shared/Settings.cs`; Test `tests/TransitPulse.Tests/SettingsTests.cs`.

**Interfaces:** Produces `sealed record Settings(...)` with one property per environment variable (PascalCase of the name, e.g. `PollIntervalSeconds`, `FeedMode` as `enum FeedMode { Live, Replay }`), `static Settings Settings.Load(IConfiguration config)` (throws `SettingsException` listing every invalid variable), and `string ToSafeString()` (key shown as `***` or `(not set)`).

- [ ] **Step 1: Write failing tests:**
  - `Load_Empty_UsesDefaults`: all defaults from Global Constraints.
  - `Load_LiveWithoutKey_Throws`: message contains `TRANSIT_API_KEY is required when FEED_MODE=live`.
  - `Load_NonPositiveInterval_Throws`: `POLL_INTERVAL_SECONDS=0` → message contains `POLL_INTERVAL_SECONDS`.
  - `Load_TwoInvalid_ReportsBoth`.
  - `ToSafeString_NeverContainsKey`: key `abc123secret` → output lacks `abc123secret`, contains `***`.
- [ ] **Step 2:** Run → Expected: FAIL (type missing).
- [ ] **Step 3:** Implement. Read variables by exact name via `config[name]` (host builders add env vars by default).
- [ ] **Step 4:** Run → Expected: PASS. **Step 5:** Commit `feat(shared): settings from environment`.

### Task 3: Domain rules

**Files:** Create `Domain/OnTime.cs`, `Domain/Sections.cs`, `Domain/Geo.cs`, `Domain/Names.cs`, `Time/Melbourne.cs`; Test `DomainTests.cs`, `MelbourneTimeTests.cs`.

**Interfaces (Produces):**
- `static bool OnTime.IsOnTime(int delaySeconds)`; `static double? OnTime.Percent(int onTime, int total)` (null when total is 0; one decimal).
- `enum SectionState { Normal, Delayed, BusReplacement }`; `enum LineStatus { Normal, Delayed, Disrupted }`.
- `static SectionState Sections.Classify(bool busReplaced, double? avgDelayMinutes, int delayedThresholdMinutes)`.
- `static LineStatus Sections.LineStatusOf(IEnumerable<SectionState> states)`.
- `static double Geo.DistanceMetres(double lat1, double lon1, double lat2, double lon2)` (haversine, earth radius 6 371 000 m).
- `static string Names.StationDisplayName(string gtfsName)`: strips trailing ` Railway Station` or ` Station`.
- `static TimeZoneInfo Melbourne.Zone`; `static DateOnly Melbourne.Today(DateTimeOffset now)`; `static TimeSpan Melbourne.ParseGtfsTime(string hhmmss)` (accepts hours ≥ 24); `static DateTimeOffset Melbourne.ToInstant(DateOnly serviceDate, TimeSpan gtfsTime)` (GTFS times count from noon minus 12 h, so DST days are correct).

- [ ] **Step 1: Write failing tests:**
  - `IsOnTime`: 299 → true, 300 → false, -60 → true.
  - `Percent`: (41, 50) → 82.0; (0, 0) → null; (2, 3) → 66.7.
  - `Classify`: bus + 20 min → BusReplacement; no bus, 3.0 → Delayed (threshold 3); 2.9 → Normal; null → Normal.
  - `LineStatusOf`: any BusReplacement → Disrupted; else any Delayed → Delayed; else Normal; empty → Normal.
  - `DistanceMetres`: Flinders Street (-37.8183, 144.9671) to Southern Cross (-37.8184, 144.9525) is between 1 250 and 1 330.
  - `StationDisplayName`: "Flinders Street Railway Station" → "Flinders Street"; "Prahran Station" → "Prahran"; "Richmond" unchanged.
  - `ParseGtfsTime("25:10:00")` = 1 day 1 h 10 m.
  - `Today` at 2026-12-06T13:30Z → 2026-12-07 (Melbourne is UTC+11).
  - `ToInstant(2026-10-04, 10:00)` (DST start day) → 2026-10-03T23:00Z.
- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement. **Step 4:** Run → PASS. **Step 5:** Commit `feat(shared): domain rules and Melbourne time`.

### Task 4: Feed analysis

**Files:** Create `Feeds/FeedAnalyzer.cs`, `Feeds/Models.cs`; Test `FeedAnalyzerTests.cs` (builds `TransitRealtime.FeedMessage` objects in code).

**Interfaces:**
- Consumes: Task 3 types.
- Produces:
  - `record StopDelay(string TripId, string RouteId, string StopId, int DelaySeconds, DateTimeOffset? ArrivalTime, DateOnly? StartDate, bool Cancelled)`.
  - `static IReadOnlyList<StopDelay> FeedAnalyzer.StopDelays(FeedMessage tripUpdates, Func<string,string> toStation)`: one per stop_time_update; delay from `arrival.delay`, else `departure.delay`, else carried from the previous update in the same trip, else 0. Stop IDs mapped through `toStation` (platform → parent station). Trips with `schedule_relationship = CANCELED` yield entries with `Cancelled = true`.
  - `record SectionKey(string FromStation, string ToStation)` (always in line order).
  - `static IReadOnlyDictionary<SectionKey,double> FeedAnalyzer.SectionDelays(IReadOnlyList<string> lineStations, IEnumerable<StopDelay> delays)`: for each trip, for each pair of consecutive updates (A then B) whose stations are adjacent in `lineStations` (either direction), add B's delay to that section. Value = mean in minutes, one decimal. Cancelled trips excluded.
  - `record LineAlert(string Id, string Header, string Description, IReadOnlyList<string> RouteIds, IReadOnlyList<string> StationIds, bool IsBusReplacement, DateTimeOffset? ActiveUntil)`.
  - `static IReadOnlyList<LineAlert> FeedAnalyzer.Alerts(FeedMessage serviceAlerts, Func<string,string> toStation, DateTimeOffset now)`: only alerts active at `now` (no active periods = active). `IsBusReplacement` true when header or description matches `/\bbus(es)?\b.*\breplac/i` or `/\breplac\w*\b.*\bbus(es)?\b/i`. (GTFS-R has no bus-replacement effect value; text is the signal.)
  - `static IReadOnlySet<SectionKey> FeedAnalyzer.BusSections(IReadOnlyList<string> lineStations, LineAlert alert)`: every section between the lowest and highest index of the alert's stations on that line; empty when fewer than two of its stations are on the line.

- [ ] **Step 1: Write failing tests:** `StopDelays_UsesArrivalThenDepartureThenPrevious`, `StopDelays_MapsPlatformToStation`, `StopDelays_CancelledTripFlagged`, `SectionDelays_AveragesAcrossTrips` (two trips +120 s and +240 s at B → 3.0), `SectionDelays_ReverseDirectionCountsSameSection`, `SectionDelays_NonAdjacentPairIgnored`, `Alerts_ExpiredExcluded`, `Alerts_BusReplacementDetected` ("Buses replace trains between South Yarra and Elsternwick" → true; "Lift out of service" → false), `BusSections_SpanBetweenOuterStations` (stations at indices 2 and 4 → sections 2-3, 3-4), `BusSections_SingleStation_Empty`.
- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement. **Step 4:** Run → PASS. **Step 5:** Commit `feat(shared): GTFS realtime feed analysis`.

### Task 5: Database

**Files:** Create `Data/Migrations/0001_initial.sql` (embedded resource), `Data/Migrator.cs`, `Data/Db.cs`, `Data/StaticDataRepository.cs`, `Data/ObservationRepository.cs`, `Data/WorkerStatusRepository.cs`; Test `tests/.../Data/*Tests.cs`, `TestDb.cs`.

**Interfaces:**
- Produces schema: `schema_migrations(version)`, `stops(stop_id pk, name, lat, lon, parent_station, mode)` (mode: `train|tram|bus`), `lines(route_id pk, name)`, `line_stations(route_id, seq, station_id, pk(route_id,seq))`, `trips(trip_id pk, route_id, service_id)`, `stop_times(trip_id, stop_seq, station_id, arrival text, pk(trip_id,stop_seq))` (metro only), `calendar(service_id pk, days bool[7], start_date, end_date)`, `calendar_dates(service_id, date, exception_type)`, `stop_routes(stop_id, route_id, route_name, mode)` (tram/bus), `observations(service_date, trip_id, stop_id, route_id, delay_seconds, observed_at, unique(service_date,trip_id,stop_id))`, `snapshot(id int pk check(id=1), json jsonb, generated_at)`, `worker_status(id int pk check(id=1), last_success timestamptz, last_error text, last_error_at timestamptz)`.
- `static Task Migrator.ApplyAsync(string connectionString)`: applies embedded `*.sql` in order, each once, in a transaction.
- `StaticDataRepository`: `Task<IReadOnlyList<LineInfo>> GetLinesAsync()` (`record LineInfo(string RouteId, string Name, IReadOnlyList<StationInfo> Stations)`, `record StationInfo(string StationId, string Name, double Lat, double Lon)`), `Task<IReadOnlyDictionary<string,string>> GetPlatformToStationAsync()`, `Task<IReadOnlyList<ScheduledStop>> GetScheduledDeparturesAsync(string stationId, DateTimeOffset from, TimeSpan window)` (`record ScheduledStop(string TripId, string RouteId, string Headsign, DateOnly ServiceDate, DateTimeOffset ScheduledAt)`), `Task<IReadOnlyList<NearbyRoute>> GetRoutesNearAsync(double lat, double lon, int radiusMetres)` (`record NearbyRoute(string RouteName, string Mode, int DistanceMetres)`; bounding-box prefilter then `Geo.DistanceMetres`; best distance per route).
- `record Observation(DateOnly ServiceDate, string TripId, string StationId, string RouteId, int DelaySeconds, DateTimeOffset ObservedAt)`.
- `ObservationRepository`: `Task<int> RecordAsync(IEnumerable<Observation>)` (insert-if-absent; returns inserted count), `Task<(int OnTime, int Total)> CountAsync(string routeId, DateOnly fromServiceDate, DateOnly toServiceDate)`, `Task<int> DeleteOlderThanAsync(DateOnly serviceDate)`.
- `WorkerStatusRepository`: `RecordSuccessAsync(DateTimeOffset)`, `RecordErrorAsync(string message, DateTimeOffset)`, `GetAsync()`.

- [ ] **Step 1: Write failing tests:** `Migrator_IsIdempotent` (run twice, one row in `schema_migrations`), `Observations_DuplicateIgnored`, `Observations_CountsOnTime` (delays 0, 299, 300 → (2,3)), `Observations_RetentionDeletesOld`, `Departures_After24h_UsePreviousServiceDate` (trip arriving "25:10:00" on service date 2026-12-06 is returned for a query at 2026-12-07 01:05 Melbourne with `ServiceDate` 2026-12-06), `Departures_RespectsCalendarAndExceptions`, `RoutesNear_ReturnsWithinRadiusSortedByDistance`.
- [ ] **Step 2:** Start local Postgres; create role/database per default connection string. Run → FAIL. **Step 3:** Implement with Dapper. **Step 4:** Run → PASS. **Step 5:** Commit `feat(shared): schema, migrator and repositories`.

### Task 6: Importer

**Files:** Create `samples/make_gtfs_mini.py`, `samples/gtfs-mini/**`, `src/TransitPulse.Importer/{Program.cs,GtfsSource.cs,GtfsImporter.cs}`; Test `ImporterTests.cs`.

**Interfaces:**
- Consumes: Task 5 schema, Migrator; Task 3 `Names`.
- Produces: CLI `TransitPulse.Importer [migrate|import|all]` (default `all`); exit code 0 on success, 1 with an `error` log line otherwise. `GtfsSource.Open(string source) -> IGtfsSource` with `bool HasMode(int folder)`, `TextReader? OpenFile(int folder, string fileName)`; handles a folder, a `.zip`, and inside either a mode folder holding either `.txt` files or one inner `.zip` (e.g. `2/google_transit.zip`). `https://` sources are downloaded to a temp file first. `GtfsImporter.ImportAsync(IGtfsSource, string connectionString, CancellationToken)` replaces all static tables in one transaction.

Rules: folder 2 → metro lines, stations, trips, stop_times, calendar; station = `parent_station` when set; line order = for each route, the most common station sequence among its trips with `direction_id = 0` (ties: the longer one); line name = `route_long_name`, else `route_short_name`. Folders 3 and 4 → `stops` (mode tram/bus) and distinct `stop_routes`, streaming `stop_times.txt` line by line with a trip→route map (never stored). Missing folder 2 → fail with "GTFS source has no metro train data (folder 2)"; missing 3 or 4 → warning, continue.

Sample data (`make_gtfs_mini.py`, stdlib only): Sandringham line (Flinders Street, Richmond, South Yarra, Prahran, Windsor, Balaclava, Ripponlea, Elsternwick, Gardenvale, North Brighton, Middle Brighton, Brighton Beach, Hampton, Sandringham) and Frankston line truncated (Flinders Street, Richmond, South Yarra, Hawksburn, Toorak, Armadale, Malvern, Caulfield), real coordinates, platforms with parent stations; trips every 15 min 05:00–24:30 both directions; calendar all days 2026-01-01..2027-12-31; tram route 6 and 72 stops near Prahran and Malvern, bus route 216 stop near Brighton Beach. Inner files written as plain `.txt` under `gtfs-mini/{2,3,4}/`.

- [ ] **Step 1:** Write and run `make_gtfs_mini.py` → Expected: files under `samples/gtfs-mini/2`, `/3`, `/4`.
- [ ] **Step 2: Write failing tests:** `Import_Mini_LoadsTwoLinesInOrder` (Sandringham first station "Flinders Street", last "Sandringham", 14 stations), `Import_PlatformStops_MapToParentStation`, `Import_TramAndBusRoutesNear` (route "72" within 400 m of Malvern), `Import_NestedInnerZip_IsRead` (test zips `gtfs-mini/2` into `2/google_transit.zip` inside an outer zip), `Import_MissingModeFolder_FailsWithMessage`, `Import_RunTwice_ReplacesData`.
- [ ] **Step 3:** Run → FAIL. **Step 4:** Implement. **Step 5:** Run → PASS.
- [ ] **Step 6:** `dotnet run --project src/TransitPulse.Importer` against local Postgres → Expected: exit 0, log line with counts (2 lines, 22 stations).
- [ ] **Step 7:** Commit `feat(importer): load static GTFS with sample dataset`.

### Task 7: Snapshot and alternatives

**Files:** Create `Snapshot/NetworkSnapshot.cs`, `Snapshot/SnapshotBuilder.cs`, `Snapshot/ISnapshotStore.cs`, `Snapshot/RedisSnapshotStore.cs`, `Snapshot/PostgresSnapshotStore.cs`, `Domain/Alternatives.cs`; Test `SnapshotBuilderTests.cs`, `AlternativesTests.cs`, `SnapshotStoreTests.cs`.

**Interfaces:**
- Consumes: Tasks 3–5.
- Produces:
  - `record NetworkSnapshot(DateTimeOffset GeneratedAt, IReadOnlyList<LineSnapshot> Lines, IReadOnlyDictionary<string,int> StopDelays /* key "tripId|stationId" */, IReadOnlyList<string> CancelledTrips)`.
  - `record LineSnapshot(string RouteId, string Name, LineStatus Status, IReadOnlyList<StationInfo> Stations, IReadOnlyList<SectionSnapshot> Sections, IReadOnlyList<LineAlert> Alerts)`; `record SectionSnapshot(string FromStation, string ToStation, SectionState State, double? AvgDelayMinutes)` (one per adjacent pair, in line order).
  - `static NetworkSnapshot SnapshotBuilder.Build(IReadOnlyList<LineInfo> lines, IReadOnlyList<StopDelay> delays, IReadOnlyList<LineAlert> alerts, int delayedThresholdMinutes, DateTimeOffset now)`. An alert applies to a line when its `RouteIds` contain the line's route or its stations touch the line.
  - `interface ISnapshotStore { Task SaveAsync(NetworkSnapshot); Task<NetworkSnapshot?> LoadAsync(); }`; Redis key `transitpulse:snapshot`; Postgres row id 1. JSON via `System.Text.Json` with enum names as strings.
  - `record Alternative(string Kind /* "bus-replacement"|"train"|"nearby"|"planner" */, string Text, string? Url)`; `static IReadOnlyList<Alternative> Alternatives.For(LineSnapshot line, string fromStation, string toStation, IReadOnlyList<LineSnapshot> allLines, IReadOnlyList<NearbyRoute> nearby, int radiusMetres, string plannerUrl)`. Order: bus replacement (when any section in the stretch is BusReplacement: "Replacement buses run between {from} and {to}"), then other lines serving `from`/`to` or a station within the radius ("Take the {line} line from {station}" + its status when not Normal), then nearby routes ("Tram route 72 stops 300 m from Malvern", distance rounded to 50 m, max 8, never a time), then the planner link.
- [ ] **Step 1: Write failing tests:** `Build_SectionsColouredByRules`, `Build_LineDisruptedWhenBusSection`, `Build_AlertMatchedByStation`, `Alternatives_OrderAndWording`, `Alternatives_NeverIncludesTimes` (no text matches `/\d{1,2}:\d{2}/`), `Alternatives_ExcludesAffectedLine`, `SnapshotStore_RoundTripsRedisAndPostgres`.
- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement. **Step 4:** Run → PASS. **Step 5:** Commit `feat(shared): snapshot builder, stores and alternatives`.

### Task 8: Worker

**Files:** Create `src/TransitPulse.Worker/{Program.cs,PollingService.cs,FeedSource.cs,SingletonLock.cs,HealthEndpoint.cs,SampleGenerator.cs}`; Test `WorkerTests.cs`.

**Interfaces:**
- Consumes: Tasks 2–7.
- Produces:
  - `interface IFeedSource { Task<FeedFetch> FetchAsync(CancellationToken); }`; `record FeedFetch(FeedMessage? TripUpdates, FeedMessage? Alerts, string? Error)`. `LiveFeedSource` sends header `KeyID: {TRANSIT_API_KEY}`, 10 s timeout, maps non-2xx to `Error` "HTTP {code}". `ReplayFeedSource(dir, Func<DateTimeOffset> now)` cycles through sorted `trip_updates/*.pb` and `service_alerts/*.pb`, shifting every timestamp by `now - header.timestamp`.
  - `SingletonLock`: `pg_try_advisory_lock(7_042_026)` on a dedicated connection held for the process lifetime; when not acquired, the Worker logs `warning` "Another worker holds the lock; standing by" and retries every 30 s without polling.
  - `PollingService.PollOnceAsync(CancellationToken) -> Task<PollResult>`: fetch → on error, record error, keep snapshot, return; else analyse, build, save to both stores (Redis failure logged, Postgres still written), record observations for updates whose arrival time ≤ now (service date = trip start date or Melbourne today), record success. Retention cleanup once per hour. On consecutive errors, interval doubles up to 5 min; resets on success.
  - Health: Kestrel on `WORKER_HEALTH_PORT`, `GET /health/live` → 200 `{"status":"ok"}`; `GET /health/status` → `{"holdsLock":bool,"lastSuccess":...,"lastError":...}`.
  - CLI: `TransitPulse.Worker generate-samples [--out samples/feeds] [--minutes 10]` writes synthetic feeds from the static data in Postgres: trips scheduled in the next hour on each line with random delays 0–9 min (one line ~6 min average), and one bus replacement alert on the Sandringham line between South Yarra and Elsternwick (or the 3rd–8th stations of the first line when that line is absent).
- [ ] **Step 1:** Verify the metro Trip Updates and Service Alerts URLs on the open data portal (WebSearch/WebFetch); put them as defaults in `Settings`. If not verifiable, leave the defaults empty and make live mode require both variables; ledger the ruling.
- [ ] **Step 2: Write failing tests:** `Replay_ShiftsTimesToNow`, `Poll_FeedReturns429_KeepsSnapshotAndRecordsError`, `Poll_RecordsArrivedStopsOnce`, `Poll_RedisDown_StillWritesPostgres`, `Lock_SecondWorkerStandsBy` (two `SingletonLock`s on one database: first acquires, second does not), `Backoff_DoublesToMaxAndResets`, `GenerateSamples_ProducesReadableFeeds`.
- [ ] **Step 3:** Run → FAIL. **Step 4:** Implement. **Step 5:** Run → PASS.
- [ ] **Step 6:** Run `generate-samples`, then the Worker for one minute in replay mode → Expected: JSON logs showing polls, `curl localhost:8081/health/status` shows `holdsLock: true` and a recent `lastSuccess`; `redis-cli get transitpulse:snapshot` non-empty.
- [ ] **Step 7:** Commit `feat(worker): polling, replay, singleton lock and health`, including `samples/feeds`.

### Task 9: API

**Files:** Create `src/TransitPulse.Api/{Program.cs,Endpoints/LinesEndpoints.cs,Endpoints/StopsEndpoints.cs,Health.cs,Properties/launchSettings.json}`; Test `ApiTests.cs` (WebApplicationFactory).

**Interfaces:**
- Consumes: Tasks 2, 5, 7.
- Produces (JSON, camelCase, enums as strings):
  - `GET /api/lines` → `[{routeId,name,status,onTimeToday,onTime7Days}]` (percent or null).
  - `GET /api/lines/{routeId}` → `LineSnapshot` + `generatedAt`, `stale` (`now - generatedAt > STALE_AFTER_SECONDS`), `onTimeToday`, `onTime7Days`, `alternativesThresholdMinutes`; 404 for unknown line.
  - `GET /api/lines/{routeId}/alternatives?from=&to=` → `Alternative[]`; 400 when stations are not both on the line or not adjacent-or-ordered.
  - `GET /api/stops/{stationId}/departures` → next 60 min: `[{tripId,routeId,lineName,headsign,scheduledAt,delayMinutes,expectedAt,cancelled}]`, delay from the snapshot's `StopDelays` (absent = null, shown as "scheduled").
  - `GET /health/live` → 200; `GET /health/ready` → 200 `{"status":"ok"|"degraded",postgres,redis,snapshotAgeSeconds}` when Postgres is reachable (Redis down = degraded); 503 when Postgres is down.
  - Snapshot read: Redis first, Postgres on failure or miss. No snapshot → 503 `{"error":"no data yet"}` on every `/api` route.
- [ ] **Step 1: Write failing tests:** `Lines_ReturnsStatusAndOnTime`, `Line_UnknownReturns404`, `Line_StaleFlag`, `Alternatives_BadStations400`, `Departures_MergesDelays`, `Lines_RedisDown_FallsBackToPostgres` (bad `REDIS_CONNECTION` port), `Lines_NoSnapshot_Returns503`, `Ready_PostgresDown_503`, `Ready_RedisDown_Degraded`.
- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement. **Step 4:** Run → PASS.
- [ ] **Step 5:** With the Worker running in replay mode, `dotnet run --project src/TransitPulse.Api`, `curl localhost:5080/api/lines` → Expected: two lines, Sandringham `Disrupted`.
- [ ] **Step 6:** Commit `feat(api): lines, alternatives, departures and health`.

### Task 10: Web dashboard

**Files:** Create `web/` via `npm create vite@latest web -- --template react-ts`; add `web/src/api.ts`, `web/src/App.tsx`, `web/src/views/{NetworkView,LineView}.tsx`, `web/src/components/{LineStrip,AlternativesPanel,StationPanel,StaleBanner,Footer}.tsx`, tests beside components (`*.test.tsx`); `vite.config.ts` proxy `/api` → `http://localhost:5080`.

**Interfaces:**
- Consumes: Task 9 JSON shapes (typed in `api.ts`).
- Produces the dashboard described in the spec's Web section and sketch: network list (status badge, today / 7 days); line strip (sections coloured normal / delayed `+N min` / bus `🚌`), alerts, "Alternatives" button on bus or ≥ threshold sections (threshold from the `/api/lines/{id}` field `alternativesThresholdMinutes`), station click → departures; 30 s refresh; "Data as of h:mm" in Melbourne time; stale banner; footer attribution. Colour is never the only signal (text labels on every state).
- [ ] **Step 1:** Add Vitest + Testing Library + jsdom. **Write failing tests:** `NetworkView_NoData_ShowsWaiting` (503 → "Waiting for data"), `LineStrip_RendersStatesWithText` (delayed shows "+6 min", bus shows "Buses replace trains"), `LineView_ShowsAlternativesOnlyWhenTriggered`, `StaleBanner_ShowsWhenStale`, `Footer_HasAttribution`.
- [ ] **Step 2:** `npm test -- --run` → FAIL. **Step 3:** Implement. **Step 4:** Run → PASS; `npm run build` → succeeds.
- [ ] **Step 5:** With Worker and API running, `npm run dev`, load the page in a headless browser (install Playwright's Chromium via npm if missing) and screenshot → Expected: two lines, Sandringham disrupted with a bus section.
- Note: real feed recordings replace the synthetic samples after the API key arrives; that is a follow-up, not part of this plan.
- [ ] **Step 6:** Commit `feat(web): dashboard`.

### Task 11: README and end-to-end check

**Files:** Modify `README.md`, `.env.example`.

- [ ] **Step 1:** Write README: what TransitPulse is, the four services and why each is separate (one copy for the Worker because of the rate limit), every environment variable, running locally without Docker (Postgres and Redis installed in WSL; `importer` → `worker generate-samples` → worker → api → `npm run dev`), running tests, data attribution, and a "Not included on purpose" note (container and deployment files are built in the DevOps course).
- [ ] **Step 2:** From a clean database, follow the README literally → Expected: dashboard shows data; `dotnet test` and `npm test -- --run` pass.
- [ ] **Step 3:** `git grep -nI -E "(KeyID: [A-Za-z0-9]{8,}|TRANSIT_API_KEY=.+)" -- ':!.env.example'` → Expected: no matches. `git ls-files | grep -iE "dockerfile|compose|\.github|k8s|\.tf$"` → Expected: none.
- [ ] **Step 4:** Commit `docs: README and local run guide`.
