using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Storage.Local;
using GhaylStack.Framework.Storage.S3;
using GhaylStack.Framework.Storage.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GhaylStack.Framework.Storage;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1724",
    Justification = "Keep the public storage registration type for existing callers.")]
public static partial class Extensions
{
    public static IServiceCollection AddGhaylLocalFileStorage(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        RegisterLocal(services);
        return services.AddScoped<IStorageService>(provider => provider.GetRequiredService<LocalStorageService>());
    }

    public static IServiceCollection AddGhaylStorage(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        var meter = configuration.GetValue<bool>("QuotaOptions:Enabled");
        if (string.Equals(configuration["Storage:Provider"], "s3", StringComparison.OrdinalIgnoreCase))
        {
            RegisterS3(services, configuration);
            return meter
                ? AddMetered<S3StorageService>(services)
                : services.AddTransient<IStorageService>(provider => provider.GetRequiredService<S3StorageService>());
        }

        RegisterLocal(services, configuration);
        return meter
            ? AddMetered<LocalStorageService>(services)
            : services.AddScoped<IStorageService>(provider => provider.GetRequiredService<LocalStorageService>());
    }

    private static IServiceCollection AddMetered<T>(IServiceCollection services)
        where T : class, IStorageService
    {
        return services.AddScoped<IStorageService>(CreateMeteredStorage);

        static IStorageService CreateMeteredStorage(IServiceProvider scope)
        {
            return new QuotaMeteredStorageService(
                inner: scope.GetRequiredService<T>(),
                quotas: scope.GetRequiredService<IQuotaService>(),
                tenantAccessor: scope.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>(),
                logger: scope.GetRequiredService<ILogger<QuotaMeteredStorageService>>());
        }
    }

    private static void RegisterLocal(IServiceCollection services, IConfiguration? configuration = null)
    {
        services.TryAddSingleton(provider => new TenantAccessWindow(
            (configuration ?? provider.GetService<IConfiguration>())?.GetValue<int?>("Billing:GracePeriodDays") ?? 7));
        services.AddOptions<LocalUploadSettings>()
            .Configure<IServiceProvider>((options, provider) =>
                options.Configure(configuration ?? provider.GetService<IConfiguration>(), provider))
            .Validate(options => options.Valid, "Local HTTP uploads require Development and a trusted delivery origin.")
            .ValidateOnStart();
        services.TryAddSingleton(provider => new LocalUploadEndpoint(
            provider.GetRequiredService<IOptions<LocalUploadSettings>>()));
        services.AddScoped(provider => new LocalStorageService(provider.GetRequiredService<IWebHostEnvironment>())
        {
            Window = provider.GetRequiredService<TenantAccessWindow>(),
            Uploads = provider.GetRequiredService<LocalUploadEndpoint>(),
            TenantContext = provider.GetService<IMultiTenantContextAccessor<AppTenantInfo>>()
        });
        services.AddOptions<LocalRetirementOptions>()
            .Configure<IServiceProvider>((options, provider) =>
            {
                var settings = configuration ?? provider.GetService<IConfiguration>();
                settings?.GetSection("Storage:Local:Retirement").Bind(options);
            });
        services.TryAddScoped<LocalUploadSnapshotStore>();
        services.TryAddScoped<IUploadSnapshotStore>(provider => provider.GetRequiredService<LocalUploadSnapshotStore>());
        services.TryAddScoped<IUploadRetirementStore>(provider => provider.GetRequiredService<LocalUploadSnapshotStore>());
    }

    private static void RegisterS3(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<S3StorageOptions>()
            .Bind(configuration.GetSection("Storage:S3"))
            .Validate(o => S3StorageOptions.ValidPrefix(o.Prefix), "Storage:S3:Prefix is invalid.")
            .Validate(o => S3StorageOptions.ValidOrigin(o.PresignServiceUrl), "Storage:S3:PresignServiceUrl is invalid.")
            .Validate(o => S3StorageOptions.ValidOrigin(o.ServiceUrl), "Storage:S3:ServiceUrl is invalid.")
            .Validate(o => S3StorageOptions.ValidBase(o.PublicBaseUrl), "Storage:S3:PublicBaseUrl is invalid.")
            .ValidateOnStart();

        services.AddScoped<S3UploadSnapshotStore>();
        services.AddScoped<IUploadSnapshotStore>(provider => provider.GetRequiredService<S3UploadSnapshotStore>());
        services.AddScoped<IUploadRetirementStore>(provider => provider.GetRequiredService<S3UploadSnapshotStore>());
        services.AddSingleton<IAmazonS3>(provider => CreateClient(provider, presign: false));
        services.AddKeyedSingleton<IAmazonS3>(S3StorageService.PresignClientKey,
            (provider, _) => CreateClient(provider, presign: true));
        services.AddTransient(provider => new S3StorageService(
            provider.GetRequiredService<IAmazonS3>(),
            provider.GetRequiredKeyedService<IAmazonS3>(S3StorageService.PresignClientKey),
            provider.GetRequiredService<IOptions<S3StorageOptions>>(),
            provider.GetRequiredService<ILogger<S3StorageService>>())
        {
            TenantContext = provider.GetService<IMultiTenantContextAccessor<AppTenantInfo>>()
        });
    }

    private static AmazonS3Client CreateClient(IServiceProvider provider, bool presign)
    {
        var settings = provider.GetRequiredService<IOptions<S3StorageOptions>>().Value;
        // Reject invalid bucket or region before constructing a client or asking the SDK for credentials.
        _ = new S3ObjectKeys(settings);
        var endpoint = presign ? settings.PresignEndpoint : settings.ServiceUrl?.Trim();
        var region = settings.Region?.Trim();
        var config = new AmazonS3Config { ForcePathStyle = settings.ForcePathStyle };
        if (!string.IsNullOrWhiteSpace(endpoint))
        {
            config.ServiceURL = endpoint;
            config.UseHttp = endpoint.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
            config.AuthenticationRegion = string.IsNullOrEmpty(region) ? "us-east-1" : region;
        }
        else if (!string.IsNullOrEmpty(region))
        {
            config.RegionEndpoint = RegionEndpoint.GetBySystemName(region);
        }

        return !string.IsNullOrWhiteSpace(settings.AccessKey) && !string.IsNullOrWhiteSpace(settings.SecretKey)
            ? new AmazonS3Client(new BasicAWSCredentials(settings.AccessKey, settings.SecretKey), config)
            : new AmazonS3Client(config);
    }
}
