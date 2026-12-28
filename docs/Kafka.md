# Kafka delivery and recovery

The gateway retains readings until ingestion settles them. Kafka decouples the speed of ingestion from that of the database and the browser relay. A prolonged consumer outage can still outlast broker retention, and a full broker can reject new writes.

## Streams and consumers

[Compose](../docker-compose.yaml) creates six partitions per topic on one broker with replication factor one. The client identities have distinct topic and group permissions.

| Topic | Producer | Consumer | Key |
| --- | --- | --- | --- |
| `telemetry-events` | Ingestion | Diagnostics group and each Web API replica | Equipment ID |
| `telemetry-alerts` | Diagnostics outbox | Each Web API replica | Equipment ID |
| `telemetry-events-dlq` | Diagnostics | Operator inspection | Source topic, partition and offset |

Keying by equipment routes a machine's events to the same partition for a stable partition count. Kafka preserves log order within a partition. Retries can append an older reading later. The system stores event time separately and makes no global order guarantee.

## Production and partial settlement

[The producer](../src/Industrial.Ingestion.Api/Program.cs) uses idempotence and `Acks.All`. On the local single broker that still means just one replica. Producer idempotence protects the broker protocol's retries. An independent application resend after a lost gRPC response can still append another event with the same ID.

[Ingestion](../src/Industrial.Ingestion.Api/Features/Ingestion/TelemetryService.cs) queues sends before waiting on the results. This allows batching without serially paying for a round trip per record.

| Result | gRPC response | Gateway action |
| --- | --- | --- |
| Deterministic validation failure | Rejected ID | Quarantine and remove the live row |
| Broker reports `Persisted` | Accepted ID | Remove the live row |
| Queue exception, timeout, `NotPersisted` or `PossiblyPersisted` | Neither list | Keep the row for retry |
| Lost reply, contradictory lists or unknown ID | No usable settlement | Keep the entire batch |

The [mixed-batch test](../tests/Industrial.Ingestion.Tests/TelemetryServiceTests.cs) includes synchronous and asynchronous failures in one request. It also pins the generated protobuf response tags.

## Processing and replay

[Diagnostics](../src/Industrial.Diagnostics.Worker/Features/Diagnostics/TelemetryConsumerWorker.cs) disables automatic commits. If persistence fails, it seeks back to the current offset before retrying. If seeking fails, it stops so that a later commit cannot silently skip the failed record.

The worker checks the ID before scoring. A unique index closes the race between that check and insertion. A failed transaction invalidates the machine's detector state. A fresh partition assignment clears the worker's cache. The next observation rebuilds its reference from the last plausible persisted temperatures.

Malformed JSON, invalid envelopes and tombstones take the [dead-letter path](../src/Industrial.Diagnostics.Worker/Features/Diagnostics/DeadLetterPublisher.cs). The copy contains the source coordinates, reason and bounded payload. An unconfirmed copy keeps the original offset retryable. The source coordinates identify duplicate copies.

## Alerts and browser delivery

An anomaly row and a pending alert commit in a single PostgreSQL transaction. The [publisher](../src/Industrial.Diagnostics.Worker/Features/Diagnostics/AlertOutboxPublisherWorker.cs) claims rows with `FOR UPDATE SKIP LOCKED`, stores the explanation and then publishes. A crash after Kafka accepts a message can cause a second send. Both sends use the original ID.

Each [Web API replica](../src/Industrial.Web.Api/Program.cs) suffixes its group with the machine name. Distinct names let every replica consume both streams for its local clients. A new group starts at the latest offsets. The [browser](../src/Industrial.Web.Dashboard/src/app/app.component.ts) keeps separate windows for 2,000 event IDs and 500 alert IDs. Disconnects, a page refresh or eviction from those windows limit what the browser can deduplicate.

Run `make verify` for a drained snapshot. Use [the isolated harness](../scripts/e2e.sh) for known-ID failure injection and an ambiguous acknowledgement drill. A zero-lag snapshot by itself cannot establish that every sensor sample arrived.
