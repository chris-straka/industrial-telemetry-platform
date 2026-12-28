using System.Diagnostics;

using Industrial.Diagnostics.Worker.Features.Diagnostics.ML;
using Industrial.Sensor.Emulator;

using Microsoft.ML;
using Microsoft.ML.Transforms.TimeSeries;

using Xunit.Abstractions;

namespace Industrial.Diagnostics.Tests;

/// <summary>
/// Compares the same seeded emulator inputs with and without the physical range check.
/// Timing covers the in-process production path, excluding Kafka, Postgres and the control.
/// </summary>
public sealed class DetectorQualityTests(ITestOutputHelper output)
{
    private const int Devices = 8;
    private const int ReadingsPerDevice = 700;
    private const int ExcludedInputs = 20;

    [Fact]
    public async Task Emulator_fault_model_recall_false_positives_and_throughput()
    {
        var artifact = Path.Combine(AppContext.BaseDirectory, "model.zip");
        using var engine = new ModelEngine(artifact);
        // Control: the same artifact with an independent window per device, but every
        // dropout goes straight into ML.NET. Run it separately from the timed production path.
        var context = new MLContext();
        var detector = context.Model.Load(artifact, out _);
        var ungated = Enumerable.Range(0, Devices)
            .Select(_ => detector.CreateTimeSeriesEngine<TelemetryData, AnomalyPrediction>(context))
            .ToArray();
        var ungatedOverheatsFlagged = 0;
        var replay = new List<(int Device, long Sequence, double Temperature)>(
            Devices * ReadingsPerDevice
        );
        var random = new Random(20261005);
        static Task<IReadOnlyList<float>> NoHistory(CancellationToken _) =>
            Task.FromResult<IReadOnlyList<float>>([]);

        int overheats = 0, overheatsFlagged = 0;
        int dropouts = 0, dropoutsFlagged = 0;
        int normals = 0, normalsFlagged = 0;

        for (long seq = 1; seq <= ReadingsPerDevice; seq++)
        {
            for (var device = 0; device < Devices; device++)
            {
                var temperature = TemperatureSimulation.Sample(seq, random);
                replay.Add((device, seq, temperature));
                var raw = ungated[device].Predict(
                    new TelemetryData { EngineTemperature = (float)temperature }
                );
                if (
                    seq > ExcludedInputs
                    && temperature == TemperatureSimulation.Overheat
                    && raw.Prediction[0] == 1
                )
                    ungatedOverheatsFlagged++;
            }
        }

        var stopwatch = Stopwatch.StartNew();
        foreach (var (device, seq, temperature) in replay)
        {
            var result = await engine.InspectAsync(
                $"EQ-{device}", temperature, NoHistory, CancellationToken.None
            );

            // Exclude the same first 20 inputs per device for both detectors. The gate
            // skips two dropouts here, so the production window may still be filling.
            if (seq <= ExcludedInputs)
                continue;

            if (temperature == TemperatureSimulation.Dropout)
            {
                dropouts++;
                dropoutsFlagged += result.IsAnomaly ? 1 : 0;
            }
            else if (temperature == TemperatureSimulation.Overheat)
            {
                overheats++;
                overheatsFlagged += result.IsAnomaly ? 1 : 0;
            }
            else
            {
                normals++;
                normalsFlagged += result.IsAnomaly ? 1 : 0;
            }
        }
        stopwatch.Stop();

        var overheatRecall = (double)overheatsFlagged / overheats;
        var dropoutRecall = (double)dropoutsFlagged / dropouts;
        var falsePositiveRate = (double)normalsFlagged / normals;

        output.WriteLine($"ungated overheat detections: {ungatedOverheatsFlagged}/{overheats}");
        output.WriteLine(
            $"detector: {replay.Count} inspections over {Devices} devices in "
                + $"{stopwatch.Elapsed.TotalSeconds:F2}s = {replay.Count / stopwatch.Elapsed.TotalSeconds:F0} inspections/s"
        );
        output.WriteLine(
            $"overheat recall {overheatRecall:P1} ({overheatsFlagged}/{overheats}), "
                + $"dropout recall {dropoutRecall:P1} ({dropoutsFlagged}/{dropouts}), "
                + $"false-positive rate {falsePositiveRate:P1} ({normalsFlagged}/{normals})"
        );

        // Guard the seeded experiment without pinning platform-dependent timing.
        Assert.Equal((704, 544, 4192), (overheats, dropouts, normals));
        Assert.True(overheatsFlagged > ungatedOverheatsFlagged);
        Assert.True(overheatRecall >= 0.99, $"overheat recall {overheatRecall:P1}");
        Assert.Equal(dropouts, dropoutsFlagged);
        Assert.Equal(0, normalsFlagged);
    }
}
