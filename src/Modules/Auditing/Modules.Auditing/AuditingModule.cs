using Asp.Versioning;
using FluentValidation;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Web.Modules;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Auditing.Contracts.Authorization;
using GhaylStack.Modules.Auditing.Features.v1.GetAuditById;
using GhaylStack.Modules.Auditing.Features.v1.GetAudits;
using GhaylStack.Modules.Auditing.Features.v1.GetAuditsByCorrelation;
using GhaylStack.Modules.Auditing.Features.v1.GetAuditsByTrace;
using GhaylStack.Modules.Auditing.Features.v1.GetAuditSummary;
using GhaylStack.Modules.Auditing.Features.v1.GetExceptionAudits;
using GhaylStack.Modules.Auditing.Features.v1.GetSecurityAudits;
using GhaylStack.Modules.Auditing.Persistence;
using Hangfire;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace GhaylStack.Modules.Auditing;

public class AuditingModule : IModule
{
    public void ConfigureServices(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        PermissionConstants.Register(AuditingPermissions.All);

        var services = builder.Services;
        var auditing = builder.Configuration.GetSection("Auditing");
        services.AddAuditingCore(builder.Configuration, options => auditing.Bind(options));
        services.AddScoped<IDbInitializer, AuditDbInitializer>();
        services.AddScoped<IAuditMaskingService, JsonMaskingService>();
        services.AddScoped<ISaveChangesInterceptor, AuditingSaveChangesInterceptor>();
        services.AddValidatorsFromAssemblyContaining<AuditingModule>();
        services.AddHostedService<AuditingConfigurator>();
        services.AddHealthChecks().AddDbContextCheck<AuditDbContext>("db:auditing", HealthStatus.Unhealthy);

        var retention = auditing.GetSection("Retention").Get<AuditRetentionOptions>();
        services.AddSingleton(retention ?? new AuditRetentionOptions());
        services.AddTransient<AuditRetentionJob>();
    }

    public void ConfigureMiddleware(IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseAuditHttp();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var version = new ApiVersion(1, 0);
        var versions = endpoints.NewApiVersionSet().HasApiVersion(version).ReportApiVersions().Build();
        var audits = endpoints.MapGroup("api/v{version:apiVersion}/audits")
            .WithTags("Audits")
            .WithApiVersionSet(versions)
            .MapToApiVersion(version);

        audits.MapGetAuditsEndpoint();
        audits.MapGetAuditsByCorrelationEndpoint();
        audits.MapGetAuditsByTraceEndpoint();
        audits.MapGetExceptionAuditsEndpoint();
        audits.MapGetSecurityAuditsEndpoint();
        audits.MapGetAuditSummaryEndpoint();
        audits.MapGetAuditByIdEndpoint();

        RegisterRetention(endpoints.ServiceProvider);
    }

    private static void RegisterRetention(IServiceProvider services)
    {
        // The job checks Enabled on execution, so switching retention off keeps the schedule intact.
        if (services.GetService<IRecurringJobManager>() is { } scheduler &&
            services.GetService<AuditRetentionOptions>() is { } retention)
        {
            scheduler.AddOrUpdate<AuditRetentionJob>(
                "auditing-retention",
                job => job.RunAsync(CancellationToken.None),
                retention.Cron,
                new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });
        }
    }
}
