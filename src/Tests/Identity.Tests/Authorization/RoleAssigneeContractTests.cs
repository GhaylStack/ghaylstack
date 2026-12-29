using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Features.v1.Roles;
using Microsoft.AspNetCore.Identity;
using NSubstitute;
using Xunit;

namespace GhaylStack.Modules.Identity.Tests.Authorization;

public sealed class RoleAssigneeContractTests
{
    [Fact]
    public async Task DirectAndInheritedAssigneesAreInvalidatedJustOnce()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var other = Guid.NewGuid();
        IdentityUserRole<string>[] direct =
        [
            new() { RoleId = "target", UserId = "direct" },
            new() { RoleId = "target", UserId = "both" },
            new() { RoleId = "unrelated", UserId = "outsider" }
        ];
        GroupRole[] groups =
        [
            GroupRole.Create(first, "target"),
            GroupRole.Create(second, "target"),
            GroupRole.Create(other, "unrelated")
        ];
        UserGroup[] members =
        [
            UserGroup.Create("both", first),
            UserGroup.Create("group", first),
            UserGroup.Create("group", second),
            UserGroup.Create("outsider", other)
        ];

        var users = RoleAssignees.Query("target", direct.AsQueryable(), groups.AsQueryable(), members.AsQueryable())
            .ToArray();
        var permissions = Substitute.For<IUserPermissionService>();
        await RoleAssignees.InvalidateAsync(users, permissions);

        Assert.Equal(3, permissions.ReceivedCalls().Count());
        await permissions.Received(1).InvalidatePermissionCacheAsync("direct", CancellationToken.None);
        await permissions.Received(1).InvalidatePermissionCacheAsync("group", CancellationToken.None);
        await permissions.Received(1).InvalidatePermissionCacheAsync("both", CancellationToken.None);
    }

    [Fact]
    public async Task ACacheFailureDoesNotSkipTheRemainingAssignees()
    {
        var permissions = Substitute.For<IUserPermissionService>();
        var failure = new InvalidOperationException("Synthetic cache failure.");
        permissions.InvalidatePermissionCacheAsync("first", CancellationToken.None).Returns(Task.FromException(failure));

        var error = await Assert.ThrowsAsync<AggregateException>(
            () => RoleAssignees.InvalidateAsync(["first", "second"], permissions));

        Assert.Same(failure, Assert.Single(error.InnerExceptions));
        await permissions.Received(1).InvalidatePermissionCacheAsync("second", CancellationToken.None);
    }
}
