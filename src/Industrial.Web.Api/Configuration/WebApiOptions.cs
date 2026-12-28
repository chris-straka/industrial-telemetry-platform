using System.ComponentModel.DataAnnotations;

using Industrial.Shared;

namespace Industrial.Web.Api.Configuration;

public sealed class KafkaOptions : KafkaClientOptions
{
    [Required(AllowEmptyStrings = false)]
    [StringLength(200)]
    public string GroupId { get; set; } = string.Empty;

    [Required(AllowEmptyStrings = false)]
    [RegularExpression("^[A-Za-z0-9._-]{1,249}$")]
    public string AlertsTopic { get; set; } = string.Empty;

    public override IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        foreach (var error in base.Validate(validationContext))
            yield return error;

        if (string.Equals(EventsTopic, AlertsTopic, StringComparison.Ordinal))
        {
            yield return new ValidationResult(
                "Kafka event and alert topics must be distinct.",
                [nameof(EventsTopic), nameof(AlertsTopic)]
            );
        }
    }
}

public class CorsOptions
{
    public const string Section = "CORS";

    [Required(AllowEmptyStrings = false)]
    public string AllowedOrigins { get; set; } = string.Empty;

    public string[] Origins =>
        AllowedOrigins.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
