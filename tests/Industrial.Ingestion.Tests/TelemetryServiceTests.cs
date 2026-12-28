using System.Text.Json;

using Confluent.Kafka;

using Industrial.Ingestion.Api;
using Industrial.Ingestion.Api.Features.Ingestion;
using Industrial.Shared;

using Microsoft.Extensions.Logging.Abstractions;

namespace Industrial.Ingestion.Tests;

public sealed class TelemetryServiceTests
{
    [Fact]
    public async Task Mixed_batch_names_only_persisted_and_permanently_invalid_ids()
    {
        var request = new UploadTelemetryRequest();
        for (var i = 1; i <= 6; i++)
        {
            var reading = TelemetryReadingValidatorTests.ValidReading();
            reading.SequenceNumber = i;
            request.Readings.Add(reading);
        }
        request.Readings[0].OilPressure = double.NaN;
        var sent = new List<long>();

        Task<DeliveryResult<string, string>> Produce(Message<string, string> message, CancellationToken _)
        {
            var data = JsonSerializer.Deserialize<TelemetryEnvelope>(message.Value)!;
            sent.Add(data.SequenceNumber);
            return data.SequenceNumber switch
            {
                2 => throw new InvalidOperationException("Queue full"),
                3 => Task.FromException<DeliveryResult<string, string>>(new TimeoutException()),
                4 => Delivered(PersistenceStatus.PossiblyPersisted),
                5 => Delivered(PersistenceStatus.NotPersisted),
                _ => Delivered(PersistenceStatus.Persisted),
            };
        }

        var result = await TelemetryService.PublishBatchAsync(
            request, new TelemetryReadingValidator(), Produce, NullLogger.Instance, CancellationToken.None
        );

        Assert.False(result.Success);
        Assert.Equal([2L, 3, 4, 5, 6], sent);
        Assert.Equal(request.Readings[5].MessageId, Assert.Single(result.AcceptedMessageIds));
        Assert.Equal(request.Readings[0].MessageId, Assert.Single(result.RejectedMessageIds));
    }

    [Fact]
    public void Current_response_field_numbers_are_frozen()
    {
        // Assert against the generated wire contract, independent of proto formatting.
        Assert.Equal(1, TelemetryResponse.SuccessFieldNumber);
        Assert.Equal(2, TelemetryResponse.AcceptedMessageIdsFieldNumber);
        Assert.Equal(3, TelemetryResponse.RejectedMessageIdsFieldNumber);
    }

    private static Task<DeliveryResult<string, string>> Delivered(PersistenceStatus status) =>
        Task.FromResult(new DeliveryResult<string, string> { Status = status });
}
