using System.Net;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Groups.UpdateGroup;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Features.v1.Groups.UpdateGroup;
using GhaylStack.Modules.Identity.Localization;
using GhaylStack.Modules.Identity.Services;
using Identity.Tests.Support;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Identity.Tests.Handlers;

public sealed class GroupRoleMutationAcceptanceTests : IAsyncLifetime
{
    private readonly IdentityAcceptanceStore _store = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private readonly ICurrentUser _actor = Substitute.For<ICurrentUser>();
    private readonly IUserPermissionService _permissions = Substitute.For<IUserPermissionService>();
    private readonly Group _team = Group.Create("Review", "before", createdBy: "founder");
    private readonly Group _system = Group.Create("Default", isDefault: true, isSystemGroup: true);
    private readonly GhaylRole _keep = new("Reader") { Id = "reader" };
    private readonly GhaylRole _remove = new("Editor") { Id = "editor" };
    private readonly GhaylRole _add = new("Reporter") { Id = "reporter" };

    public async ValueTask InitializeAsync()
    {
        await _store.InitializeAsync();
        _actor.GetUserId().Returns(Guid.NewGuid());
        await using var db = _store.Open();
        db.AddRange(_team, _system, _keep, _remove, _add,
            GroupRole.Create(_team.Id, _keep.Id), GroupRole.Create(_team.Id, _remove.Id),
            GroupRole.Create(_system.Id, _keep.Id),
            new GhaylRoleClaim { RoleId = _remove.Id, ClaimType = ClaimConstants.Permission, ClaimValue = "review.edit" },
            new GhaylRoleClaim { RoleId = _add.Id, ClaimType = ClaimConstants.Permission, ClaimValue = "review.report" });
        foreach (var member in new[] { "one", "two", "other" })
        {
            db.Add(new GhaylUser { Id = member, UserName = member, IsActive = true });
            db.Add(UserGroup.Create(member, member == "other" ? _system.Id : _team.Id, "founder"));
        }

        await db.SaveChangesAsync(_ct);
    }

    public ValueTask DisposeAsync() => _store.DisposeAsync();

    [Fact]
    public async Task ReplacementKeepsExistingLinksAndInvalidatesOnlyCurrentMembersAfterCommit()
    {
        await using var db = _store.Open();
        var existing = await db.GroupRoles.SingleAsync(link => link.GroupId == _team.Id && link.RoleId == _keep.Id, _ct);
        var handler = new UpdateGroupCommandHandler(db, _actor, _permissions);
        List<string> evictions = [];
        _permissions.InvalidatePermissionCacheAsync(Arg.Any<string>(), _ct).Returns(call =>
        {
            Assert.Null(db.Database.CurrentTransaction);
            evictions.Add(call.Arg<string>());
            return Task.CompletedTask;
        });

        var command = new UpdateGroupCommand(_team.Id, "  RevIew  ", "after", true, [_add.Id, _keep.Id, _add.Id]);
        var result = await handler.Handle(command, _ct);
        Assert.Equal(_team.Id, result.Id);
        Assert.Equal(command.Name, result.Name);
        Assert.Equal(command.Description, result.Description);
        Assert.True(result.IsDefault);
        Assert.False(result.IsSystemGroup);
        Assert.Equal(_team.CreatedOnUtc, result.CreatedAt);
        Assert.Equal(2, result.MemberCount);
        Assert.Equal(["reader", "reporter"], result.RoleIds!.Order(StringComparer.Ordinal));
        Assert.Equal(["Reader", "Reporter"], result.RoleNames!.Order(StringComparer.Ordinal));
        Assert.True(Assert.IsAssignableFrom<ICollection<string>>(result.RoleIds).IsReadOnly);
        Assert.True(Assert.IsAssignableFrom<ICollection<string>>(result.RoleNames).IsReadOnly);
        Assert.Equal(EntityState.Unchanged, db.Entry(existing).State);
        Assert.Equal(["one", "two"], evictions.Order(StringComparer.Ordinal));

        var sameRoles = command with { Description = "metadata only", RoleIds = [_keep.Id, _add.Id] };
        var metadata = await handler.Handle(sameRoles, _ct);
        Assert.Equal(2, metadata.MemberCount);
        Assert.Equal(["one", "two"], evictions.Order(StringComparer.Ordinal));

        await using var reader = _store.Open();
        var persisted = await reader.Groups.SingleAsync(team => team.Id == _team.Id, _ct);
        Assert.Equal(command.Name, persisted.Name);
        Assert.Equal(sameRoles.Description, persisted.Description);
        Assert.Equal("founder", persisted.CreatedBy);
        Assert.Equal(_actor.GetUserId().ToString(), persisted.LastModifiedBy);
        Assert.NotNull(persisted.LastModifiedOnUtc);
        Assert.True(persisted.IsDefault);
        Assert.True(await reader.Groups.AnyAsync(team => team.Id == _system.Id && team.IsDefault && team.IsSystemGroup, _ct));
        Assert.Equal(["reader", "reporter"], await RoleIdsAsync(reader));
        Assert.Equal(2, await reader.UserGroups.CountAsync(link => link.GroupId == _team.Id && link.AddedBy == "founder", _ct));
        Assert.Equal(_keep.Id, (await reader.GroupRoles.SingleAsync(link => link.GroupId == _system.Id, _ct)).RoleId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NullAndEmptyBothClearAssignmentsAndRetryOnlyAFailedMember(bool omitRoles)
    {
        await using var db = _store.Open();
        var handler = new UpdateGroupCommandHandler(db, _actor, _permissions);
        var command = new UpdateGroupCommand(_team.Id, _team.Name, null, false, omitRoles ? null : []);
        _permissions.InvalidatePermissionCacheAsync("one", _ct)
            .Returns(Task.FromException(new IOException("Temporary cache outage.")), Task.CompletedTask);

        var result = await handler.Handle(command, _ct);
        Assert.Empty(result.RoleIds!);
        Assert.Empty(result.RoleNames!);
        Assert.Equal(2, result.MemberCount);
        await _permissions.Received(2).InvalidatePermissionCacheAsync("one", _ct);
        await _permissions.Received(1).InvalidatePermissionCacheAsync("two", _ct);
        await _permissions.DidNotReceive().InvalidatePermissionCacheAsync("other", Arg.Any<CancellationToken>());
        await using var reader = _store.Open();
        Assert.Empty(await RoleIdsAsync(reader));
    }

    [Fact]
    public async Task FailedSaveRollsBackLinksAndMetadataWithoutInvalidation()
    {
        await using var db = _store.Open();
        var handler = new UpdateGroupCommandHandler(db, _actor, _permissions);
        var command = new UpdateGroupCommand(_team.Id, "replacement", null, true, [_add.Id]);
        // Throw after EF has sent the statements, before the handler can commit.
        db.SavedChanges += (_, _) => throw new DbUpdateException("Injected storage failure.");
        await Assert.ThrowsAsync<DbUpdateException>(() => handler.Handle(command, _ct).AsTask());
        Assert.Empty(_permissions.ReceivedCalls());
        await using var reader = _store.Open();
        Assert.Equal(["editor", "reader"], await RoleIdsAsync(reader));
        var persisted = await reader.Groups.SingleAsync(team => team.Id == _team.Id, _ct);
        Assert.Equal(_team.Name, persisted.Name);
        Assert.Null(persisted.LastModifiedBy);
    }

    [Fact]
    public async Task PersistentInvalidationFailureIsReportedAfterCommitAndDoesNotSkipPeers()
    {
        await using var db = _store.Open();
        var handler = new UpdateGroupCommandHandler(db, _actor, _permissions);
        var command = new UpdateGroupCommand(_team.Id, _team.Name, null, true, [_add.Id]);
        var failure = new IOException("Persistent cache outage.");
        _permissions.InvalidatePermissionCacheAsync("one", _ct).Returns(_ => Task.FromException(failure));

        var observed = await Assert.ThrowsAsync<IOException>(() => handler.Handle(command, _ct).AsTask());
        Assert.Same(failure, observed);
        await _permissions.Received(2).InvalidatePermissionCacheAsync("one", _ct);
        await _permissions.Received(1).InvalidatePermissionCacheAsync("two", _ct);
        await using var reader = _store.Open();
        Assert.Equal(["reporter"], await RoleIdsAsync(reader));
        Assert.True(await reader.Groups.AnyAsync(team => team.Id == _team.Id && team.IsDefault, _ct));

        // A replay now has no role delta. It cannot prove recovery of the failed eviction.
        _permissions.ClearReceivedCalls();
        await new UpdateGroupCommandHandler(reader, _actor, _permissions).Handle(command, _ct);
        Assert.Empty(_permissions.ReceivedCalls());
    }

    [Fact]
    public async Task TenantAndSystemRestrictionsPrecedeNameConflictsAndMissingRoles()
    {
        var foreignTeam = Group.Create("Outside");
        var foreignRole = new GhaylRole("External") { Id = "external" };
        await using (var other = _store.Open("globex"))
        {
            other.AddRange(foreignTeam, foreignRole);
            await other.SaveChangesAsync(_ct);
        }

        await using var db = _store.Open();
        db.SavingChanges += (_, _) => throw new InvalidOperationException("Unexpected save.");
        var handler = new UpdateGroupCommandHandler(db, _actor, _permissions);
        var command = new UpdateGroupCommand(foreignTeam.Id, _system.Name, null, true,
            [foreignRole.Id, _keep.Id, "missing", foreignRole.Id, "missing"]);
        async Task UpdateAsync(UpdateGroupCommand update) => await handler.Handle(update, _ct);
        var hidden = await Assert.ThrowsAsync<NotFoundException>(() => UpdateAsync(command));
        Assert.Equal("Identity.GroupNotFound", hidden.MessageKey);
        Assert.Equal(foreignTeam.Id, Assert.Single(hidden.MessageArgs));

        var system = await Assert.ThrowsAsync<ForbiddenException>(() =>
            UpdateAsync(command with { Id = _system.Id, Name = _team.Name }));
        Assert.Equal("Identity.SystemGroupsCannotBeModified", system.MessageKey);
        var conflict = await Assert.ThrowsAsync<CustomException>(() =>
            UpdateAsync(command with { Id = _team.Id }));
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal("Identity.GroupNameAlreadyExists", conflict.MessageKey);
        Assert.Equal(_system.Name, Assert.Single(conflict.MessageArgs));

        var roles = await Assert.ThrowsAsync<NotFoundException>(() =>
            UpdateAsync(command with { Id = _team.Id, Name = _team.Name }));
        Assert.Equal("Identity.RolesNotFoundWithIds", roles.MessageKey);
        Assert.Equal("external, missing", Assert.Single(roles.MessageArgs));
        Assert.All(new CustomException[] { hidden, system, conflict, roles },
            error => Assert.Equal(typeof(IdentityResources), error.ResourceSource));
        Assert.False(db.ChangeTracker.HasChanges());
        Assert.Empty(_permissions.ReceivedCalls());
        Assert.Equal(["editor", "reader"], await RoleIdsAsync(db));
    }

    [Fact]
    public async Task ASecondWorkerDeniesTheRemovedPermissionOnItsFirstNewRequest()
    {
        var shared = new SharedStore(Options.Create(new MemoryDistributedCacheOptions()));
        await using var writer = CreateWorker(shared);
        await using var peer = CreateWorker(shared);

        // Both workers resolve the same membership before either sees a change.
        Assert.True(await CanEditAsync(writer));
        Assert.True(await CanEditAsync(peer));
        await DropEditorAsync(writer);

        Assert.False(await CanEditAsync(writer));
        Assert.False(await CanEditAsync(peer));
    }

    [Fact]
    public async Task AFailedEvictionFollowedByAnIdenticalReplayCannotKeepAuthorizingEdits()
    {
        await using var worker = CreateWorker();
        Assert.True(await CanEditAsync(worker));
        var failure = new IOException("Persistent invalidation failure.");
        _permissions.InvalidatePermissionCacheAsync("one", _ct).Returns(_ => Task.FromException(failure));
        var observed = await Assert.ThrowsAsync<IOException>(() => DropEditorAsync(worker, _permissions));
        Assert.Same(failure, observed);
        await using (var reader = _store.Open())
        {
            Assert.Equal(["reader"], await RoleIdsAsync(reader));
        }

        // Restore the real permission service for the identical command and
        // for the next authorization decision, each in a fresh request scope.
        await DropEditorAsync(worker);
        Assert.False(await CanEditAsync(worker));
    }

    private async Task DropEditorAsync(IServiceProvider worker, IUserPermissionService? eviction = null)
    {
        await using var scope = worker.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var handler = new UpdateGroupCommandHandler(services.GetRequiredService<IdentityDbContext>(), _actor,
            eviction ?? services.GetRequiredService<IUserPermissionService>());
        await handler.Handle(new UpdateGroupCommand(_team.Id, _team.Name, null, false, [_keep.Id]), _ct);
    }

    private async Task<bool> CanEditAsync(IServiceProvider worker)
    {
        await using var scope = worker.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IUserPermissionService>()
            .HasPermissionAsync("one", "review.edit", _ct);
    }

    // A separate concrete type enables HybridCache's distributed path. Both
    // providers share the same bytes but retain independent local cache layers.
    private sealed class SharedStore(IOptions<MemoryDistributedCacheOptions> options) : MemoryDistributedCache(options);

    private ServiceProvider CreateWorker(IDistributedCache? shared = null)
    {
        var services = new ServiceCollection().AddLogging()
            .AddSingleton<IMultiTenantContextAccessor<AppTenantInfo>>(
                new StaticMultiTenantContextAccessor<AppTenantInfo>(new("acme", "acme")))
            .AddSingleton(Substitute.For<IHttpContextAccessor>())
            .AddScoped(_ => _store.Open())
            .AddScoped<IUserPermissionService, UserPermissionService>();
        if (shared is not null) services.AddSingleton(shared);
        services.AddHybridCache();
        services.AddIdentityCore<GhaylUser>().AddRoles<GhaylRole>().AddEntityFrameworkStores<IdentityDbContext>();
        return services.BuildServiceProvider(validateScopes: true);
    }

    [Fact]
    public async Task SuccessfulChangeRemovesPreviouslyCachedGroupPermissionsForAllMembers()
    {
        await using var provider = CreateWorker();
        await using var scope = provider.CreateAsyncScope();
        var permissions = scope.ServiceProvider.GetRequiredService<IUserPermissionService>();
        var members = new[] { "one", "two" };
        foreach (var member in members)
        {
            Assert.True(await permissions.HasPermissionAsync(member, "review.edit", _ct));
            Assert.False(await permissions.HasPermissionAsync(member, "review.report", _ct));
        }

        var handler = new UpdateGroupCommandHandler(scope.ServiceProvider.GetRequiredService<IdentityDbContext>(),
            _actor, permissions);
        await handler.Handle(new UpdateGroupCommand(_team.Id, _team.Name, null, false, [_add.Id]), _ct);
        await using var fresh = provider.CreateAsyncScope();
        var reader = fresh.ServiceProvider.GetRequiredService<IUserPermissionService>();
        foreach (var member in members)
        {
            Assert.False(await reader.HasPermissionAsync(member, "review.edit", _ct));
            Assert.True(await reader.HasPermissionAsync(member, "review.report", _ct));
        }

        Assert.False(await reader.HasPermissionAsync("other", "review.report", _ct));
    }

    private Task<string[]> RoleIdsAsync(IdentityDbContext db) => db.GroupRoles
        .Where(link => link.GroupId == _team.Id).OrderBy(link => link.RoleId)
        .Select(link => link.RoleId).ToArrayAsync(_ct);
}
