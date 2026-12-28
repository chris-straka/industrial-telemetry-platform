# Trace one reading

Start with [the detector replay](../README.md#detector-replay). For the longer walkthrough, follow a single `MessageId` through the system. The sensor owns the ID and event time. Every other component preserves both.

## Follow the write path

1. **Acquire a sample.** [The emulator](../src/Industrial.Sensor.Emulator/Program.cs) runs one periodic loop per device. A bounded channel separates acquisition from HTTP transmission. `TryWrite` can fail when full. A second counter records dequeued samples that never receive 202.
2. **Admit it.** [The receiver](../src/Industrial.Sensor.EdgeGateway/Features/Buffer/ReceiveTelemetryEndpoint.cs) checks the certificate, [shared input limits](../src/Industrial.Shared/TelemetryContract.cs) and existing IDs. The mutation gate serializes admission and settlement. A new row consumes capacity only if a reservation succeeds.
3. **Commit locally.** [The connection interceptor](../src/Industrial.Sensor.EdgeGateway/Features/Buffer/SqlitePragmaInterceptor.cs) applies SQLite durability settings. Once admission succeeds, a disconnected caller cannot cancel the pending write. A retry may therefore find an existing ID.
4. **Upload and settle.** [The uploader](../src/Industrial.Sensor.EdgeGateway/Features/Upload/UploaderWorker.cs) selects the oldest queue IDs first. Compare the [wire contract](../src/Protos/telemetry.proto) with [the settlement transaction](../src/Industrial.Sensor.EdgeGateway/Features/Buffer/BufferSettlementStore.cs). An unknown or contradictory acknowledgement set leaves the entire batch in place.
5. **Publish.** [Ingestion](../src/Industrial.Ingestion.Api/Features/Ingestion/TelemetryService.cs) validates individual readings and starts the Kafka sends before awaiting delivery. Each message carries an [envelope](../src/Industrial.Shared/TelemetryContracts.cs) keyed by equipment. The gateway can retry IDs omitted from a partially successful response.
6. **Score and persist.** [Diagnostics](../src/Industrial.Diagnostics.Worker/Features/Diagnostics/TelemetryConsumerWorker.cs) validates Kafka input, normalizes timestamps to UTC and checks for duplicates before asking [ModelEngine](../src/Industrial.Diagnostics.Worker/Features/Diagnostics/ML/ModelEngine.cs) to score a reading. It commits an anomaly and its pending alert together. A poisoned Kafka record takes the [dead-letter path](../src/Industrial.Diagnostics.Worker/Features/Diagnostics/DeadLetterPublisher.cs).
7. **Explain the decision.** [The outbox worker](../src/Industrial.Diagnostics.Worker/Features/Diagnostics/AlertOutboxPublisherWorker.cs) claims an alert and loads evidence after commit. The [offline rules](../src/Industrial.Diagnostics.Worker/Features/Diagnostics/Advice/RuleBasedDiagnosisAdvisor.cs) and [optional model service](../src/diagnosis-advisor/diagnosis/advisor.py) produce text. Neither can alter the stored classification.
8. **Display the result.** [The Web API](../src/Industrial.Web.Api/Program.cs) relays raw events and alerts on separate SignalR methods. [The Angular root](../src/Industrial.Web.Dashboard/src/app/app.component.ts) maintains separate dedupe windows. An alert and its source reading share an ID, so a single window would suppress one of them.

## Experiments

| Change or failure | Predict the outcome | Check |
| --- | --- | --- |
| Pass −999 °C through the online window | The detector misses most overheats | `make replay` runs both paths on identical inputs |
| Submit the same ID twice to a full queue | The known ID returns 202 and a new one gets 429 | `dotnet test tests/Industrial.EdgeGateway.Tests --filter Full_buffer` |
| Mix a validation error, producer failures and a durable acknowledgement | Only the validation error enters the rejection list | `dotnet test tests/Industrial.Ingestion.Tests --filter Mixed_batch` |
| Invalidate one window and then simulate partition reassignment | One device reloads after a local failure, all reload lazily after reassignment | `dotnet test tests/Industrial.Diagnostics.Tests --filter Equipment_states` |
| Feed an invented reading to the advisor | The fake model gets one retry before the service rejects its answer | `(cd src/diagnosis-advisor && uv run pytest)` |

## Two kinds of history

The **detector** rebuilds the last 20 plausible temperatures in processing order. It uses persisted time and row ID so a sensor clock change cannot reorder the window. The **advisor** looks at up to 20 earlier readings in event time, filters implausible values for its baseline and may use recent peer context. A range fault is a valid stored observation even though it does not advance the online detector.

The sensor's trace travels in the Kafka `traceparent` header. A batch spans many sensor traces, so the uploader links them to its own activity. See [observability](Observability.md) for tracing and [interview questions](Interview.md) for failure scenarios.
