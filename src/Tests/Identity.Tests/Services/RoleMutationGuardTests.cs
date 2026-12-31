using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Features.v1.Roles;
using Identity.Tests.Support;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Identity.Tests.Services;

public sealed class RoleMutationGuardTests : IAsyncLifetime
{
    private readonly IdentityAcceptanceStore _store = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private readonly ICurrentUser _actor = Substitute.For<ICurrentUser>();
    private readonly IUserPermissionService _permissions = Substitute.For<IUserPermissionService>();
    private readonly GhaylRole _reviewer = new("Reviewer", "Original");
    private readonly GhaylRole _archivist = new("Archivist");
    private readonly ServiceProvider _provider;
    private readonly AsyncServiceScope _scope;
    // The test scope owns and disposes the same context used by RoleService.
    private IdentityDbContext Db => _scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
    private readonly RoleService _roles;

    public RoleMutationGuardTests()
    {
        var tenant = new StaticMultiTenantContextAccessor<AppTenantInfo>(new("acme", "acme"));
        _actor.GetTenant().Returns("acme");
        _actor.GetUserId().Returns(Guid.NewGuid());
        var services = new ServiceCollection().AddLogging()
            .AddSingleton<IMultiTenantContextAccessor<AppTenantInfo>>(tenant)
            .AddSingleton(_actor).AddSingleton(_permissions)
            .AddScoped(_ => _store.Open(tenant)).AddScoped<RoleService>();
        services.AddIdentityCore<GhaylUser>().AddRoles<GhaylRole>().AddEntityFrameworkStores<IdentityDbContext>();
        _provider = services.BuildServiceProvider(validateScopes: true);
        _scope = _provider.CreateAsyncScope();
        _roles = _scope.ServiceProvider.GetRequiredService<RoleService>();
    }

    public async ValueTask InitializeAsync()
    {
        await _store.InitializeAsync();
        var team = Group.Create("Review team");
        foreach (var id in new[] { "direct", "both", "inherited", "unrelated" })
            Db.Users.Add(new GhaylUser { Id = id, UserName = id, IsActive = true });

        Db.AddRange(_reviewer, _archivist, team,
            new IdentityUserRole<string> { RoleId = _reviewer.Id, UserId = "direct" },
            new IdentityUserRole<string> { RoleId = _reviewer.Id, UserId = "both" },
            new IdentityUserRole<string> { RoleId = _archivist.Id, UserId = "unrelated" },
            UserGroup.Create("both", team.Id), UserGroup.Create("inherited", team.Id),
            GroupRole.Create(team.Id, _reviewer.Id), GroupRole.Create(team.Id, _archivist.Id),
            new GhaylRoleClaim { RoleId = _reviewer.Id, ClaimType = ClaimConstants.Permission, ClaimValue = "review.read" },
            new GhaylRoleClaim { RoleId = _archivist.Id, ClaimType = ClaimConstants.Permission, ClaimValue = "archive.read" });
        await Db.SaveChangesAsync(_ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _provider.DisposeAsync();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task RenameCommitsBeforeInvalidatingEachDirectOrInheritedAssigneeOnce()
    {
        List<string> evicted = [];
        _permissions.InvalidatePermissionCacheAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            Assert.False(call.Arg<CancellationToken>().CanBeCanceled);
            Assert.Null(Db.Database.CurrentTransaction);
            await using var reader = _store.Open();
            var saved = await reader.Roles.SingleAsync(role => role.Id == _reviewer.Id, _ct);
            Assert.Equal("Approver", saved.Name);
            Assert.Equal("APPROVER", saved.NormalizedName);
            Assert.Equal("Updated", saved.Description);
            evicted.Add(call.Arg<string>());
        });

        var result = await _roles.CreateOrUpdateRoleAsync(_reviewer.Id, "Approver", "Updated", _ct);

        Assert.Equal(_reviewer.Id, result.Id);
        Assert.Equal("Approver", result.Name);
        Assert.Equal("Updated", result.Description);
        Assert.Equal(["both", "direct", "inherited"], evicted.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task RejectedDuplicateRenameCannotLeakIntoALaterSave()
    {
        var error = await Assert.ThrowsAsync<CustomException>(() =>
            _roles.CreateOrUpdateRoleAsync(_reviewer.Id, "ARCHIVIST", "Rejected", _ct));

        Assert.Equal("Identity.OperationFailed", error.MessageKey);
        Assert.Empty(_permissions.ReceivedCalls());
        _archivist.Description = "Independent change";
        await Db.SaveChangesAsync(_ct);
        await using var reader = _store.Open();
        var original = await reader.Roles.SingleAsync(role => role.Id == _reviewer.Id, _ct);
        Assert.Equal("Reviewer", original.Name);
        Assert.Equal("Original", original.Description);
        Assert.Equal("Independent change", (await reader.Roles.SingleAsync(role => role.Id == _archivist.Id, _ct)).Description);
    }

    [Fact]
    public async Task FailedDeleteDiscardsOnlyItsOwnPendingCascade()
    {
        // Keep the other role itself. A database cascade would hide any lost independent deletions.
        Db.UserRoles.Remove(await Db.UserRoles.SingleAsync(link => link.RoleId == _archivist.Id, _ct));
        Db.GroupRoles.Remove(await Db.GroupRoles.SingleAsync(link => link.RoleId == _archivist.Id, _ct));
        Db.RoleClaims.Remove(await Db.RoleClaims.SingleAsync(claim => claim.RoleId == _archivist.Id, _ct));
        Db.UserGroups.Remove(await Db.UserGroups.SingleAsync(link => link.UserId == "both", _ct));
        var failure = new DbUpdateException("Synthetic failure before the delete reaches storage.");
        void RejectSave(object? sender, SavingChangesEventArgs args) => throw failure;
        Db.SavingChanges += RejectSave;
        var observed = await Assert.ThrowsAsync<DbUpdateException>(() => _roles.DeleteRoleAsync(_reviewer.Id, _ct));
        Db.SavingChanges -= RejectSave;

        Assert.Same(failure, observed);
        Assert.Empty(_permissions.ReceivedCalls());
        await Db.SaveChangesAsync(_ct);
        await using var reader = _store.Open();
        Assert.True(await reader.Roles.AnyAsync(role => role.Id == _reviewer.Id, _ct));
        Assert.Equal("inherited", (await reader.UserGroups.SingleAsync(_ct)).UserId);
        Assert.Equal(["both", "direct"], await reader.UserRoles.OrderBy(link => link.UserId)
            .Select(link => link.UserId).ToArrayAsync(_ct));
        Assert.Equal(_reviewer.Id, (await reader.GroupRoles.SingleAsync(_ct)).RoleId);
        var claim = await reader.RoleClaims.SingleAsync(_ct);
        Assert.Equal(_reviewer.Id, claim.RoleId);
        Assert.Equal("review.read", claim.ClaimValue);
    }

    [Theory]
    [InlineData(RoleConstants.Admin, null)]
    [InlineData(RoleConstants.Basic, "  ")]
    public async Task NormalizedSystemNameStillProtectsARoleWithAMissingDisplayName(string reserved, string? display)
    {
        var system = new GhaylRole(reserved) { Name = display };
        Db.Roles.Add(system);
        await Db.SaveChangesAsync(_ct);
        Db.SavingChanges += (_, _) => throw new InvalidOperationException("Unexpected system role write.");

        var rename = await Assert.ThrowsAsync<CustomException>(() =>
            _roles.CreateOrUpdateRoleAsync(system.Id, "Approver", "Rejected", _ct));
        var delete = await Assert.ThrowsAsync<CustomException>(() => _roles.DeleteRoleAsync(system.Id, _ct));
        var grants = await Assert.ThrowsAsync<CustomException>(() =>
            _roles.UpdatePermissionsAsync(system.Id, ["review.edit"], _ct));

        Assert.Equal("Identity.SystemRoleCannotBeModified", rename.MessageKey);
        Assert.Equal("Identity.SystemRolesCannotBeDeleted", delete.MessageKey);
        Assert.Equal("Identity.SystemRolePermissionsManaged", grants.MessageKey);
        Assert.False(Db.ChangeTracker.HasChanges());
        Assert.Empty(_permissions.ReceivedCalls());
    }

    [Fact]
    public async Task MismatchedActorCannotWriteEvenWhenTheRoleIsAlreadyTracked()
    {
        _actor.GetTenant().Returns("globex");
        Db.SavingChanges += (_, _) => throw new InvalidOperationException("Unexpected tenant write.");

        var rename = await Assert.ThrowsAsync<NotFoundException>(() =>
            _roles.CreateOrUpdateRoleAsync(_reviewer.Id, "Approver", "Rejected", _ct));
        var delete = await Assert.ThrowsAsync<NotFoundException>(() => _roles.DeleteRoleAsync(_reviewer.Id, _ct));
        var grants = await Assert.ThrowsAsync<NotFoundException>(() =>
            _roles.UpdatePermissionsAsync(_reviewer.Id, [], _ct));

        Assert.Equal("Identity.RoleNotFound", rename.MessageKey);
        Assert.Equal("Identity.RoleNotFound", delete.MessageKey);
        Assert.Equal("Identity.RoleNotFound", grants.MessageKey);
        Assert.False(Db.ChangeTracker.HasChanges());
        Assert.Empty(_permissions.ReceivedCalls());
    }

    [Fact]
    public async Task AnotherTenantsRoleIsHiddenFromDeletionAndPermissionChanges()
    {
        var foreign = new GhaylRole("Publisher");
        await using (var other = _store.Open("globex"))
        {
            other.AddRange(foreign, new GhaylRoleClaim
            {
                RoleId = foreign.Id, ClaimType = ClaimConstants.Permission, ClaimValue = "publish.write"
            });
            await other.SaveChangesAsync(_ct);
        }

        var delete = await Assert.ThrowsAsync<NotFoundException>(() => _roles.DeleteRoleAsync(foreign.Id, _ct));
        var grants = await Assert.ThrowsAsync<NotFoundException>(() =>
            _roles.UpdatePermissionsAsync(foreign.Id, [], _ct));

        Assert.Equal("Identity.RoleNotFound", delete.MessageKey);
        Assert.Equal("Identity.RoleNotFound", grants.MessageKey);
        Assert.False(Db.ChangeTracker.HasChanges());
        Assert.Empty(_permissions.ReceivedCalls());
        await using var reader = _store.Open("globex");
        Assert.Equal(foreign.Id, (await reader.Roles.SingleAsync(_ct)).Id);
        Assert.Equal("publish.write", (await reader.RoleClaims.SingleAsync(_ct)).ClaimValue);
    }
}
