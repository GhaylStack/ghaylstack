using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Identity.Contracts.Authorization;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Groups.AddUsersToGroup;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Localization;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Identity.Features.v1.Groups.AddUsersToGroup;

public sealed class AddUsersToGroupCommandHandler(
    IdentityDbContext dbContext, ICurrentUser currentUser, IUserPermissionService userPermissionService)
    : ICommandHandler<AddUsersToGroupCommand, AddUsersToGroupResponse>
{
    public async ValueTask<AddUsersToGroupResponse> Handle(
        AddUsersToGroupCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(command.UserIds);
        var requested = command.UserIds.Distinct(StringComparer.Ordinal).ToArray();
        var change = await GroupWrite.SaveAsync(dbContext, async token =>
        {
            var actor = await GroupWrite.AuthorizedActorAsync(
                dbContext, currentUser, userPermissionService, IdentityPermissions.Groups.ManageMembers, token)
                .ConfigureAwait(false);
            if (!await GroupViews.Visible(dbContext).AnyAsync(g => g.Id == command.GroupId, token).ConfigureAwait(false))
            {
                throw GroupViews.Missing(command.GroupId);
            }

            var users = await dbContext.Users.Where(user => requested.Contains(user.Id))
                .Select(user => user.Id).ToListAsync(token).ConfigureAwait(false);
            var missing = requested.Except(users, StringComparer.Ordinal).ToArray();
            if (missing.Length > 0)
            {
                throw new NotFoundException("One or more users were not found.")
                    .Localized<IdentityResources>("Identity.UsersNotFound", string.Join(", ", missing));
            }

            var members = await dbContext.UserGroups
                .Where(link => link.GroupId == command.GroupId && requested.Contains(link.UserId))
                .OrderBy(link => link.UserId)
                .Select(link => link.UserId)
                .ToListAsync(token).ConfigureAwait(false);

            var added = requested.Except(members, StringComparer.Ordinal).ToArray();
            foreach (var id in added)
            {
                token.ThrowIfCancellationRequested();
                dbContext.UserGroups.Add(UserGroup.Create(id, command.GroupId, actor));
            }

            return (Added: added, Existing: members);
        }, cancellationToken).ConfigureAwait(false);

        await GroupWrite.InvalidateAsync(userPermissionService, change.Added).ConfigureAwait(false);
        return new AddUsersToGroupResponse(change.Added.Length, change.Existing);
    }
}
