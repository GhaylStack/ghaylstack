using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Identity.Tests.Services;

public sealed class AdministrativeRoleTransactionTests
{
    [Fact]
    public async Task RemovingTheLastAdministratorRequiresAnotherDirectAdministrator()
    {
        await using var fixture = new RoleStore("acme");
        var ct = TestContext.Current.CancellationToken;
        await fixture.SeedAsync(ct);
        var target = fixture.Target.Id;
        var error = await Assert.ThrowsAsync<CustomException>(() =>
            fixture.Roles.AssignRolesAsync(target, Demote(), ct));

        Assert.Equal("Identity.TenantMustRetainOneAdmin", error.MessageKey);
        Assert.Empty(fixture.Permissions.ReceivedCalls());
        Assert.True(await fixture.Db.UserRoles.AnyAsync(link => link.UserId == target, ct));

        await fixture.AddPeerAsync(ct);
        await fixture.Roles.AssignRolesAsync(target, Demote(), ct);
        Assert.False(await fixture.Db.UserRoles.AnyAsync(link => link.UserId == target, ct));
        Assert.Equal(fixture.Admin.Id, (await fixture.Db.UserRoles.SingleAsync(ct)).RoleId);
        await fixture.Permissions.Received(1).InvalidatePermissionCacheAsync(target, CancellationToken.None);
    }

    [Fact]
    public async Task RecoveryAdministratorCannotBeDemotedEvenWithAnotherAdministrator()
    {
        await using var fixture = new RoleStore(MultitenancyConstants.Root.Id);
        fixture.Target.Email = MultitenancyConstants.Root.EmailAddress;
        var ct = TestContext.Current.CancellationToken;
        await fixture.SeedAsync(ct);
        await fixture.AddPeerAsync(ct);

        var refusal = await Assert.ThrowsAsync<ForbiddenException>(() =>
            fixture.Roles.AssignRolesAsync(fixture.Target.Id, Demote(), ct));

        Assert.Equal("Identity.RootAdminCannotBeDemoted", refusal.MessageKey);
        Assert.Equal(2, await fixture.Db.UserRoles.CountAsync(ct));
        Assert.Empty(fixture.Permissions.ReceivedCalls());
    }

    [Fact]
    public async Task RejectedSecondGrantRollsBackTheFirstAndDiscardsPendingMemberships()
    {
        await using var fixture = new RoleStore("acme");
        var ct = TestContext.Current.CancellationToken;
        await fixture.SeedAsync(ct);
        int validations = 0;
        fixture.Validator.ValidateAsync(Arg.Any<UserManager<GhaylUser>>(), Arg.Any<GhaylUser>())
            .Returns(_ => ++validations == 1 ? IdentityResult.Success :
                IdentityResult.Failed(new IdentityError { Description = "Synthetic second rejection." }));
        List<UserRoleDto> grants =
        [
            new() { RoleName = "Editor", Enabled = true },
            new() { RoleName = "Reviewer", Enabled = true }
        ];
        var target = fixture.Target.Id;

        var failure = await Assert.ThrowsAsync<CustomException>(() => fixture.Roles.AssignRolesAsync(target, grants, ct));

        Assert.Equal("Identity.OperationFailed", failure.MessageKey);
        Assert.Equal(2, validations);
        Assert.Empty(fixture.Db.ChangeTracker.Entries<GhaylUser>());
        Assert.Empty(fixture.Db.ChangeTracker.Entries<IdentityUserRole<string>>());
        Assert.Equal(0, await fixture.Db.SaveChangesAsync(ct));
        var remaining = await fixture.Db.UserRoles.AsNoTracking().SingleAsync(ct);
        Assert.Equal(fixture.Admin.Id, remaining.RoleId);
        Assert.Equal(target, remaining.UserId);
        await fixture.Permissions.Received(1).InvalidatePermissionCacheAsync(target, CancellationToken.None);
    }

    private static List<UserRoleDto> Demote() => [new() { RoleName = RoleConstants.Admin, Enabled = false }];

    private sealed class RoleStore : IAsyncDisposable
    {
        private readonly ServiceProvider _services;
        private readonly AsyncServiceScope _scope;
        internal GhaylUser Target { get; } = new() { UserName = "target", NormalizedUserName = "TARGET", IsActive = true };
        internal GhaylRole Admin { get; } = new(RoleConstants.Admin);
        internal IUserPermissionService Permissions { get; } = Substitute.For<IUserPermissionService>();
        internal IUserValidator<GhaylUser> Validator { get; } = Substitute.For<IUserValidator<GhaylUser>>();
        internal IdentityDbContext Db { get; }
        internal IUserRoleService Roles { get; }

        internal RoleStore(string tenant)
        {
            var selection = new StaticMultiTenantContextAccessor<AppTenantInfo>(new(tenant, tenant));
            var actor = Substitute.For<ICurrentUser>();
            actor.GetTenant().Returns(tenant);
            actor.GetUserId().Returns(Guid.NewGuid());
            var options = new DbContextOptionsBuilder<IdentityDbContext>().UseSqlite("Data Source=:memory:").Options;
            Validator.ValidateAsync(Arg.Any<UserManager<GhaylUser>>(), Arg.Any<GhaylUser>()).Returns(IdentityResult.Success);
            var services = new ServiceCollection().AddLogging()
                .AddSingleton<IMultiTenantContextAccessor<AppTenantInfo>>(selection)
                .AddSingleton(actor).AddSingleton(Permissions).AddSingleton(Validator)
                .AddScoped(_ => new IdentityDbContext(selection, options, Options.Create(new DatabaseOptions()),
                    Substitute.For<IHostEnvironment>()))
                .AddScoped<IUserRoleService, UserRoleService>();
            services.AddIdentityCore<GhaylUser>().AddRoles<GhaylRole>().AddEntityFrameworkStores<IdentityDbContext>();
            _services = services.BuildServiceProvider(validateScopes: true);
            _scope = _services.CreateAsyncScope();
            Db = _scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            Roles = _scope.ServiceProvider.GetRequiredService<IUserRoleService>();
        }

        public async ValueTask DisposeAsync()
        {
            await _scope.DisposeAsync();
            await _services.DisposeAsync();
        }

        internal async Task SeedAsync(CancellationToken ct)
        {
            await Db.Database.OpenConnectionAsync(ct);
            await Db.Database.EnsureCreatedAsync(ct);
            Db.AddRange(Admin, Target, new GhaylRole("Editor"), new GhaylRole("Reviewer"),
                new IdentityUserRole<string> { RoleId = Admin.Id, UserId = Target.Id });
            await Db.SaveChangesAsync(ct);
            Db.ChangeTracker.Clear();
        }

        internal async Task AddPeerAsync(CancellationToken ct)
        {
            var peer = new GhaylUser { UserName = "peer", NormalizedUserName = "PEER", IsActive = true };
            Db.AddRange(peer, new IdentityUserRole<string> { RoleId = Admin.Id, UserId = peer.Id });
            await Db.SaveChangesAsync(ct);
        }
    }
}
