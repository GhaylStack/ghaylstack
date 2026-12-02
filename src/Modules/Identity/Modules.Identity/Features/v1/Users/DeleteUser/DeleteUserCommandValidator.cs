using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Modules.Identity.Contracts.v1.Users.DeleteUser;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Features.v1.Users.DeleteUser;

public sealed class DeleteUserCommandValidator : AbstractValidator<DeleteUserCommand>
{
    public DeleteUserCommandValidator(IStringLocalizer<SharedResources> localizer)
    {
        RuleFor(x => x.Id)
            .NotEmpty().WithMessage(_ => localizer["Validation.UserIdRequired"]);
    }
}