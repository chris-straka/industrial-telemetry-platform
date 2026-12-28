# IoT Telemetry & Anomaly Detection

A .NET 10 platform that buffers machine readings during network outages and detects abnormal temperatures as readings arrive. A simulated fleet sends data through a SQLite gateway to Kafka. A diagnostics worker scores each machine independently, saves decisions in PostgreSQL and publishes alerts to an Angular dashboard over SignalR.

**Why the sensor range matters.** A failed probe reports −999 °C. Feeding those values into an online detector made genuine 245 °C spikes look ordinary. On a seeded replay, separating probe faults from temperature measurements raised overheat detection from **0 to 703 of 704**, with **0 false alarms in 4,192 normal readings**.

[Reproduce the result](#detector-replay) · [Run the outage demo](#outage-demo) · [Trace a reading](docs/LEARN.md) · [Discuss design decisions](docs/Interview.md)

![Four simulated machines on the Angular dashboard, with a temperature chart, probe faults and recent alerts](docs/dashboard.png)

_Production dashboard build with synthetic SignalR readings and illustrative alert text. Gaps in a line mark readings outside the probe range. Hiding a machine leaves its alerts visible._

## Detector replay

Run from the repository root with the .NET 10 SDK and Make. This experiment runs locally without Docker, a database or an API key.

```sh
make replay
```

The [replay test](tests/Industrial.Diagnostics.Tests/DetectorQualityTests.cs) sends the same 5,600 inputs through two versions of the detector. Both use the checked-in ML.NET artifact and independent windows for eight machines. The control feeds every value to ML.NET. The production path flags readings outside −50 to 400 °C separately and keeps them out of the window.

| Outcome | Observed | Interpretation |
| --- | ---: | --- |
| Overheats detected with no range check | 0 / 704 | Dropouts distort the reference window |
| Overheats detected with the range check | 703 / 704 | One missed overheat |
| Dropouts detected by the range rule | 544 / 544 | The rule handles physically implausible values |
| Normal readings flagged by the combined detector | 0 / 4,192 | False alarms on this synthetic stream |

Each machine emits 700 samples. The test excludes the first 20 per machine from the counts. Every tenth sample is a dropout. Every seventh is a 245 °C overheat unless a dropout takes precedence. Normal temperatures range from 70 to below 110 °C. The [experiment notes](docs/ML/MLOps.md) explain the seed, thresholds and limits. Real equipment accuracy and end-to-end throughput remain unmeasured.

## Outage demo

Use Docker with Compose v2 and Make. The queue inspection command uses curl and Python 3. A fresh checkout uses local rules for diagnosis. No model credentials are required.

```sh
git clone https://github.com/chris-straka/industrial-telemetry-platform.git
cd industrial-telemetry-platform
docker compose up -d --build
docker compose ps
```

Wait for [gateway readiness](http://localhost:5272/health/ready) and the first readings on the [dashboard](http://localhost:5173). Four devices each emit one sample every two seconds. The first start installs dashboard dependencies and creates development certificates. Run `make fleet` for twelve devices.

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

## Architecture

```mermaid
flowchart LR
  S[Sensor emulator] -->|HTTPS + mTLS| G[SQLite gateway]
  G -->|gRPC + mTLS| I[Ingestion]
  I --> E[(Kafka events)]
  E --> D[Diagnostics]
  D -->|One transaction| P[(PostgreSQL + outbox)]
  D -->|Malformed records| Q[(Kafka dead letters)]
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
docker compose config --quiet
./scripts/e2e.sh          # Requires a running Docker daemon
```

The [isolated Compose suite](scripts/e2e.sh) uses its own project and volumes. It injects an ingestion outage, a gateway restart, a database interruption, malformed messages, failed and ambiguous Kafka publishes, and identity failures. It cleans up its test volumes on exit.

## Operations and limitations

- **Local endpoints** include the [dashboard](http://localhost:5173), [Web API readiness](http://localhost:5090/health/ready), [ingestion readiness](http://localhost:5089/health/ready), [queue](http://localhost:5272/buffer), [quarantine](http://localhost:5272/buffer/quarantine?limit=10), [Kafka UI](http://localhost:8080) and [alert inbox](http://localhost:8025).
- **Trust boundaries** use per-device certificates on port 5273, an allowlisted gateway certificate on gRPC port 5091, Kafka workload certificates and ACLs, and verified PostgreSQL TLS. The local CA, single broker, shared development credentials and unauthenticated observability traffic constrain the demo. See [security](docs/Security.md) and [rotation](docs/CA-lifecycle.md).
- **Supported environment** is Docker Compose. Helm and Terraform are prototypes. See [open work](TODO.md), [Kafka delivery](docs/Kafka.md), [SQLite durability](docs/DB/SQLite.md) and [alert tuning](docs/Alert-tuning.md).
