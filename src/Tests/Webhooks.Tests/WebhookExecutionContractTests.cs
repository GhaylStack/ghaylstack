using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Webhooks.Contracts.v1.CreateWebhookSubscription;
using GhaylStack.Modules.Webhooks.Contracts.v1.DeleteWebhookSubscription;
using GhaylStack.Modules.Webhooks.Contracts.v1.GetWebhookDeliveries;
using GhaylStack.Modules.Webhooks.Contracts.v1.GetWebhookSubscriptions;
using GhaylStack.Modules.Webhooks.Contracts.v1.TestWebhookSubscription;
using GhaylStack.Modules.Webhooks.Data;
using GhaylStack.Modules.Webhooks.Domain;
using GhaylStack.Modules.Webhooks.Features.v1.CreateWebhookSubscription;
using GhaylStack.Modules.Webhooks.Features.v1.DeleteWebhookSubscription;
using GhaylStack.Modules.Webhooks.Features.v1.GetWebhookDeliveries;
using GhaylStack.Modules.Webhooks.Features.v1.GetWebhookSubscriptions;
using GhaylStack.Modules.Webhooks.Features.v1.TestWebhookSubscription;
using GhaylStack.Modules.Webhooks.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace GhaylStack.Webhooks.Tests;

public sealed class WebhookExecutionContractTests
{
    private const string Destination = "https://events.example.invalid/receiver";
    private const string EventData = "{\"name\":\"طلب\"}\n";
    private readonly InMemoryDatabaseRoot _root = new();

    [Fact]
    public async Task CreationHistoryTestingAndDeletionStayWithinTheAuthenticatedTenant()
    {
        var ct = TestContext.Current.CancellationToken;
        var protector = NewProtector();
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        await using var north = Database("north");
        await using var south = Database("south");
        var create = new CreateWebhookSubscriptionCommandHandler(north, protector);
        var id = await create.Handle(new CreateWebhookSubscriptionCommand(Destination, ["Created"], secret), ct);
        var stored = await north.Subscriptions.AsNoTracking().SingleAsync(ct);
        Assert.Equal(id, stored.Id);
        Assert.NotEqual(secret, stored.ProtectedSecret);
        Assert.Equal(secret, protector.Unprotect(stored.ProtectedSecret));

        var list = new GetWebhookSubscriptionsQuery();
        var current = await new GetWebhookSubscriptionsQueryHandler(north).Handle(list, ct);
        Assert.Equal(id, Assert.Single(current.Items).Id);
        Assert.Equal(1, current.TotalPages);
        Assert.Empty((await new GetWebhookSubscriptionsQueryHandler(south).Handle(list, ct)).Items);
        var remove = new DeleteWebhookSubscriptionCommand(id);
        var missing = await Assert.ThrowsAsync<NotFoundException>(() =>
            new DeleteWebhookSubscriptionCommandHandler(south).Handle(remove, ct).AsTask());
        Assert.Equal("Webhooks.SubscriptionNotFound", missing.MessageKey);
        Assert.Equal(id, Assert.Single(missing.MessageArgs));

        using var receiver = new Receiver(404);
        var attempt = new TestWebhookSubscriptionCommand(id);
        var denied = new TestWebhookSubscriptionCommandHandler(south, Sender(south, receiver), protector);
        await Assert.ThrowsAsync<NotFoundException>(() => denied.Handle(attempt, ct).AsTask());
        Assert.Equal(0, receiver.Calls);
        var test = new TestWebhookSubscriptionCommandHandler(north, Sender(north, receiver), protector);
        Assert.True(await test.Handle(attempt, ct));
        Assert.Equal(1, receiver.Calls);
        using var payload = JsonDocument.Parse(receiver.Body);
        Assert.Equal("webhook.test", payload.RootElement.GetProperty("eventType").GetString());
        Assert.Equal("This is a test webhook delivery.", payload.RootElement.GetProperty("message").GetString());
        Assert.Equal(DateTimeKind.Utc, payload.RootElement.GetProperty("timestamp").GetDateTime().Kind);
        Assert.Equal(WebhookPayloadSigner.Sign(Encoding.UTF8.GetString(receiver.Body), secret), receiver.Signature);

        var history = new GetWebhookDeliveriesQuery(id);
        var records = await new GetWebhookDeliveriesQueryHandler(north).Handle(history, ct);
        var failure = Assert.Single(records.Items);
        Assert.Equal(404, failure.HttpStatusCode);
        Assert.False(failure.Success);
        Assert.Empty((await new GetWebhookDeliveriesQueryHandler(south).Handle(history, ct)).Items);
        await new DeleteWebhookSubscriptionCommandHandler(north).Handle(remove, ct);
        Assert.False(await north.Subscriptions.AnyAsync(ct));
    }

    [Theory]
    [InlineData(200, true)]
    [InlineData(299, true)]
    [InlineData(300, false)]
    [InlineData(404, false)]
    [InlineData(503, false)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    public async Task ImmediateAttemptPreservesThePayloadAndRecordsOnlySafeOutcomes(int status, bool success)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = Database("north");
        using var receiver = new Receiver(status);
        var subscriptionId = Guid.NewGuid();
        await Sender(db, receiver).DeliverAsync(subscriptionId, Destination, null, "Created", EventData, ct);
        var attempt = await db.Deliveries.AsNoTracking().SingleAsync(ct);
        Assert.Equal(Math.Max(status, 0), attempt.HttpStatusCode);
        Assert.Equal(success, attempt.Success);
        Assert.Equal(1, attempt.AttemptCount);
        Assert.Equal(subscriptionId, attempt.SubscriptionId);
        Assert.Equal(attempt.Id.ToString("D"), receiver.DeliveryId);
        Assert.Equal("Created", receiver.EventType);
        Assert.Equal("application/json", receiver.MediaType);
        Assert.Equal(Encoding.UTF8.GetBytes(EventData), receiver.Body);
        Assert.Null(receiver.Signature);
        if (status <= 0)
        {
            Assert.NotNull(attempt.ErrorMessage);
            Assert.DoesNotContain("private-marker", attempt.ErrorMessage, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task CancellationSkipsSendingAndPersistenceFailureEscapes()
    {
        using var receiver = new Receiver(204);
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        var db = Database("north");
        var service = Sender(db, receiver);
        var subscription = Guid.NewGuid();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.DeliverAsync(subscription, Destination, null, "Signal", EventData, canceled.Token));
        Assert.Equal(0, receiver.Calls);
        await db.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            service.DeliverAsync(subscription, Destination, null, "Signal", EventData, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(204, false)]
    [InlineData(301, false)]
    [InlineData(400, false)]
    [InlineData(408, true)]
    [InlineData(429, true)]
    [InlineData(503, true)]
    [InlineData(0, true)]
    public async Task JobRecordsBeforeRetryAndRestoresAmbientScope(int status, bool retry)
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = Tenant("north");
        var accessor = new AsyncLocalMultiTenantContextAccessor<AppTenantInfo>();
        var setter = (IMultiTenantContextSetter)accessor;
        var previous = accessor.MultiTenantContext;
        var original = new MultiTenantContext<AppTenantInfo>(Tenant("south"));
        setter.MultiTenantContext = original;
        try
        {
            var protector = NewProtector();
            var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            var active = WebhookSubscription.Create(Destination, ["Created"], protector.Protect(secret));
            var inactive = WebhookSubscription.Create(Destination, ["*"], null);
            inactive.Deactivate();
            await using var source = Database("north");
            source.Subscriptions.AddRange(active, inactive);
            await source.SaveChangesAsync(ct);

            var catalog = Substitute.For<IMultiTenantStore<AppTenantInfo>>();
            catalog.GetAsync("north").Returns(tenant);
            var services = new ServiceCollection();
            services.AddSingleton(catalog);
            services.AddSingleton<IMultiTenantContextAccessor<AppTenantInfo>>(accessor);
            services.AddSingleton(setter);
            services.AddScoped(_ => Database(accessor));
            using var provider = services.BuildServiceProvider();
            using var receiver = new Receiver(status);
            var job = new WebhookDispatchJob(provider.GetRequiredService<IServiceScopeFactory>(),
                receiver, protector, NullLogger<WebhookDispatchJob>.Instance);
            await job.DispatchAsync(active.Id, "missing", "Created", EventData, null, ct);
            await job.DispatchAsync(Guid.NewGuid(), "north", "Created", EventData, null, ct);
            await job.DispatchAsync(inactive.Id, "north", "Created", EventData, null, ct);
            Assert.Equal(0, receiver.Calls);

            Task Dispatch() => job.DispatchAsync(active.Id, "north", "Created", EventData, null, ct);
            if (retry)
            {
                await Assert.ThrowsAsync<WebhookDeliveryFailedException>(Dispatch);
            }
            else
            {
                await Dispatch();
            }

            Assert.Same(original, accessor.MultiTenantContext);
            var delivery = await source.Deliveries.AsNoTracking().SingleAsync(ct);
            Assert.Equal(1, delivery.AttemptCount);
            Assert.Equal(status, delivery.HttpStatusCode);
            Assert.Equal(active.Id, delivery.SubscriptionId);
            Assert.Equal(delivery.Id.ToString("D"), receiver.DeliveryId);
            Assert.Equal(WebhookPayloadSigner.Sign(EventData, secret), receiver.Signature);
            Assert.Equal(1, receiver.Calls);
        }
        finally
        {
            setter.MultiTenantContext = previous;
        }
    }

    [Fact]
    public async Task FanoutMatchesOnlyActiveLocalRowsAndContinuesAfterAnEnqueueFailure()
    {
        var ct = TestContext.Current.CancellationToken;
        var accessor = new StaticMultiTenantContextAccessor<AppTenantInfo>(Tenant("north"));
        await using var db = Database(accessor);
        await using var foreign = Database("south");
        foreign.Subscriptions.Add(WebhookSubscription.Create(Destination, ["*"], null));
        await foreign.SaveChangesAsync(ct);

        var selected = WebhookSubscription.Create(Destination, [" trigger "], null);
        var wildcard = WebhookSubscription.Create(Destination, ["*"], null);
        var disabled = WebhookSubscription.Create(Destination, ["*"], null);
        disabled.Deactivate();
        db.Subscriptions.AddRange(selected, wildcard, disabled, WebhookSubscription.Create(Destination, ["Other"], null));
        await db.SaveChangesAsync(ct);

        var queue = new RecordingQueue();
        var serializer = Substitute.For<IEventSerializer>();
        serializer.Serialize(Arg.Any<IIntegrationEvent>()).Returns(EventData);
        var handler = new WebhookFanoutHandler<Trigger>(
            db, queue, serializer, accessor, NullLogger<WebhookFanoutHandler<Trigger>>.Instance);
        var previous = accessor.MultiTenantContext;
        await handler.HandleAsync(new Trigger(null), ct);
        await handler.HandleAsync(new Trigger("south"), ct);
        serializer.DidNotReceive().Serialize(Arg.Any<IIntegrationEvent>());
        Assert.Empty(queue.Calls);

        var signal = new Trigger("north");
        await handler.HandleAsync(signal, ct);
        serializer.Received(1).Serialize(signal);
        Assert.Equal(2, queue.Calls.Count);
        Assert.Contains(selected.Id, queue.Calls);
        Assert.Contains(wildcard.Id, queue.Calls);
        Assert.Equal(previous.TenantInfo?.Id, accessor.MultiTenantContext.TenantInfo?.Id);
    }

    private static WebhookSecretProtector NewProtector() => new(new EphemeralDataProtectionProvider());

    private static WebhookDeliveryService Sender(WebhookDbContext db, Receiver receiver)
        => new(receiver, db, NullLogger<WebhookDeliveryService>.Instance);

    private static AppTenantInfo Tenant(string name) => new(name, name, name);

    private WebhookDbContext Database(string name) =>
        Database(new StaticMultiTenantContextAccessor<AppTenantInfo>(Tenant(name)));

    private WebhookDbContext Database(IMultiTenantContextAccessor<AppTenantInfo> accessor)
    {
        var options = new DbContextOptionsBuilder<WebhookDbContext>().UseInMemoryDatabase("shared", _root).Options;
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns("Testing");
        return new WebhookDbContext(accessor, options, Options.Create(new DatabaseOptions()), environment);
    }

    private sealed record Trigger(string? TenantId) : IIntegrationEvent
    {
        public Guid Id { get; } = Guid.NewGuid();
        public DateTime OccurredOnUtc { get; } = DateTime.UtcNow;
        public string Source => "isolated";
        public string CorrelationId => Id.ToString("D");
    }

    private sealed class RecordingQueue : IWebhookDispatcher
    {
        internal List<Guid> Calls { get; } = [];

        public Task EnqueueAsync(string tenantId, Guid subscriptionId, string eventType,
            string payloadJson, CancellationToken cancellationToken = default)
        {
            Assert.Equal("north", tenantId);
            Assert.Equal(nameof(Trigger), eventType);
            Assert.Equal(EventData, payloadJson);
            Calls.Add(subscriptionId);
            return Calls.Count == 1 ? Task.FromException(new IOException("offline")) : Task.CompletedTask;
        }
    }

    private sealed class Receiver(int status) : HttpMessageHandler, IHttpClientFactory
    {
        internal int Calls { get; private set; }
        internal byte[] Body { get; private set; } = [];
        internal string? MediaType { get; private set; }
        internal string? Signature { get; private set; }
        internal string? EventType { get; private set; }
        internal string? DeliveryId { get; private set; }

        public HttpClient CreateClient(string name)
        {
            Assert.Equal("Webhooks", name);
            return new HttpClient(this, disposeHandler: false);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal(Destination, request.RequestUri?.AbsoluteUri);
            EventType = request.Headers.GetValues("X-Webhook-Event").Single();
            DeliveryId = request.Headers.GetValues("X-Webhook-Delivery-Id").Single();
            Signature = request.Headers.TryGetValues("X-Webhook-Signature", out var values) ? values.Single() : null;
            Assert.NotNull(request.Content);
            MediaType = request.Content.Headers.ContentType?.MediaType;
            Body = await request.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            return status switch
            {
                -1 => throw new TaskCanceledException("private-marker"),
                0 => throw new HttpRequestException("private-marker"),
                _ => new HttpResponseMessage((HttpStatusCode)status)
            };
        }
    }
}
