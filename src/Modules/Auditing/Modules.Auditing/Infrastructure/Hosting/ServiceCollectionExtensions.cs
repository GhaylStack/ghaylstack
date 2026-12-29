using GhaylStack.Framework.Persistence;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Auditing.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GhaylStack.Modules.Auditing;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddAuditingCore(
        this IServiceCollection services, IConfiguration config, Action<AuditHttpOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        var http = new AuditHttpOptions();
        configure?.Invoke(http);
        services.AddSingleton(http);

        services.AddGhaylDbContext<AuditDbContext>();
        services.AddHttpContextAccessor();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IAuditClient, DefaultAuditClient>();
        services.AddScoped<ISecurityAudit, SecurityAudit>();
        services.AddScoped<IAuditScope, HttpAuditScope>();
        services.AddSingleton<IAuditSerializer, SystemTextJsonAuditSerializer>();
        services.AddSingleton<IAuditSink, SqlAuditSink>();
        services.AddSingleton<IAuditDlqSink, FileAuditDlqSink>();
        services.AddSingleton<ChannelAuditPublisher>();
        services.AddSingleton<IAuditPublisher>(provider => provider.GetRequiredService<ChannelAuditPublisher>());
        services.AddHostedService<AuditBackgroundWorker>();
        return services;
    }

    public static IApplicationBuilder UseAuditHttp(this IApplicationBuilder app) =>
        app.UseMiddleware<AuditHttpMiddleware>();
}
