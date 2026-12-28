using System.Text;
using System.Text.Json;

using Confluent.Kafka;

using FluentValidation;

using Grpc.Core;

using Industrial.Shared;

using Microsoft.Extensions.Options;

namespace Industrial.Ingestion.Api.Features.Ingestion;

/// <summary>
/// Accepts a batch of readings from an Edge Gateway and hands each one to Kafka.
/// </summary>
public class TelemetryService(
    IProducer<string, string> kafkaProducer,
    IValidator<TelemetryReading> validator,
    IOptions<KafkaClientOptions> kafkaOptions,
    ILogger<TelemetryService> logger
) : TelemetryIngestion.TelemetryIngestionBase
{
    private readonly string _topic = kafkaOptions.Value.EventsTopic;

    public override Task<TelemetryResponse> UploadTelemetry(
        UploadTelemetryRequest request,
        ServerCallContext context
    ) => PublishBatchAsync(
        request,
        validator,
        (message, token) => kafkaProducer.ProduceAsync(_topic, message, token),
        logger,
        context.CancellationToken
    );

    internal static async Task<TelemetryResponse> PublishBatchAsync(
        UploadTelemetryRequest request,
        IValidator<TelemetryReading> validator,
        Func<Message<string, string>, CancellationToken, Task<DeliveryResult<string, string>>> produce,
        ILogger logger,
        CancellationToken cancellationToken
    )
    {
        if (request.Readings.Count > TelemetryContract.MaxBatchSize)
        {
            throw new RpcException(
                new Status(
                    StatusCode.InvalidArgument,
                    $"A batch cannot contain more than {TelemetryContract.MaxBatchSize} readings."
                )
            );
        }

        var response = new TelemetryResponse();
        var inflight = new List<(string MessageId, Task<DeliveryResult<string, string>> Delivery)>(
            request.Readings.Count
        );
        Exception? firstFailure = null;

        foreach (var reading in request.Readings)
        {
            var validation = validator.Validate(reading);

            if (!validation.IsValid)
            {
                logger.LogWarning(
                    "Rejecting reading {MessageId} from {EquipmentId}: {Errors}.",
                    reading.MessageId,
                    reading.EquipmentId,
                    string.Join("; ", validation.Errors.Select(e => e.ErrorMessage))
                );

                response.RejectedMessageIds.Add(reading.MessageId);
                continue;
            }

            try
            {
                var payload = new TelemetryEnvelope(
                    reading.MessageId,
                    reading.EquipmentId,
                    reading.SequenceNumber,
                    reading.OccurredAt.ToDateTimeOffset(),
                    DateTimeOffset.UtcNow,
                    reading.EngineTemperature,
                    reading.OilPressure
                );

                var kafkaMsg = new Message<string, string>
                {
                    Key = reading.EquipmentId,
                    Value = JsonSerializer.Serialize(payload),
                };

                // This header is the only link between the sensor's trace and the consumer's.
                if (!string.IsNullOrEmpty(reading.Traceparent))
                {
                    kafkaMsg.Headers =
                    [
                        new Header("traceparent", Encoding.UTF8.GetBytes(reading.Traceparent)),
                    ];
                }

                // Start every produce before awaiting any so librdkafka can batch them into one
                // broker request.
                inflight.Add((reading.MessageId, produce(kafkaMsg, cancellationToken)));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // Local producer errors can occur before we get a delivery task. Leave that ID
                // unnamed, just as we do for an asynchronous delivery failure.
                firstFailure ??= ex;
            }
        }

        foreach (var (messageId, delivery) in inflight)
        {
            try
            {
                var result = await delivery;
                if (result.Status == PersistenceStatus.Persisted)
                {
                    response.AcceptedMessageIds.Add(messageId);
                }
                else
                {
                    // PossiblyPersisted is deliberately ambiguous. Naming it accepted would let
                    // the gateway delete its copy without a durable broker acknowledgement.
                    firstFailure ??= new KafkaException(
                        new Error(
                            ErrorCode.Local_MsgTimedOut,
                            $"Kafka reported {result.Status} for {messageId}."
                        )
                    );
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                firstFailure ??= ex;
            }
        }

        // Success describes settlement of the whole batch. The two ID lists are authoritative
        // even on partial success. One summary avoids a log storm during a broker outage.
        var accepted = response.AcceptedMessageIds.Count;
        var rejected = response.RejectedMessageIds.Count;
        var pending = request.Readings.Count - accepted - rejected;
        response.Success = pending == 0;
        if (response.Success)
        {
            logger.LogInformation("Batch settled: {Accepted} accepted, {Rejected} rejected.", accepted, rejected);
        }
        else
        {
            logger.LogError(
                firstFailure,
                "Batch: {Accepted} accepted, {Rejected} rejected, {Pending} pending gateway retry.",
                accepted,
                rejected,
                pending
            );
        }

        return response;
    }
}
