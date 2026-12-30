#nullable enable

using FluentValidation;
using GhaylStack.Framework.Web.Validation;
using GhaylStack.Modules.Identity.Contracts.v1.Roles.UpdatePermissions;

namespace GhaylStack.Modules.Identity.Features.v1.Roles.UpdateRolePermissions;

public sealed class UpdatePermissionsCommandValidator : AbstractValidator<UpdatePermissionsCommand>
{
    public UpdatePermissionsCommandValidator()
    {
        CommandFields.RequireText(this, static command => command.RoleId);
        RuleFor(static command => command.Permissions).NotNull();
    }
}
