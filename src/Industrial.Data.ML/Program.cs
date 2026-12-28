using System.Runtime.CompilerServices;

using Industrial.Diagnostics.Worker.Features.Diagnostics.ML;

using Microsoft.ML;

// CallerFilePath resolves to this source file, so the output path ignores the working directory.
string GetSourceDir([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

var localDir = GetSourceDir();
var modelPath = Path.GetFullPath(
    Path.Combine(localDir, "..", "Industrial.Diagnostics.Worker", "model.zip")
);

Console.WriteLine("Building online IID spike-detector configuration...");

var mlContext = new MLContext();

// DetectIidSpike is an online statistical detector. Fit validates the schema but does not learn
// parameters from historical rows, so one representative value is sufficient to build the
// transformer. The worker warms each equipment's independent state from its recent Postgres rows.
var schemaData = mlContext.Data.LoadFromEnumerable(
    new[] { new TelemetryData { EngineTemperature = 90.0f } }
);

var pipeline = mlContext.Transforms.DetectIidSpike(
    outputColumnName: nameof(AnomalyPrediction.Prediction),
    inputColumnName: nameof(TelemetryData.EngineTemperature),
    confidence: 90.0,
    pvalueHistoryLength: TelemetryData.HistoryLength
);

var model = pipeline.Fit(schemaData);

mlContext.Model.Save(model, schemaData.Schema, modelPath);
Console.WriteLine($"Saved detector configuration to {modelPath}");
