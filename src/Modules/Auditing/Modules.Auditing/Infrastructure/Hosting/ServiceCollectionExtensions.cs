using System;
using GhaylStack.Framework.Persistence;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Auditing.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GhaylStack.Modules.Auditing;

/// <summary>Registers the auditing runtime and the HTTP capture middleware.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Configures HTTP capture once, leaving configuration binding to the host.
    /// </summary>
    public static IServiceCollection AddAuditingCore(
        this IServiceCollection services,
        IConfiguration config,
        Action<AuditHttpOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        // Finish caller code before committing any service descriptors.
        var capture = new AuditHttpOptions();
        configure?.Invoke(capture);

        services.AddSingleton(capture);
        services.AddHttpContextAccessor();
        services.TryAddSingleton(TimeProvider.System);
        services.AddGhaylDbContext<AuditDbContext>();

        RegisterRequestServices(services);
        RegisterDelivery(services);
        return services;
    }

    /// <summary>Adds the audit middleware at the current pipeline position.</summary>
    public static IApplicationBuilder UseAuditHttp(this IApplicationBuilder app) =>
        app.UseMiddleware<AuditHttpMiddleware>();

    private static void RegisterRequestServices(IServiceCollection services)
    {
        services.AddScoped<IAuditScope, HttpAuditScope>();
        services.AddScoped<IAuditClient, DefaultAuditClient>();
        services.AddScoped<ISecurityAudit, SecurityAudit>();
    }

    private static void RegisterDelivery(IServiceCollection services)
    {
        services.AddSingleton<IAuditSerializer, SystemTextJsonAuditSerializer>();
        services.AddSingleton<IAuditSink, SqlAuditSink>();
        services.AddSingleton<IAuditDlqSink, FileAuditDlqSink>();

        // Producers and the hosted consumer must see the same pair of queues.
        services.AddSingleton<ChannelAuditPublisher>();
        services.AddSingleton<IAuditPublisher>(
            static provider => provider.GetRequiredService<ChannelAuditPublisher>());
        services.AddHostedService<AuditBackgroundWorker>();
    }
}
