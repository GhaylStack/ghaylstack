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

namespace GhaylStack.Framework.Eventing;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddEventingCore(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (services.Any(descriptor => descriptor.ServiceType == typeof(Registration)))
        {
            return services;
        }

        var section = configuration.GetSection(nameof(EventingOptions));
        services.AddOptions<EventingOptions>().Bind(section);
        var rabbit = services.AddOptions<RabbitMqOptions>().Bind(section.GetSection("RabbitMQ"));
        if (string.Equals(section[nameof(EventingOptions.Provider)], "RabbitMQ", StringComparison.OrdinalIgnoreCase))
        {
            rabbit.Validate(settings => settings.IsConfigured(), RabbitMqOptions.ConfigurationError).ValidateOnStart();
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
        services.TryAddScoped<AmbientDbTransactionRegistry>();
        if (services.All(descriptor => descriptor.ServiceType != typeof(EventingDbContext)))
        {
            services.AddGhaylDbContext<EventingDbContext>();
        }

        services.TryAddEnumerable(ServiceDescriptor.Scoped<IDbInitializer, EventingDbInitializer>());
        services.TryAddScoped<IOutboxStore, EfCoreOutboxStore>();
        services.TryAddScoped<IOutboxWriter>(provider => provider.GetRequiredService<IOutboxStore>());
        services.TryAddScoped<IInboxStore, EfCoreInboxStore>();
        services.TryAddScoped<OutboxDispatcher>();
        if (section.GetValue(nameof(EventingOptions.UseHostedServiceDispatcher), true))
        {
            services.AddHostedService<OutboxDispatcherHostedService>();
        }

        services.AddSingleton(Registration.Instance);
        return services;
    }

    public static IServiceCollection AddIntegrationEventHandlers(this IServiceCollection services, params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (assemblies is null or { Length: 0 })
        {
            return services;
        }

        foreach (var type in assemblies.Distinct().SelectMany(assembly => assembly.DefinedTypes)
            .Where(type => type.IsClass && !type.IsAbstract && !type.ContainsGenericParameters))
        {
            foreach (var contract in type.ImplementedInterfaces.Where(HandlerCatalog.IsContract))
            {
                services.TryAddEnumerable(ServiceDescriptor.Scoped(contract, type));
                services.TryAddScoped(type);
            }
        }

        services.TryAddSingleton(_ => new HandlerCatalog(services));
        return services;
    }

    private sealed class Registration
    {
        internal static readonly Registration Instance = new();
    }
}
