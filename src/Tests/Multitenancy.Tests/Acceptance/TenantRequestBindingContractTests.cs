using System.Security.Claims;
using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.AspNetCore.Extensions;
using Finbuckle.MultiTenant.Stores;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Multitenancy.Contracts.Authorization;
using GhaylStack.Modules.Multitenancy.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace GhaylStack.Modules.Multitenancy.Tests.Acceptance;

public sealed class TenantRequestBindingContractTests
{
    [Fact]
    public async Task Resolver_rejects_a_case_folded_identifier_without_warming_the_cache()
    {
        await using var request = new TenantBindingRequest();
        await request.SeedAsync(TenantBindingRequest.Tenant("catalog-id", "alpha"));
        var stores = request.Services.GetServices<IMultiTenantStore<AppTenantInfo>>();
        var cache = Assert.Single(stores.OfType<DistributedCacheStore<AppTenantInfo>>());
        var resolver = request.Services.GetRequiredService<ITenantResolver<AppTenantInfo>>();

        // Prove that SQLite actually returned the row for the non-ordinal lookup.
        Assert.Equal("alpha", (await request.Catalog.GetByIdentifierAsync("ALPHA"))?.Identifier);
        var rejected = await resolver.ResolveAsync(request.Http("ALPHA"));
        Assert.Null(rejected.TenantInfo);
        Assert.Null(await cache.GetAsync("catalog-id"));
        Assert.Null(await cache.GetByIdentifierAsync("alpha"));

        var accepted = await resolver.ResolveAsync(request.Http("alpha"));
        Assert.Equal("catalog-id", accepted.TenantInfo?.Id);
        Assert.Equal("catalog-id", (await cache.GetByIdentifierAsync("alpha"))?.Id);
    }

    [Theory]
    [InlineData("alpha", "beta")]
    [InlineData("root", "alpha")]
    public async Task A_stale_binding_is_replaced_only_with_the_signed_home_for_this_request(
        string home, string previous)
    {
        await using var request = new TenantBindingRequest();
        await request.SeedAsync(TenantBindingRequest.Tenant("alpha"), TenantBindingRequest.Tenant("root"),
            TenantBindingRequest.Tenant("beta"));
        var http = request.Http(home);
        var original = TenantBindingRequest.Tenant(previous);
        http.SetTenantInfo(original, resetServiceProviderScope: false);

        await request.ExpectEndpointAsync(http, home);

        Assert.Equal(0, request.PermissionChecks);
        Assert.Same(original, http.GetTenantInfo<AppTenantInfo>());
        Assert.Same(original, request.Ambient);
    }

    [Theory]
    [InlineData("unknown", null, null)]
    [InlineData("unknown", "root", null)]
    [InlineData("ALPHA", "beta", "alpha")]
    public async Task An_unavailable_or_nonordinal_home_cannot_fall_back_to_a_valid_header(
        string home, string? previous, string? catalogId)
    {
        await using var request = new TenantBindingRequest();
        await request.SeedAsync(TenantBindingRequest.Tenant("alpha"), TenantBindingRequest.Tenant("beta"));
        var http = request.Http(home);
        var original = previous is null ? null : TenantBindingRequest.Tenant(previous);
        if (original is not null)
        {
            http.SetTenantInfo(original, resetServiceProviderScope: false);
        }

        Assert.Equal(catalogId, (await request.Catalog.GetAsync(home))?.Id);

        await TenantBindingRequest.EnforceAsync(http, UnexpectedEndpoint);

        Assert.Equal(StatusCodes.Status401Unauthorized, http.Response.StatusCode);
        Assert.Same(original, request.Ambient);
    }

    [Theory]
    [InlineData(false, "Multitenancy.TenantDeactivated")]
    [InlineData(true, "Multitenancy.TenantSubscriptionExpired")]
    public async Task Recovery_applies_the_home_subscription_before_entering_any_endpoint(
        bool active, string expectedKey)
    {
        await using var request = new TenantBindingRequest();
        var home = TenantBindingRequest.Tenant("alpha");
        home.IsActive = active;
        if (active)
        {
            home.ValidUpto = TenantBindingRequest.Now.AddDays(-30);
        }

        var other = TenantBindingRequest.Tenant("beta");
        await request.SeedAsync(home, other);
        var http = request.Http(home.Id);
        http.SetTenantInfo(other, resetServiceProviderScope: false);

        var denied = await Assert.ThrowsAsync<ForbiddenException>(() =>
            TenantBindingRequest.EnforceAsync(http, UnexpectedEndpoint));

        Assert.Equal(expectedKey, denied.MessageKey);
        Assert.Same(other, http.GetTenantInfo<AppTenantInfo>());
        Assert.Same(other, request.Ambient);
    }

    [Theory]
    [InlineData(null, true, "beta", "root", 0)]
    [InlineData("  ", true, "beta", "root", 0)]
    [InlineData(TenantBindingRequest.Subject, false, "beta", "root", 0)]
    [InlineData(TenantBindingRequest.Subject, true, "BETA", "root", 1)]
    [InlineData(TenantBindingRequest.Subject, true, "beta", "beta", 1)]
    public async Task Operator_access_requires_a_subject_authorization_and_an_exact_target(
        string? nameIdentifier, bool registerAuthorization, string target, string expected, int checks)
    {
        await using var request = new TenantBindingRequest(registerAuthorization);
        await request.SeedAsync(TenantBindingRequest.Tenant("beta"));
        var http = request.Http("root", nameIdentifier);
        http.Request.Headers[MultitenancyConstants.Identifier] = target;
        var root = TenantBindingRequest.Tenant("root");
        http.SetTenantInfo(root, resetServiceProviderScope: false);

        await request.ExpectEndpointAsync(http, expected);

        Assert.Equal(checks, request.PermissionChecks);
        Assert.Same(root, http.GetTenantInfo<AppTenantInfo>());
        Assert.Same(root, request.Ambient);
    }

    private static Task UnexpectedEndpoint(HttpContext _)
        => throw new InvalidOperationException("A rejected tenant reached the endpoint.");
}

internal sealed class TenantBindingRequest : IAsyncDisposable
{
    internal const string Subject = "synthetic-operator";
    internal static readonly DateTime Now = new(2032, 1, 15, 0, 0, 0, DateTimeKind.Utc);
    private readonly ServiceProvider _root;
    private readonly AsyncServiceScope _scope;

    internal IServiceProvider Services => _scope.ServiceProvider;
    internal IMultiTenantStore<AppTenantInfo> Catalog => Services.GetRequiredService<IMultiTenantStore<AppTenantInfo>>();
    internal AppTenantInfo? Ambient => Services.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>()
        .MultiTenantContext.TenantInfo;
    internal int PermissionChecks { get; private set; }

    internal TenantBindingRequest(bool registerAuthorization = true)
    {
        var host = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        new MultitenancyModule().ConfigureServices(host);
        var services = host.Services;
        services.AddLogging().AddDistributedMemoryCache();
        services.AddSingleton<TimeProvider>(new FixedClock());
        services.Replace(ServiceDescriptor.Scoped<TenantDbContext>(static _ => new FoldedCatalog()));
        if (registerAuthorization)
        {
            services.AddAuthorization(options => options.AddPolicy(PermissionConstants.RequiredPermissionPolicyName,
                policy => policy.RequireAuthenticatedUser().RequireAssertion(context =>
                {
                    PermissionChecks++;
                    return context.User.HasClaim(ClaimConstants.Permission, MultitenancyPermissions.Tenants.View);
                })));
        }

        _root = services.BuildServiceProvider(validateScopes: true);
        _scope = _root.CreateAsyncScope();
    }

    internal static AppTenantInfo Tenant(string id, string? identifier = null)
        => new(id, identifier ?? id, id) { IsActive = true, ValidUpto = Now.AddDays(30) };

    internal async Task SeedAsync(params AppTenantInfo[] tenants)
    {
        var db = Services.GetRequiredService<TenantDbContext>();
        var token = TestContext.Current.CancellationToken;
        await db.Database.OpenConnectionAsync(token);
        await db.Database.EnsureCreatedAsync(token);
        db.TenantInfo.AddRange(tenants);
        await db.SaveChangesAsync(token);
        db.ChangeTracker.Clear();
    }

    internal DefaultHttpContext Http(string home, string? nameIdentifier = Subject)
    {
        var identity = new ClaimsIdentity("fixture");
        identity.AddClaim(new Claim(ClaimConstants.Tenant, home));
        identity.AddClaim(new Claim(ClaimConstants.Permission, MultitenancyPermissions.Tenants.View));
        identity.AddClaim(new Claim("sub", Subject));
        if (nameIdentifier is not null)
        {
            identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, nameIdentifier));
        }

        var http = new DefaultHttpContext
        {
            RequestServices = Services,
            User = new ClaimsPrincipal(identity),
            RequestAborted = TestContext.Current.CancellationToken
        };
        http.Request.Headers[MultitenancyConstants.Identifier] = "beta";
        return http;
    }

    internal static Task EnforceAsync(HttpContext http, RequestDelegate endpoint)
    {
        var pipeline = new ApplicationBuilder(http.RequestServices);
        new MultitenancyModule().ConfigureMiddleware(pipeline);
        pipeline.Run(endpoint);
        return pipeline.Build()(http);
    }

    internal async Task ExpectEndpointAsync(HttpContext http, string expected)
    {
        var caller = http.User;
        var signedHome = caller.FindFirst(ClaimConstants.Tenant)?.Value;
        await EnforceAsync(http, async context =>
        {
            await Task.Yield();
            Assert.Same(caller, context.User);
            Assert.Equal(signedHome, context.User.FindFirst(ClaimConstants.Tenant)?.Value);
            Assert.Same(Services, context.RequestServices);
            Assert.Equal(expected, context.GetTenantInfo<AppTenantInfo>()?.Id);
            Assert.Equal(expected, Ambient?.Id);
            context.Response.StatusCode = StatusCodes.Status204NoContent;
        });
        Assert.Equal(StatusCodes.Status204NoContent, http.Response.StatusCode);
    }

    public async ValueTask DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _root.DisposeAsync();
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(Now);
    }

    // A separate EF model reproduces a store that compares keys more loosely than the application.
    private sealed class FoldedCatalog() : TenantDbContext(
        new DbContextOptionsBuilder<TenantDbContext>().UseSqlite("Data Source=:memory:").Options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            ArgumentNullException.ThrowIfNull(modelBuilder);
            base.OnModelCreating(modelBuilder);
            var tenants = modelBuilder.Entity<AppTenantInfo>();
            tenants.Property(tenant => tenant.Id).UseCollation("NOCASE");
            tenants.Property(tenant => tenant.Identifier).UseCollation("NOCASE");
        }
    }
}
