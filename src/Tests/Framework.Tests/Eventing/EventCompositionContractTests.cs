using GhaylStack.Framework.Eventing;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Eventing.Inbox;
using GhaylStack.Framework.Eventing.InMemory;
using GhaylStack.Framework.Eventing.Outbox;
using GhaylStack.Framework.Eventing.Persistence;
using GhaylStack.Framework.Eventing.RabbitMq;
using GhaylStack.Framework.Eventing.Serialization;
using GhaylStack.Framework.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace Framework.Tests.Eventing;

public sealed class EventCompositionContractTests
{
    [Fact]
    public void ValidatesArgumentsEvenOnRepeatedCallsAndLeavesEmptyScansUntouched()
    {
        IServiceCollection missing = null!;
        using var configuration = new ConfigurationManager();
        Assert.Throws<ArgumentNullException>("services", () => missing.AddEventingCore(configuration));
        Assert.Throws<ArgumentNullException>("services", () => missing.AddIntegrationEventHandlers());

        var services = new ServiceCollection();
        Assert.Same(services, services.AddIntegrationEventHandlers());
        Assert.Same(services, services.AddIntegrationEventHandlers(assemblies: null!));
        Assert.Empty(services);
        Assert.Same(services, services.AddEventingCore(configuration));
        Assert.Throws<ArgumentNullException>("configuration", () => services.AddEventingCore(null!));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("other")]
    [InlineData(" RabbitMQ ")]
    public void FirstConfigurationControlsProviderBindingAndWorkerSelection(string? provider)
    {
        using var settings = new ConfigurationManager
        {
            ["EventingOptions:OutboxBatchSize"] = "37",
            ["EventingOptions:RabbitMQ:Host"] = "unused.invalid",
            ["EventingOptions:UseHostedServiceDispatcher"] = "false"
        };
        if (provider is not null)
        {
            settings["EventingOptions:Provider"] = provider;
        }

        var services = new ServiceCollection();
        services.AddLogging();
        using var later = BrokerConfiguration();
        services.AddEventingCore(settings);
        services.AddEventingCore(later);
        using var root = services.BuildServiceProvider(validateScopes: true);
        var options = root.GetRequiredService<IOptions<EventingOptions>>().Value;
        Assert.Equal(provider ?? "InMemory", options.Provider);
        Assert.Equal(37, options.OutboxBatchSize);
        Assert.Equal("unused.invalid", root.GetRequiredService<IOptions<RabbitMqOptions>>().Value.Host);
        Assert.IsType<InMemoryEventBus>(Assert.Single(root.GetServices<IEventBus>()));
        Assert.Empty(root.GetServices<IHostedService>());
    }

    [Fact]
    public async Task BrokerStartupValidationRunsEvenWhenTheHostSuppliesItsOwnBus()
    {
        var services = new ServiceCollection();
        var bus = Substitute.For<IEventBus>();
        services.AddSingleton(bus);
        using var configuration = BrokerConfiguration();
        services.AddEventingCore(configuration);
        using var root = services.BuildServiceProvider(validateScopes: true);
        Assert.Same(bus, Assert.Single(root.GetServices<IEventBus>()));
        var validator = root.GetRequiredService<IAsyncStartupValidator>();
        var failure = await Assert.ThrowsAsync<OptionsValidationException>(async () =>
            await validator.ValidateAsync(TestContext.Current.CancellationToken));
        Assert.Contains(RabbitMqOptions.ConfigurationError, failure.Failures);
    }

    [Fact]
    public async Task ValidBrokerSettingsResolveOneBusWithoutPublishing()
    {
        using var configuration = BrokerConfiguration();
        var settings = configuration.GetSection("EventingOptions:RabbitMQ");
        settings["UserName"] = "fixture";
        settings["Password"] = Guid.NewGuid().ToString("N");
        settings["ExchangeName"] = "test-events";
        settings["QueuePrefix"] = "test-queue";
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddEventingCore(configuration);
        await using var root = services.BuildServiceProvider(validateScopes: true);
        await root.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(TestContext.Current.CancellationToken);
        var bus = Assert.IsType<RabbitMqEventBus>(Assert.Single(root.GetServices<IEventBus>()));
        Assert.Same(bus, root.GetRequiredService<IEventBus>());
    }

    [Fact]
    public void HostOverridesRemainTheOnlyCandidatesForTheirContracts()
    {
        var services = new ServiceCollection();
        var serializer = Substitute.For<IEventSerializer>();
        var targets = Substitute.For<IEventingDrainTargetProvider>();
        var drain = Substitute.For<IEventingDrainScope>();
        var clock = Substitute.For<TimeProvider>();
        var inbox = Substitute.For<IInboxStore>();
        var store = Substitute.For<IOutboxStore>();
        var writer = Substitute.For<IOutboxWriter>();
        services.AddSingleton(serializer);
        services.AddScoped(_ => targets);
        services.AddSingleton(drain);
        services.AddSingleton(clock);
        services.AddScoped(_ => inbox);
        services.AddScoped(_ => store);
        services.AddScoped(_ => writer);
        using var configuration = new ConfigurationManager();
        services.AddEventingCore(configuration);

        using var root = services.BuildServiceProvider(validateScopes: true);
        using var scope = root.CreateScope();
        var scoped = scope.ServiceProvider;
        Assert.Same(serializer, Assert.Single(root.GetServices<IEventSerializer>()));
        Assert.Same(targets, Assert.Single(scoped.GetServices<IEventingDrainTargetProvider>()));
        Assert.Same(drain, Assert.Single(root.GetServices<IEventingDrainScope>()));
        Assert.Same(clock, Assert.Single(root.GetServices<TimeProvider>()));
        Assert.Same(inbox, Assert.Single(scoped.GetServices<IInboxStore>()));
        Assert.Same(store, Assert.Single(scoped.GetServices<IOutboxStore>()));
        Assert.Same(writer, Assert.Single(scoped.GetServices<IOutboxWriter>()));
    }

    [Fact]
    public void HostContextSupportsScopedStoresAndRetainsOtherInitializersAndWorkers()
    {
        var services = new ServiceCollection();
        var initializer = Substitute.For<IDbInitializer>();
        var worker = Substitute.For<IHostedService>();
        services.AddLogging();
        services.AddSingleton(initializer);
        services.AddSingleton(worker);
        services.AddScoped(_ => new EventingDbContext(
            EventingTestContext.Tenant(), new DbContextOptionsBuilder<EventingDbContext>().Options,
            EventingTestContext.Settings(), EventingTestContext.Host()));
        using var configuration = new ConfigurationManager { ["EventingOptions:EnableInbox"] = "false" };
        services.AddEventingCore(configuration);

        using var root = services.BuildServiceProvider(validateScopes: true);
        using var first = root.CreateScope();
        using var second = root.CreateScope();
        var scoped = first.ServiceProvider;
        Assert.Null(scoped.GetService<DbContextOptions<EventingDbContext>>());
        Assert.Collection(scoped.GetServices<IDbInitializer>(),
            item => Assert.Same(initializer, item), item => Assert.IsType<EventingDbInitializer>(item));
        Assert.Collection(root.GetServices<IHostedService>(),
            item => Assert.Same(worker, item), item => Assert.IsType<OutboxDispatcherHostedService>(item));
        Assert.IsType<JsonEventSerializer>(root.GetRequiredService<IEventSerializer>());
        Assert.IsType<NullEventTenantScope>(root.GetRequiredService<IEventTenantScope>());
        Assert.IsType<NullEventingDrainScope>(root.GetRequiredService<IEventingDrainScope>());
        Assert.IsType<SingleDatabaseDrainTargetProvider>(root.GetRequiredService<IEventingDrainTargetProvider>());
        Assert.Same(TimeProvider.System, root.GetRequiredService<TimeProvider>());
        Assert.Same(root.GetRequiredService<IEventBus>(), scoped.GetRequiredService<IEventBus>());
        Assert.IsType<EfCoreInboxStore>(Scoped<IInboxStore>());
        Assert.Same(Assert.IsType<EfCoreOutboxStore>(Scoped<IOutboxStore>()), scoped.GetRequiredService<IOutboxWriter>());
        Scoped<OutboxDispatcher>();
        Scoped<AmbientDbTransactionRegistry>();

        T Scoped<T>() where T : class
        {
            var current = scoped.GetRequiredService<T>();
            Assert.Same(current, scoped.GetRequiredService<T>());
            Assert.NotSame(current, second.ServiceProvider.GetRequiredService<T>());
            return current;
        }
    }

    [Fact]
    public void ScanWithoutMatchesStillIndexesHandlersRegisteredLater()
    {
        var services = new ServiceCollection();
        Assert.Same(services, services.AddIntegrationEventHandlers(typeof(IIntegrationEvent).Assembly));
        services.AddScoped<Existing>();
        services.AddScoped<IIntegrationEventHandler<Probe>, Existing>();
        using var root = services.BuildServiceProvider(validateScopes: true);
        var catalog = root.GetRequiredService<HandlerCatalog>();
        Assert.Equal([typeof(Existing)], catalog.For(typeof(IIntegrationEventHandler<Probe>)));
    }

    [Fact]
    public void CatalogSeesLaterScansPreservesEarlierHandlersAndDefersFactoriesToTheContainer()
    {
        var services = new ServiceCollection();
        services.AddIntegrationEventHandlers(typeof(IIntegrationEvent).Assembly);
        services.AddScoped<IIntegrationEventHandler<Probe>, Existing>();
        var assembly = typeof(Combined).Assembly;
        services.AddIntegrationEventHandlers(assembly, assembly);
        var supplied = new Combined();
        services.AddScoped<IIntegrationEventHandler<IIntegrationEvent>>(_ => supplied);
        using var root = services.BuildServiceProvider(validateScopes: true);
        using var first = root.CreateScope();
        using var second = root.CreateScope();
        var scoped = first.ServiceProvider;
        var catalog = Assert.Single(root.GetServices<HandlerCatalog>());
        Assert.Same(catalog, scoped.GetRequiredService<HandlerCatalog>());
        Assert.Equal([typeof(Existing), typeof(Combined)], catalog.For(typeof(IIntegrationEventHandler<Probe>)));
        Assert.Null(catalog.For(typeof(IIntegrationEventHandler<IIntegrationEvent>)));
        Assert.Collection(scoped.GetServices<IIntegrationEventHandler<Probe>>(),
            item => Assert.IsType<Existing>(item), item => Assert.IsType<Combined>(item));
        Assert.Collection(scoped.GetServices<IIntegrationEventHandler<IIntegrationEvent>>(),
            item => Assert.IsType<Combined>(item), item => Assert.Same(supplied, item));
        var direct = Assert.Single(scoped.GetServices<Combined>());
        Assert.Same(direct, scoped.GetRequiredService<Combined>());
        Assert.NotSame(direct, second.ServiceProvider.GetRequiredService<Combined>());
    }

    private static ConfigurationManager BrokerConfiguration() =>
        new() { ["EventingOptions:Provider"] = "RABBITmq" };

    private sealed record Probe(Guid Id, DateTime OccurredOnUtc, string? TenantId, string CorrelationId, string Source)
        : IIntegrationEvent;

    private abstract class BaseHandler : IIntegrationEventHandler<Probe>
    {
        public Task HandleAsync(Probe @event, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class Existing : BaseHandler;

    private sealed class Combined : BaseHandler, IIntegrationEventHandler<IIntegrationEvent>
    {
        Task IIntegrationEventHandler<IIntegrationEvent>.HandleAsync(IIntegrationEvent @event, CancellationToken ct)
            => Task.CompletedTask;
    }
}
