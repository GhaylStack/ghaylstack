#nullable enable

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
            services.TryAddSingleton<IEventBus, RabbitMqEventBus>();
        }
        else
        {
            services.TryAddSingleton<IEventBus, InMemoryEventBus>();
        }

        services.TryAddSingleton<IEventSerializer, JsonEventSerializer>();
        services.TryAddSingleton<IEventTenantScope, NullEventTenantScope>();
        services.TryAddSingleton<IEventingDrainTargetProvider, SingleDatabaseDrainTargetProvider>();
        services.TryAddSingleton<IEventingDrainScope, NullEventingDrainScope>();
        services.TryAddSingleton(TimeProvider.System);

        AddStorage(services);
        services.TryAddScoped<OutboxDispatcher>();
        if (plan.RunDispatcher)
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, OutboxDispatcherHostedService>());
        }

        services.AddSingleton(plan);
        return services;
    }

    private static void AddStorage(IServiceCollection services)
    {
        services.TryAddScoped<AmbientDbTransactionRegistry>();
        // Even a keyed context means the host owns the database setup.
        if (!services.Any(static entry => entry.ServiceType == typeof(EventingDbContext)))
        {
            services.AddGhaylDbContext<EventingDbContext>();
        }

        services.TryAddEnumerable(ServiceDescriptor.Scoped<IDbInitializer, EventingDbInitializer>());
        services.TryAddScoped<IInboxStore, EfCoreInboxStore>();
        services.TryAddScoped<IOutboxStore, EfCoreOutboxStore>();
        services.TryAddScoped<IOutboxWriter>(static scope => scope.GetRequiredService<IOutboxStore>());
    }

    /// <summary>Adds scoped handlers from the supplied assemblies in discovery order.</summary>
    public static IServiceCollection AddIntegrationEventHandlers(
        this IServiceCollection services,
        params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (assemblies is not { Length: > 0 })
        {
            return services;
        }

        foreach (var assembly in assemblies)
        {
            ArgumentNullException.ThrowIfNull(assembly, nameof(assemblies));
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
