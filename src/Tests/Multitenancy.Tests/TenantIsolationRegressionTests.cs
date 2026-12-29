using System.Security.Claims;
using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.AspNetCore.Extensions;
using Finbuckle.MultiTenant.Extensions;
using Finbuckle.MultiTenant.Stores;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Multitenancy;
using GhaylStack.Modules.Multitenancy.Contracts.Authorization;
using GhaylStack.Modules.Multitenancy.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Multitenancy.Tests;

public sealed class TenantIsolationRegressionTests
{
    private static readonly DateTime Validity = new(2096, 1, 31, 12, 30, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(0, "Active")]
    [InlineData(1, "InGrace")]
    [InlineData(7 * TimeSpan.TicksPerDay, "InGrace")]
    [InlineData((7 * TimeSpan.TicksPerDay) + 1, "Expired")]
    public async Task SubscriptionStateRemainsIndependentOfActivation(long offset, string expected)
    {
        using var provider = BuildServices();
        var store = provider.GetRequiredService<IMultiTenantStore<AppTenantInfo>>();
        var tenant = Tenant("alpha", "  ");
        tenant.IsActive = false;
        Assert.True(await store.AddAsync(tenant));
        var service = Catalog(provider, Validity.AddTicks(offset));

        var result = await service.GetStatusAsync(tenant.Id, TestContext.Current.CancellationToken);

        Assert.Equal(expected, result.ExpiryState);
        Assert.Equal(Validity.AddDays(7), result.GraceEndsUtc);
        Assert.False(result.IsActive);
        Assert.False(result.HasConnectionString);
    }

    [Fact]
    public async Task CalendarRenewalAndBackwardAdjustmentRefreshTheDistributedEntry()
    {
        using var provider = BuildServices();
        var service = Catalog(provider, Validity.AddDays(-1));
        var ct = TestContext.Current.CancellationToken;
        var id = await service.CreateAsync("alpha", "Alpha", " shared ", "operator@example.invalid",
            null, "Free", Validity, ct);
        var cache = provider.GetServices<IMultiTenantStore<AppTenantInfo>>()
            .OfType<DistributedCacheStore<AppTenantInfo>>().Single();

        var renewal = await service.RenewAsync(id, "free", 1, ct);
        var cached = await cache.GetByIdentifierAsync(id);
        Assert.NotNull(cached);
        Assert.Equal(string.Empty, cached.ConnectionString);
        Assert.False(renewal.PlanChanged);
        Assert.Equal("Free", cached.Plan);
        Assert.Equal(Validity, renewal.PeriodStartUtc);
        Assert.Equal(new DateTime(2096, 2, 29, 12, 30, 0, DateTimeKind.Utc), renewal.ValidUpto);
        Assert.Equal(renewal.ValidUpto, cached.ValidUpto);

        var adjustment = DateTime.SpecifyKind(Validity.AddMonths(-1), DateTimeKind.Unspecified);
        var applied = await service.AdjustValidityAsync(id, adjustment, ct);
        Assert.Equal(adjustment.Ticks, applied.Ticks);
        Assert.Equal(DateTimeKind.Utc, applied.Kind);
        Assert.Equal(applied, (await cache.GetAsync(id))?.ValidUpto);
        var fromLapse = await service.RenewAsync(id, "standard", 1, ct);
        Assert.Equal(Validity.AddDays(-1), fromLapse.PeriodStartUtc);
        Assert.True(fromLapse.PlanChanged);
        Assert.Equal("standard", (await cache.GetAsync(id))?.Plan);
    }

    [Theory]
    [InlineData("root", true, "beta", "beta")]
    [InlineData("root", false, "beta", "root")]
    [InlineData("root", true, "unknown", "root")]
    [InlineData("alpha", true, "beta", "alpha")]
    [InlineData("alpha", false, "root", "alpha")]
    public async Task HeaderSwitchRequiresTheHomeTenantAndOperatorGrant(
        string home, bool authorized, string header, string expected)
    {
        using var provider = BuildServices();
        var source = Tenant(home, "home");
        var target = Tenant("beta", "dedicated");
        target.IsActive = false;
        var store = provider.GetRequiredService<IMultiTenantStore<AppTenantInfo>>();
        Assert.True(await store.AddAsync(source));
        Assert.True(await store.AddAsync(target));
        var caller = new ClaimsIdentity("local");
        caller.AddClaim(new Claim(ClaimConstants.Tenant, home));
        var subject = Guid.NewGuid().ToString("D");
        caller.AddClaim(new Claim(ClaimTypes.NameIdentifier, subject));
        caller.AddClaim(new Claim("sub", subject));
        if (authorized)
        {
            caller.AddClaim(new Claim(ClaimConstants.Permission, MultitenancyPermissions.Tenants.View));
        }

        var http = new DefaultHttpContext { RequestServices = provider, User = new ClaimsPrincipal(caller) };
        http.Request.Headers[MultitenancyConstants.Identifier] = new[] { header, "alpha" };
        http.SetTenantInfo(source, resetServiceProviderScope: false);
        var accessor = provider.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
        var app = new ApplicationBuilder(provider);
        new MultitenancyModule().ConfigureMiddleware(app);
        var invoked = false;
        app.Run(context =>
        {
            invoked = true;
            Assert.Equal(home, context.User.FindFirst(ClaimConstants.Tenant)?.Value);
            Assert.Equal(expected, context.GetTenantInfo<AppTenantInfo>()?.Id);
            Assert.Equal(expected, accessor.MultiTenantContext.TenantInfo?.Id);
            return Task.FromException(new InvalidOperationException("request interrupted"));
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() => app.Build()(http));
        Assert.True(invoked);
        Assert.Same(source, http.GetTenantInfo<AppTenantInfo>());
        Assert.Same(source, accessor.MultiTenantContext.TenantInfo);
    }

    [Fact]
    public async Task ConcurrentEventsCannotInheritAnotherDrainConnection()
    {
        using var provider = BuildServices();
        var store = provider.GetRequiredService<IMultiTenantStore<AppTenantInfo>>();
        Assert.True(await store.AddAsync(Tenant("alpha", "one")));
        Assert.True(await store.AddAsync(Tenant("beta", "two")));
        var setter = provider.GetRequiredService<IMultiTenantContextSetter>();
        var accessor = provider.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
        var events = new FinbuckleEventTenantScope(accessor, setter, provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<FinbuckleEventTenantScope>.Instance);
        var drain = new FinbuckleEventingDrainScope(accessor, setter);
        var previous = accessor.MultiTenantContext;
        var ct = TestContext.Current.CancellationToken;
        using (drain.Begin(new EventingDrainTarget("worker", "worker-db")))
        {
            await Task.WhenAll(CheckAsync("alpha", "one"), CheckAsync("beta", "two"));
            await events.ExecuteAsync("unknown", _ =>
            {
                Assert.Equal("unknown", accessor.MultiTenantContext.TenantInfo?.Id);
                Assert.True(string.IsNullOrEmpty(accessor.MultiTenantContext.TenantInfo?.ConnectionString));
                return Task.CompletedTask;
            }, ct);
            Assert.Equal("worker-db", accessor.MultiTenantContext.TenantInfo?.ConnectionString);
        }

        Assert.Same(previous.TenantInfo, accessor.MultiTenantContext.TenantInfo);

        Task CheckAsync(string id, string route) => events.ExecuteAsync(id, async token =>
        {
            await Task.Yield();
            Assert.Equal(ct, token);
            Assert.Equal(id, accessor.MultiTenantContext.TenantInfo?.Id);
            Assert.Equal(route, accessor.MultiTenantContext.TenantInfo?.ConnectionString);
        }, ct);
    }

    [Fact]
    public async Task PasswordReplacementCanBeConsumedOnlyOnce()
    {
        var host = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        new MultitenancyModule().ConfigureServices(host);
        using var provider = host.Services.BuildServiceProvider();
        var buffer = provider.GetRequiredService<ITenantInitialPasswordBuffer>();
        buffer.Store("alpha", Guid.NewGuid().ToString("N"));
        var latest = Guid.NewGuid().ToString("N");
        buffer.Store("ALPHA", latest);

        var results = await Task.WhenAll(Enumerable.Range(0, 32)
            .Select(_ => Task.Run(() => buffer.TryConsume("Alpha"), TestContext.Current.CancellationToken)));

        Assert.Equal(latest, Assert.Single(results.OfType<string>()));
        Assert.Null(buffer.TryConsume("alpha"));
    }

    private static AppTenantInfo Tenant(string id, string route)
        => new(id, id, id) { IsActive = true, ConnectionString = route, ValidUpto = Validity };

    private static TenantService Catalog(ServiceProvider provider, DateTime now)
        => new(provider.GetRequiredService<IMultiTenantStore<AppTenantInfo>>(),
            Options.Create(new DatabaseOptions { ConnectionString = "shared" }), provider, null!, null!,
            new FixedClock(now), Options.Create(new TenantBillingOptions()), NullLogger<TenantService>.Instance);

    private static ServiceProvider BuildServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDistributedMemoryCache();
        services.AddMultiTenant<AppTenantInfo>()
            .WithDistributedCacheStore(TimeSpan.FromMinutes(60)).WithInMemoryStore();
        services.AddAuthorization(options => options.AddPolicy(PermissionConstants.RequiredPermissionPolicyName,
            policy => policy.RequireAuthenticatedUser()
                .RequireClaim(ClaimConstants.Permission, MultitenancyPermissions.Tenants.View)));
        services.AddSingleton<TimeProvider>(new FixedClock(Validity));
        return services.BuildServiceProvider();
    }

    private sealed class FixedClock(DateTime utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utc);
    }
}
