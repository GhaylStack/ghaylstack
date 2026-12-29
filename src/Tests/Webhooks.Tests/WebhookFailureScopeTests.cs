using System.Net;
using System.Security.Cryptography;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Webhooks.Contracts.v1.CreateWebhookSubscription;
using GhaylStack.Modules.Webhooks.Data;
using GhaylStack.Modules.Webhooks.Domain;
using GhaylStack.Modules.Webhooks.Features.v1.CreateWebhookSubscription;
using GhaylStack.Modules.Webhooks.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Probe = GhaylStack.Modules.Webhooks.Contracts.v1.TestWebhookSubscription.TestWebhookSubscriptionCommand;
using ProbeHandler = GhaylStack.Modules.Webhooks.Features.v1.TestWebhookSubscription.TestWebhookSubscriptionCommandHandler;

namespace GhaylStack.Webhooks.Tests;

public sealed class WebhookFailureScopeTests
{
    private const string Destination = "https://receiver.example.invalid/events";

    [Fact]
    public async Task MissingProtectedValueCannotTurnASignedRegistrationIntoAnUnsignedOne()
    {
        await using var db = Database();
        var protector = Substitute.For<IWebhookSecretProtector>();
        protector.Protect(Arg.Any<string>()).Returns((string?)null);
        var secret = Guid.NewGuid().ToString("N");
        var command = new CreateWebhookSubscriptionCommand(Destination, ["changed"], secret);
        var handler = new CreateWebhookSubscriptionCommandHandler(db, protector);
        var ct = TestContext.Current.CancellationToken;

        var failure = await Assert.ThrowsAsync<CryptographicException>(() => handler.Handle(command, ct).AsTask());

        Assert.DoesNotContain(secret, failure.Message, StringComparison.Ordinal);
        Assert.Empty(db.ChangeTracker.Entries<WebhookSubscription>());
        Assert.False(await db.Subscriptions.AnyAsync(ct));
    }

    [Fact]
    public async Task AnUnreadableSigningValueNeverFallsBackToUnsignedDelivery()
    {
        await using var db = Database();
        var protector = Substitute.For<IWebhookSecretProtector>();
        var stored = Guid.NewGuid().ToString("N");
        protector.Unprotect(stored).Returns((string?)null);
        var broken = WebhookSubscription.Create(Destination, ["changed"], stored);
        var unsigned = WebhookSubscription.Create(Destination, ["changed"], null);
        db.AddRange(broken, unsigned);
        var ct = TestContext.Current.CancellationToken;
        await db.SaveChangesAsync(ct);
        var transport = Substitute.For<IWebhookDeliveryService>();
        var probe = new ProbeHandler(db, transport, protector);

        var failure = await Assert.ThrowsAsync<CryptographicException>(() => probe.Handle(new Probe(broken.Id), ct).AsTask());
        Assert.DoesNotContain(stored, failure.Message, StringComparison.Ordinal);
        Assert.Empty(transport.ReceivedCalls());
        Assert.True(await probe.Handle(new Probe(unsigned.Id), ct));
        await transport.Received(1).DeliverAsync(unsigned.Id, Destination,
            Arg.Is<string?>(value => value == null), "webhook.test", Arg.Any<string>(), ct);
        protector.Received(1).Unprotect(stored);
        Assert.Single(protector.ReceivedCalls());
    }

    [Theory]
    [InlineData("file:///invalid", "changed")]
    [InlineData(Destination, "changed\r\nunexpected")]
    public async Task InvalidDeliveryIsRecordedWithoutCallingTheTransport(string url, string eventType)
    {
        await using var db = Database();
        using var transport = new Transport();
        var service = new WebhookDeliveryService(transport, db, NullLogger<WebhookDeliveryService>.Instance);
        var id = Guid.NewGuid();
        var ct = TestContext.Current.CancellationToken;
        await service.DeliverAsync(id, url, null, eventType, "{}", ct);

        Assert.Equal(0, transport.Sends);
        var result = await db.Deliveries.AsNoTracking().SingleAsync(ct);
        Assert.Equal(id, result.SubscriptionId);
        Assert.Equal(0, result.HttpStatusCode);
        Assert.False(result.Success);
        Assert.Equal("Invalid webhook request.", result.ErrorMessage);
    }

    [Fact]
    public async Task AJobRejectsAnAlreadyBoundForeignDatabaseAndRestoresTheOriginalSelection()
    {
        await using var db = Database();
        var foreign = WebhookSubscription.Create(Destination, ["changed"], null);
        db.Subscriptions.Add(foreign);
        var ct = TestContext.Current.CancellationToken;
        await db.SaveChangesAsync(ct);

        var catalog = Substitute.For<IMultiTenantStore<AppTenantInfo>>();
        catalog.GetAsync("acme").Returns(new AppTenantInfo("acme", "acme"));
        var ambient = new StaticMultiTenantContextAccessor<AppTenantInfo>(new("previous", "previous"));
        var setter = Substitute.For<IMultiTenantContextSetter>();
        var selections = new List<string?>();
        setter.When(value => value.MultiTenantContext = Arg.Any<IMultiTenantContext>())
            .Do(call => selections.Add(call.Arg<IMultiTenantContext>().TenantInfo?.Id));
        await using var root = new ServiceCollection().AddSingleton(catalog).AddSingleton(setter)
            .AddSingleton<IMultiTenantContextAccessor<AppTenantInfo>>(ambient)
            .AddSingleton(db).BuildServiceProvider(validateScopes: true);
        using var transport = new Transport();
        var job = new WebhookDispatchJob(root.GetRequiredService<IServiceScopeFactory>(), transport,
            Substitute.For<IWebhookSecretProtector>(), NullLogger<WebhookDispatchJob>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            job.DispatchAsync(foreign.Id, "acme", "changed", "{}", null, ct));
        Assert.Equal(["acme", "previous"], selections);
        Assert.Equal(0, transport.Sends);
        Assert.False(await db.Deliveries.AnyAsync(ct));
    }

    private static WebhookDbContext Database()
    {
        var current = new StaticMultiTenantContextAccessor<AppTenantInfo>(new("globex", "globex"));
        var options = new DbContextOptionsBuilder<WebhookDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString("N"));
        return new WebhookDbContext(current, options.Options, Options.Create(new DatabaseOptions()), Substitute.For<IHostEnvironment>());
    }

    private sealed class Transport : HttpMessageHandler, IHttpClientFactory
    {
        internal int Sends { get; private set; }
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Sends++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        }
    }
}
