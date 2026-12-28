using System.ComponentModel.DataAnnotations;

using Industrial.Shared;

namespace Industrial.Diagnostics.Worker.Configuration;

public sealed class KafkaOptions : KafkaClientOptions
{
    [Required(AllowEmptyStrings = false)]
    [StringLength(200)]
    public string GroupId { get; set; } = string.Empty;

    [Required(AllowEmptyStrings = false)]
    [RegularExpression("^[A-Za-z0-9._-]{1,249}$")]
    public string AlertsTopic { get; set; } = string.Empty;

    [Required(AllowEmptyStrings = false)]
    [RegularExpression("^[A-Za-z0-9._-]{1,249}$")]
    public string DeadLetterTopic { get; set; } = string.Empty;

    public override IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        foreach (var error in base.Validate(validationContext))
            yield return error;

        var topics = new[] { EventsTopic, AlertsTopic, DeadLetterTopic };
        if (topics.Distinct(StringComparer.Ordinal).Count() != topics.Length)
        {
            yield return new ValidationResult(
                "Kafka event, alert, and dead-letter topics must be distinct.",
                [nameof(EventsTopic), nameof(AlertsTopic), nameof(DeadLetterTopic)]
            );
        }
    }
}

public enum DiagnosisProvider
{
    /// <summary>Deterministic rule-based advice; no key, no network.</summary>
    Offline,

    /// <summary>
    /// The LangChain service in src/diagnosis-advisor, with the offline advisor as the fallback on
    /// any failure.
    /// </summary>
    LangChain,
}

public class DiagnosisOptions
{
    public const string Section = "Diagnosis";

    // Offline is the checked-in default (appsettings.json): an LLM is an opt-in enrichment, so a
    // fresh clone and CI never need an API key or make a paid call.
    [EnumDataType(typeof(DiagnosisProvider))]
    public DiagnosisProvider Provider { get; set; } = DiagnosisProvider.Offline;

    // How long an alert waits for its text before the offline diagnosis is used instead.
    [Range(1, 120)]
    public int TimeoutSeconds { get; set; } = 20;
}

/// <summary>Bound and validated only when <see cref="DiagnosisProvider.LangChain"/> is selected.</summary>
public class DiagnosisServiceOptions
{
    public const string Section = "DiagnosisService";

    [Required(AllowEmptyStrings = false)]
    [Url]
    public string BaseUrl { get; set; } = string.Empty;
}

public class ConsumerOptions
{
    public const string Section = "Consumer";

    [Range(1, 3_600)]
    public int BaseBackoffSeconds { get; set; }

    [Range(1, 3_600)]
    public int MaxBackoffSeconds { get; set; }
}

public class OutboxOptions
{
    public const string Section = "Outbox";

    [Range(10, 60_000)]
    public int IdleDelayMs { get; set; }

    [Range(1, 3_600)]
    public int BaseBackoffSeconds { get; set; }

    [Range(1, 3_600)]
    public int MaxBackoffSeconds { get; set; }

    // Only acknowledged rows expire. Pending rows remain until Kafka accepts them.
    [Range(1, 87_600)]
    public int PublishedRetentionHours { get; set; }

    [Range(5, 3_600)]
    public int MaintenanceIntervalSeconds { get; set; }
}
