namespace Industrial.Shared;

/// <summary>Limits shared by edge admission, the gRPC producer and the Kafka consumer.</summary>
public static class TelemetryContract
{
    public const int MaxBatchSize = 1_000;
    public const int MaxTraceParentLength = 128;

    public static bool IsEquipmentId(string? id) =>
        id is { Length: > 0 and <= 64 }
        && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':');

    // The wire uses doubles and ML.NET takes floats. Keep finite sensor faults such as
    // -999 here so the detector can report them instead of silently discarding them.
    public static bool IsSupportedMeasurement(double value) =>
        double.IsFinite(value) && Math.Abs(value) <= float.MaxValue;

    // TryParseExact alone trims surrounding whitespace, which would change the dedupe key.
    public static bool TryParseMessageId(string? value, out Guid id)
    {
        id = default;
        return value is { Length: 36 } && Guid.TryParseExact(value, "D", out id);
    }
}
