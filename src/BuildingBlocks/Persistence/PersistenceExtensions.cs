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

public static class PersistenceExtensions
{
    public static IServiceCollection AddGhaylDatabaseOptions(
        this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<DatabaseOptions>()
            .Bind(configuration.GetSection(nameof(DatabaseOptions)))
            .ValidateDataAnnotations()
            .Validate(options => !string.IsNullOrWhiteSpace(options.Provider), "Database provider is required.")
            .ValidateOnStart();

        services.AddHostedService<DatabaseOptionsStartupLogger>();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped<IScopedDbConnectionProvider, ScopedDbConnectionProvider>();
        services.TryAddScoped<AmbientDbTransactionRegistry>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ISaveChangesInterceptor, AuditableEntitySaveChangesInterceptor>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ISaveChangesInterceptor, DomainEventsInterceptor>());
        return services;
    }

    public static IServiceCollection AddGhaylDbContext<TContext>(this IServiceCollection services)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.AddDbContext<TContext>((scope, builder) =>
        {
            var settings = scope.GetRequiredService<IOptions<DatabaseOptions>>().Value;
            var environment = scope.GetRequiredService<IHostEnvironment>();
            var connection = scope.GetRequiredService<IScopedDbConnectionProvider>()
                .GetConnection(settings.Provider, settings.ConnectionString);

            builder.ConfigureGhaylDatabase(
                settings.Provider, connection, settings.MigrationsAssembly, environment.IsDevelopment());
            var interceptors = scope.GetServices<ISaveChangesInterceptor>()
                .Concat<IInterceptor>(scope.GetServices<IDbTransactionInterceptor>())
                .Append(scope.GetRequiredService<AmbientDbTransactionRegistry>())
                .Distinct<IInterceptor>(ReferenceEqualityComparer.Instance);
            builder.AddInterceptors(interceptors);
        });
    }

    public static IServiceCollection AddHeroDatabaseOptions(this IServiceCollection services, IConfiguration configuration)
        => services.AddGhaylDatabaseOptions(configuration);

    public static IServiceCollection AddHeroDbContext<TContext>(this IServiceCollection services) where TContext : DbContext
        => services.AddGhaylDbContext<TContext>();
}
