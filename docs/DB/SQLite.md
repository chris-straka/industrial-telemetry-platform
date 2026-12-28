# What a gateway 202 means

A new, valid reading receives HTTP 202 only after the [receiver](../../src/Industrial.Sensor.EdgeGateway/Features/Buffer/ReceiveTelemetryEndpoint.cs) commits it to local SQLite. A duplicate gets the same response if its ID is queued, recently settled or still quarantined. The latter response acknowledges prior custody and makes no promise of successful cloud delivery.

## Write path

1. The receiver validates the device identity and input bounds. The mutation gate serializes duplicate checks, admissions and settlement in the gateway process.
2. A new ID must reserve a slot. When the queue reaches the configured limit, new readings get HTTP 429 with a jittered retry delay. A duplicate uses no additional space.
3. [Startup](../../src/Industrial.Sensor.EdgeGateway/Features/Buffer/EdgeDatabaseInitializer.cs) enables write-ahead logging. The [connection interceptor](../../src/Industrial.Sensor.EdgeGateway/Features/Buffer/SqlitePragmaInterceptor.cs) sets `synchronous=FULL` and a busy timeout each time a connection opens. A successful commit syncs the log before the response. This costs write latency and depends on storage honoring flushes.
4. The database write continues if the sensor disconnects after reservation. If the commit succeeds but the response is lost, the sensor retries the original ID. A failed insert releases its slot.

## Settlement and recovery

The [uploader](../../src/Industrial.Sensor.EdgeGateway/Features/Upload/UploaderWorker.cs) selects queue IDs in insertion order. The cloud can acknowledge only part of a batch. In one [settlement transaction](../../src/Industrial.Sensor.EdgeGateway/Features/Buffer/BufferSettlementStore.cs), the gateway records settled IDs, copies rejected records to quarantine and removes the corresponding live rows. Unnamed rows remain available for retry.

[Compose](../../docker-compose.yaml) sets a 500,000-row queue limit, retains settled IDs for 24 hours and bounds quarantine by age and count. A restart rebuilds the in-memory depth from SQLite. The queue is local to one process and volume. Sharing that file across replicas would bypass the in-process admission gate.

Use `make queue` to inspect depth. The [gateway tests](../../tests/Industrial.EdgeGateway.Tests/) cover duplicate retries, concurrent admission, quarantine and settlement. The [Compose drill](../../scripts/e2e.sh) restarts the gateway during an outage. Neither simulates physical disk failure.
