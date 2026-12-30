using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Xml.Linq;
using GhaylStack.Modules.Webhooks.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace GhaylStack.Webhooks.Tests;

public sealed class WebhookSecretProtectionTests
{
    private const string Purpose = "GhaylStack.Webhooks.SubscriptionSecret.v2";

    [Fact]
    public void AProviderIsRequired() =>
        Assert.Throws<ArgumentNullException>(() => new WebhookSecretProtector(null!));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void OnlyMissingValuesRepresentAnAbsentSecret(string? value)
    {
        var service = new WebhookSecretProtector(new EphemeralDataProtectionProvider());
        Assert.Null(service.Protect(value));
        Assert.Null(service.Unprotect(value));
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("\t\r\n")]
    [InlineData("  استلام 📨 e\u0301  ")]
    [InlineData("a\0b")]
    public void CurrentPeerAndServicePreserveTheExactSigningText(string value)
    {
        var provider = new EphemeralDataProtectionProvider();
        var peer = provider.CreateProtector(Purpose);
        var service = new WebhookSecretProtector(provider);
        var protectedValue = Assert.IsType<string>(service.Protect(value));

        Assert.NotEqual(value, protectedValue);
        Assert.Equal(value, peer.Unprotect(protectedValue));
        Assert.Equal(value, service.Unprotect(peer.Protect(value)));
        Assert.Equal(value, service.Unprotect(protectedValue));
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("\r\n")]
    [InlineData("unprotected/invalid!")]
    [InlineData("استلام")]
    public void NonemptyInvalidValuesFailClosed(string value)
    {
        var service = new WebhookSecretProtector(new EphemeralDataProtectionProvider());
        Assert.Throws<CryptographicException>(() => service.Unprotect(value));
    }

    [Fact]
    public void DifferentKeysPurposesAndTamperingAreRejected()
    {
        var provider = new EphemeralDataProtectionProvider();
        var service = new WebhookSecretProtector(provider);
        var alternate = provider.CreateProtector("GhaylStack.Webhooks.Unrelated");
        var stranger = new WebhookSecretProtector(new EphemeralDataProtectionProvider());
        var input = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var saved = Assert.IsType<string>(service.Protect(input));

        Assert.DoesNotContain(input, saved, StringComparison.Ordinal);
        Assert.Throws<CryptographicException>(() => service.Unprotect(input));
        Assert.Throws<CryptographicException>(() => stranger.Unprotect(saved));
        Assert.Throws<CryptographicException>(() => alternate.Unprotect(saved));
        Assert.Throws<CryptographicException>(() => service.Unprotect(alternate.Protect(input)));

        var bytes = WebEncoders.Base64UrlDecode(saved);
        bytes[^1] ^= 1;
        Assert.Throws<CryptographicException>(() => service.Unprotect(WebEncoders.Base64UrlEncode(bytes)));
    }

    [Fact]
    public void SharedKeysStillRequireMatchingApplicationNames()
    {
        var keys = new TestKeyStore();
        using var writer = Application("GhaylStack", keys);
        using var reader = Application("GhaylStack", keys);
        using var unrelated = Application("OtherApplication", keys);
        var first = writer.GetRequiredService<IWebhookSecretProtector>();
        var second = reader.GetRequiredService<IWebhookSecretProtector>();
        var third = unrelated.GetRequiredService<IWebhookSecretProtector>();
        var text = Guid.NewGuid().ToString("N");
        var saved = Assert.IsType<string>(first.Protect(text));
        Assert.Equal(text, second.Unprotect(saved));
        Assert.Throws<CryptographicException>(() => third.Unprotect(saved));
    }

    private static ServiceProvider Application(string name, IXmlRepository keys)
    {
        var services = new ServiceCollection();
        services.AddDataProtection().SetApplicationName(name);
        services.Configure<KeyManagementOptions>(options => options.XmlRepository = keys);
        services.AddSingleton<IWebhookSecretProtector, WebhookSecretProtector>();
        return services.BuildServiceProvider();
    }

    private sealed class TestKeyStore : IXmlRepository
    {
        private readonly ConcurrentQueue<XElement> _records = new();

        public IReadOnlyCollection<XElement> GetAllElements() =>
            [.. _records.Select(element => new XElement(element))];

        public void StoreElement(XElement element, string friendlyName) =>
            _records.Enqueue(new XElement(element));
    }
}
