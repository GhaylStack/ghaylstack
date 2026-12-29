using GhaylStack.Framework.Eventing;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Eventing.Inbox;
using GhaylStack.Framework.Eventing.InMemory;
using GhaylStack.Framework.Eventing.Outbox;
using GhaylStack.Framework.Eventing.RabbitMq;
using GhaylStack.Framework.Eventing.Serialization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace Framework.Tests.Eventing;

public sealed class DeliveryIsolationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DeduplicatesPerConsumerAndRestoresAmbientTenantAfterFailure()
    {
        var state = new Ledger { Failing = true };
        using var provider = Handlers(state);
        var bus = new InMemoryEventBus(provider, NullLogger<InMemoryEventBus>.Instance, state);
        var value = DeliveryEnvelope.Create();
        var original = await Assert.ThrowsAsync<InvalidOperationException>(() => bus.PublishAsync(value, Ct));
        Assert.Same(state.Failure, original);
        Assert.Equal("prior", state.Current);
        Assert.Single(state.Markers);
        state.Failing = false;
        await bus.PublishAsync(value, Ct);
        await bus.PublishAsync(value, Ct);
        Assert.Equal(2, state.Markers.Count);
        Assert.Equal(3, state.Invocations.Count);
        Assert.Equal(3, state.Invocations.Select(x => x.Scope).Distinct().Count());
        Assert.All(state.Invocations, invocation => Assert.Equal(value.TenantId, invocation.Tenant));
        Assert.All(state.Markers.Values, marker => Assert.Equal(value.GetType().AssemblyQualifiedName, marker));
        Assert.Equal("prior", state.Current);
    }

    [Fact]
    public async Task ReportsEveryConsumerFailureAndNeverMarksFailedWork()
    {
        var state = new Ledger { Failing = true, FailAll = true };
        using var provider = Handlers(state);
        var bus = new InMemoryEventBus(provider, NullLogger<InMemoryEventBus>.Instance, state);
        var error = await Assert.ThrowsAsync<AggregateException>(() => bus.PublishAsync(DeliveryEnvelope.Create(), Ct));
        Assert.Equal(2, error.InnerExceptions.Count);
        Assert.Empty(state.Markers);
        Assert.Equal("prior", state.Current);
    }

    [Fact]
    public async Task CancellationStopsSiblingsAndRestoresTheScope()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var state = new Ledger { Stop = cancellation };
        using var provider = Handlers(state);
        var bus = new InMemoryEventBus(provider, NullLogger<InMemoryEventBus>.Instance, state);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => bus.PublishAsync(DeliveryEnvelope.Create(), cancellation.Token));
        Assert.Single(state.Invocations);
        Assert.Empty(state.Markers);
        Assert.Equal("prior", state.Current);
    }

    [Fact]
    public void RepeatedRegistrationRetainsOverridesAndSingleScopedWriter()
    {
        var services = new ServiceCollection();
        var state = new Ledger();
        services.AddSingleton<IEventTenantScope>(state);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["EventingOptions:OutboxDispatchIntervalSeconds"] = "0"
        }).Build();
        services.AddEventingCore(config).AddEventingCore(config);
        services.AddScoped<IOutboxStore>(_ => Substitute.For<IOutboxStore>());
        using var root = services.BuildServiceProvider(validateScopes: true);
        using var scope = root.CreateScope();
        var provider = scope.ServiceProvider;
        Assert.Same(state, provider.GetRequiredService<IEventTenantScope>());
        Assert.Same(provider.GetRequiredService<IOutboxStore>(), provider.GetRequiredService<IOutboxWriter>());
        Assert.Single(services, item => item.ServiceType == typeof(IHostedService)
            && item.ImplementationType == typeof(OutboxDispatcherHostedService));
        Assert.Single(services, item => item.ServiceType == typeof(IInboxStore));
        Assert.Single(services, item => item.ServiceType == typeof(IOutboxWriter));
        Assert.Equal(TimeSpan.FromSeconds(10), provider.GetRequiredService<IOptions<EventingOptions>>().Value.PollDelay);
    }

    [Fact]
    public void BrokerSelectionRequiresExplicitTopologyAndHostedDispatchCanBeDisabled()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["EventingOptions:Provider"] = "rabBitMQ",
            ["EventingOptions:UseHostedServiceDispatcher"] = "false"
        }).Build();
        var services = new ServiceCollection();
        services.AddEventingCore(config);
        Assert.Contains(services, service => service.ImplementationType == typeof(RabbitMqEventBus));
        Assert.DoesNotContain(services, service => service.ImplementationType == typeof(OutboxDispatcherHostedService));
        using var provider = services.BuildServiceProvider();
        Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<RabbitMqOptions>>().Value);
    }

    [Fact]
    public async Task PoisonedOrFailedMessagesCannotBlockTheirSiblingOrExposeSensitiveData()
    {
        var original = DeliveryEnvelope.Create();
        var unknown = Envelope(original, 0);
        unknown.Type = "Unknown.Type, Unknown.Assembly";
        var malformed = Envelope(DeliveryEnvelope.Create(), 0);
        malformed.Payload = "{";
        var rejected = Envelope(DeliveryEnvelope.Create(), 4);
        var valid = Envelope(DeliveryEnvelope.Create(), 0);
        var store = StoreWith(unknown, malformed, rejected, valid);
        var bus = Substitute.For<IEventBus>();
        bus.PublishAsync(Arg.Is<IIntegrationEvent>(item => item.Id == rejected.Id), Ct)
            .Returns(Task.FromException(new InvalidOperationException("sensitive diagnostic")));
        var log = new CaptureLog<OutboxDispatcher>();
        await Dispatcher(store, bus, log).DispatchAsync(Ct);
        await store.Received(1).MarkAsFailedAsync(unknown, Arg.Any<string>(), true, Ct);
        await store.Received(1).MarkAsFailedAsync(malformed, Arg.Any<string>(), false, Ct);
        await store.Received(1).MarkAsFailedAsync(rejected, Arg.Is<string>(reason => !reason.Contains("sensitive")), true, Ct);
        await store.Received(1).MarkAsProcessedAsync(valid, Ct);
        Assert.DoesNotContain("sensitive", log.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(original.Detail, log.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ShutdownDuringPublicationDoesNotWriteAnAcknowledgementOrAttemptTheNextEvent()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var first = Envelope(DeliveryEnvelope.Create(), 0);
        var second = Envelope(DeliveryEnvelope.Create(), 0);
        var store = StoreWith(first, second);
        var bus = Substitute.For<IEventBus>();
        bus.PublishAsync(Arg.Any<IIntegrationEvent>(), stop.Token).Returns(_ => stop.CancelAsync());
        var dispatcher = Dispatcher(store, bus, NullLogger<OutboxDispatcher>.Instance);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => dispatcher.DispatchAsync(stop.Token));
        await bus.Received(1).PublishAsync(Arg.Any<IIntegrationEvent>(), stop.Token);
        await store.DidNotReceive().MarkAsProcessedAsync(Arg.Any<OutboxMessage>(), stop.Token);
        await store.DidNotReceive().MarkAsFailedAsync(Arg.Any<OutboxMessage>(), Arg.Any<string>(), Arg.Any<bool>(), stop.Token);
    }

    [Fact]
    public async Task RefusesTenantMismatchWhileRetainingHistoricalPayloadIdentity()
    {
        var wrongTenant = Envelope(DeliveryEnvelope.Create(), 0);
        wrongTenant.TenantId = "different-tenant";
        var historical = DeliveryEnvelope.Create();
        var valid = Envelope(historical, 0);
        valid.Id = Guid.NewGuid();
        var store = StoreWith(wrongTenant, valid);
        var bus = Substitute.For<IEventBus>();
        await Dispatcher(store, bus, NullLogger<OutboxDispatcher>.Instance).DispatchAsync(Ct);
        await store.Received(1).MarkAsFailedAsync(wrongTenant, Arg.Any<string>(), true, Ct);
        await bus.DidNotReceive().PublishAsync(Arg.Is<IIntegrationEvent>(item => item.Id == wrongTenant.Id), Ct);
        await bus.Received(1).PublishAsync(Arg.Is<IIntegrationEvent>(item => item.Id == historical.Id), Ct);
        await store.Received(1).MarkAsProcessedAsync(valid, Ct);
    }

    [Fact]
    public async Task FailedAcknowledgementIsSurfacedAfterRemainingMessagesAreAttempted()
    {
        var first = Envelope(DeliveryEnvelope.Create(), 0);
        var second = Envelope(DeliveryEnvelope.Create(), 0);
        var store = StoreWith(first, second);
        var cause = new InvalidOperationException("write failed");
        store.MarkAsProcessedAsync(first, Ct).Returns(Task.FromException(cause));
        var dispatcher = Dispatcher(store, Substitute.For<IEventBus>(), NullLogger<OutboxDispatcher>.Instance);
        Assert.Same(cause, await Assert.ThrowsAsync<InvalidOperationException>(() => dispatcher.DispatchAsync(Ct)));
        await store.Received(1).MarkAsProcessedAsync(second, Ct);
        await store.DidNotReceive().MarkAsFailedAsync(first, Arg.Any<string>(), Arg.Any<bool>(), Ct);
    }

    [Fact]
    public async Task EveryCycleDiscoversTargetsAndOneBrokenDatabaseDoesNotBlockTheNext()
    {
        var requests = Substitute.For<IEventingDrainTargetProvider>();
        requests.GetTargetsAsync(Ct).Returns(
            Task.FromException<IReadOnlyList<EventingDrainTarget>>(new InvalidOperationException("sensitive discovery error")),
            Task.FromResult<IReadOnlyList<EventingDrainTarget>>([new("broken", "hidden"), new(null, null)]),
            Task.FromResult<IReadOnlyList<EventingDrainTarget>>([new("new", "hidden")]));
        var log = new CaptureLog<OutboxDispatcherHostedService>();
        var state = new Ledger();
        var observed = new List<string?>();
        var services = new ServiceCollection();
        services.AddSingleton(requests);
        services.AddSingleton<IEventingDrainScope>(state);
        services.AddScoped(_ =>
        {
            observed.Add(state.Current);
            if (state.Current == "broken")
            {
                throw new InvalidOperationException("sensitive store error");
            }

            return Dispatcher(StoreWith(), Substitute.For<IEventBus>(), NullLogger<OutboxDispatcher>.Instance);
        });

        using var provider = services.BuildServiceProvider(validateScopes: true);
        using var service = new OutboxDispatcherHostedService(
            provider.GetRequiredService<IServiceScopeFactory>(), Options.Create(new EventingOptions()), log);
        await service.DispatchOutboxAsync(Ct);
        await service.DispatchOutboxAsync(Ct);
        await service.DispatchOutboxAsync(Ct);
        Assert.Equal(["broken", null, "new"], observed);
        Assert.Equal("prior", state.Current);
        Assert.DoesNotContain("hidden", log.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("sensitive", log.Output, StringComparison.Ordinal);
    }

    private static OutboxMessage Envelope(DeliveryEnvelope value, int attempts) => new()
    {
        Id = value.Id,
        Payload = new JsonEventSerializer().Serialize(value),
        Type = value.GetType().AssemblyQualifiedName!,
        RetryCount = attempts,
        TenantId = value.TenantId
    };

    private static IOutboxStore StoreWith(params OutboxMessage[] messages)
    {
        var store = Substitute.For<IOutboxStore>();
        store.ClaimBatchAsync(100, Arg.Is<string>(worker => worker.Length > 0 && worker.Length <= 128),
            TimeSpan.FromSeconds(300), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<OutboxMessage>>(messages));
        return store;
    }

    private static OutboxDispatcher Dispatcher(IOutboxStore store, IEventBus bus, ILogger<OutboxDispatcher> logger) =>
        new(store, bus, new JsonEventSerializer(), Options.Create(new EventingOptions()), logger);

    private static ServiceProvider Handlers(Ledger state)
    {
        var services = new ServiceCollection();
        services.AddSingleton(state);
        services.AddSingleton<IInboxStore>(state);
        services.AddScoped(_ => new ConsumerScope(state));
        services.AddIntegrationEventHandlers(typeof(First).Assembly);
        services.AddIntegrationEventHandlers(typeof(Second).Assembly);
        return services.BuildServiceProvider(validateScopes: true);
    }

    private sealed class ConsumerScope(Ledger ledger)
    {
        internal Guid Id { get; } = Guid.NewGuid();
        internal string? Tenant { get; } = ledger.Current;
    }

    // Instantiated by the assembly scanning path that these tests exercise.
#pragma warning disable CA1812
    private sealed class First(Ledger state, ConsumerScope scope) : IIntegrationEventHandler<DeliveryEnvelope>
    {
        public Task HandleAsync(DeliveryEnvelope @event, CancellationToken ct = default) =>
            state.Invoke(scope, state.Failing);
    }

    private sealed class Second(Ledger state, ConsumerScope scope) : IIntegrationEventHandler<DeliveryEnvelope>
    {
        public Task HandleAsync(DeliveryEnvelope @event, CancellationToken ct = default) =>
            state.Invoke(scope, state.FailAll);
    }

#pragma warning restore CA1812

    private sealed class Ledger : IInboxStore, IEventTenantScope, IEventingDrainScope
    {
        internal InvalidOperationException Failure { get; } = new("expected failure");
        internal Dictionary<(Guid Event, string Handler), string> Markers { get; } = [];
        internal List<(Guid Scope, string? Tenant)> Invocations { get; } = [];
        internal string? Current { get; private set; } = "prior";
        internal bool Failing { get; set; }
        internal bool FailAll { get; init; }
        internal CancellationTokenSource? Stop { get; init; }

        internal Task Invoke(ConsumerScope scope, bool fail)
        {
            Invocations.Add((scope.Id, scope.Tenant));
            if (Stop is not null)
            {
                return Stop.CancelAsync();
            }

            return fail ? Task.FromException(Failure) : Task.CompletedTask;
        }

        public IDisposable Begin(EventingDrainTarget target) => Begin(target.TenantId);

        public IDisposable Begin(string? tenantId)
        {
            var prior = Current;
            Current = tenantId;
            return new Restore(this, prior);
        }

        public Task<bool> HasProcessedAsync(Guid eventId, string handlerName, CancellationToken ct = default) =>
            Task.FromResult(Markers.ContainsKey((eventId, handlerName)));

        public Task MarkProcessedAsync(Guid eventId, string handlerName, string? tenantId, string eventType, CancellationToken ct = default)
        {
            Markers.Add((eventId, handlerName), eventType);
            return Task.CompletedTask;
        }

        private sealed class Restore(Ledger state, string? prior) : IDisposable
        {
            public void Dispose() => state.Current = prior;
        }
    }

    private sealed class CaptureLog<T> : ILogger<T>
    {
        internal string Output { get; private set; } = string.Empty;
        public bool IsEnabled(LogLevel logLevel) => true;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Output += formatter(state, exception) + exception?.Message;
    }
}
