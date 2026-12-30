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
using GhaylStack.Modules.Multitenancy.Features.v1.AdjustTenantValidity;
using GhaylStack.Modules.Multitenancy.Features.v1.ChangeTenantActivation;
using GhaylStack.Modules.Multitenancy.Features.v1.CreateTenant;
using GhaylStack.Modules.Multitenancy.Features.v1.GetMyTenantStatus;
using GhaylStack.Modules.Multitenancy.Features.v1.GetTenantMigrations;
using GhaylStack.Modules.Multitenancy.Features.v1.GetTenants;
using GhaylStack.Modules.Multitenancy.Features.v1.GetTenantStatus;
using GhaylStack.Modules.Multitenancy.Features.v1.GetTenantTheme;
using GhaylStack.Modules.Multitenancy.Features.v1.RenewTenant;
using GhaylStack.Modules.Multitenancy.Features.v1.ResetTenantTheme;
using GhaylStack.Modules.Multitenancy.Features.v1.TenantProvisioning.GetTenantProvisioningStatus;
using GhaylStack.Modules.Multitenancy.Features.v1.TenantProvisioning.RetryTenantProvisioning;
using GhaylStack.Modules.Multitenancy.Features.v1.UpdateTenantTheme;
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
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<ChangeTenantActivationCommand>,
            ChangeTenantActivationCommandValidator>());

        AddTenantCatalog(services);
        UseTenantEventScopes(services);

        services.AddScoped<ITenantService, TenantService>();
        services.AddScoped<TenantThemeService>();
        services.AddScoped<ITenantThemeService>(static scope => scope.GetRequiredService<TenantThemeService>());
        services.AddScoped<ITenantReportBrand>(static scope => scope.GetRequiredService<TenantThemeService>());

        services.AddSingleton<ITenantInitialPasswordBuffer>(static _ => new TenantInitialPasswordBuffer());
        services.AddScoped<ITenantProvisioningService, TenantProvisioningService>();
        services.AddTransient<TenantProvisioningJob>();
        services.AddTransient<TenantExpiryScanJob>();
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
        var tenants = endpoints.MapGroup("api/v{version:apiVersion}/tenants")
            .WithTags("Tenants")
            .WithApiVersionSet(versions)
            .MapToApiVersion(version);

        GetTenantsEndpoint.Map(tenants);
        CreateTenantEndpoint.Map(tenants);
        ChangeTenantActivationEndpoint.Map(tenants);
        GetTenantStatusEndpoint.Map(tenants);
        GetMyTenantStatusEndpoint.Map(tenants);
        RenewTenantEndpoint.Map(tenants);
        AdjustTenantValidityEndpoint.Map(tenants);
        GetTenantProvisioningStatusEndpoint.Map(tenants);
        RetryTenantProvisioningEndpoint.Map(tenants);
        TenantMigrationsEndpoint.Map(tenants);
        GetTenantThemeEndpoint.Map(tenants);
        UpdateTenantThemeEndpoint.Map(tenants);
        ResetTenantThemeEndpoint.Map(tenants);

        endpoints.ServiceProvider.GetService<IRecurringJobManager>()?.AddOrUpdate<TenantExpiryScanJob>(
            "tenant-expiry-scan",
            job => job.RunAsync(CancellationToken.None),
            "0 2 * * *",
            new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });
    }

    private static void AddTenantCatalog(IServiceCollection services)
    {
        services.AddGhaylDbContext<TenantDbContext>();
        services.AddTransient<IConnectionStringValidator, ConnectionStringValidator>();

        // Resolution searches in order. Single-store consumers must receive the durable catalog.
        services.AddMultiTenant<AppTenantInfo>(static options =>
                options.Events.OnStoreResolveCompleted = TenantRequestBinding.PopulateCacheAsync)
            .WithHttpContextStrategy(TenantRequestIdentity.SelectAsync)
            .WithDistributedCacheStore(TimeSpan.FromMinutes(60))
            .WithEFCoreStore<TenantDbContext, AppTenantInfo>();

        services.AddHealthChecks()
            .AddDbContextCheck<TenantDbContext>("db:multitenancy", HealthStatus.Unhealthy)
            .AddCheck<TenantMigrationsHealthCheck>("db:tenants-migrations", HealthStatus.Unhealthy);
    }

    private static void UseTenantEventScopes(IServiceCollection services)
    {
        services.RemoveAll<IEventTenantScope>().AddSingleton<IEventTenantScope, FinbuckleEventTenantScope>();
        services.RemoveAll<IEventingDrainScope>().AddSingleton<IEventingDrainScope, FinbuckleEventingDrainScope>();
        services.RemoveAll<IEventingDrainTargetProvider>()
            .AddScoped<IEventingDrainTargetProvider, TenantStoreDrainTargetProvider>();
    }
}
