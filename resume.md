# Lead with the first three bullets. Swap in a role-specific example below as needed.
# See docs/Interview.md for the outage demo and the sensor fault debugging story.
projects:
  - id: telemetry
    name: "IoT Telemetry & Anomaly Detection Platform"
    context: "Personal Project"
    stack: ".NET 11, gRPC, Kafka, PostgreSQL, ML.NET, SQLite, Angular, SignalR"
    bullets:
      - id: arch
        track: both
        text: "Built a .NET telemetry pipeline with gRPC and Kafka, using a unique PostgreSQL index on message IDs to prevent retries from duplicating readings."
      - id: detector-gate
        track: swe
        text: "Implemented per-machine baselines in ML.NET and streamed alerts for simulated overheating and sensor faults to an Angular dashboard via SignalR."
      - id: edge-buffer
        track: swe
        text: "Designed a SQLite gateway to buffer up to 500,000 readings during outages, retry unconfirmed uploads and isolate rejected records."
      # Role-specific alternatives
      - id: outbox
        track: swe
        text: "Implemented a transactional outbox in PostgreSQL so the worker can resume publishing pending alerts to Kafka after a crash."
      - id: ai-diagnosis
        track: both
        text: "Added optional LangChain diagnosis using machine and fleet history, checked numerical claims against the supplied evidence and provided a local fallback when the model timed out."
      - id: device-identity
        track: csa
        text: "Bound each simulated device to its own client certificate, restricted gateway access by fingerprint and scoped Kafka permissions by workload in Docker Compose."
      - id: e2e-chaos
        track: both
        text: "Built a Docker Compose test harness that interrupts ingestion, PostgreSQL and Kafka, then checks recovery against known message IDs and verifies that retries leave one stored reading per ID."
