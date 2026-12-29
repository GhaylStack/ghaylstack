using System.Net;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Identity.Authorization;
using GhaylStack.Modules.Identity.Authorization.Jwt;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace GhaylStack.Modules.Identity.Tests.Authorization;

public sealed class RoleAuthorizationContractTests
{
    [Fact]
    public void NamedDefaultAndFallbackPoliciesAllProtectRoutes()
    {
        var services = new ServiceCollection();
        Assert.Same(services, JwtAuthenticationExtensions.ConfigureJwtAuth(services));
        var binding = Assert.Single(services, item => item.ImplementationType == typeof(ConfigureJwtBearerOptions));
        Assert.Equal(typeof(IConfigureOptions<JwtBearerOptions>), binding.ServiceType);
        Assert.Equal(ServiceLifetime.Singleton, binding.Lifetime);

        using var provider = services.BuildServiceProvider();
        var auth = provider.GetRequiredService<IOptions<AuthenticationOptions>>().Value;
        Assert.Equal(JwtBearerDefaults.AuthenticationScheme, auth.DefaultAuthenticateScheme);
        Assert.Equal(JwtBearerDefaults.AuthenticationScheme, auth.DefaultChallengeScheme);
        var policies = provider.GetRequiredService<IOptions<AuthorizationOptions>>().Value;
        var policy = policies.GetPolicy(PermissionConstants.RequiredPermissionPolicyName);
        Assert.NotNull(policy);
        Assert.Same(policy, policies.DefaultPolicy);
        Assert.Same(policy, policies.FallbackPolicy);
        Assert.Equal(JwtBearerDefaults.AuthenticationScheme, Assert.Single(policy.AuthenticationSchemes));
        Assert.Single(policy.Requirements.OfType<DenyAnonymousAuthorizationRequirement>());
        Assert.Single(policy.Requirements.OfType<PermissionAuthorizationRequirement>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("another")]
    public void MissingAndMismatchedTenantsFailClosed(string? resolved)
    {
        var actor = Substitute.For<ICurrentUser>();
        actor.GetTenant().Returns("acme");
        var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        var tenant = resolved is null ? null : new AppTenantInfo { Id = resolved, Identifier = resolved };
        accessor.MultiTenantContext.Returns(new MultiTenantContext<AppTenantInfo>(tenant));

        Assert.Throws<NotFoundException>(() => RoleOperation.RequireTenant(accessor, actor));
        Assert.Throws<NotFoundException>(() => RoleOperation.RequireTenant(accessor, actor, userOperation: true));
    }

    [Fact]
    public void ActiveTenantIsResolvedFromTheServer()
    {
        var actor = Substitute.For<ICurrentUser>();
        var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        accessor.MultiTenantContext.Returns(new MultiTenantContext<AppTenantInfo>(new AppTenantInfo { Id = "acme", Identifier = "acme" }));

        Assert.Equal("acme", RoleOperation.RequireTenant(accessor, actor));
    }

    [Fact]
    public void FailedIdentityWritesKeepTheirDetails()
    {
        var result = IdentityResult.Failed(new IdentityError { Code = "Validation", Description = "Role unavailable." });
        var error = Assert.Throws<CustomException>(() => RoleOperation.EnsureSucceeded(result));

        Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
        Assert.Equal("Identity.OperationFailed", error.MessageKey);
        Assert.Equal("Role unavailable.", Assert.Single(error.ErrorMessages));
        RoleOperation.EnsureSucceeded(IdentityResult.Success);
    }

    [Fact]
    public void PermissionDiffIsOrdinalAndDoesNotRemoveUnrelatedClaims()
    {
        var keep = Grant("Read");
        var stale = Grant("read");
        var malformed = Grant(null);
        var unrelated = Grant("display", "profile");
        var anotherRole = Grant("Unrelated", roleId: "other");
        var changes = RolePermissionChanges.Compare(
            "role", [keep, stale, malformed, unrelated, anotherRole], ["Read", "Edit", "Edit", " "], removeObsolete: true);

        Assert.Equal("Edit", Assert.Single(changes.Added));
        Assert.Equal([stale, malformed], changes.Removed);
        Assert.Equal(3, changes.Count);
    }

    [Fact]
    public async Task ExplicitCustomRoleIsResolvedInTheActiveTenant()
    {
        var tenant = new AppTenantInfo { Id = "acme", Identifier = "acme" };
        var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        accessor.MultiTenantContext.Returns(new MultiTenantContext<AppTenantInfo>(tenant));
        using var context = new IdentityDbContext(accessor, new DbContextOptionsBuilder<IdentityDbContext>().Options,
            Options.Create(new DatabaseOptions()), Substitute.For<IHostEnvironment>());
        var store = Substitute.For<IRoleStore<GhaylRole>>();
        using var manager = new RoleManager<GhaylRole>(store, [], new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(), NullLogger<RoleManager<GhaylRole>>.Instance);
        var syncer = new RolePermissionSyncer(context, manager, accessor, Substitute.For<HybridCache>(),
            TimeProvider.System, Options.Create(new PermissionSyncOptions { RemoveRevoked = false }),
            NullLogger<RolePermissionSyncer>.Instance);

        // The role is not seeded. The tenant store must still be asked to resolve it.
        var changed = await syncer.SyncRoleAsync("Invoice reviewer",
            [new GhaylPermission("Review", "Review", "Invoices")], TestContext.Current.CancellationToken);

        Assert.Equal(0, changed);
        await store.Received(1).FindByNameAsync("INVOICE REVIEWER", Arg.Any<CancellationToken>());
    }

    [Fact]
    public void PartialCatalogCanAddWithoutRevoking()
    {
        var changes = RolePermissionChanges.Compare(
            "role", [Grant("OutsideThisHost"), Grant(null)], ["Read", "Read"], removeObsolete: false);

        Assert.True(new PermissionSyncOptions().RemoveRevoked);
        Assert.Equal("Read", Assert.Single(changes.Added));
        Assert.Empty(changes.Removed);
        Assert.Equal(2, changes.Skipped);
    }

    private static GhaylRoleClaim Grant(string? value, string type = ClaimConstants.Permission, string roleId = "role") =>
        new() { RoleId = roleId, ClaimType = type, ClaimValue = value };
}
