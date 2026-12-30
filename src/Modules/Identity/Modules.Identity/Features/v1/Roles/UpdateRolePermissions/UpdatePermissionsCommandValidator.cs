using FluentValidation;
using GhaylStack.Modules.Identity.Contracts.v1.Roles.UpdatePermissions;

namespace GhaylStack.Modules.Identity.Features.v1.Roles.UpdateRolePermissions;

public sealed class UpdatePermissionsCommandValidator : AbstractValidator<UpdatePermissionsCommand>
{
    public UpdatePermissionsCommandValidator()
    {
        RuleFor(static command => command.RoleId).NotEmpty();

        // An empty permission list is a valid replacement.
        RuleFor(static command => command.Permissions).NotNull();
    }
}
