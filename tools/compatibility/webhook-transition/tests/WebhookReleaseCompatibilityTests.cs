using System.Security.Cryptography;
using GhaylStack.Modules.Webhooks.Services;
using Microsoft.AspNetCore.DataProtection;
using Xunit;

namespace GhaylStack.Webhooks.Compatibility.Tests;

public sealed class WebhookReleaseCompatibilityTests
{
    [Fact]
    public void TheReleaseCannotReadOrProduceOriginalPurposeValues()
    {
        var provider = new EphemeralDataProtectionProvider();
        var release = new WebhookSecretProtector(provider);
        var original = provider.CreateProtector("FSH.Webhooks.SubscriptionSecret.v1");
        var current = provider.CreateProtector("GhaylStack.Webhooks.SubscriptionSecret.v2");
        var value = Guid.NewGuid().ToString("N");
        var saved = Assert.IsType<string>(release.Protect(value));
        var historical = original.Protect(value);

        Assert.Equal(value, current.Unprotect(saved));
        Assert.Equal(value, release.Unprotect(current.Protect(value)));
        Assert.Throws<CryptographicException>(() => release.Unprotect(historical));
        Assert.Throws<CryptographicException>(() => original.Unprotect(saved));
    }
}
