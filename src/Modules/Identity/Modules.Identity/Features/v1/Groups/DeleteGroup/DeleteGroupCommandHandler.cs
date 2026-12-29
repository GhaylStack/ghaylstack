using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Identity.Contracts.Authorization;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Groups.DeleteGroup;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Localization;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Identity.Features.v1.Groups.DeleteGroup;

public sealed class DeleteGroupCommandHandler(
    IdentityDbContext dbContext, ICurrentUser currentUser, IUserPermissionService userPermissionService)
    : ICommandHandler<DeleteGroupCommand, Unit>
{
    public async ValueTask<Unit> Handle(DeleteGroupCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var users = await GroupWrite.SaveAsync(dbContext, async token =>
        {
            var actor = await GroupWrite.AuthorizedActorAsync(
                dbContext, currentUser, userPermissionService, IdentityPermissions.Groups.Delete, token)
                .ConfigureAwait(false);

            // Read the protection flag from the current row even when the entity was tracked earlier.
            var target = await dbContext.Groups.AsTracking()
                .Where(group => group.Id == command.Id && !group.IsDeleted)
                .Select(group => new { Entity = group, group.IsSystemGroup })
                .SingleOrDefaultAsync(token).ConfigureAwait(false) ?? throw GroupViews.Missing(command.Id);
            if (target.IsSystemGroup)
            {
                throw new ForbiddenException("System groups cannot be deleted.")
                    .Localized<IdentityResources>("Identity.SystemGroupsCannotBeDeleted");
            }

            var members = await dbContext.UserGroups.Where(link => link.GroupId == command.Id)
                .OrderBy(link => link.UserId).Select(link => link.UserId)
                .ToListAsync(token).ConfigureAwait(false);
            target.Entity.Delete(actor);
            return members;
        }, cancellationToken).ConfigureAwait(false);

        await GroupWrite.InvalidateAsync(userPermissionService, users).ConfigureAwait(false);
        return default;
    }
}
