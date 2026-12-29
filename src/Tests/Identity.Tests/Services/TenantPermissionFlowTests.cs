using System.Security.Claims;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Caching;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Identity.Tests.Services;

public sealed class TenantPermissionFlowTests : IAsyncDisposable
{
    private const string Subject = "operator";
    private const string Home = "acme";
    private const string Active = "globex";
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private readonly SqliteConnection _home = new("Data Source=:memory:");
    private readonly SqliteConnection _active = new("Data Source=:memory:");
    private readonly IMultiTenantStore<AppTenantInfo> _catalog = Substitute.For<IMultiTenantStore<AppTenantInfo>>();
    private readonly DefaultHttpContext _request = new();
    private readonly IMultiTenantContextAccessor<AppTenantInfo> _selection =
        Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
    private readonly ServiceProvider _root;

    public TenantPermissionFlowTests()
    {
        _home.Open();
        _active.Open();
        _catalog.GetAsync(Home).Returns(new AppTenantInfo(Home, Home));
        var requests = Substitute.For<IHttpContextAccessor>();
        requests.HttpContext.Returns(_request);
        _request.User = Actor(Home);
        _request.Request.Headers["tenant"] = Active;
        // Keep changes observable across awaits so ExecutionContext cannot mask a missing tenant reset.
        IMultiTenantContext<AppTenantInfo> current = new MultiTenantContext<AppTenantInfo>(new AppTenantInfo(Active, Active));
        var setter = Substitute.For<IMultiTenantContextSetter>();
        setter.When(x => x.MultiTenantContext = Arg.Any<IMultiTenantContext>())
            .Do(call => current = call.Arg<IMultiTenantContext<AppTenantInfo>>());
        _selection.MultiTenantContext.Returns(_ => current);
        ((IMultiTenantContextAccessor)_selection).MultiTenantContext.Returns(_ => current);
        var services = new ServiceCollection().AddLogging().AddSingleton(_catalog).AddSingleton(requests)
            .AddSingleton(_selection).AddSingleton(setter)
            .AddScoped<IUserPermissionService, UserPermissionService>()
            .AddScoped(_ => Open(_selection));
        services.AddHybridCache();
        services.AddIdentityCore<GhaylUser>().AddRoles<GhaylRole>().AddEntityFrameworkStores<IdentityDbContext>();
        _root = services.BuildServiceProvider(validateScopes: true);
    }

    public async ValueTask DisposeAsync()
    {
        await _root.DisposeAsync();
        await _active.DisposeAsync();
        await _home.DisposeAsync();
    }

    [Fact]
    public async Task AGrantInTheSignedHomeRequiresALiveCatalogEntryEvenOnACacheHit()
    {
        await SeedAsync(Home, "home.read");
        await SeedAsync(Active, "data.write");
        using var scope = _root.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IUserPermissionService>();
        var previous = _selection.MultiTenantContext;

        Assert.Equal(["home.read"], await service.GetPermissionsAsync(Subject, _ct));
        Assert.False(await service.HasPermissionAsync(Subject, "data.write", _ct));
        Assert.Same(previous, _selection.MultiTenantContext);

        _catalog.GetAsync(Home).Returns(new AppTenantInfo(Active, Active));
        await Assert.ThrowsAsync<UnauthorizedException>(() => service.HasPermissionAsync(Subject, "home.read", _ct));
        _catalog.GetAsync(Home).Returns((AppTenantInfo?)null);
        await Assert.ThrowsAsync<UnauthorizedException>(() => service.HasPermissionAsync(Subject, "home.read", _ct));
        Assert.Same(previous, _selection.MultiTenantContext);
    }

    [Fact]
    public async Task FailureInTheHomeStoreRestoresTheSelectedTenantWithoutBorrowingItsGrants()
    {
        await SeedAsync(Home, "other.read", userId: "other");
        await SeedAsync(Active, "data.write");
        using var scope = _root.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IUserPermissionService>();
        var previous = _selection.MultiTenantContext;
        await Assert.ThrowsAsync<UnauthorizedException>(() => service.GetPermissionsAsync(Subject, _ct));
        Assert.Same(previous, _selection.MultiTenantContext);
        _request.User = Actor(Active);
        Assert.True(await service.HasPermissionAsync(Subject, "data.write", _ct));
    }

    [Fact]
    public async Task AnOverrideInvalidatesBothStoresForTheSameSubjectAndRetiresItsLegacyEntry()
    {
        await SeedAsync(Home, "home.read");
        await SeedAsync(Active, "data.write");
        using var scope = _root.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IUserPermissionService>();
        var cache = scope.ServiceProvider.GetRequiredService<HybridCache>();
        var legacyKey = CacheKeys.UserPermissions(Subject);
        await cache.SetAsync(legacyKey, "previous", cancellationToken: _ct);
        Assert.True(await service.HasPermissionAsync(Subject, "home.read", _ct));
        _request.User = Actor(Active);
        Assert.True(await service.HasPermissionAsync(Subject, "data.write", _ct));
        await RevokeAsync(Home);
        await RevokeAsync(Active);

        var homeKey = CacheKeys.UserPermissions(Home, Subject);
        var activeKey = CacheKeys.UserPermissions(Active, Subject);
        await cache.SetAsync<List<string>>(homeKey, ["home.read"], cancellationToken: _ct);
        await cache.SetAsync<List<string>>(activeKey, ["data.write"], cancellationToken: _ct);

        // Revocations must already hold with warm grants, even before best-effort eviction.
        Assert.False(await service.HasPermissionAsync(Subject, "data.write", _ct));
        _request.User = Actor(Home);
        Assert.False(await service.HasPermissionAsync(Subject, "home.read", _ct));
        await service.InvalidatePermissionCacheAsync(Subject, _ct);
        foreach (var key in new[] { activeKey, homeKey })
        {
            var grants = await cache.GetOrCreateAsync<List<string>>(key,
                _ => ValueTask.FromResult(new List<string>()), cancellationToken: _ct);
            Assert.Empty(grants);
        }
        Assert.False(await service.HasPermissionAsync(Subject, "home.read", _ct));
        _request.User = Actor(Active);
        Assert.False(await service.HasPermissionAsync(Subject, "data.write", _ct));
        Assert.Equal("new", await cache.GetOrCreateAsync(legacyKey, _ => ValueTask.FromResult("new"), cancellationToken: _ct));
    }

    [Fact]
    public async Task SplitClaimsCannotChooseAStoreAndAmbiguousInvalidationEvictsExistingGrants()
    {
        await SeedAsync(Active, "data.write");
        _request.User = Actor(Active);
        using var scope = _root.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IUserPermissionService>();
        Assert.True(await service.HasPermissionAsync(Subject, "data.write", _ct));
        await RevokeAsync(Active);

        _request.User = new ClaimsPrincipal([
            new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Subject)], "test"),
            new ClaimsIdentity([new Claim("tenant", Active)], "other")
        ]);
        await Assert.ThrowsAsync<UnauthorizedException>(() => service.HasPermissionAsync(Subject, "data.write", _ct));
        await service.InvalidatePermissionCacheAsync(Subject, _ct);
        _request.User = Actor(Active);
        Assert.False(await service.HasPermissionAsync(Subject, "data.write", _ct));
        await _catalog.DidNotReceive().GetAsync(Arg.Any<string>());
    }

    private static ClaimsPrincipal Actor(string tenant) =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Subject), new Claim("tenant", tenant)], "test"));

    private async Task SeedAsync(string tenant, string grant, string userId = Subject)
    {
        await using var db = Open(new StaticMultiTenantContextAccessor<AppTenantInfo>(new(tenant, tenant)));
        await db.Database.EnsureCreatedAsync(_ct);
        var role = new GhaylRole("Operators");
        db.AddRange(
            new GhaylUser { Id = userId, UserName = userId, IsActive = true },
            role,
            new IdentityUserRole<string> { UserId = userId, RoleId = role.Id },
            new GhaylRoleClaim { RoleId = role.Id, ClaimType = ClaimConstants.Permission, ClaimValue = grant });
        await db.SaveChangesAsync(_ct);
    }

    private async Task RevokeAsync(string tenant)
    {
        await using var db = Open(new StaticMultiTenantContextAccessor<AppTenantInfo>(new(tenant, tenant)));
        db.RoleClaims.Remove(await db.RoleClaims.SingleAsync(_ct));
        await db.SaveChangesAsync(_ct);
    }

    private IdentityDbContext Open(IMultiTenantContextAccessor<AppTenantInfo> accessor)
    {
        var connection = accessor.MultiTenantContext.TenantInfo?.Id switch
        {
            Home => _home,
            Active => _active,
            _ => throw new InvalidOperationException("No database for an unknown tenant."),
        };
        var options = new DbContextOptionsBuilder<IdentityDbContext>().UseSqlite(connection).Options;
        return new IdentityDbContext(accessor, options, Options.Create(new DatabaseOptions()), Substitute.For<IHostEnvironment>());
    }
}
