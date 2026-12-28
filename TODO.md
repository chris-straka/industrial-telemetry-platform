# Open work

## Measurement and reliability

- Compare the range-gated detector with fixed-threshold and rolling-median baselines on held-out devices, drift and less extreme faults. Record time to detection and false alerts per machine-hour.
- Add persistent emulator run IDs and source totals so the audit can distinguish restarts, internal gaps and missing tails. Include a browser reconnect in the isolated failure suite.
- Measure sustainable ingestion and drain rates, disk usage per queued reading, and p95/p99 event-to-browser latency under normal and degraded conditions. Track alert delay separately with the model enabled.
- Test multi-broker failover, partition reassignment under load and retention exhaustion. Add an operational limit for free disk space alongside the queue row limit.
- Calibrate backlog, lag and sensor-drop alerts under sustained load and an outage longer than 15 minutes. Follow a firing alert through metrics, logs and traces to the affected IDs. See [existing drills](docs/Alert-tuning.md).

## Before deploying outside local Compose

- Introduce managed enrollment, renewal, revocation and audit for device and workload identities. Separate migration privileges from the worker role and secure operator UIs and telemetry transport. See [the current boundary](docs/Security.md).
- Publish immutable application images and close the [Helm prototype](chart/README.md) gaps in Kafka authorization, TLS, database roles and persistent gateway storage.
- Configure encrypted remote state, locking, cloud identity and external secrets. Exercise plan, rollout, rollback and teardown in a disposable environment before enabling promotion. See [infrastructure notes](infra/README.md).
