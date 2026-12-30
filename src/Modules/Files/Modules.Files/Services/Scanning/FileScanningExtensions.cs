using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Domain;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace GhaylStack.Modules.Files.Services.Scanning;

public static class FileScanningExtensions
{
    /// <summary>Configure the upload scanner and its readiness checks.</summary>
    public static IServiceCollection AddFileScanning(
        this IServiceCollection services, IConfiguration configuration, IHostEnvironment? environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        var section = configuration.GetSection("Files:Scanner");
        var allowNoOp = !section.Exists() &&
            (environment?.IsDevelopment() == true || environment?.IsEnvironment("Testing") == true);

        if (HasCustomScanner(services, allowNoOp)) return services;
        if (allowNoOp && environment is not null)
        {
            return services.AddSingleton<IFileScanner>(new NoOpFileScanner(environment, section));
        }

        // Bind once. A partial or malformed configuration never selects a bypass.
        var endpoint = ClamAvConnectionSettings.Parse(section);
        if (endpoint is null)
        {
            services.AddSingleton<IFileScanner>(UnavailableScanner.Instance);
        }
        else
        {
            services.AddScoped<IFileScanner>(provider =>
                provider.GetService<IStorageService>() is { } storage &&
                provider.GetService<IMultiTenantContextAccessor<AppTenantInfo>>() is { } tenants
                    ? new ClamAvFileScanner(endpoint, storage, tenants)
                    : UnavailableScanner.Instance);
        }

        services.AddHealthChecks().Add(new HealthCheckRegistration(
            "files-scanner",
            provider => new ClamAvHealthCheck(endpoint, provider.GetService<IServiceProviderIsService>()),
            HealthStatus.Unhealthy, ["ready"]));
        return services;
    }

    private static bool HasCustomScanner(IServiceCollection services, bool allowNoOp)
    {
        var found = false;
        for (var i = services.Count - 1; i >= 0; i--)
        {
            var descriptor = services[i];
            if (descriptor.IsKeyedService || descriptor.ServiceType != typeof(IFileScanner)) continue;
            if (!allowNoOp)
            {
                if (descriptor.ImplementationType == typeof(NoOpFileScanner) ||
                    descriptor.ImplementationInstance is NoOpFileScanner)
                {
                    services.RemoveAt(i);
                    continue;
                }

                if (descriptor.ImplementationFactory is { } factory)
                {
                    services[i] = ServiceDescriptor.Describe(typeof(IFileScanner), provider =>
                    {
                        var scanner = factory(provider);
                        return scanner is IFileScanner and not NoOpFileScanner ? scanner : UnavailableScanner.Instance;
                    }, descriptor.Lifetime);
                }
            }

            found = true;
        }

        return found;
    }

    private sealed class UnavailableScanner : IFileScanner
    {
        public static readonly UnavailableScanner Instance = new();

        public ValueTask<ScanStatus> ScanAsync(string storageKey, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(ScanStatus.ScanFailed);
        }
    }
}
