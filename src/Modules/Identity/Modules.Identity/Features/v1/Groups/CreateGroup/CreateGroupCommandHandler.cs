using System.Net;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.v1.Groups.CreateGroup;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Localization;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Identity.Features.v1.Groups.CreateGroup;

public sealed class CreateGroupCommandHandler(IdentityDbContext dbContext, ICurrentUser currentUser)
    : ICommandHandler<CreateGroupCommand, GroupDto>
{
    public async ValueTask<GroupDto> Handle(CreateGroupCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return await GroupWrite.SaveAsync(dbContext, async token =>
        {
            var actor = GroupWrite.Actor(dbContext, currentUser).AuditId;
            if (await GroupViews.Visible(dbContext).AnyAsync(group => group.Name == command.Name, token)
                .ConfigureAwait(false))
            {
                throw new CustomException("Group name already exists.", errors: null, statusCode: HttpStatusCode.Conflict)
                    .Localized<IdentityResources>("Identity.GroupNameAlreadyExists", command.Name);
            }

            var requested = command.RoleIds?.Distinct(StringComparer.Ordinal).ToArray() ?? [];
            var ids = new List<string>();
            var names = new List<string>();
            if (requested.Length > 0)
            {
                var roles = await dbContext.Roles.Where(role => requested.Contains(role.Id))
                    .OrderBy(role => role.Id).Select(role => new { role.Id, role.Name })
                    .ToListAsync(token).ConfigureAwait(false);
                foreach (var role in roles)
                {
                    ids.Add(role.Id);
                    names.Add(role.Name ?? role.Id);
                }

                var missing = requested.Except(ids, StringComparer.Ordinal).ToArray();
                if (missing.Length > 0)
                {
                    throw new NotFoundException("One or more roles were not found.")
                        .Localized<IdentityResources>("Identity.RolesNotFoundWithIds", string.Join(", ", missing));
                }
            }

            var group = Group.Create(command.Name, command.Description, command.IsDefault, createdBy: actor);
            foreach (var roleId in ids)
            {
                group.GroupRoles.Add(GroupRole.Create(group.Id, roleId));
            }

            dbContext.Groups.Add(group);
            return new GroupDto
            {
                Id = group.Id,
                Name = group.Name,
                Description = group.Description,
                IsDefault = group.IsDefault,
                IsSystemGroup = group.IsSystemGroup,
                MemberCount = 0,
                RoleIds = ids.AsReadOnly(),
                RoleNames = names.AsReadOnly(),
                CreatedAt = group.CreatedOnUtc
            };
        }, cancellationToken).ConfigureAwait(false);
    }
}
