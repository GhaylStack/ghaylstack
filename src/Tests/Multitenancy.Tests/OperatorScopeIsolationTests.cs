using System.Security.Claims;
using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.AspNetCore.Extensions;
using Finbuckle.MultiTenant.Extensions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Multitenancy;
using GhaylStack.Modules.Multitenancy.Contracts.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Multitenancy.Tests;

public sealed class OperatorScopeIsolationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PermissionLookupAndDataAccessMustUseSeparateScopes(bool warmCache)
    {
        using var services = BuildRoot();
        using var request = services.CreateScope();
        var provider = request.ServiceProvider;
        var subject = Guid.NewGuid().ToString("D");
        var http = Bind(provider, subject);
        var store = provider.GetRequiredService<IMultiTenantStore<AppTenantInfo>>();
        Assert.True(await store.AddAsync(new AppTenantInfo("beta", "beta") { IsActive = true }));

        if (warmCache)
        {
            provider.GetRequiredService<IMemoryCache>().Set(subject, "root");
        }

        var app = new ApplicationBuilder(provider);
        new MultitenancyModule().ConfigureMiddleware(app);
        var called = false;
        app.Run(context =>
        {
            called = true;
            Assert.Equal("root", context.User.FindFirst(ClaimConstants.Tenant)?.Value);
            Assert.Equal("root", provider.GetRequiredService<IMemoryCache>().Get<string>(subject));
            Assert.Equal("beta", context.GetTenantInfo<AppTenantInfo>()?.Id);
            Assert.Equal("beta", context.RequestServices.GetRequiredService<TenantAtConstruction>().Id);
            return Task.FromCanceled(new CancellationToken(canceled: true));
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => app.Build()(http));
        Assert.True(called);
        Assert.Equal("root", http.GetTenantInfo<AppTenantInfo>()?.Id);
        Assert.Equal("root", provider.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>()
            .MultiTenantContext.TenantInfo?.Id);
    }

    [Fact]
    public async Task ConflictingSignedTenantClaimsCannotSelectATarget()
    {
        using var services = BuildRoot();
        using var request = services.CreateScope();
        var http = Bind(request.ServiceProvider, Guid.NewGuid().ToString("D"));
        var identity = Assert.IsType<ClaimsIdentity>(http.User.Identity);
        identity.AddClaim(new Claim(ClaimConstants.Tenant, "beta"));
        var app = new ApplicationBuilder(request.ServiceProvider);
        new MultitenancyModule().ConfigureMiddleware(app);
        app.Run(static _ => throw new InvalidOperationException("A conflicting identity reached the endpoint."));

        await app.Build()(http);

        Assert.Equal(StatusCodes.Status401Unauthorized, http.Response.StatusCode);
        Assert.Equal("root", http.GetTenantInfo<AppTenantInfo>()?.Id);
    }

    private static DefaultHttpContext Bind(IServiceProvider provider, string subject)
    {
        var caller = new ClaimsIdentity("local");
        caller.AddClaim(new Claim(ClaimTypes.NameIdentifier, subject));
        caller.AddClaim(new Claim("sub", subject));
        caller.AddClaim(new Claim(ClaimConstants.Tenant, "root"));
        caller.AddClaim(new Claim(ClaimConstants.Permission, MultitenancyPermissions.Tenants.View));
        var http = new DefaultHttpContext { RequestServices = provider, User = new ClaimsPrincipal(caller) };
        http.Request.Headers[MultitenancyConstants.Identifier] = "beta";
        http.SetTenantInfo(new AppTenantInfo("root", "root") { IsActive = true }, resetServiceProviderScope: false);
        return http;
    }

    private static ServiceProvider BuildRoot()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMemoryCache();
        services.AddMultiTenant<AppTenantInfo>().WithInMemoryStore();
        services.AddScoped(static p => new TenantAtConstruction(
            p.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>()));
        services.AddScoped<IAuthorizationHandler>(static p => new ObserveAuthorizationScope(
            p.GetRequiredService<TenantAtConstruction>(), p.GetRequiredService<IMemoryCache>()));
        services.AddAuthorization(options => options.AddPolicy(PermissionConstants.RequiredPermissionPolicyName,
            policy => policy.RequireAuthenticatedUser()
                .RequireClaim(ClaimConstants.Permission, MultitenancyPermissions.Tenants.View)));
        return services.BuildServiceProvider(validateScopes: true);
    }

    private sealed class TenantAtConstruction(IMultiTenantContextAccessor<AppTenantInfo> accessor)
    {
        public string? Id { get; } = accessor.MultiTenantContext.TenantInfo?.Id;
    }

    // This observer does not grant access. The registered ASP.NET Core policy
    // still requires the explicit permission. Capturing a scoped service here
    // reproduces the lifetime of a tenant-bound Identity repository.
    private sealed class ObserveAuthorizationScope(TenantAtConstruction home, IMemoryCache cache) : IAuthorizationHandler
    {
        public Task HandleAsync(AuthorizationHandlerContext context)
        {
            var endpoint = Assert.IsType<Endpoint>(context.Resource);
            var metadata = endpoint.Metadata.GetMetadata<IRequiredPermissionMetadata>();
            Assert.NotNull(metadata);
            Assert.Contains(MultitenancyPermissions.Tenants.View, metadata.RequiredPermissions);
            Assert.Equal("root", home.Id);
            var subject = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            Assert.NotNull(subject);
            cache.GetOrCreate(subject, _ => home.Id);
            return Task.CompletedTask;
        }
    }
}
