using System;
using System.Collections.Generic;
using GhaylStack.Framework.Persistence.Inteceptors;
using GhaylStack.Framework.Shared.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace GhaylStack.Framework.Persistence;

/// <summary>Registers the database configuration and its scoped EF Core consumers.</summary>
public static partial class PersistenceExtensions
{
    /// <summary>Binds startup settings and supplies the default persistence services.</summary>
    public static IServiceCollection AddGhaylDatabaseOptions(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var options = services.AddOptions<DatabaseOptions>();
        var section = configuration.GetSection(nameof(DatabaseOptions));
        options.Bind(section);
        options.ValidateDataAnnotations();
        options.Validate(HasProviderName, "Database provider is required.");
        options.ValidateOnStart();

        services.AddHostedService<DatabaseOptionsStartupLogger>();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped<IScopedDbConnectionProvider, ScopedDbConnectionProvider>();
        services.TryAddScoped<AmbientDbTransactionRegistry>();
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<ISaveChangesInterceptor, AuditableEntitySaveChangesInterceptor>());
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<ISaveChangesInterceptor, DomainEventsInterceptor>());

        return services;
    }

    /// <summary>Registers a scoped context that borrows a connection from its application scope.</summary>
    public static IServiceCollection AddGhaylDbContext<TContext>(this IServiceCollection services)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(services);

        return services.AddDbContext<TContext>(ConfigureScopedContext);
    }

    // The connection owner checks driver support when a consumer requests a connection.
    private static bool HasProviderName(DatabaseOptions settings) =>
        !string.IsNullOrWhiteSpace(settings.Provider);

    private static void ConfigureScopedContext(IServiceProvider scope, DbContextOptionsBuilder builder)
    {
        var settings = scope.GetRequiredService<IOptions<DatabaseOptions>>().Value;
        var environment = scope.GetRequiredService<IHostEnvironment>();
        var owner = scope.GetRequiredService<IScopedDbConnectionProvider>();
        var connection = owner.GetConnection(settings.Provider, settings.ConnectionString);

        builder.ConfigureGhaylDatabase(
            settings.Provider, connection, settings.MigrationsAssembly, environment.IsDevelopment());

        // Activate interceptors only after the provider has accepted the connection.
        builder.AddInterceptors(ResolveScopedInterceptors(scope));
    }

    private static List<IInterceptor> ResolveScopedInterceptors(IServiceProvider scope)
    {
        var ordered = new List<IInterceptor>();
        var seen = new HashSet<IInterceptor>(ReferenceEqualityComparer.Instance);

        void Include(IInterceptor interceptor)
        {
            if (seen.Add(interceptor))
            {
                ordered.Add(interceptor);
            }
        }

        foreach (var save in scope.GetServices<ISaveChangesInterceptor>())
        {
            Include(save);
        }

        foreach (var transaction in scope.GetServices<IDbTransactionInterceptor>())
        {
            Include(transaction);
        }

        Include(scope.GetRequiredService<AmbientDbTransactionRegistry>());
        return ordered;
    }
}
