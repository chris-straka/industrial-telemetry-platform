using System.ComponentModel.DataAnnotations;

using Industrial.Shared;

namespace Industrial.Ingestion.Api.Configuration;

public sealed class TransportSecurityOptions : IValidatableObject
{
    public const string Section = "TransportSecurity";

    public bool Enabled { get; set; }

    public string TrustedClientCaPath { get; set; } = string.Empty;

    public string AllowedClientFingerprintsPath { get; set; } = string.Empty;

    // How often ingestion re-reads the CA and allowlist files. Removing a gateway
    // fingerprint revokes it within one interval, without a restart.
    [Range(5, 3600)]
    public int AllowlistReloadIntervalSeconds { get; set; } = 30;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Enabled)
            yield break;

        if (string.IsNullOrWhiteSpace(TrustedClientCaPath))
        {
            yield return new ValidationResult(
                "TransportSecurity:TrustedClientCaPath is required when mTLS is enabled.",
                [nameof(TrustedClientCaPath)]
            );
        }

        if (string.IsNullOrWhiteSpace(AllowedClientFingerprintsPath))
        {
            yield return new ValidationResult(
                "TransportSecurity:AllowedClientFingerprintsPath is required when mTLS is enabled.",
                [nameof(AllowedClientFingerprintsPath)]
            );
        }
    }
}
