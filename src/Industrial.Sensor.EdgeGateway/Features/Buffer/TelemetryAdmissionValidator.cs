using Industrial.Shared;

namespace Industrial.Sensor.EdgeGateway.Features.Buffer;

/// <summary>
/// Applies permanent, retry-independent checks before a reading can consume durable capacity.
/// </summary>
public static class TelemetryAdmissionValidator
{
    public static string? Validate(TelemetryDto reading, out string canonicalMessageId)
    {
        canonicalMessageId = string.Empty;

        if (!TelemetryContract.TryParseMessageId(reading.MessageId, out var parsedMessageId))
            return "message_id_must_be_a_guid";

        canonicalMessageId = parsedMessageId.ToString("D");

        if (!TelemetryContract.IsEquipmentId(reading.EquipmentId))
            return "equipment_id_is_invalid";

        if (reading.SequenceNumber <= 0)
            return "sequence_number_must_be_positive";

        if (reading.OccurredAt == default)
            return "occurred_at_is_required";

        if (
            !TelemetryContract.IsSupportedMeasurement(reading.EngineTemperature)
            || !TelemetryContract.IsSupportedMeasurement(reading.OilPressure)
        )
            return "measurements_are_invalid";

        return null;
    }
}
