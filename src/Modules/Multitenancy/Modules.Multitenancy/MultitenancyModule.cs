using Asp.Versioning;
using Finbuckle.MultiTenant.AspNetCore.Extensions;
using Finbuckle.MultiTenant.EntityFrameworkCore.Extensions;
using Finbuckle.MultiTenant.Extensions;
using FluentValidation;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Web.Modules;
using GhaylStack.Modules.Multitenancy.Contracts;
using GhaylStack.Modules.Multitenancy.Contracts.Authorization;
using GhaylStack.Modules.Multitenancy.Contracts.v1.ChangeTenantActivation;
using GhaylStack.Modules.Multitenancy.Data;
using GhaylStack.Modules.Multitenancy.Features.v1.ChangeTenantActivation;
using GhaylStack.Modules.Multitenancy.Provisioning;
using GhaylStack.Modules.Multitenancy.Services;
using Hangfire;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace GhaylStack.Modules.Multitenancy;

public sealed class MultitenancyModule : IModule
{
    public void ConfigureServices(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        PermissionConstants.Register(MultitenancyPermissions.All);
        var services = builder.Services;
        services.Configure<TenantBillingOptions>(builder.Configuration.GetSection(TenantBillingOptions.SectionName));
        services.AddGhaylDbContext<TenantDbContext>();
        // Assembly scanning covers public validators. This rule belongs to the module boundary.
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<ChangeTenantActivationCommand>,
            ChangeTenantActivationCommandValidator>());
        services.AddTransient<IConnectionStringValidator, ConnectionStringValidator>();
        services.AddScoped<ITenantService, TenantService>();
        services.AddScoped<TenantThemeService>();
        services.AddScoped<ITenantThemeService>(static p => p.GetRequiredService<TenantThemeService>());
        services.AddScoped<ITenantReportBrand>(static p => p.GetRequiredService<TenantThemeService>());
        services.AddScoped<ITenantProvisioningService, TenantProvisioningService>();
        services.AddTransient<TenantProvisioningJob>();
        services.AddTransient<TenantExpiryScanJob>();
        services.AddSingleton<ITenantInitialPasswordBuffer>(static _ => new TenantInitialPasswordBuffer());

        services.RemoveAll<IEventTenantScope>().AddSingleton<IEventTenantScope, FinbuckleEventTenantScope>();
        services.RemoveAll<IEventingDrainScope>().AddSingleton<IEventingDrainScope, FinbuckleEventingDrainScope>();
        services.RemoveAll<IEventingDrainTargetProvider>()
            .AddScoped<IEventingDrainTargetProvider, TenantStoreDrainTargetProvider>();

        services.AddHealthChecks()
            .AddDbContextCheck<TenantDbContext>("db:multitenancy", HealthStatus.Unhealthy)
            .AddCheck<TenantMigrationsHealthCheck>("db:tenants-migrations", HealthStatus.Unhealthy);

        // Keep the catalog last. Single-store injection must always resolve to
        // the durable store, whereas the resolver iterates in registration order.
        services.AddMultiTenant<AppTenantInfo>(options =>
            options.Events.OnStoreResolveCompleted = TenantRequestBinding.PopulateCacheAsync)
            .WithHttpContextStrategy(TenantRequestIdentity.SelectAsync)
            .WithDistributedCacheStore(TimeSpan.FromMinutes(60))
            .WithEFCoreStore<TenantDbContext, AppTenantInfo>();
    }

    public void ConfigureMiddleware(IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.Use(TenantRequestBinding.EnforceAsync);
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var version = new ApiVersion(1);
        var versions = endpoints.NewApiVersionSet().HasApiVersion(version).ReportApiVersions().Build();
        var group = endpoints.MapGroup("api/v{version:apiVersion}/tenants")
            .WithTags("Tenants").WithApiVersionSet(versions).MapToApiVersion(version);

        Features.v1.GetTenants.GetTenantsEndpoint.Map(group);
        Features.v1.CreateTenant.CreateTenantEndpoint.Map(group);
        Features.v1.ChangeTenantActivation.ChangeTenantActivationEndpoint.Map(group);
        Features.v1.GetTenantStatus.GetTenantStatusEndpoint.Map(group);
        Features.v1.GetMyTenantStatus.GetMyTenantStatusEndpoint.Map(group);
        Features.v1.RenewTenant.RenewTenantEndpoint.Map(group);
        Features.v1.AdjustTenantValidity.AdjustTenantValidityEndpoint.Map(group);
        Features.v1.TenantProvisioning.GetTenantProvisioningStatus.GetTenantProvisioningStatusEndpoint.Map(group);
        Features.v1.TenantProvisioning.RetryTenantProvisioning.RetryTenantProvisioningEndpoint.Map(group);
        Features.v1.GetTenantMigrations.TenantMigrationsEndpoint.Map(group);
        Features.v1.GetTenantTheme.GetTenantThemeEndpoint.Map(group);
        Features.v1.UpdateTenantTheme.UpdateTenantThemeEndpoint.Map(group);
        Features.v1.ResetTenantTheme.ResetTenantThemeEndpoint.Map(group);

        endpoints.ServiceProvider.GetService<IRecurringJobManager>()?.AddOrUpdate<TenantExpiryScanJob>(
            "tenant-expiry-scan", job => job.RunAsync(CancellationToken.None), "0 2 * * *",
            new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });
    }
}
