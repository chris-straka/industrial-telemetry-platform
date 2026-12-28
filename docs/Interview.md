# Interview walkthrough

## The short version

> I built a .NET pipeline that keeps collecting readings from simulated machines during cloud
> outages. The gateway saves each reading to SQLite before acknowledging it. If an upload times
> out, the gateway retries with the same message ID. Kafka can deliver a reading twice, so I
> made that ID unique in PostgreSQL. An ML.NET worker tracks each machine's normal temperature,
> and the dashboard distinguishes overheating from a failed sensor.

## A five-minute demo

| Time | Show | Explain |
| --- | --- | --- |
| Before the call | Start [Compose](../README.md#outage-demo) and wait for readings. Run `make replay` once to restore dependencies for the optional debugging example. | Keep the local rule-based advisor selected. No API key is needed. |
| 0–1 min | Open the [dashboard](http://localhost:5173) and run `make queue`. | Trace one reading from the sensor to SQLite, Kafka and PostgreSQL. Point out where the gateway acknowledges it. |
| 1–2 min | Run `make chaos-cloud-down`, wait 15 seconds and run `make queue` again. | Ingestion is stopped. The gateway still accepts readings even as the chart stops updating. |
| 2–3 min | Run `make chaos-gateway-kill`. Once the gateway is ready, repeat `make queue`. | The container restarted with its volume intact. The backlog should still be there. New readings can increase the count. |
| 3–4 min | Run `make chaos-cloud-up` and watch the queue drain. | Explain how the gateway retries unconfirmed IDs and how PostgreSQL handles a redelivery. |
| 4–5 min | Run `make verify`. While it runs, show a probe fault and a temperature spike on the dashboard. | The audit pauses sensors and checks for duplicate IDs and visible sequence gaps. It cannot count samples that never left a device. |

If Docker is unavailable, use the [replay test](../tests/Industrial.Diagnostics.Tests/DetectorQualityTests.cs), [mixed batch test](../tests/Industrial.Ingestion.Tests/TelemetryServiceTests.cs) and [dashboard preview](dashboard.png). These let you demonstrate the code paths without implying that you ran a live outage.

## Debugging example for a follow-up question

**Why did the detector miss an obvious spike?** A simulated probe reported −999 °C when it failed. Feeding those values into the rolling baseline distorted it enough to hide even a 245 °C spike. I classified out-of-range readings as sensor faults and kept them out of the baseline, including when the worker rebuilt its history after a restart.

Run `make replay` to compare both paths on the same seeded simulation. With failed probes in the baseline, the detector missed all 704 overheats. With those readings excluded, it caught 703 and flagged none of the 4,192 normal readings. The [experiment](ML/MLOps.md) isolates one failure mode. It leaves performance on real equipment open.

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

### How does the daily report tell a dead sensor from a lost connection?

It compares two clocks. Each reading carries the time the sensor took it and the time the cloud received it. SQL's `LEAD` finds gaps between readings on the sensor's clock, so a gap over a minute means the machine was silent. A reading that arrived more than a minute after it was taken came through an outage and counts as late. The report runs under a database role that can only `SELECT`. While a site is still offline the two cases look the same, so that day has to be run again after the queue drains. [Query](../src/daily-report/report/daily.sql)

### Why a Kafka group per Web API instance?

Each instance owns its SignalR connections. A shared group would divide partitions across servers, leaving local browsers with partial streams. Separate groups increase broker traffic as replicas grow. A backplane and a replay API would address fan-out cost and missed updates during disconnects separately.

### What would you change before a real deployment?

Start with persistent device run IDs and counts, then load-test outage recovery and database write capacity. Add replicated brokers, operating limits for the local disk, managed credentials and authenticated operator access. The single-broker Compose demo cannot demonstrate broker failover. [Remaining work](../TODO.md)
