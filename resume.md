# Select two or three bullets for the role. Reproduce the synthetic numbers with make replay.
# See docs/Interview.md for demo steps, limitations and follow-up questions.
projects:
  - id: telemetry
    name: "IoT Telemetry & Anomaly Detection Platform"
    context: "Personal Project"
    stack: ".NET 10, Kafka, ML.NET, SQLite, PostgreSQL, Angular, Docker"
    bullets:
      - id: detector-gate
        track: swe
        text: "Improved ML.NET overheat detection from 0 to 703 of 704 simulated events by keeping failed probe readings out of each machine’s rolling baseline, with no false alarms on 4,192 normal readings."
      - id: edge-buffer
        track: swe
        text: "Built a SQLite gateway that buffers up to 500,000 sensor readings during outages, retries unconfirmed uploads and quarantines invalid records without blocking the queue."
      - id: outbox
        track: swe
        text: "Used unique message IDs to keep one PostgreSQL row per reading across Kafka retries and a transactional outbox to save each anomaly with its pending alert."
      - id: ai-diagnosis
        track: both
        text: "Added optional LangChain diagnosis using machine and fleet history, checked numerical claims against the supplied evidence and provided a local fallback when the model timed out."
      - id: device-identity
        track: csa
        text: "Bound each simulated device to its own client certificate, restricted gateway access by fingerprint and scoped Kafka permissions by workload in Docker Compose."
      - id: e2e-chaos
        track: both
        text: "Built a Docker Compose test harness that interrupts ingestion, PostgreSQL and Kafka, then checks recovery against known message IDs and verifies that retries leave one stored reading per ID."
