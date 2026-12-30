using System.Net;
using System.Security.Cryptography;
using System.Text;
using GhaylStack.Modules.Webhooks.Contracts.v1.DeleteWebhookSubscription;
using GhaylStack.Modules.Webhooks.Contracts.v1.TestWebhookSubscription;
using GhaylStack.Modules.Webhooks.Domain;
using GhaylStack.Modules.Webhooks.Features.v1.DeleteWebhookSubscription;
using GhaylStack.Modules.Webhooks.Features.v1.TestWebhookSubscription;
using GhaylStack.Modules.Webhooks.Services;
using Microsoft.AspNetCore.DataProtection;
using Xunit;

namespace GhaylStack.Webhooks.Tests;

public sealed class IndependentWebhookProtocolTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("LocalHost.")]
    [InlineData("server.LOCALHOST")]
    [InlineData("localhost.localdomain")]
    [InlineData("127.1")]
    [InlineData("2130706433")]
    [InlineData("[::1]")]
    [InlineData("[::ffff:127.0.0.1]")]
    [InlineData("not a host")]
    public void RegistrationBlocksLocalAndInvalidHosts(string? host) =>
        Assert.True(WebhookUrlGuard.IsBlockedHost(host));

    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("0.0.0.1")]
    [InlineData("10.255.255.255")]
    [InlineData("100.64.0.0")]
    [InlineData("100.127.255.255")]
    [InlineData("127.255.255.255")]
    [InlineData("169.254.169.254")]
    [InlineData("172.16.0.0")]
    [InlineData("172.31.255.255")]
    [InlineData("192.0.0.42")]
    [InlineData("192.0.2.1")]
    [InlineData("192.88.99.1")]
    [InlineData("192.168.7.1")]
    [InlineData("198.18.0.1")]
    [InlineData("198.19.255.255")]
    [InlineData("198.51.100.10")]
    [InlineData("203.0.113.1")]
    [InlineData("224.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("::")]
    [InlineData("::1")]
    [InlineData("::ffff:192.168.1.4")]
    [InlineData("::ffff:100.64.0.1")]
    [InlineData("64:ff9b::7f00:1")]
    [InlineData("2001::1")]
    [InlineData("2001:db8::1")]
    [InlineData("2002:7f00:1::")]
    [InlineData("3fff::1")]
    [InlineData("fc00::1")]
    [InlineData("fdfe::a")]
    [InlineData("fe80::42")]
    [InlineData("fec0::1")]
    [InlineData("ff02::1")]
    public void ConnectionRejectsNonPublicAddresses(string ip)
    {
        Assert.True(WebhookUrlGuard.IsBlockedAddress(IPAddress.Parse(ip)));
        Assert.True(WebhookUrlGuard.IsBlockedHost(ip));
    }

    [Theory]
    [InlineData("100.63.255.255")]
    [InlineData("100.128.0.0")]
    [InlineData("172.15.255.255")]
    [InlineData("172.32.0.0")]
    [InlineData("8.8.8.8")]
    [InlineData("::ffff:8.8.8.8")]
    [InlineData("2606:4700:4700::1111")]
    public void PublicAddressesOutsideTheBoundariesRemainEligible(string ip)
    {
        Assert.False(WebhookUrlGuard.IsBlockedAddress(IPAddress.Parse(ip)));
        Assert.False(WebhookUrlGuard.IsBlockedHost(ip));
        Assert.False(WebhookUrlGuard.IsBlockedHost("events.example.org"));
    }

    [Fact]
    public void SignatureMatchesStandardHmacAndChangesWithUtf8Bytes()
    {
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        const string payload = "{\"event\":\"استلام\"}\n";
        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(payload));
        var signature = WebhookPayloadSigner.Sign(payload, secret);

        Assert.Equal("sha256=" + Convert.ToHexStringLower(expected), signature);
        Assert.NotEqual(signature, WebhookPayloadSigner.Sign(payload.TrimEnd(), secret));
        Assert.Equal("sha256=b613679a0814d9ec772f95d778c35fc5ff1697c493715653c6c712144292c5ad",
            WebhookPayloadSigner.Sign(string.Empty, string.Empty));
    }

    [Fact]
    public void ProtectionIsBidirectionallyCompatibleAndRejectsUntrustedCiphertext()
    {
        var ring = new EphemeralDataProtectionProvider();
        var oldReader = ring.CreateProtector("GhaylStack.Webhooks.SubscriptionSecret.v2");
        var service = new WebhookSecretProtector(ring);
        var plaintext = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        Assert.Null(service.Protect(null));
        Assert.Null(service.Unprotect(string.Empty));
        var saved = Assert.IsType<string>(service.Protect(plaintext));
        Assert.DoesNotContain(plaintext, saved, StringComparison.Ordinal);
        Assert.Equal(plaintext, oldReader.Unprotect(saved));
        Assert.Equal(plaintext, service.Unprotect(oldReader.Protect(plaintext)));
        Assert.Throws<CryptographicException>(() => service.Unprotect(plaintext));
        var otherRing = new WebhookSecretProtector(new EphemeralDataProtectionProvider());
        Assert.Throws<CryptographicException>(() => otherRing.Unprotect(saved));
        Assert.Throws<ArgumentNullException>(() => new WebhookSecretProtector(null!));
    }

    [Fact]
    public void EachDeliveryHasItsOwnIdAndOutcome()
    {
        var subscription = Guid.NewGuid();
        var initial = WebhookDelivery.Create(subscription, "Notification", "{}");
        var retry = WebhookDelivery.Create(subscription, "Notification", "{}", 2);
        Assert.Equal(7, retry.Id.Version);
        Assert.Equal(DateTimeKind.Utc, retry.AttemptedAtUtc.Kind);
        Assert.Equal(1, initial.AttemptCount);
        Assert.Equal(2, retry.AttemptCount);
        Assert.NotEqual(initial.Id, retry.Id);
        Assert.Equal(subscription, retry.SubscriptionId);
        retry.RecordResult(500, false, "HTTP 500");
        retry.RecordResult(204, true, null);
        Assert.Null(retry.ErrorMessage);
        Assert.True(retry.Success);
        Assert.Equal(204, retry.HttpStatusCode);
        Assert.Throws<ArgumentOutOfRangeException>(() => WebhookDelivery.Create(subscription, "Event", "{}", 0));
    }

    [Fact]
    public void MutatingRoutesRequireSubscriptionIds()
    {
        var test = new TestWebhookSubscriptionCommandValidator();
        var delete = new DeleteWebhookSubscriptionCommandValidator();
        Assert.False(test.Validate(new TestWebhookSubscriptionCommand(Guid.Empty)).IsValid);
        Assert.False(delete.Validate(new DeleteWebhookSubscriptionCommand(Guid.Empty)).IsValid);
        var id = Guid.NewGuid();
        Assert.True(test.Validate(new TestWebhookSubscriptionCommand(id)).IsValid);
        Assert.True(delete.Validate(new DeleteWebhookSubscriptionCommand(id)).IsValid);
    }
}
