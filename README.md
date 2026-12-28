# IoT Telemetry & Anomaly Detection

This .NET 10 pipeline collects readings from simulated machines during cloud outages. A SQLite gateway buffers readings locally and retries uploads over gRPC when connectivity returns. An ML.NET worker consumes readings from Kafka to detect temperature spikes on each machine. The web API streams readings and alerts to an Angular dashboard over SignalR. A Python and SQL job emails a summary of each day the next morning.

**What if an upload succeeds but the reply gets lost?** The gateway retries with the same message ID. Kafka can deliver both copies, but a unique PostgreSQL index keeps one row per ID. The worker saves an anomaly and its pending alert in the same transaction so another worker can resume publication after a crash.

[Architecture](#architecture) · [Run the outage demo](#outage-demo) · [See the daily report](#daily-report) · [Try the detector without Docker](#detector-replay) · [Trace a reading](docs/LEARN.md) · [Interview walkthrough](docs/Interview.md)

![Four simulated machines on the Angular dashboard, with a temperature chart, probe faults and recent alerts](docs/dashboard.png)

_Production dashboard build with synthetic SignalR readings and illustrative alert text. Gaps in a line mark readings outside the probe range. Hiding a machine leaves its alerts visible._

## Architecture

```mermaid
flowchart LR
  S[Sensor emulator] -->|HTTPS + mTLS| G[SQLite gateway]
  G -->|gRPC + mTLS| I[Ingestion]
  I --> E[(Kafka events)]
  E --> D[Diagnostics]
  D -->|One transaction| P[(PostgreSQL + outbox)]
  D -->|Malformed records| Q[(Kafka dead letters)]
  P -->|Read-only SQL| R[Daily report email]
  P --> A[Outbox publisher]
  A -. Optional advice .-> L[LangChain service]
  A --> K[(Kafka alerts)]
  E --> W[Web API]
  K --> W
  W -->|SignalR| U[Angular dashboard]
```

| Boundary | What happens on failure |
| --- | --- |
| Sensor → gateway | Acquisition runs independently. A full channel or exhausted HTTP retries can drop a sample. Both losses have counters. |
| Gateway → ingestion | A new reading receives HTTP 202 after SQLite commits with WAL and `synchronous=FULL`. At capacity, a new ID gets 429 and `Retry-After`. Known retries consume no new slot. |
| Ingestion → Kafka | A batch can partially succeed. The gateway removes IDs acknowledged as persisted, quarantines explicit validation failures, and retries unnamed IDs. |
| Kafka → PostgreSQL | Diagnostics commits offsets after processing. Replays meet a unique `MessageId` index. A malformed record or tombstone requires an acknowledged dead-letter copy first. |
| Database → alert | A reading and its pending alert commit together. Publication can repeat after an ambiguous acknowledgement. The dashboard remembers recent IDs in bounded windows. |
| Web API → browser | Each replica consumes both topics in its own group for local clients. A disconnected browser can miss messages. There is no historical catch-up endpoint. |

The sensor assigns a UUIDv7 and `OccurredAt` once. The cloud adds `ReceivedAt`. The chart uses event time so delayed samples retain their original position. The detector reconstructs its window in database processing order so a drifting sensor clock cannot reorder that history.

## Outage demo

Use Docker with Compose v2 and Make. The queue inspection command uses curl and Python 3. A fresh checkout uses local rules for diagnosis. No model credentials are required.

```sh
git clone https://github.com/chris-straka/industrial-telemetry-platform.git
cd industrial-telemetry-platform
docker compose up -d --build
docker compose ps
```

Wait for [gateway readiness](http://localhost:5272/health/ready) and the first readings on the [dashboard](http://localhost:5173). Four devices each emit one sample every two seconds. The first start installs dashboard dependencies and creates development certificates. Run `make fleet` for twelve devices.

Record the queue depth, stop ingestion and restart the gateway while it has unsent data. The SQLite volume should preserve the backlog across the restart. [Compose](docker-compose.yaml) caps the queue at 500,000 readings. At the limit the gateway refuses new IDs with HTTP 429.

```sh
make queue                # Record the current depth
make chaos-cloud-down     # Stop ingestion while the sensors keep running
sleep 15
make queue                # Depth should grow
make chaos-gateway-kill   # Restart the gateway with the same SQLite volume
curl --retry 10 --retry-connrefused -fsS http://localhost:5272/health/ready
make queue                # Once ready, the backlog should still be there
make chaos-cloud-up       # Restore ingestion and watch the queue drain
make verify               # Pause sensors, drain, audit, then resume them
make down                 # Stop the default stack and retain its data
```

If interrupted, run `make chaos-cloud-up` before resuming. To stop the expanded fleet use `docker compose --profile fleet down`. Avoid `make clean` unless you intend to erase data and the development certificates.

In [Grafana](http://localhost:3000), watch queue depth and oldest message age. The initial local login is `admin` / `admin`. [The audit](scripts/verify.sh) checks the edge queue, consumer lag, pending alerts, a nonempty database and duplicate IDs. It can report gaps between observed sequence numbers. Only the sensor knows whether its final sample ever left the device.

## Daily report

![Daily report email putting a machine that went silent first, then one that overheated nine times](docs/daily-report.png)

_Made from the [sample day](src/daily-report/tests/sample_day.py) the tests use._

Every morning the [report](src/daily-report/report/daily.sql) covers the day before: how long each machine was online, its temperature alerts, bad sensor readings and silent periods. The machine to check first goes on top, and a CSV is attached. A machine that sent nothing still gets a row if it reported in the past week.

Silence is measured on the sensor's clock. Readings the gateway saved during an outage count as late, never as missing. If a site is still cut off when the report goes out, run that day again once its queue drains.

```sh
make report                                                      # Email today so far
docker compose run --rm daily-report send --date 2026-12-27     # Email any other day
```

Read it in the [local inbox](http://localhost:8025). Nothing leaves your computer. Set `REPORT_HOUR` and `REPORT_TIMEZONE` in `.env` to change when it runs. If the container is down at that time, the report is skipped, so send that day by hand. The live emulator gives every machine the same fault rate, so its machines look alike in the report.

## Detector replay

Run from the repository root with the .NET 10 SDK and Make. This experiment runs locally without Docker, a database or an API key.

```sh
make replay
```

The [replay test](tests/Industrial.Diagnostics.Tests/DetectorQualityTests.cs) sends 5,600 simulated readings from eight machines through two versions of the same ML.NET detector. A failed probe reports −999 °C. One version feeds that value into the machine's rolling baseline. The other flags the sensor fault separately and keeps it out of the baseline.

The [experiment notes](docs/ML/MLOps.md) show how that choice affects missed overheats and false alarms. This regression test uses a fixed synthetic stream. Real equipment accuracy and end-to-end throughput remain unmeasured.

## Diagnosis

The [offline advisor](src/Industrial.Diagnostics.Worker/Features/Diagnostics/Advice/RuleBasedDiagnosisAdvisor.cs) compares plausible prior readings using a median and median absolute deviation. Oil pressure and a rising trend help choose an explanation. An alert suggests a possible cause for investigation.

For optional model-generated text, follow [.env.example](.env.example) and enable the `ai` profile and `LangChain` provider together. Recreate the stack with `docker compose up -d --build`. The [Python service](src/diagnosis-advisor/diagnosis/advisor.py) sends machine and fleet context to the configured model. An external provider receives that context and may bill for calls. A failed, slow or unsupported answer falls back to local rules. This can delay an alert but leaves the committed decision intact.

## Build and test

Use .NET 10, Node 24, npm and uv. On Apple Silicon, `brew install protobuf grpc` supplies native code generators if Rosetta is unavailable.

```sh
make restore
dotnet build IndustrialPlatform.slnx --no-restore --warnaserror
dotnet test IndustrialPlatform.slnx --no-build
dotnet format IndustrialPlatform.slnx --no-restore --verify-no-changes
dotnet ef migrations has-pending-model-changes --project src/Industrial.Diagnostics.Worker --no-build
(cd src/Industrial.Web.Dashboard && npm ci && npm run lint && npm test && npm run build)
(cd src/diagnosis-advisor && uv sync --frozen && uv run ruff check . && uv run ruff format --check . && uv run pytest)
(cd src/daily-report && uv sync --frozen && uv run ruff check . && uv run ruff format --check . && TEST_DATABASE_URL=postgresql://postgres@localhost:5432/postgres uv run pytest)   # Any Postgres. Uses temporary tables
docker compose config --quiet
./scripts/e2e.sh          # Requires a running Docker daemon
```

The [isolated Compose suite](scripts/e2e.sh) uses its own project and volumes. It injects an ingestion outage, a gateway restart, a database interruption, malformed messages, failed and ambiguous Kafka publishes, and identity failures. It cleans up its test volumes on exit.

## Operations and limitations

- **Local endpoints** include the [dashboard](http://localhost:5173), [Web API readiness](http://localhost:5090/health/ready), [ingestion readiness](http://localhost:5089/health/ready), [queue](http://localhost:5272/buffer), [quarantine](http://localhost:5272/buffer/quarantine?limit=10), [Kafka UI](http://localhost:8080) and [alert and report inbox](http://localhost:8025).
- **Trust boundaries** use per-device certificates on port 5273, an allowlisted gateway certificate on gRPC port 5091, Kafka workload certificates and ACLs, and verified PostgreSQL TLS. The local CA, single broker, shared development credentials and unauthenticated observability traffic constrain the demo. See [security](docs/Security.md) and [rotation](docs/CA-lifecycle.md).
- **Supported environment** is Docker Compose. Helm and Terraform are prototypes. See [open work](TODO.md), [Kafka delivery](docs/Kafka.md), [SQLite durability](docs/DB/SQLite.md) and [alert tuning](docs/Alert-tuning.md).
