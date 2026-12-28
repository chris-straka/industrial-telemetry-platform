using System.ComponentModel.DataAnnotations;

using Industrial.Shared;

namespace Industrial.Ingestion.Tests;

public sealed class KafkaClientOptionsValidationTests
{
    [Fact]
    public void Tls_without_a_client_identity_is_rejected_before_any_broker_call()
    {
        var options = ValidTlsOptions();
        options.SslCaLocation = " ";
        options.SslCertificateLocation = string.Empty;
        options.SslKeyLocation = string.Empty;

        var results = Validate(options);

        Assert.Contains(results, r => r.MemberNames.Contains(nameof(KafkaClientOptions.SslCaLocation)));
        Assert.Contains(results, r => r.MemberNames.Contains(nameof(KafkaClientOptions.SslCertificateLocation)));
        Assert.Contains(results, r => r.MemberNames.Contains(nameof(KafkaClientOptions.SslKeyLocation)));
    }

    [Fact]
    public void Tls_with_a_client_identity_is_accepted()
    {
        Assert.Empty(Validate(ValidTlsOptions()));
    }

    [Fact]
    public void Plaintext_needs_no_client_identity()
    {
        var options = ValidTlsOptions();
        options.UseTls = false;
        options.SslCaLocation = string.Empty;
        options.SslCertificateLocation = string.Empty;
        options.SslKeyLocation = string.Empty;

        Assert.Empty(Validate(options));
    }

    private static KafkaClientOptions ValidTlsOptions() =>
        new()
        {
            BootstrapServers = "kafka:9092",
            UseTls = true,
            SslCaLocation = "/kafka-tls/ca.crt",
            SslCertificateLocation = "/kafka-clients/ingestion-client.crt",
            SslKeyLocation = "/kafka-clients/ingestion-client.key",
            EventsTopic = "telemetry-events",
            ReadinessTimeoutSeconds = 3,
        };

    private static List<ValidationResult> Validate(KafkaClientOptions options)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(options, new ValidationContext(options), results, true);
        return results;
    }
}
