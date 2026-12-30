using System.Security.Cryptography;
using GhaylStack.Modules.Webhooks.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Xunit;

namespace GhaylStack.Webhooks.Compatibility.Tests;

public sealed class WebhookTransitionTests
{
    private const string Original = "FSH.Webhooks.SubscriptionSecret.v1";
    private const string Current = "GhaylStack.Webhooks.SubscriptionSecret.v2";

    [Theory]
    [InlineData("  ")]
    [InlineData("\r\n")]
    [InlineData("  استلام 📨 e\u0301  ")]
    [InlineData("a\0b")]
    public void TransitionReadsBothAndAlwaysWritesForTheOriginalPeer(string value)
    {
        var provider = new EphemeralDataProtectionProvider();
        var original = provider.CreateProtector(Original);
        var current = provider.CreateProtector(Current);
        var service = new WebhookSecretProtector(provider);
        var originalText = original.Protect(value);
        var currentText = current.Protect(value);

        Assert.Equal(value, service.Unprotect(originalText));
        Assert.Equal(value, service.Unprotect(currentText));
        Assert.Throws<CryptographicException>(() => original.Unprotect(currentText));
        Assert.Throws<CryptographicException>(() => current.Unprotect(originalText));
        var saved = Assert.IsType<string>(service.Protect(value));
        Assert.Equal(value, original.Unprotect(saved));
        Assert.Equal(value, service.Unprotect(saved));
        Assert.Throws<CryptographicException>(() => current.Unprotect(saved));
    }

    [Theory]
    [InlineData(Original)]
    [InlineData(Current)]
    public void TransitionRejectsWrongApplicationsKeysAndChangedValues(string purpose)
    {
        var provider = new EphemeralDataProtectionProvider();
        var application = provider.CreateProtector("GhaylStack");
        var service = new WebhookSecretProtector(application);
        var other = new WebhookSecretProtector(provider.CreateProtector("OtherApplication"));
        var stranger = new WebhookSecretProtector(new EphemeralDataProtectionProvider().CreateProtector("GhaylStack"));
        var text = Guid.NewGuid().ToString("N");
        var saved = application.CreateProtector(purpose).Protect(text);

        Assert.Equal(text, service.Unprotect(saved));
        Assert.Throws<CryptographicException>(() => other.Unprotect(saved));
        Assert.Throws<CryptographicException>(() => stranger.Unprotect(saved));
        var bytes = WebEncoders.Base64UrlDecode(saved);
        bytes[^1] ^= 1;
        Assert.Throws<CryptographicException>(() => service.Unprotect(WebEncoders.Base64UrlEncode(bytes)));
    }

    [Fact]
    public void OnlyMissingValuesMayPassWithoutProtection()
    {
        var provider = new EphemeralDataProtectionProvider();
        var service = new WebhookSecretProtector(provider);
        var foreign = provider.CreateProtector("Unrelated").Protect(Guid.NewGuid().ToString("N"));
        Assert.Null(service.Protect(null));
        Assert.Null(service.Protect(string.Empty));
        Assert.Null(service.Unprotect(null));
        Assert.Null(service.Unprotect(string.Empty));
        Assert.Throws<ArgumentNullException>(() => new WebhookSecretProtector(null!));
        Assert.Throws<CryptographicException>(() => service.Unprotect(foreign));
        Assert.Throws<CryptographicException>(() => service.Unprotect("plain!"));
        Assert.Throws<CryptographicException>(() => service.Unprotect("  "));
    }
}
