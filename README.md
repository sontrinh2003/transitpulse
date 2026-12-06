# TransitPulse

A live disruption monitor for Melbourne's metro trains. For each line it shows which sections are replaced by buses, which are running late and by how much, how the line has performed today and over the last week, and what else you can take when a delay is long: another train line, nearby tram and bus routes, or the official journey planner.

It is built from Transport Victoria's open data: the GTFS Schedule (timetable) and GTFS Realtime (live trip updates and service alerts).

## How it fits together

```
Transport Victoria feeds ──► Worker ──► Postgres ◄── API ◄── Web dashboard
  (trip updates,            (polls,     (timetable,   (.NET,    (React)
   service alerts)           1 copy)     history)      any number of copies)
                               │                         │
                               └────────► Redis ◄────────┘
                                     (latest snapshot)
GTFS Schedule zip ──► Importer (runs once, then exits) ──► Postgres
```

| Service | What it does | How it runs |
|---|---|---|
| **Importer** (`src/TransitPulse.Importer`) | Applies database migrations, then loads the timetable: metro trains in full; trams and buses as stop locations and the routes serving them. | Once, before anything else. Exits 0 on success, 1 on failure. |
| **Worker** (`src/TransitPulse.Worker`) | Polls the live feeds every 30 seconds, works out each section's state, and writes a snapshot to Redis and Postgres. Records arrivals for the on-time figures. | **Exactly one copy.** The feeds allow 24 calls a minute, so two pollers would get the key throttled. A second copy waits on a database lock instead of polling. |
| **API** (`src/TransitPulse.Api`) | Read-only JSON for the dashboard. Reads the snapshot from Redis, or from Postgres when Redis is down. | As many copies as you like. |
| **Web** (`web/`) | The dashboard. Calls the API on the relative path `/api`. | Static files. |
| **Shared** (`src/TransitPulse.Shared`) | Settings, domain rules, feed parsing, database access. Used by all three .NET services so they agree on the schema. | Library. |

### Health checks

- API: `GET /health/live` (the process is up) and `GET /health/ready` (200 when Postgres is reachable; `"status": "degraded"` when Redis is down; 503 when Postgres is down). The body includes `snapshotAgeSeconds`.
- Worker: `GET /health/live` and `GET /health/status` (whether it holds the lock, its last successful poll and last error) on `WORKER_HEALTH_PORT`.

## Configuration

Everything is configured with environment variables; nothing differs between environments except these. `.env.example` lists them all with safe defaults.

| Variable | Used by | Default | Notes |
|---|---|---|---|
| `POSTGRES_CONNECTION` | all | local `transitpulse` database | Npgsql connection string |
| `REDIS_CONNECTION` | Worker, API | `localhost:6379` | |
| `FEED_MODE` | Worker | `replay` | `live` reads Transport Victoria; `replay` plays files from `REPLAY_DIR` |
| `TRANSIT_API_KEY` | Worker | none | Required when `FEED_MODE=live`. **A secret: never commit it.** |
| `FEED_KEY_HEADER` | Worker | `KeyID` | Header the key is sent in. Transport Victoria's dataset page says `KeyID`; its OpenAPI file says `Ocp-Apim-Subscription-Key`. |
| `FEED_TRIP_UPDATES_URL`, `FEED_SERVICE_ALERTS_URL` | Worker | metro train endpoints | |
| `REPLAY_DIR` | Worker | `samples/feeds` | |
| `POLL_INTERVAL_SECONDS` | Worker | `30` | Doubles on each failure, up to 5 minutes |
| `HISTORY_RETENTION_DAYS` | Worker | `14` | |
| `WORKER_HEALTH_PORT` | Worker | `8081` | |
| `DELAYED_SECTION_MINUTES` | Worker | `3` | Average delay at which a section counts as delayed |
| `ALTERNATIVES_THRESHOLD_MINUTES` | API | `15` | Delay at which the dashboard offers alternatives |
| `NEARBY_RADIUS_METRES` | API | `400` | How far to look for tram and bus stops |
| `STALE_AFTER_SECONDS` | API | `120` | When the dashboard warns that data is old |
| `JOURNEY_PLANNER_URL` | API | `https://www.ptv.vic.gov.au/journey` | |
| `GTFS_SOURCE` | Importer | `samples/gtfs-mini` | A folder, a `.zip` path or an `https://` URL |

The API listens wherever ASP.NET's standard variables say (`ASPNETCORE_URLS` or `ASPNETCORE_HTTP_PORTS`). Logs from all services are JSON on standard output.

**Quoting:** the connection string contains semicolons, so `.env.example` quotes it. That is what bash's `source` needs. `docker run --env-file` does not strip quotes, though; it would pass them through as part of the value.

## Running locally (Ubuntu / WSL)

You need the .NET 10 SDK, Node.js 22 or later, PostgreSQL and Redis:

```bash
sudo apt install dotnet-sdk-10.0 postgresql redis-server nodejs npm
sudo service postgresql start && sudo service redis-server start
sudo -u postgres psql -c "create role transitpulse login createdb password 'transitpulse'"
sudo -u postgres createdb -O transitpulse transitpulse
```

Then, from the repo root:

```bash
cp .env.example .env
set -a; source .env; set +a                                    # load the settings into this shell

dotnet run --project src/TransitPulse.Importer                 # migrations + sample timetable
dotnet run --project src/TransitPulse.Worker -- generate-samples   # fresh replay feeds
dotnet run --project src/TransitPulse.Worker                   # leave running
```

In a second terminal (load `.env` again; settings don't cross between shells):

```bash
set -a; source .env; set +a
dotnet run --project src/TransitPulse.Api                      # http://localhost:5080
```

In a third:

```bash
cd web && npm ci && npm run dev                                # http://localhost:5173
```

The sample data has two lines (Sandringham and Frankston, with real stations) and a bus replacement between South Yarra and Elsternwick. Regenerate the samples before a demo: they are built around the current time.

### Real data

- **Timetable:** set `GTFS_SOURCE` to Transport Victoria's GTFS Schedule download (about 263 MB) and run the Importer again.
- **Live feeds:** register for a key on the [Transport Victoria open data portal](https://opendata.transport.vic.gov.au/dataset/gtfs-realtime), put `FEED_MODE=live` and `TRANSIT_API_KEY=...` in `.env`, and restart the Worker.

## Tests

```bash
dotnet test                  # needs the local Postgres and Redis
cd web && npm test -- --run
```

Every test case, with what it proves, is listed in the [test cases appendix](docs/test-cases.md).

Database tests create and drop their own `transitpulse_test_*` databases. Point them elsewhere with `TEST_POSTGRES_CONNECTION` and `TEST_REDIS_CONNECTION` (Redis tests use database 15).

## Not included on purpose

There are no Dockerfiles, Compose files, CI workflows, Kubernetes manifests or Terraform here yet. They're being built step by step as part of a DevOps course: containerising, deploying and running this app is the point of the project.

## Data and licence

Data: Transport Victoria, licensed under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). This project is not affiliated with or endorsed by Transport Victoria. The GTFS Realtime schema in `src/TransitPulse.Shared/Feeds/Proto` is © The GTFS Specifications Authors, Apache License 2.0.
