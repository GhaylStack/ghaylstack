using System.Data;
using System.Net;
using System.Runtime.ExceptionServices;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Groups.UpdateGroup;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Localization;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Identity.Features.v1.Groups.UpdateGroup;

public sealed class UpdateGroupCommandHandler(
    IdentityDbContext dbContext,
    ICurrentUser currentUser,
    IUserPermissionService userPermissionService) : ICommandHandler<UpdateGroupCommand, GroupDto>
{
    public async ValueTask<GroupDto> Handle(UpdateGroupCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        string[] requested = command.RoleIds?.Distinct(StringComparer.Ordinal).ToArray() ?? [];
        var change = await SaveGroupAsync(command, requested, cancellationToken).ConfigureAwait(false);

        if (change.Members.Length != 0)
        {
            await InvalidateMembersAsync(change.Members, cancellationToken).ConfigureAwait(false);
        }

        return change.Result;
    }

    private async Task<(GroupDto Result, string[] Members)> SaveGroupAsync(
        UpdateGroupCommand command,
        string[] requested,
        CancellationToken ct)
    {
        var database = dbContext.Database;
        if (!database.IsRelational() || database.CurrentTransaction is not null ||
            System.Transactions.Transaction.Current is not null)
        {
            return await ApplyAsync(command, requested, ct).ConfigureAwait(false);
        }

        // The name index is nonunique. Keep the duplicate check and the role
        // snapshot in the same serializable unit as the aggregate write.
        bool retry = false;
        string[] previousMembers = [];
        return await database.CreateExecutionStrategy().ExecuteAsync(async token =>
        {
            if (retry)
            {
                ForgetAttempt(command.Id);
            }

            retry = true;
            var transaction = await database.BeginTransactionAsync(IsolationLevel.Serializable, token)
                .ConfigureAwait(false);
            await using var lifetime = transaction.ConfigureAwait(false);
            var change = await ApplyAsync(command, requested, token).ConfigureAwait(false);
            // A lost acknowledgement of the first commit can turn the retry
            // into a metadata-only change. Keep its invalidation obligations.
            previousMembers = previousMembers.Length == 0
                ? change.Members
                : previousMembers.Union(change.Members, StringComparer.Ordinal).ToArray();
            await transaction.CommitAsync(token).ConfigureAwait(false);
            return (change.Result, previousMembers);
        }, ct).ConfigureAwait(false);
    }

    private void ForgetAttempt(Guid id)
    {
        foreach (var link in dbContext.ChangeTracker.Entries<GroupRole>()
            .Where(entry => entry.Entity.GroupId == id).ToArray())
        {
            link.State = EntityState.Detached;
        }

        var group = dbContext.Groups.Local.FindEntry(id);
        if (group is not null)
        {
            group.State = EntityState.Detached;
        }
    }

    private async Task<(GroupDto Result, string[] Members)> ApplyAsync(
        UpdateGroupCommand command,
        string[] requested,
        CancellationToken ct)
    {
        var group = await dbContext.Groups.SingleOrDefaultAsync(item => item.Id == command.Id, ct)
            .ConfigureAwait(false);
        if (group is null)
        {
            const string key = "Identity.GroupNotFound";
            throw new NotFoundException(key).Localized<IdentityResources>(key, command.Id);
        }

        if (group.IsSystemGroup)
        {
            const string key = "Identity.SystemGroupsCannotBeModified";
            throw new ForbiddenException(key).Localized<IdentityResources>(key);
        }

        if (await dbContext.Groups.AnyAsync(item => item.Id != command.Id && item.Name == command.Name, ct)
            .ConfigureAwait(false))
        {
            const string key = "Identity.GroupNameAlreadyExists";
            throw new CustomException(key, errors: null, statusCode: HttpStatusCode.Conflict)
                .Localized<IdentityResources>(key, command.Name);
        }

        var names = await ValidateRolesAsync(requested, ct).ConfigureAwait(false);
        string modifier = currentUser.GetUserId().ToString();
        bool changed = await ReplaceLinksAsync(group.Id, requested, ct).ConfigureAwait(false);
        group.Update(command.Name, command.Description, modifier);
        group.SetAsDefault(command.IsDefault, modifier);
        await dbContext.SaveChangesAsync(ct).ConfigureAwait(false);

        var members = dbContext.UserGroups.Where(item => item.GroupId == group.Id).Select(item => item.UserId);
        string[] affected = changed ? await members.Distinct().ToArrayAsync(ct).ConfigureAwait(false) : [];
        int count = changed ? affected.Length : await members.CountAsync(ct).ConfigureAwait(false);
        var dto = new GroupDto
        {
            Id = group.Id,
            Name = group.Name,
            Description = group.Description,
            IsDefault = group.IsDefault,
            IsSystemGroup = group.IsSystemGroup,
            CreatedAt = group.CreatedOnUtc,
            RoleIds = Array.AsReadOnly(requested),
            RoleNames = Array.AsReadOnly(names),
            MemberCount = count
        };
        return (dto, affected);
    }

    private async Task<string[]> ValidateRolesAsync(string[] requested, CancellationToken ct)
    {
        if (requested.Length == 0)
        {
            return [];
        }

        var visible = await dbContext.Roles
            .Where(role => requested.Contains(role.Id))
            .Select(role => new { role.Id, role.Name })
            .ToListAsync(ct)
            .ConfigureAwait(false);
        string[] missing = requested.Except(visible.Select(role => role.Id), StringComparer.Ordinal).ToArray();
        if (missing.Length != 0)
        {
            const string key = "Identity.RolesNotFoundWithIds";
            throw new NotFoundException(key).Localized<IdentityResources>(key, string.Join(", ", missing));
        }

        return visible.Select(role => role.Name).OfType<string>().ToArray();
    }

    private async Task<bool> ReplaceLinksAsync(Guid groupId, string[] requested, CancellationToken ct)
    {
        var existing = await dbContext.GroupRoles.Where(link => link.GroupId == groupId)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        var additions = requested.ToHashSet(StringComparer.Ordinal);
        bool removed = false;
        foreach (var link in existing)
        {
            if (!additions.Remove(link.RoleId))
            {
                dbContext.GroupRoles.Remove(link);
                removed = true;
            }
        }

        foreach (string roleId in additions)
        {
            dbContext.GroupRoles.Add(GroupRole.Create(groupId, roleId));
        }

        return removed || additions.Count != 0;
    }

    private async Task InvalidateMembersAsync(string[] members, CancellationToken ct)
    {
        // The write has committed. Visit every member before retrying a failed
        // eviction once. A persistent failure remains visible to the caller.
        var failures = await EvictAsync(members, ct).ConfigureAwait(false);
        if (failures.Count == 0)
        {
            return;
        }

        var unresolved = await EvictAsync(failures.Select(item => item.Member), ct).ConfigureAwait(false);
        if (unresolved.Count == 1)
        {
            ExceptionDispatchInfo.Throw(unresolved[0].Error);
        }

        if (unresolved.Count > 1)
        {
            throw new AggregateException(unresolved.Select(item => item.Error));
        }
    }

    private async Task<List<(string Member, Exception Error)>> EvictAsync(
        IEnumerable<string> members,
        CancellationToken ct)
    {
        List<(string, Exception)> failures = [];
        foreach (string member in members)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await userPermissionService.InvalidatePermissionCacheAsync(member, ct).ConfigureAwait(false);
            }
            catch (Exception error) when (!ct.IsCancellationRequested)
            {
                failures.Add((member, error));
            }
        }

        return failures;
    }
}
