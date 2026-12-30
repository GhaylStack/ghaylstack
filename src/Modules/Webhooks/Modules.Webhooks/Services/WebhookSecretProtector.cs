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
    private readonly IDataProtector _protector;

    public WebhookSecretProtector(IDataProtectionProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        var selected = provider.CreateProtector("GhaylStack.Webhooks.SubscriptionSecret.v2");
#if GHAYL_WEBHOOK_TRANSITION
        selected = SelectFormat(provider, selected);
#endif
        _protector = selected;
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

        // A configured signing secret must never degrade to an unsigned delivery.
        var secret = protector.Unprotect(stored);
        return !string.IsNullOrEmpty(secret)
            ? secret
            : throw new CryptographicException("The saved webhook secret is invalid.");
    }
}
