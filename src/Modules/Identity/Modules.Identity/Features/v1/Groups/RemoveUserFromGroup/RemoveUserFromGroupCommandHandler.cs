using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Groups.RemoveUserFromGroup;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Localization;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Identity.Features.v1.Groups.RemoveUserFromGroup;

public sealed class RemoveUserFromGroupCommandHandler(
    IdentityDbContext dbContext, IUserPermissionService userPermissionService)
    : ICommandHandler<RemoveUserFromGroupCommand, Unit>
{
    public async ValueTask<Unit> Handle(RemoveUserFromGroupCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var removed = await GroupWrite.SaveAsync(dbContext, async token =>
        {
            var target = await (
                from link in dbContext.UserGroups
                join active in GroupViews.Visible(dbContext) on link.GroupId equals active.Id
                where link.GroupId == command.GroupId && link.UserId == command.UserId
                select new { Link = link, active.IsDefault })
                .AsTracking().SingleOrDefaultAsync(token).ConfigureAwait(false);

            if (target is null)
            {
                throw new NotFoundException("User is not a member of this group.")
                    .Localized<IdentityResources>("Identity.UserNotMemberOfGroup", command.UserId, command.GroupId);
            }

            if (target.IsDefault)
            {
                throw new ForbiddenException("Membership in a default group is required.")
                    .Localized<IdentityResources>("Identity.CannotRemoveFromDefaultGroup");
            }

            dbContext.UserGroups.Remove(target.Link);
            return target.Link.UserId;
        }, cancellationToken).ConfigureAwait(false);

        await GroupWrite.InvalidateAsync(userPermissionService, [removed]).ConfigureAwait(false);
        return default;
    }
}
