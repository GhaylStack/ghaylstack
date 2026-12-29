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
        var section = builder.Configuration.GetSection("Auditing");
        services.AddAuditingCore(builder.Configuration, options => section.Bind(options));
        services.AddSingleton(section.GetSection("Retention").Get<AuditRetentionOptions>() ?? new AuditRetentionOptions());
        services.AddTransient<AuditRetentionJob>();
        services.AddScoped<IDbInitializer, AuditDbInitializer>();
        services.AddScoped<IAuditMaskingService, JsonMaskingService>();
        services.AddScoped<ISaveChangesInterceptor, AuditingSaveChangesInterceptor>();
        services.AddHostedService<AuditingConfigurator>();
        services.AddValidatorsFromAssemblyContaining<AuditingModule>();
        services.AddHealthChecks().AddDbContextCheck<AuditDbContext>(
            "db:auditing", failureStatus: HealthStatus.Unhealthy);
    }

    public void ConfigureMiddleware(IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.UseAuditHttp();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var versions = endpoints.NewApiVersionSet().HasApiVersion(new ApiVersion(1, 0))
            .ReportApiVersions().Build();
        var group = endpoints.MapGroup("api/v{version:apiVersion}/audits")
            .WithTags("Audits")
            .WithApiVersionSet(versions)
            .MapToApiVersion(new ApiVersion(1, 0));

        group.MapGetAuditsEndpoint();
        group.MapGetAuditsByCorrelationEndpoint();
        group.MapGetAuditsByTraceEndpoint();
        group.MapGetExceptionAuditsEndpoint();
        group.MapGetSecurityAuditsEndpoint();
        group.MapGetAuditSummaryEndpoint();
        group.MapGetAuditByIdEndpoint();

        var services = endpoints.ServiceProvider;
        if (services.GetService<IRecurringJobManager>() is { } jobs
            && services.GetService<AuditRetentionOptions>() is { } retention)
        {
            jobs.AddOrUpdate<AuditRetentionJob>(
                "auditing-retention",
                job => job.RunAsync(CancellationToken.None),
                retention.Cron,
                new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });
        }
    }
}
