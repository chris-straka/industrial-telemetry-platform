using Microsoft.ML.Data;

namespace Industrial.Diagnostics.Worker.Features.Diagnostics.ML;

/// <summary>Schema and history size shared by the artifact builder and the replaying worker.</summary>
public sealed class TelemetryData
{
    public const int HistoryLength = 20;
    public float EngineTemperature { get; set; }
}

public sealed class AnomalyPrediction
{
    // DetectIidSpike returns [alert, raw score, p-value].
    [VectorType(3)]
    public double[] Prediction { get; set; } = default!;
}
