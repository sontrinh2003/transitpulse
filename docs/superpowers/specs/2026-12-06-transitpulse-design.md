# TransitPulse: design

Date: 2026-12-06 · Status: approved; built and merged to `main` (PR #1)

## Intent

TransitPulse is a live disruption monitor for Melbourne's metro train network. It exists as the vehicle for Son's DevOps learning: the app is written mostly by Claude so Son can spend his time containerising, building CI/CD for, deploying to Kubernetes and running it in the cloud. It must look and behave like something an IT manager would recognise as useful, and Son must be able to explain every part of it in an interview.

The why shapes every decision: the **operations** should be realistic; the **app** should be useful but no bigger than it needs to be.

## Goals

1. Show, per metro line, which **sections** are replaced by buses, which run with delays, and which run normally.
2. Show each line's on-time record today and over the last 7 days.
3. When a delay passes a threshold, suggest **alternatives**: other train lines, nearby tram and bus routes, and a link to the official journey planner.
4. Let a user click a station to see its next departures with live delays.
5. Give the DevOps course real material: four images, three run patterns (scalable service, singleton, run-once job), a secret, persistent data, a cache, and meaningful health signals.

## Non-goals

- Trams, buses and V/Line as first-class modes (no live data for them; trams and buses appear only as nearby-route suggestions).
- Journey planning (door-to-door routing). We link to the official planner instead.
- User accounts, saved trips, notifications.
- A mobile app.

## Anti-goals (would make this a failure even if it works)

- Claude writing the DevOps parts. Dockerfiles, Compose, CI workflows, Kubernetes manifests and Terraform are **Son's work in the lessons**. The app repo must not contain them when handed over.
- Any secret in the repo, its history, or an image.
- Suggestions that overstate what they know (e.g. presenting scheduled tram times as live).
- An app so large Son can't explain it.

## Constraints

- **Data:** Transport Victoria GTFS Realtime feeds (CC BY 4.0). API key in a request header: `KeyID` per the dataset page, `Ocp-Apim-Subscription-Key` per its OpenAPI file, so the header name is configurable (`FEED_KEY_HEADER`). Rate limit 24 calls per 60 s per mode. Protocol Buffers. Metro feeds used: Trip Updates and Service Alerts.
- **Static data:** realtime feeds carry IDs only. Names, line order and stop locations come from the GTFS Schedule (static timetable) download, which covers all modes.
- **Key not yet issued** (expected 2026-12-07); development must not depend on it.
- **Son's machine:** Windows 10, 16 GB, WSL2 Ubuntu 26.04, Docker Desktop. Everything must run comfortably beside a local Kubernetes cluster later.
- **Cloud budget:** free tier, up to about $5.
- **Licence:** CC BY 4.0 attribution in the dashboard footer; no PTV trademarks or implied endorsement.

## Approaches considered

- **A. Separate services (chosen).** API, Worker, Importer and web as four images, plus Postgres and Redis. Maps directly onto Deployment, single-replica Deployment and Job in Kubernetes; the realistic shape.
- **B. One .NET app with the poller inside.** Fewer images, but scaling the API multiplies pollers and breaks the rate limit. Good to discuss, poor to build.
- **C. A without Redis.** One less moving part, but loses the caching story and the cache-failure incident drill.

Son picked A.

For alternatives, a self-hosted journey planner (OpenTripPlanner) was ruled out: several GB of memory just for Melbourne, too heavy for the laptop beside Kubernetes and for a free cloud tier. The official timetable API returns raw data, not journey plans.

## Architecture (as built)

### The parts

```
                     Transport Victoria live feeds
                                 │ (1)
                                 ▼
 Importer ──(0)──► Postgres ◄─(2)─ Worker ─(3)─► Redis
 (runs once)          │                            │
                      └──(4)──────► API ◄─────(5)──┘
                                     ▲
                                     │ (6)
                               Web dashboard
```

0. The Importer writes the timetable and the database schema, once.
1. The Worker fetches the live feeds every 30 seconds (one copy only).
2. It reads line and station order from Postgres, and writes the snapshot copy and the arrival history there.
3. It writes the same snapshot to Redis.
4. The API reads the timetable and history from Postgres, plus the snapshot copy if Redis is unavailable.
5. The API reads the latest snapshot from Redis: the fast path.
6. The dashboard, running in the browser, asks the API for JSON on `/api` every 30 seconds.

The Worker and the API never talk to each other directly: only through Postgres and Redis.

| Service | Role | Runs as | Kubernetes shape (Night 4) |
|---|---|---|---|
| **Importer** | Applies database migrations; loads the timetable | Once, then exits 0 (success) or 1 (failure) | Job |
| **Worker** | Polls the live feeds, builds the snapshot, records arrivals | **Exactly one copy** (rate limit); a second copy stands by on a lock | Deployment with one replica |
| **API** | Answers the dashboard's questions with JSON | Any number of copies | Deployment, scaled |
| **Web** | Draws the dashboard; runs in the user's browser | Static files (Vite dev server locally, nginx later) | Deployment or static hosting |
| **Postgres** | Long-term memory: timetable, history, a copy of the snapshot | Always on; data on disk | StatefulSet or managed database |
| **Redis** | Fast memory: the latest snapshot only (a cache) | Always on; contents disposable | Deployment |

### What the Worker does on every poll

1. **Reads** the lines and their station order from Postgres (loaded by the Importer).
2. **Fetches** the Trip Updates and Service Alerts feeds (or replays sample files).
3. **Builds** the snapshot in memory: each section's state and average delay, each line's status, active alerts, per-stop delays and cancellations.
4. **Writes the same snapshot to both** Postgres and Redis, side by side. Redis is a parallel copy, not a step on the way to Postgres.
5. **Records arrivals** (stops whose arrival time has passed) in Postgres, for the on-time figures.
6. Once an hour, deletes history older than 14 days.

### Who reads and writes what

| Data | Written by | Read by | Stored in |
|---|---|---|---|
| Timetable: lines, stations, trips, stop times, calendar | Importer | Worker (line order), API (departures) | Postgres |
| Tram and bus stop locations and their routes | Importer | API (nearby alternatives) | Postgres |
| Live snapshot | Worker, every poll | API: Redis first, Postgres copy if Redis is down or empty | Redis **and** Postgres |
| Arrival history (14 days) | Worker | API (on-time % today and over 7 days) | Postgres only: it can't be re-created, so it never lives only in a cache |
| Worker status (lock held, last success, last error) | Worker | Worker's own health endpoint | Memory, plus Postgres |
| Schema version | Importer (migrations) | Importer | Postgres |

The rule behind the split: **Redis only holds what can be re-created.** The snapshot is rebuilt every 30 seconds, so losing it costs nothing; history and the timetable can't be re-created from the live feed, so they belong in Postgres.

### How a dashboard request flows

```
Browser ── GET /api/lines/2-SHM ──► API ──► Redis: latest snapshot (fallback: Postgres copy)
                                        └─► Postgres: on-time % for the line
        ◄──────────── JSON ─────────────┘
```

The web app only ever calls the relative path `/api`, so the same build works anywhere: locally the Vite dev server forwards `/api` to the API on port 5080; in containers, nginx or an ingress does (Night 2 and Night 4).

### Why the Worker and API never talk directly

They share only the stores. So the API can scale to any number of copies without creating a second poller, and the Worker can crash or restart without taking the website down: the API keeps serving the last snapshot, and the dashboard says when it's old.

### When something fails

| Failure | What a user sees | Why |
|---|---|---|
| Redis down | Dashboard works normally | API reads the Postgres copy; `/health/ready` reports `degraded` (still 200) |
| Worker down | Last snapshot, then a "not updated since" banner after 2 minutes | API serves what's stored; on-time figures stop growing |
| Live feed errors (bad key, 429, timeout, bad data) | Last snapshot, then the stale banner | Worker keeps the last good snapshot, records the error, backs off up to 5 minutes |
| Second Worker started by mistake | Nothing | It waits on the Postgres advisory lock and takes over only if the first goes away |
| Postgres restarts | Brief errors, then normal | A Worker that lost its lock notices on the next poll and stops |
| No data yet (before the first import or poll) | "Waiting for data" | API answers 503 "no data yet", never a crash |
| **Postgres down (known gap)** | **Dashboard errors**, although Redis still has a snapshot | The Worker can't poll (it needs line data); the API's on-time and timetable lookups fail, so whole requests return 500; `/health/ready` returns 503. Planned as the **Night 5 incident drill**: break it, diagnose it from logs and health checks, then add graceful degradation (serve the snapshot without the Postgres-only parts) test-first. |

### Running it

- **Locally (now):** Postgres and Redis run as Ubuntu services; the Importer runs once; the Worker, API and web dev server each run in their own terminal, because each stays in the foreground.
- **Night 2:** Docker Compose starts and stops the whole stack with one command.

### Repo layout

```
src/TransitPulse.Shared/     settings, domain rules, feed parsing, snapshot, database access
src/TransitPulse.Importer/   console app: migrate + import
src/TransitPulse.Worker/     polling service + health port + sample generator
src/TransitPulse.Api/        web API
web/                         React (Vite, TypeScript)
tests/TransitPulse.Tests/    .NET tests (unit + integration against real Postgres and Redis)
samples/                     sample timetable and generated replay feeds
docs/                        design, plan, test cases appendix
```

### Shared
Database schema and data access shared by all three .NET apps so they cannot disagree. Schema changes are applied by migrations run by the Importer (it already runs once, before anything else, which is where a migration belongs).

### Importer
Downloads (or reads a local copy of) the GTFS Schedule zip and loads:
- metro train: routes, stops, service calendar, trips and stop times (the scheduled timetable is needed for departures and on-time %), and each line's station order (the most common stop pattern per direction; City Loop stations shown as served);
- trams and buses: **stops (with coordinates) and route names only**, plus which routes serve which stop. No tram/bus timetables.

Idempotent: re-running replaces the static data. Exits 0 on success, non-zero on failure.

### Worker
- Every `POLL_INTERVAL_SECONDS` (default 30), fetches metro Trip Updates and Service Alerts. Stays well under the rate limit.
- **Feed mode** `FEED_MODE=live|replay`. `replay` reads recorded feed files from a folder in a loop, so everything works without a key and without spending rate limit. Recorded samples are committed (they contain no secrets).
- Writes the latest computed snapshot (per-line sections, delays, alerts, departures) to Redis, and history (observed delays per trip/stop) to Postgres.
- Records the time of its last successful poll (in memory for its health endpoint, and in Postgres); the snapshot's own timestamp shows freshness to the API.
- Deletes history older than `HISTORY_RETENTION_DAYS` (default 14).
- Must run as exactly one copy. If a second copy starts, it must not double-poll: it takes a lock (Postgres advisory lock) and idles if it can't get it. This turns a deployment mistake into a log line instead of a ban.
- Exposes a small HTTP port (`WORKER_HEALTH_PORT`, default 8081) with `GET /health/live` and `GET /health/status` (holds the lock? time of last successful poll?), so Kubernetes can probe it on Night 4.
- Until the API key arrives, replay samples are synthetic feeds made by `generate-samples` from the timetable in Postgres; once the key works, real samples are recorded. Snapshots built from replayed data are flagged as sample data, and the dashboard says so.

### API
Read-only JSON API:
- `GET /api/lines`: every line with status (normal / delayed / disrupted) and on-time % today and 7 days.
- `GET /api/lines/{id}`: line detail: ordered stations, per-section state (normal, delayed with average minutes, bus replacement), active alerts, data time, a stale flag, the alternatives threshold and whether the data is sample data.
- `GET /api/lines/{id}/alternatives?from={stopId}&to={stopId}`: alternatives for a disrupted or heavily delayed stretch.
- `GET /api/stops/{id}/departures`: next departures with live delay.
- Health: `GET /health/live` (process is up), `GET /health/ready` (Postgres and Redis reachable), and the freshness of the latest snapshot reported in `/health/ready`'s body.

Reads the current state from Redis. If Redis is unavailable, falls back to Postgres (slower) and reports itself degraded in `/health/ready`. History and on-time figures come from Postgres.

### Web
Single-page React app served as static files:
- **Network view:** all lines with status badge and on-time %.
- **Line view:** the line drawn as a strip of stations, each section coloured: normal, delayed (+N min), bus replacement. Alert text below. "Today / 7 days" on-time.
- **Alternatives panel:** opens on a section delayed past the threshold or replaced by buses.
- **Station panel:** next departures with live delays.
- Auto-refreshes (every 30 s). Shows "data as of hh:mm" and a clear stale-data banner if the snapshot is old.
- Footer: CC BY 4.0 attribution.
- Calls the API on the relative path `/api`, never a hardcoded host. Locally, the Vite dev server proxies `/api` to the API. In containers, routing `/api` is Son's job (nginx or an ingress), which makes a good Night 2 and Night 4 lesson.

```
Sandringham line                         ⚠ Disrupted
 Flinders St ─── Richmond ─── South Yarra ═══ Prahran ═══ Elsternwick ─── Sandringham
   on time        +4 min        +6 min      🚌 buses replace trains   +2 min
 Buses South Yarra → Elsternwick until 11:30pm (Transport Victoria alert)
 Alternatives ▸   Today: 82% on time · 7 days: 88%      Data as of 5:42pm
```

## Domain rules

- **Delay of a section** (between consecutive stations): average of the latest predicted delays of trips currently scheduled to traverse it.
- **Section states:** bus replacement (an active alert says buses replace trains and its affected stops cover the section) > delayed (average ≥ `DELAYED_SECTION_MINUTES`, default 3) > normal.
- **On time:** a train arriving at a station no more than 4 min 59 s late (Victoria's metro punctuality standard). On-time % for a line = share of observed arrivals that were on time, over today (Melbourne time) and the last 7 days.
- **Alternatives** trigger when a section is bus-replaced or delayed ≥ `ALTERNATIVES_THRESHOLD_MINUTES` (default 15):
  1. **Train:** other lines serving the stations at either end of the affected stretch, or a nearby station, with their current status. Expressed simply ("take the Frankston line from Caulfield").
  2. **Nearby trams and buses:** routes with a stop within `NEARBY_RADIUS_METRES` (default 400) of the affected stations, labelled as nearby routes, **never with times**.
  3. **Official journey planner** link.
  4. When a bus replacement is in place, say so first; it is often the best option.

## Operational requirements (what the app must offer the DevOps work)

- **All configuration via environment variables**, documented in `.env.example`. No config differs between environments except through variables.
- **The API key** read from an environment variable only, never logged, never committed.
- Logs: structured JSON to stdout; no log files.
- Each .NET app listens or behaves correctly when started with only its environment variables (no machine-specific paths).
- Graceful shutdown on SIGTERM (finish the current poll or request, then exit).
- `.gitignore` excludes `.env`; `.gitattributes` forces LF line endings for scripts.
- A README explaining what each service does and how to run it locally **without Docker** (Son containerises it on Night 2).
- The builder may run Postgres and Redis however it likes to develop and test, but commits nothing Docker- or Kubernetes-related.

## Delivery

- **Repo:** public, `github.com/sontrinh2003/transitpulse`. Son creates it empty (no README, licence or .gitignore) so the first push is clean.
- **Build:** Claude builds the app in its cloud workspace and pushes it in small commits Son can read. Nothing is pushed without Son's go-ahead.
- **Son's working copy:** cloned into WSL at `~/code/transitpulse` (Linux filesystem: real permissions, fast builds, reliable file watching), opened from Windows through VS Code's WSL connection. Not on `D:\Code`, which would put it on the Windows filesystem via `/mnt/d`.
- Because the repo is public, everything committed is visible to anyone: secrets stay in `.env` (ignored) and replay samples contain only public feed data.

## Testing

- Unit tests for the domain rules: section delay, section state precedence, on-time %, alternatives selection, alert-to-section mapping, line ordering from static data.
- API tests against a real Postgres and Redis (for CI on Night 3).
- Replay-mode feed samples double as test fixtures.
- Web: a few component tests for section rendering and stale-data banner.

## Decided by Son

- Metro trains only; trams and buses only as nearby-route suggestions.
- Rich disruption view: bus-replaced sections, delayed sections, alternatives when the delay is long.
- Alternatives: train alternatives + nearby tram/bus routes (no live times) + official journey planner link.
- Approach A: separate services with Redis.
- Claude writes the app; Son does the DevOps parts.

## Claude's calls (correct any)

- **.NET 10 (LTS)**, not .NET 8: .NET 8 left support in November 2026, and a project built now should be on a supported runtime. Interview line: "I chose the current LTS."
- Postgres and Redis (latest stable major versions, pinned).
- React with Vite and TypeScript.
- Importer applies migrations.
- Worker uses a Postgres advisory lock to stay a singleton.
- Replay mode with committed recorded samples.
- Defaults: poll every 30 s; delayed section ≥ 3 min; alternatives at ≥ 15 min; nearby radius 400 m; history kept 14 days.
- No authentication: a public read-only dashboard.
- The Importer also loads the **metro** scheduled timetable (needed for departures and on-time %); tram and bus timetables stay out.
- The Worker has a small health port so it can be probed like the API.
- The web app calls a relative `/api` path; routing it is part of Son's container work.
- Synthetic replay samples until the key arrives, then real recordings.

## Left to the builder

- Exact table design and indexes.
- Exact GTFS Schedule source URL and how its zip is structured per mode (verify against the current Transport Victoria open data portal).
- How bus-replacement alerts are recognised (alert effect fields first, text as fallback) and how affected stops map to sections.
- Library choices within .NET (protobuf bindings, data access) and the web (chart/strip rendering).
- The journey planner link format.
