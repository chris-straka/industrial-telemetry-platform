# Interview walkthrough

## The short version

> I built a telemetry pipeline for simulated machines that can lose their connection to the cloud.
> The gateway commits each accepted reading to SQLite, then retries delivery by message ID.
> The most surprising failure came from the detector. A broken probe reported −999 °C, which
> distorted the statistics enough to hide every simulated overheat. I separated sensor faults
> from plausible temperatures and replayed the same data. Detection went from zero to 703 of
> 704 overheats with no false alerts on 4,192 normal readings.

Use the numbers together with the qualifier **seeded simulation**. The experiment measures the detector. It says nothing about factory accuracy, end-to-end latency or the correctness of a suggested diagnosis.

## A five-minute demo

| Time | Show | Explain |
| --- | --- | --- |
| Before the call | Run `make replay` once to restore dependencies. For the live demo start [Compose](../README.md#outage-demo) and wait for readings. | Keep the local rule-based advisor selected. No API key is needed. |
| 0–1 min | Run `make replay` again. Compare the control and gated overheat counts. | Both runs use the same artifact, devices and input values. Only the treatment of implausible samples differs. |
| 1–2 min | In the [dashboard](http://localhost:5173), hide a device. Find a probe fault and a high-temperature alert. | The chart hides a line while the alerts stay visible. A sensor fault breaks the line instead of stretching the scale. |
| 2–3 min | Run `make chaos-cloud-down`, wait 15 seconds and run `make queue`. | Ingestion is stopped. The gateway still accepts readings. A connected browser can become stale. |
| 3–4 min | Run `make chaos-gateway-kill`. Once the gateway is ready, repeat `make queue`. | This restarts the container with its volume intact. The depth can increase as new readings arrive. |
| 4–5 min | Run `make chaos-cloud-up` and `make verify`. | Explain the drain checks and the sequence numbers the audit can see. Never promise that every sample was acquired and persisted. |

If Docker is unavailable, use the [replay test](../tests/Industrial.Diagnostics.Tests/DetectorQualityTests.cs), [mixed batch test](../tests/Industrial.Ingestion.Tests/TelemetryServiceTests.cs) and [dashboard preview](dashboard.png). These let you demonstrate the code paths without implying that you ran a live outage.

## Questions worth rehearsing

### Why use SQLite at the edge?

It gives one local transaction for a payload and its identity, a unique index for retries and ordered reads for upload. WAL lets readers proceed while a writer commits. The gateway sets `synchronous=FULL` on each connection and pays the cost of a sync for each new accepted reading. The guarantee assumes the disk honors flushes. A destroyed volume still loses its contents. [Durability details](DB/SQLite.md)

### What if the gateway writes the row but the sensor never receives the 202?

The sensor can retry the same ID. The gateway checks live, recently settled and quarantined IDs **before** reserving capacity. A known ID still gets 202 when the queue is full. A new one gets 429 and a retry delay. The sensor can exhaust its own retry budget. The local dedupe horizon is finite, with the PostgreSQL unique index as the downstream guard.

### How would you size the queue?

The default four devices produce two readings per second in total. A 500,000-row limit gives about 69 hours at that steady rate from empty. Twelve devices give about 23 hours. Those are arithmetic upper bounds. Disk space, prior backlog and sustained write speed matter. After recovery, uploads must outpace incoming samples or the queue never drains.

### What does a partial Kafka failure look like?

Suppose A is persisted, B fails validation and C times out. Ingestion names A as accepted and B as rejected. It omits C. The gateway deletes A, quarantines B and retries C even if the broker actually stored the first attempt. Treating C as a rejection would discard the gateway's durable copy. [Service implementation](../src/Industrial.Ingestion.Api/Features/Ingestion/TelemetryService.cs)

### Why keep both a UUID and a sequence number?

The sensor generates a UUIDv7 once to identify a logical reading across retries. Its sequence resets on restart and serves as a gap indicator. The database enforces uniqueness on the UUID. A time-ordered UUID does not replace a trusted clock or establish global event order.

### What if the database commits just before the worker crashes?

Kafka can replay the record because the offset is still uncommitted. Diagnostics checks the ID before advancing the detector and has a unique index as a final guard. A failed write invalidates that machine's in-memory state. On a new partition assignment the worker clears cached windows because another worker may have advanced them. [Consumer](../src/Industrial.Diagnostics.Worker/Features/Diagnostics/TelemetryConsumerWorker.cs)

### Why an outbox if Kafka already supports transactions?

The reading and pending alert share a PostgreSQL transaction. A separate worker locks pending rows and publishes them to Kafka. A crash between the broker acknowledgement and marking a row published can duplicate an alert. Browser deduplication is bounded. The publisher can also hold a row lock while awaiting advice, so a slow provider reduces alert throughput. [Publisher](../src/Industrial.Diagnostics.Worker/Features/Diagnostics/AlertOutboxPublisherWorker.cs)

### Why a statistical detector if a threshold can catch 245 °C?

A simple high threshold could solve this synthetic benchmark. The useful engineering problem is keeping each machine's rolling reference valid across dropouts, replays and restarts. To justify the extra complexity, compare against threshold and rolling-median baselines on held-out machines with varying operating ranges, gradual faults and drift. Measure false alarms per machine-hour and detection delay as well as recall.

### What does the AI decide?

Detection finishes and commits first. Local rules use the median, median absolute deviation, oil pressure and trend. The optional advisor also receives neighboring-machine context and earlier faults. It checks numbers cited in causes and evidence, retries an unsupported answer once and falls back on failure or timeout. A real number can still support a wrong explanation. These are hypotheses for an operator. [Advisor tests](../src/diagnosis-advisor/tests/test_advisor.py)

### Why a Kafka group per Web API instance?

Each instance owns its SignalR connections. A shared group would divide partitions across servers, leaving local browsers with partial streams. Separate groups increase broker traffic as replicas grow. A backplane and a replay API would address fan-out cost and missed updates during disconnects separately.

### What would you change before a real deployment?

Start with persistent device run IDs and counts, then load-test outage recovery and database write capacity. Add replicated brokers, operating limits for the local disk, managed credentials and authenticated operator access. The single-broker Compose demo cannot demonstrate broker failover. [Remaining work](../TODO.md)
