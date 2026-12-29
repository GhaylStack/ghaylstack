using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Files.Services.Delivery;

/// <summary>Register in every host serving managed objects, including local development.</summary>
public static class ManagedFileDeliveryExtensions
{
    public static IServiceCollection AddManagedFileDelivery(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddOptions<ManagedFileDeliveryOptions>()
            .Bind(configuration.GetSection("Files:PublicDelivery"))
            .Validate(options => ManagedFilePath.ValidPrefix(options.PathPrefix),
                "Files:PublicDelivery:PathPrefix must contain only safe, non-reserved path segments.")
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped(provider => new ManagedFileReader(
            provider.GetRequiredService<FilesDbContext>(),
            provider.GetRequiredService<IStorageService>(),
            provider.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetService<FileAccessPolicyRegistry>()));
        return services;
    }

    /// <summary>Install before local grants, output caching, and every static file handler.</summary>
    public static IApplicationBuilder UseManagedFileDelivery(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var root = app.ApplicationServices;
        return app.Use(next => new ManagedFileDeliveryMiddleware(
            next,
            root.GetRequiredService<IServiceScopeFactory>(),
            root.GetRequiredService<IOptions<ManagedFileDeliveryOptions>>(),
            root.GetRequiredService<TimeProvider>(),
            root.GetRequiredService<ILogger<ManagedFileDeliveryMiddleware>>()).InvokeAsync);
    }
}

public sealed class ManagedFileDeliveryOptions
{
    // The alias belongs to the deployment. Never derive it from the incoming Host or forwarding headers.
    public string? PathPrefix { get; set; }
}
