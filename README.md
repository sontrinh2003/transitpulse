# TransitPulse

![CI](https://github.com/sontrinh2003/transitpulse/actions/workflows/ci.yml/badge.svg)

A live disruption monitor for Melbourne's metro trains. For each line it shows which sections are replaced by buses, which are running late and by how much, how the line has performed today and over the last week, and what else you can take when a delay is long: another train line, nearby tram and bus routes, or the official journey planner.

It is built from Transport Victoria's open data: the GTFS Schedule (timetable) and GTFS Realtime (live trip updates and service alerts).

TransitPulse is also a working DevOps project. The same four container images run under Docker Compose, in a GitHub Actions pipeline and on Kubernetes. Every change reaches `main` only through a pull request that passes tests, image builds, a vulnerability scan and a smoke test that starts the whole stack.

## How it fits together

```
Transport Victoria feeds ──► Worker ──► Postgres ◄── API ◄── Web dashboard
  (trip updates,            (polls,     (timetable,   (.NET,    (React, served
   service alerts)           1 copy)     history)      any number of copies)  by nginx)
                               │                         │
                               └────────► Redis ◄────────┘
                                     (latest snapshot)
GTFS Schedule zip ──► Importer (runs once, then exits) ──► Postgres
```

| Service | What it does | How it runs |
|---|---|---|
| **Importer** (`src/TransitPulse.Importer`) | Applies database migrations, then loads the timetable: metro trains in full; trams and buses as stop locations and the routes serving them. | Once, before anything else. Exits 0 on success, 1 on failure. A Compose service with `restart: on-failure:3`; a Kubernetes Job. |
| **Worker** (`src/TransitPulse.Worker`) | Polls the live feeds every 30 seconds, works out each section's state, and writes a snapshot to Redis and Postgres. Records arrivals for the on-time figures. | **Exactly one active copy.** The feeds allow 24 calls a minute, so two pollers would get the key throttled. A second copy waits on a Postgres advisory lock instead of polling, and takes over if the first stops. |
| **API** (`src/TransitPulse.Api`) | Read-only JSON for the dashboard. Reads the snapshot from Redis, or from Postgres when Redis is down. | As many copies as you like (two on Kubernetes). |
| **Web** (`web/`) | The dashboard, served by nginx, which also forwards `/api/` to the API. | Static files in an unprivileged nginx image. |
| **Shared** (`src/TransitPulse.Shared`) | Settings, domain rules, feed parsing, database access. Used by all three .NET services so they agree on the schema. | Library. |

Postgres is the source of truth and keeps its data on a volume. Redis is only a cache: if it is empty or down, the API reads from Postgres and the Worker's next poll refills it.

### Health checks

- API: `GET /health/live` (the process is up) and `GET /health/ready` (200 when Postgres is reachable; `"status": "degraded"` when Redis is down; 503 when Postgres is down). The body includes `snapshotAgeSeconds`.
- Worker: `GET /health/live` and `GET /health/status` (whether it holds the lock, its last successful poll and last error) on `WORKER_HEALTH_PORT` (8081).

On Kubernetes, readiness probes use `/health/ready` and liveness probes use `/health/live`. Liveness never checks a dependency, so a database outage takes Pods out of traffic instead of restarting them.

## Running it with Docker Compose

You need Docker and a free API key from the [Transport Victoria open data portal](https://opendata.transport.vic.gov.au/dataset/gtfs-realtime).

```bash
echo "TRANSIT_API_KEY=<your key>" > .env
chmod 600 .env
docker compose up -d --build
```

Open <http://localhost:8088>. Compose starts Postgres and Redis, waits for them to be healthy, runs the Importer to completion, then starts the Worker, API and dashboard. Without a key in `.env`, Compose refuses to start and says so.

`compose.yaml` uses the small sample timetable in `samples/gtfs-mini` (two lines), so it runs anywhere, including CI. For the full network, add a git-ignored `compose.override.yaml`; Compose merges it automatically:

```yaml
services:
  importer:
    environment:
      GTFS_SOURCE: https://opendata.transport.vic.gov.au/dataset/3f4e292e-7f8a-4ffe-831f-1953be0fe448/resource/8af7737c-5c9e-4022-aa98-911aa04370a7/download/gtfs.zip
```

`GTFS_SOURCE` also accepts a local `.zip` path or folder, mounted into the container.

## Running it on Kubernetes

The `k8s/` folder deploys the stack to a local [kind](https://kind.sigs.k8s.io/) cluster using the images CI publishes to GitHub Container Registry, pinned to a commit SHA.

| Object | Runs |
|---|---|
| StatefulSet with a PersistentVolumeClaim, plus a Service | Postgres |
| Deployment and Service | Redis, API (2 replicas), Worker (1), web |
| Job | Importer, downloading the current timetable |
| NodePort Service on 30080, mapped to `127.0.0.1:8088` by `kind-cluster.yaml` | The dashboard |
| ConfigMap and Secrets | Shared settings, the database password and the API key |

You need Docker, [kind](https://kind.sigs.k8s.io/docs/user/quick-start/) and `kubectl`. Secrets are created from the command line, never from files in the repo:

```bash
kind create cluster --config k8s/kind-cluster.yaml
kubectl apply -f k8s/namespace.yaml
kubectl config set-context --current --namespace=transitpulse

kubectl create secret generic postgres --from-literal=password=transitpulse
kubectl create secret generic transit-api \
  --from-literal=key="$(grep '^TRANSIT_API_KEY=' .env | cut -d= -f2-)"

kubectl apply -f k8s/config.yaml -f k8s/postgres.yaml -f k8s/redis.yaml
kubectl apply -f k8s/importer.yaml
kubectl wait --for=condition=complete job/importer --timeout=10m
kubectl apply -f k8s/api.yaml -f k8s/worker.yaml -f k8s/web.yaml
```

Open <http://localhost:8088>. `kind delete cluster --name transitpulse` removes everything, including the Postgres data.

## CI/CD

`.github/workflows/ci.yml` runs on every pull request and on every push to `main`:

| Job | What it checks |
|---|---|
| `dotnet` | Builds and runs the .NET tests against real Postgres and Redis service containers |
| `web` | Installs from the lock file, runs the web tests, builds the dashboard |
| `images` | Builds all four images in parallel and scans each with Trivy; any critical vulnerability with a fix available fails the build. On `main`, publishes each image to `ghcr.io/sontrinh2003/transitpulse-<service>:<commit SHA>` |
| `smoke` | Starts the whole stack with `compose.yaml`, waits for the API's `/health/ready`, checks nginx serves the dashboard, and prints container logs on failure |
| `ci-ok` | Passes only if every job above succeeded; this is the single check branch protection requires |

Supporting practices:

- **Branch protection:** a ruleset on `main` requires a pull request, a passing `ci-ok` and an up-to-date branch, blocks force pushes and deletion, and allows no bypass.
- **Dependabot** opens weekly grouped updates for GitHub Actions, NuGet, npm and Docker base images, each tested by the same pipeline. Major .NET versions are ignored to stay on .NET 10 LTS.
- **Supply chain:** third-party actions that handle credentials are pinned to a full commit SHA; images are tagged by commit SHA; the published images are public and contain no secrets.
- **Images** are multi-stage builds that run as non-root users and are built with the repository root as context, filtered by `.dockerignore`.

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

The API listens wherever ASP.NET's standard variables say (`ASPNETCORE_URLS` or `ASPNETCORE_HTTP_PORTS`; 8080 in the container images). Logs from all services are JSON on standard output.

**Quoting:** the connection string contains semicolons, so `.env.example` quotes it. That is what bash's `source` needs. `docker run --env-file` does not strip quotes, though; it would pass them through as part of the value.

## Running without containers (Ubuntu / WSL)

For working on the code itself. You need the .NET 10 SDK, Node.js 22 or later, PostgreSQL and Redis:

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

The sample data has two lines (Sandringham and Frankston, with real stations) and a bus replacement between South Yarra and Elsternwick. Regenerate the samples before a demo: they are built around the current time. For live data, set `FEED_MODE=live` and `TRANSIT_API_KEY` in `.env` and restart the Worker.

## Tests

```bash
dotnet test                  # needs Postgres and Redis on localhost
cd web && npm test -- --run
```

Every test case, with what it proves, is listed in the [test cases appendix](docs/test-cases.md).

Database tests create and drop their own `transitpulse_test_*` databases. Point them elsewhere with `TEST_POSTGRES_CONNECTION` and `TEST_REDIS_CONNECTION` (Redis tests use database 15). Without local installs, throwaway containers work:

```bash
docker run -d --rm --name tp-test-pg -p 127.0.0.1:5432:5432 \
  -e POSTGRES_USER=transitpulse -e POSTGRES_PASSWORD=transitpulse -e POSTGRES_DB=transitpulse postgres:17
docker run -d --rm --name tp-test-redis -p 127.0.0.1:6379:6379 redis:8
dotnet test
docker stop tp-test-pg tp-test-redis
```

## Repository layout

| Path | Contents |
|---|---|
| `src/` | The Importer, Worker, API and Shared .NET projects, each service with its Dockerfile |
| `web/` | React dashboard, its Dockerfile and `nginx.conf` |
| `tests/` | .NET tests |
| `samples/` | Sample timetable used by default, in Compose and in CI |
| `compose.yaml` | The full stack for Docker Compose |
| `k8s/` | kind cluster definition and Kubernetes manifests |
| `.github/` | CI workflow and Dependabot configuration |
| `docs/` | Design, build plan and test case appendix |

## Data and licence

Data: Transport Victoria, licensed under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). This project is not affiliated with or endorsed by Transport Victoria. The GTFS Realtime schema in `src/TransitPulse.Shared/Feeds/Proto` is © The GTFS Specifications Authors, Apache License 2.0.
