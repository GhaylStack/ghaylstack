using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Files.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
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
            .Configure(options =>
            {
                if (string.IsNullOrEmpty(options.Origin))
                {
                    options.Origin = configuration["OriginOptions:OriginUrl"];
                }
            })
            .Validate(options => !string.Equals(configuration["Storage:Provider"], "s3", StringComparison.OrdinalIgnoreCase)
                || !string.IsNullOrWhiteSpace(options.Origin),
                "Set Files:PublicDelivery:Origin or OriginOptions:OriginUrl to the trusted API origin for S3 downloads.")
            .Validate(options => ManagedFilePath.ValidPrefix(options.PathPrefix),
                "Files:PublicDelivery:PathPrefix must contain only safe, non-reserved path segments.")
            .Validate<IServiceProvider>((options, provider) => FileGrantCodec.ValidOrigin(options.Origin,
                provider.GetService<IHostEnvironment>()?.IsDevelopment() == true),
                "Files:PublicDelivery:Origin must be an HTTPS origin or a loopback development address.")
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(new TenantAccessWindow(0));
        services.TryAddSingleton(provider => new FileGrantCodec(provider.GetService<IDataProtectionProvider>(),
            provider.GetRequiredService<IOptions<ManagedFileDeliveryOptions>>().Value,
            provider.GetRequiredService<TimeProvider>()));
        services.TryAddScoped(provider => new FileDownloadGrants(provider.GetRequiredService<FileGrantCodec>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>(),
            provider.GetServices<IFileGrantIdentity>().SingleOrDefault(),
            provider.GetRequiredService<TenantAccessWindow>()));
        services.TryAddScoped(provider => new ManagedFileReader(
            provider.GetRequiredService<FilesDbContext>(),
            provider.GetRequiredService<IStorageService>(),
            provider.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<TenantAccessWindow>(),
            provider.GetService<FileAccessPolicyRegistry>()));
        return services;
    }

    /// <summary>Allow public image delivery only for uploads issued for this registered model.</summary>
    public static IServiceCollection AddPublicBrandImage<T>(this IServiceCollection services) where T : class
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPublicBrandFolder>(new PublicBrandFolder<T>()));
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
            root.GetRequiredService<TenantAccessWindow>(),
            root.GetRequiredService<FileGrantCodec>(),
            new PublicBrandImages(root.GetServices<IPublicBrandFolder>()),
            root.GetRequiredService<ILogger<ManagedFileDeliveryMiddleware>>()).InvokeAsync);
    }
}

public sealed class ManagedFileDeliveryOptions
{
    // The alias belongs to the deployment. Never derive it from the incoming Host or forwarding headers.
    public string? PathPrefix { get; set; }

    // Native clients may require an absolute first-party URL. Otherwise prefer a rooted relative link.
    public string? Origin { get; set; }
}
