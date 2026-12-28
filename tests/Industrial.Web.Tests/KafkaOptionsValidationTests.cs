using System.ComponentModel.DataAnnotations;

using Industrial.Web.Api.Configuration;

namespace Industrial.Web.Tests;

public sealed class KafkaOptionsValidationTests
{
    [Fact]
    public void Event_and_alert_routes_cannot_share_a_topic()
    {
        var options = new KafkaOptions
        {
            BootstrapServers = "kafka:9092",
            EventsTopic = "telemetry-events",
            AlertsTopic = "telemetry-events",
            GroupId = "web-api-tests",
            ReadinessTimeoutSeconds = 3,
        };

        var errors = new List<ValidationResult>();
        Validator.TryValidateObject(options, new ValidationContext(options), errors, true);

        Assert.Contains(errors, error => error.MemberNames.Contains(nameof(KafkaOptions.AlertsTopic)));
    }
}
