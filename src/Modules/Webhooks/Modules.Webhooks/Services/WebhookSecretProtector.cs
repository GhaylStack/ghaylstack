using System;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace GhaylStack.Modules.Webhooks.Services;

public interface IWebhookSecretProtector
{
    string? Protect(string? plaintext);

    string? Unprotect(string? ciphertext);
}

public sealed partial class WebhookSecretProtector : IWebhookSecretProtector
{
    private const string Purpose = "GhaylStack.Webhooks.SubscriptionSecret.v2";
    private readonly IDataProtector _protector;

    public WebhookSecretProtector(IDataProtectionProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        var standard = provider.CreateProtector(Purpose);
#if GHAYL_WEBHOOK_TRANSITION
        _protector = SelectFormat(provider, standard);
#else
        _protector = standard;
#endif
    }

    public string? Protect(string? plaintext) =>
        string.IsNullOrEmpty(plaintext) ? null : _protector.Protect(plaintext);

    public string? Unprotect(string? ciphertext) =>
        string.IsNullOrEmpty(ciphertext) ? null : _protector.Unprotect(ciphertext);
}

internal static class PersistedWebhookSecrets
{
    internal static string? Read(IWebhookSecretProtector protector, string? stored)
    {
        if (string.IsNullOrEmpty(stored))
        {
            return null;
        }

        // A configured subscription must never become unsigned because a read produced no secret.
        var recovered = protector.Unprotect(stored);
        if (string.IsNullOrEmpty(recovered))
        {
            throw new CryptographicException("The saved webhook secret is invalid.");
        }

        return recovered;
    }
}
