using System.Diagnostics;

using FluentValidation;

using Google.Protobuf.WellKnownTypes;

using Industrial.Shared;

namespace Industrial.Ingestion.Api.Features.Ingestion;

/// <summary>
/// What the cloud requires of a reading before it produces to Kafka.
/// </summary>
/// <remarks>
/// Each rule must describe a defect no retry can fix. A failure here tells the gateway to delete
/// its durable copy.
/// </remarks>
public class TelemetryReadingValidator : AbstractValidator<TelemetryReading>
{
    private static readonly long MinSeconds = Timestamp
        .FromDateTimeOffset(DateTimeOffset.MinValue)
        .Seconds;
    private static readonly long MaxSeconds = Timestamp
        .FromDateTimeOffset(DateTimeOffset.MaxValue)
        .Seconds;

    private const int NanosPerSecond = 1_000_000_000;

    // proto3 scalars have no presence, so a missing field arrives as 0 or an empty string.
    public TelemetryReadingValidator()
    {
        // Downstream hops, including the Postgres unique index, deduplicate on this ID.
        RuleFor(x => x.MessageId)
            .Must(id => TelemetryContract.TryParseMessageId(id, out _))
            .WithMessage("MessageId must use the canonical GUID format.");

        // Becomes the Kafka message key, which selects the partition.
        RuleFor(x => x.EquipmentId)
            .Must(TelemetryContract.IsEquipmentId)
            .WithMessage("EquipmentId must contain 1 to 64 ASCII letters, digits or . _ : -.");

        // Sensors count from 1, so 0 means the field was missing.
        RuleFor(x => x.SequenceNumber).GreaterThan(0);

        RuleFor(x => x.EngineTemperature)
            .Must(TelemetryContract.IsSupportedMeasurement)
            .WithMessage("EngineTemperature is non-finite or outside the detector's numeric range.");

        RuleFor(x => x.OilPressure)
            .Must(TelemetryContract.IsSupportedMeasurement)
            .WithMessage("OilPressure is non-finite or outside the supported numeric range.");

        RuleFor(x => x.OccurredAt)
            .NotNull()
            .Must(IsValidEventTime)
            .WithMessage("OccurredAt must be a valid, non-default timestamp.");

        // This becomes a Kafka header. Bounding and parsing it prevents an otherwise valid
        // reading from becoming an oversized or malformed downstream message.
        RuleFor(x => x.Traceparent)
            .MaximumLength(TelemetryContract.MaxTraceParentLength)
            .Must(IsTraceParent)
            .WithMessage("Traceparent is not a valid W3C trace context.");
    }

    // Npgsql receives a DateTimeOffset with 100 ns resolution. Reject values that
    // would truncate to the default instant and be sent to the DLQ after acceptance.
    private static bool IsValidEventTime(Timestamp? occurredAt) =>
        occurredAt is null
        || (
            occurredAt.Seconds >= MinSeconds
            && occurredAt.Seconds <= MaxSeconds
            && occurredAt.Nanos is >= 0 and < NanosPerSecond
            && (occurredAt.Seconds != MinSeconds || occurredAt.Nanos >= 100)
        );

    private static bool IsTraceParent(string traceParent) =>
        string.IsNullOrEmpty(traceParent)
        || ActivityContext.TryParse(traceParent, null, isRemote: true, out _);
}
