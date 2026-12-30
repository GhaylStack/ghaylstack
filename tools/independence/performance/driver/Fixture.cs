using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Eventing;
using GhaylStack.Framework.Eventing.Persistence;
using GhaylStack.Framework.Jobs.Services;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Web;
using GhaylStack.Framework.Web.Modules;
using GhaylStack.Modules.Auditing;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Identity;
using GhaylStack.Modules.Identity.Contracts.Authorization;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Users.GetUserPermissions;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Multitenancy;
using GhaylStack.Modules.Multitenancy.Contracts.v1.GetTenantStatus;
using GhaylStack.Modules.Multitenancy.Data;
using Hangfire;
using Hangfire.InMemory;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection.Extensions;

internal sealed record Caller(string Tenant, string Permission, AuthenticationHeaderValue Header);

internal static class Fixture
{
    private const string Origin = "https://fixture.invalid";

    public static async Task<WebApplication> StartAsync()
    {
        // No application checkout, local overrides, user secrets or operator settings.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production,
            ContentRootPath = Directory.GetCurrentDirectory()
        });
        builder.WebHost.UseTestServer();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["OpenTelemetryOptions:Enabled"] = "false",
            ["EventingOptions:UseHostedServiceDispatcher"] = "false",
            ["Storage:Provider"] = "local",
            ["DatabaseOptions:ConnectionString"] = "Host=fixture.invalid;Database=unused",
            ["FrontendOptions:DefaultOrigin"] = Origin,
            ["FrontendOptions:AllowedOrigins:0"] = Origin,
            ["HangfireOptions:UserName"] = "fixture",
            ["HangfireOptions:Password"] = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),
            ["JwtOptions:Issuer"] = Origin,
            ["JwtOptions:Audience"] = "fixture",
            ["JwtOptions:SigningKey"] = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),
            ["RateLimitingOptions:Tenant:PermitLimit"] = "1000000",
            ["RateLimitingOptions:Ip:PermitLimit"] = "1000000",
            ["RateLimitingOptions:User:PermitLimit"] = "1000000",
            ["Serilog:MinimumLevel:Default"] = "Fatal"
        });
        var services = builder.Services;
        services.AddDataProtection().UseEphemeralDataProtectionProvider();
        services.AddMediator(o =>
        {
            o.ServiceLifetime = ServiceLifetime.Scoped;
            o.Assemblies = [typeof(IdentityModule), typeof(GetCurrentUserPermissionsQuery),
                            typeof(MultitenancyModule), typeof(GetTenantStatusQuery)];
        });
        // Only the registration API differs between these two source generations.
#if FROZEN_CONTROL
        builder.AddHeroPlatform(o =>
#else
        builder.AddGhaylPlatform(o =>
#endif
        {
            o.EnableCaching = true;
            o.EnableMailing = true;
            o.EnableOpenApi = false;
            o.EnableOpenTelemetry = false;
        });
        services.AddEventingCore(builder.Configuration);
        services.AddIntegrationEventHandlers(typeof(Receipt).Assembly);
        services.AddSingleton<Receipt>();
        services.AddSingleton<IAuditClient, DefaultAuditClient>();
        services.AddTransient<IJobService, HangfireService>();
        services.AddHangfire(configuration => configuration.UseInMemoryStorage());
        builder.AddModules(typeof(IdentityModule).Assembly, typeof(MultitenancyModule).Assembly);

        // No background writes or external database access. Keep the real contexts and query filters.
        foreach (var item in services.Where(d => d.ServiceType == typeof(IHostedService)
            && d.ImplementationType?.Name is "RolePermissionSyncHostedService" or "SessionCleanupHostedService").ToArray())
            services.Remove(item);
        UseMemory<TenantDbContext>(services);
        UseMemory<IdentityDbContext>(services);
        UseMemory<EventingDbContext>(services);

        var app = builder.Build();
#if FROZEN_CONTROL
        app.UseHeroMultiTenantDatabases();
        app.UseHeroPlatform(o =>
#else
        app.UseGhaylMultiTenantDatabases();
        app.UseGhaylPlatform(o =>
#endif
        {
            o.ServeStaticFiles = false;
            o.UseOpenApi = false;
            o.MapModules = true;
        });
        await app.StartAsync();
        return app;
    }

    private static void UseMemory<T>(IServiceCollection services) where T : DbContext
    {
        services.RemoveAll<IDbContextOptionsConfiguration<T>>();
        services.AddDbContext<T>(options => options.UseInMemoryDatabase(typeof(T).Name));
    }

    public static async Task<Caller[]> SeedAsync(IServiceProvider root)
    {
        return [
            await SeedTenantAsync(root, "probe-a", IdentityPermissions.Roles.View),
            await SeedTenantAsync(root, "probe-b", IdentityPermissions.Users.View)
        ];
    }

    private static async Task<Caller> SeedTenantAsync(IServiceProvider root, string id, string permission)
    {
        await using var scope = root.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var tenant = new AppTenantInfo(id, id, string.Empty, id + "@example.invalid")
        {
            ValidUpto = new DateTime(2040, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };
        var catalog = services.GetRequiredService<TenantDbContext>();
        catalog.TenantInfo.Add(tenant);
        await catalog.SaveChangesAsync();
        var setter = services.GetRequiredService<IMultiTenantContextSetter>();
        var previous = services.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>().MultiTenantContext;
        try
        {
            setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(tenant);
            var user = new GhaylUser { Id = Guid.NewGuid().ToString(), UserName = id, IsActive = true,
                NormalizedUserName = id.ToUpperInvariant(), Email = tenant.AdminEmail };
            var role = new GhaylRole(id);
            var session = UserSession.Create(user.Id, Convert.ToHexString(RandomNumberGenerator.GetBytes(8)),
                "127.0.0.1", "fixture", DateTime.UtcNow.AddHours(1));
            var db = services.GetRequiredService<IdentityDbContext>();
            db.AddRange(user, role, session,
                new IdentityUserRole<string> { UserId = user.Id, RoleId = role.Id },
                new GhaylRoleClaim { RoleId = role.Id, ClaimType = ClaimConstants.Permission, ClaimValue = permission });
            await db.SaveChangesAsync();
            var token = await services.GetRequiredService<ITokenService>().IssueAccessOnlyAsync(user.Id, [
                new Claim(ClaimTypes.NameIdentifier, user.Id),
                new Claim(ClaimConstants.Tenant, id),
                new Claim(ClaimConstants.SessionId, session.Id.ToString("D"))
            ]);
            return new Caller(id, permission, new AuthenticationHeaderValue("Bearer", token.AccessToken));
        }
        finally
        {
            setter.MultiTenantContext = previous;
        }
    }
}
