using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Webhooks;
using GhaylStack.Modules.Webhooks.Contracts.v1.TestWebhookSubscription;
using GhaylStack.Modules.Webhooks.Data;
using GhaylStack.Modules.Webhooks.Domain;
using GhaylStack.Modules.Webhooks.Features.v1.TestWebhookSubscription;
using GhaylStack.Modules.Webhooks.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;
using System.Security.Cryptography;

namespace Webhooks.Tests.Acceptance;

public sealed class WebhookSecretProtectorContractTests
{
    private const string Purpose = "GhaylStack.Webhooks.SubscriptionSecret.v2";
    private const string Destination = "https://receiver.example.invalid/hook";

    [Fact]
    public void ModuleSharesOnePurposeBoundProtectorAcrossScopesWithoutCachingWrites()
    {
        var peer = new EphemeralDataProtectionProvider().CreateProtector(Purpose);
        var provider = Substitute.For<IDataProtectionProvider>();
        provider.CreateProtector(Purpose).Returns(peer);
        var host = Host.CreateEmptyApplicationBuilder(null);
        host.Services.AddSingleton(provider);
        new WebhooksModule().ConfigureServices(host);
        using var root = host.Services.BuildServiceProvider(validateScopes: true);
        using var first = root.CreateScope();
        using var second = root.CreateScope();
        var service = Assert.Single(first.ServiceProvider.GetServices<IWebhookSecretProtector>());
        Assert.IsType<WebhookSecretProtector>(service);
        Assert.Same(service, second.ServiceProvider.GetRequiredService<IWebhookSecretProtector>());
        provider.Received(1).CreateProtector(Purpose);

        var text = Guid.NewGuid().ToString("N");
        var one = Assert.IsType<string>(service.Protect(plaintext: text));
        var two = Assert.IsType<string>(service.Protect(plaintext: text));
        Assert.NotEqual(one, two);
        Assert.Equal(text, peer.Unprotect(one));
        Assert.Equal(text, service.Unprotect(ciphertext: two));
        Assert.Equal(text, service.Unprotect(ciphertext: peer.Protect(text)));
        Assert.Single(provider.ReceivedCalls());
    }

    [Fact]
    public void ConstructionSurfacesProviderErrorsAndAbsentInputsNeverReachTheTransform()
    {
        Assert.Throws<ArgumentNullException>("provider", () => new WebhookSecretProtector(provider: null!));
        var unavailable = Substitute.For<IDataProtectionProvider>();
        var fault = new InvalidOperationException("Synthetic provider failure.");
        unavailable.CreateProtector(Purpose).Returns(_ => throw fault);
        Assert.Same(fault, Assert.Throws<InvalidOperationException>(() => new WebhookSecretProtector(unavailable)));
        Assert.Single(unavailable.ReceivedCalls());

        var provider = Substitute.For<IDataProtectionProvider>();
        var transform = Substitute.For<IDataProtector>();
        provider.CreateProtector(Purpose).Returns(transform);
        var service = new WebhookSecretProtector(provider);
        Assert.Null(service.Protect(null));
        Assert.Null(service.Protect(string.Empty));
        Assert.Null(service.Unprotect(null));
        Assert.Null(service.Unprotect(string.Empty));
        Assert.Empty(transform.ReceivedCalls());
    }

    [Fact]
    public async Task AnEmptyPayloadMatchesTheFrameworkReaderAndCannotAuthorizeUnsignedDelivery()
    {
        var token = TestContext.Current.CancellationToken;
        var ring = new EphemeralDataProtectionProvider();
        var peer = ring.CreateProtector(Purpose);
        var service = new WebhookSecretProtector(ring);
        var empty = peer.Protect(string.Empty);
        Assert.NotEmpty(empty);

        // A framework reader can reject its empty payload before the application sees any text.
        string? decoded = null;
        var failure = Record.Exception(() => { decoded = peer.Unprotect(empty); });
        if (failure is null)
        {
            Assert.Equal(string.Empty, decoded);
            Assert.Equal(decoded, service.Unprotect(empty));
        }
        else
        {
            Assert.IsType<CryptographicException>(failure);
            Assert.Throws<CryptographicException>(() => service.Unprotect(empty));
        }

        const string spaces = " \t\r\n ";
        var invalid = Subscription(empty);
        var signed = Subscription(peer.Protect(spaces));
        await using var db = Database();
        db.AddRange(invalid, signed);
        await db.SaveChangesAsync(token);
        var delivery = Substitute.For<IWebhookDeliveryService>();
        var handler = new TestWebhookSubscriptionCommandHandler(db, delivery, service);

        await Assert.ThrowsAsync<CryptographicException>(() =>
            handler.Handle(new TestWebhookSubscriptionCommand(invalid.Id), token).AsTask());
        Assert.Empty(delivery.ReceivedCalls());
        Assert.False(await db.Deliveries.AnyAsync(token));
        Assert.True(await handler.Handle(new TestWebhookSubscriptionCommand(signed.Id), token));
        await delivery.Received(1).DeliverAsync(signed.Id, Destination, spaces, "webhook.test", Arg.Any<string>(), token);
    }

    [Fact]
    public async Task AReaderReturningEmptyTextForAConfiguredSecretTriggersThePersistenceGuard()
    {
        var token = TestContext.Current.CancellationToken;
        var stored = Guid.NewGuid().ToString("N");
        var configured = Subscription(stored);
        await using var db = Database();
        db.Add(configured);
        await db.SaveChangesAsync(token);
        var reader = Substitute.For<IWebhookSecretProtector>();
        reader.Unprotect(stored).Returns(string.Empty);
        var delivery = Substitute.For<IWebhookDeliveryService>();
        var handler = new TestWebhookSubscriptionCommandHandler(db, delivery, reader);

        var error = await Assert.ThrowsAsync<CryptographicException>(() =>
            handler.Handle(new TestWebhookSubscriptionCommand(configured.Id), token).AsTask());
        Assert.Equal("The saved webhook secret is invalid.", error.Message);
        reader.Received(1).Unprotect(stored);
        Assert.Single(reader.ReceivedCalls());
        Assert.Empty(delivery.ReceivedCalls());
        Assert.False(await db.Deliveries.AnyAsync(token));
    }

    [Fact]
    public async Task EmptyStoredTextSkipsTheReaderButWhitespacePropagatesItsOriginalFailure()
    {
        var token = TestContext.Current.CancellationToken;
        var absent = Subscription(string.Empty);
        const string stored = " \t ";
        var configured = Subscription(stored);
        await using var db = Database();
        db.AddRange(absent, configured);
        await db.SaveChangesAsync(token);
        var reader = Substitute.For<IWebhookSecretProtector>();
        var fault = new InvalidOperationException("Synthetic read failure.");
        reader.Unprotect(stored).Returns(_ => throw fault);
        var delivery = Substitute.For<IWebhookDeliveryService>();
        var handler = new TestWebhookSubscriptionCommandHandler(db, delivery, reader);

        Assert.True(await handler.Handle(new TestWebhookSubscriptionCommand(absent.Id), token));
        Assert.Empty(reader.ReceivedCalls());
        await delivery.Received(1).DeliverAsync(absent.Id, Destination, Arg.Is<string?>(value => value == null),
            "webhook.test", Arg.Any<string>(), token);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.Handle(new TestWebhookSubscriptionCommand(configured.Id), token).AsTask());
        Assert.Same(fault, error);
        reader.Received(1).Unprotect(stored);
        Assert.Single(reader.ReceivedCalls());
        Assert.Single(delivery.ReceivedCalls());
        Assert.False(await db.Deliveries.AnyAsync(token));
    }

    private static WebhookSubscription Subscription(string stored) =>
        WebhookSubscription.Create(Destination, ["Created"], stored);

    private static WebhookDbContext Database()
    {
        var current = new StaticMultiTenantContextAccessor<AppTenantInfo>(new("north", "north"));
        var db = new DbContextOptionsBuilder<WebhookDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString("N"));
        return new WebhookDbContext(current, db.Options, Options.Create(new DatabaseOptions()), Substitute.For<IHostEnvironment>());
    }
}
