using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace GhaylStack.Modules.Webhooks.Services;

public interface IWebhookSecretProtector
{
    string? Protect(string? plaintext);
    string? Unprotect(string? ciphertext);
}

public sealed class WebhookSecretProtector : IWebhookSecretProtector
{
    private readonly IDataProtector _protector;

    public WebhookSecretProtector(IDataProtectionProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _protector = PersistedWebhookSecrets.Open(provider);
    }

    public string? Protect(string? plaintext) =>
        string.IsNullOrEmpty(plaintext) ? null : _protector.Protect(plaintext);

    public string? Unprotect(string? ciphertext) =>
        string.IsNullOrEmpty(ciphertext) ? null : _protector.Unprotect(ciphertext);
}

internal static class PersistedWebhookSecrets
{
    // A purpose change requires a coordinated key-ring and ciphertext migration.
    internal static IDataProtector Open(IDataProtectionProvider provider) =>
        provider.CreateProtector("FSH.Webhooks.SubscriptionSecret.v1");

    internal static string? Read(IWebhookSecretProtector protector, string? stored)
    {
        if (string.IsNullOrEmpty(stored))
        {
            return null;
        }

        var secret = protector.Unprotect(stored);
        return !string.IsNullOrEmpty(secret)
            ? secret
            : throw new CryptographicException("The saved webhook secret is invalid.");
    }
}
