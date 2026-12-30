using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace GhaylStack.Modules.Identity.Authorization.Jwt;

public class JwtOptions : IValidatableObject
{
    public string Issuer { get; init; } = string.Empty;
    public string Audience { get; init; } = string.Empty;
    public string SigningKey { get; init; } = string.Empty;
    public int AccessTokenMinutes { get; init; } = 30;
    public int RefreshTokenDays { get; init; } = 7;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        static ValidationResult Error(string member, string message) => new(message, [member]);

        // Presence here permits whitespace. The production host applies its own policy.
        var key = SigningKey;
        if (string.IsNullOrEmpty(key))
        {
            yield return Error(nameof(SigningKey), "No Key defined in JwtOptions config");
        }
        else if (key.Length < 32)
        {
            yield return Error(nameof(SigningKey), "SigningKey must be at least 32 characters long.");
        }

        // A short key can also contain the marker. Report both problems in order.
        if (key?.Contains("replace-with", StringComparison.OrdinalIgnoreCase) is true)
        {
            yield return Error(nameof(SigningKey),
                "SigningKey looks like a sample placeholder ('replace-with-…'). Set a real secret via environment variable or user-secrets before starting the host.");
        }

        if (string.IsNullOrEmpty(Issuer))
        {
            yield return Error(nameof(Issuer), "No Issuer defined in JwtOptions config");
        }

        if (string.IsNullOrEmpty(Audience))
        {
            yield return Error(nameof(Audience), "No Audience defined in JwtOptions config");
        }
    }
}
