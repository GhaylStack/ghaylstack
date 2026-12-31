#nullable enable

using System.Collections.Immutable;
using System.Reflection;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Eventing.Inbox;
using GhaylStack.Framework.Eventing.InMemory;
using GhaylStack.Framework.Eventing.Outbox;
using GhaylStack.Framework.Eventing.Persistence;
using GhaylStack.Framework.Eventing.RabbitMq;
using GhaylStack.Framework.Eventing.Serialization;
using GhaylStack.Framework.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace GhaylStack.Framework.Eventing;

/// <summary>Registers the eventing infrastructure and module handlers.</summary>
public static class ServiceCollectionExtensions
{
    // The completed plan doubles as a collection-local marker. Only these
    // choices are fixed at composition time. Both options bindings remain live.
    private sealed record StartupPlan(bool UseRabbitMq, bool RunDispatcher);

    // Descriptors hold types and a stateless alias factory. Only the system
    // clock is an instance shared by providers.
    private static class Defaults
    {
        internal static ServiceDescriptor LocalBus { get; } =
            ServiceDescriptor.Singleton<IEventBus, InMemoryEventBus>();

        internal static ServiceDescriptor BrokerBus { get; } =
            ServiceDescriptor.Singleton<IEventBus, RabbitMqEventBus>();

        internal static ImmutableArray<ServiceDescriptor> Infrastructure { get; } =
        [
            ServiceDescriptor.Singleton<IEventSerializer, JsonEventSerializer>(),
            ServiceDescriptor.Singleton<IEventTenantScope, NullEventTenantScope>(),
            ServiceDescriptor.Singleton<IEventingDrainTargetProvider, SingleDatabaseDrainTargetProvider>(),
            ServiceDescriptor.Singleton<IEventingDrainScope, NullEventingDrainScope>(),
            ServiceDescriptor.Singleton(TimeProvider.System),
            ServiceDescriptor.Scoped<AmbientDbTransactionRegistry, AmbientDbTransactionRegistry>()
        ];

        internal static ServiceDescriptor Initializer { get; } =
            ServiceDescriptor.Scoped<IDbInitializer, EventingDbInitializer>();

        internal static ImmutableArray<ServiceDescriptor> MessageProcessing { get; } =
        [
            ServiceDescriptor.Scoped<IInboxStore, EfCoreInboxStore>(),
            ServiceDescriptor.Scoped<IOutboxStore, EfCoreOutboxStore>(),
            ServiceDescriptor.Scoped<IOutboxWriter>(static scope => scope.GetRequiredService<IOutboxStore>()),
            ServiceDescriptor.Scoped<OutboxDispatcher, OutboxDispatcher>()
        ];

        internal static ServiceDescriptor Worker { get; } =
            ServiceDescriptor.Singleton<IHostedService, OutboxDispatcherHostedService>();
    }

    /// <summary>Chooses the bus and dispatcher once for this collection and binds eventing options.</summary>
    public static IServiceCollection AddEventingCore(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        if (services.Any(static entry => entry.ServiceType == typeof(StartupPlan)))
        {
            return services;
        }

        var section = configuration.GetSection(nameof(EventingOptions));
        var plan = new StartupPlan(
            string.Equals(section[nameof(EventingOptions.Provider)], "RabbitMQ", StringComparison.OrdinalIgnoreCase),
            section.GetValue(nameof(EventingOptions.UseHostedServiceDispatcher), true));

        services.AddOptions<EventingOptions>().Bind(section);
        var broker = services.AddOptions<RabbitMqOptions>().Bind(section.GetSection("RabbitMQ"));
        if (plan.UseRabbitMq)
        {
            broker.Validate(static options => options.IsConfigured(), RabbitMqOptions.ConfigurationError)
                .ValidateOnStart();
        }

        ApplyDefaults(services, plan);
        services.AddSingleton(plan);
        return services;
    }

    private static void ApplyDefaults(IServiceCollection services, StartupPlan plan)
    {
        services.TryAdd(plan.UseRabbitMq ? Defaults.BrokerBus : Defaults.LocalBus);
        services.TryAdd(Defaults.Infrastructure);

        // Even a keyed context means the host owns the database setup.
        if (!services.Any(static entry => entry.ServiceType == typeof(EventingDbContext)))
        {
            services.AddGhaylDbContext<EventingDbContext>();
        }

        services.TryAddEnumerable(Defaults.Initializer);
        services.TryAdd(Defaults.MessageProcessing);
        if (plan.RunDispatcher)
        {
            services.TryAddEnumerable(Defaults.Worker);
        }
    }

    /// <summary>Adds scoped handlers from the supplied assemblies in discovery order.</summary>
    public static IServiceCollection AddIntegrationEventHandlers(
        this IServiceCollection services,
        params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (assemblies is null || assemblies.Length == 0)
        {
            return services;
        }

        var seen = new HashSet<Assembly>();
        foreach (var assembly in assemblies)
        {
            if (!seen.Add(assembly))
            {
                continue;
            }

            foreach (var candidate in assembly.DefinedTypes)
            {
                if (candidate.IsClass && !candidate.IsAbstract && !candidate.ContainsGenericParameters)
                {
                    AddHandlerContracts(services, candidate.AsType());
                }
            }
        }

        // Defer the catalog snapshot until all modules have had a chance to register.
        services.TryAddSingleton<HandlerCatalog>(_ => new HandlerCatalog(services));
        return services;
    }

    private static void AddHandlerContracts(IServiceCollection services, Type implementation)
    {
        var matched = false;
        foreach (var contract in implementation.GetInterfaces())
        {
            if (!HandlerCatalog.IsContract(contract))
            {
                continue;
            }

            services.TryAddEnumerable(ServiceDescriptor.Scoped(contract, implementation));
            matched = true;
        }

        if (matched)
        {
            services.TryAddScoped(implementation);
        }
    }
}
