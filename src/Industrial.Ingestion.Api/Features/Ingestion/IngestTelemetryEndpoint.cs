using System.Text.Json;

using Confluent.Kafka;

using FluentValidation;

using Industrial.Shared;

using Microsoft.Extensions.Options;

namespace Industrial.Ingestion.Api.Features.Ingestion;

public class TelemetryValidator : AbstractValidator<TelemetryDto>
{
    public TelemetryValidator()
    {
        RuleFor(x => x.EquipmentId).Must(TelemetryContract.IsEquipmentId);
        RuleFor(x => x.MessageId)
            .Must(id => id is null || TelemetryContract.TryParseMessageId(id, out _))
            .WithMessage("MessageId must use the canonical GUID format.");
        RuleFor(x => x.EngineTemperature).Must(TelemetryContract.IsSupportedMeasurement);
        RuleFor(x => x.OilPressure).Must(TelemetryContract.IsSupportedMeasurement);
        RuleFor(x => x.OccurredAt).Must(value => value is null || value.Value != default);
    }
}

/// <summary>Development-only producer. This bypasses the durable edge queue.</summary>
public static class IngestTelemetryEndpoint
{
    public static void MapDebugTelemetryEndpoint(this IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/debug/telemetry",
            async (
                TelemetryDto request,
                IValidator<TelemetryDto> validator,
                IProducer<string, string> kafkaProducer,
                IOptions<KafkaClientOptions> kafkaOptions
            ) =>
            {
                var validationResult = await validator.ValidateAsync(request);
                if (!validationResult.IsValid)
                    return Results.ValidationProblem(validationResult.ToDictionary());

                // Same envelope the gRPC path produces.
                var payload = new TelemetryEnvelope(
                    request.MessageId ?? Guid.CreateVersion7().ToString("D"),
                    request.EquipmentId,
                    SequenceNumber: 1,
                    (request.OccurredAt ?? DateTimeOffset.UtcNow).ToUniversalTime(),
                    DateTimeOffset.UtcNow,
                    request.EngineTemperature,
                    request.OilPressure
                );

                var message = new Message<string, string>
                {
                    Key = request.EquipmentId,
                    Value = JsonSerializer.Serialize(payload),
                };

                var delivery = await kafkaProducer.ProduceAsync(kafkaOptions.Value.EventsTopic, message);
                return delivery.Status == PersistenceStatus.Persisted
                    ? Results.Accepted()
                    : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
        );
    }
}

// MessageId and OccurredAt are optional so the route is easy to call by hand. The handler fills
// in defaults.
public record TelemetryDto(
    string EquipmentId,
    double EngineTemperature,
    double OilPressure,
    string? MessageId = null,
    DateTimeOffset? OccurredAt = null
);
