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

        return services
            .AddRequestAuditing()
            .AddAuditWriters()
            .AddHostedDelivery();
    }

    /// <summary>Adds the audit middleware at the current pipeline position.</summary>
    public static IApplicationBuilder UseAuditHttp(this IApplicationBuilder app) =>
        app.UseMiddleware<AuditHttpMiddleware>();

    private static IServiceCollection AddRequestAuditing(this IServiceCollection services) =>
        services.AddScoped<IAuditScope, HttpAuditScope>()
            .AddScoped<IAuditClient, DefaultAuditClient>()
            .AddScoped<ISecurityAudit, SecurityAudit>();

    // Both writers use the same serializer. The SQL writer opens its own scopes.
    private static IServiceCollection AddAuditWriters(this IServiceCollection services) =>
        services.AddSingleton<IAuditSerializer, SystemTextJsonAuditSerializer>()
            .AddSingleton<IAuditSink, SqlAuditSink>()
            .AddSingleton<IAuditDlqSink, FileAuditDlqSink>();

    // The worker depends on the concrete queue owner. Producers use its interface.
    private static IServiceCollection AddHostedDelivery(this IServiceCollection services) =>
        services.AddSingleton<ChannelAuditPublisher>()
            .AddSingleton<IAuditPublisher>(static provider => provider.GetRequiredService<ChannelAuditPublisher>())
            .AddHostedService<AuditBackgroundWorker>();
}
