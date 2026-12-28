# Detector experiment

The [artifact builder](../../src/Industrial.Data.ML/Program.cs) sets ML.NET's IID spike detector to 90% confidence with a 20-reading history. Fitting one representative row establishes the schema. The resulting `model.zip` stores that configuration. Each device builds its own statistical reference online. Rebuild intentionally with `make train`, which overwrites the local artifact, then run `make replay`.

## Reproduce the comparison

The [test](../../tests/Industrial.Diagnostics.Tests/DetectorQualityTests.cs) uses seed `20261005`. It creates eight independent streams of 700 readings matching the [emulator](../../src/Industrial.Sensor.Emulator/TemperatureSimulation.cs). For sequence number n, multiples of ten mean −999 °C, other multiples of seven mean 245 °C, and the rest are drawn uniformly from [70, 110) °C.

Both arms read the same sequence and the same saved configuration. The control passes all inputs directly to ML.NET. The [worker](../../src/Industrial.Diagnostics.Worker/Features/Diagnostics/ML/ModelEngine.cs) treats values outside [−50, 400] °C as sensor faults. It never adds them to an active window or its restart history.

The counts exclude the first 20 **inputs** per device, including two dropouts. That leaves 8 × 680 = 5,440 scored cases. The gated path has only 18 plausible observations at the cutoff, so this experiment includes the last part of its warm-up.

| Measurement | Release replay on Apple M4, .NET SDK 10.0.301 |
| --- | ---: |
| Control overheat detections | 0 / 704 |
| Gated overheat detections | 703 / 704 |
| Dropouts flagged by the range rule | 544 / 544 |
| Normal readings flagged | 0 / 4,192 |

A dropout changes the reference distribution for the next plausible value. Removing it from the reference preserves sensitivity to a true spike. Each stored decision includes a method, score, history count and artifact hash. A zero stored for a range-gated p-value is a placeholder. Only the IID path computes a p-value.

The timer covers the in-process worker path with empty initial histories. It excludes the control run, Kafka, SQLite, PostgreSQL and the dashboard. The stream is short, so timing varies substantially. The test guards detection quality and never asserts a timing target.

## What the result can support

This is a controlled regression experiment with a fixed seed and extreme synthetic faults. The confidence parameter is a detector setting. It does not report measured accuracy. A useful next study would compare a simple temperature limit, a rolling median and the current detector on held-out devices with drift, irregular sampling and less extreme faults.

## Diagnosis is a separate experiment

The [optional advisor evaluation](../../src/diagnosis-advisor/evals/run.py) compares proposed causes on ten hand-written cases. An earlier DeepSeek V4.1 Flash run matched the expected category in 28 of 30 responses with a median response time of 5.7 seconds. The local rule proxy matched 7 of 10. The prompt was developed on these cases, and three repetitions do not create independent test cases. These are development observations only.

The command `(cd src/diagnosis-advisor && uv run python -m evals.run)` calls the configured model and can incur charges. The ordinary pytest suite uses a fake model.
