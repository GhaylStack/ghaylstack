using System.Globalization;
using FluentValidation;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Users.ChangePassword;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Features.v1.Users.ChangePassword;

public sealed class ChangePasswordValidator : AbstractValidator<ChangePasswordCommand>
{
    public ChangePasswordValidator(
        IPasswordHistoryService passwordHistoryService,
        ICurrentUser currentUser,
        IStringLocalizer<SharedResources> localizer)
    {
        ArgumentNullException.ThrowIfNull(passwordHistoryService);
        ArgumentNullException.ThrowIfNull(currentUser);

        RuleFor(change => change.Password)
            .NotEmpty().WithMessage(_ => localizer["Validation.CurrentPasswordRequired"]);

        RuleFor(change => change.NewPassword)
            .NotEmpty().WithMessage(_ => localizer["Validation.NewPasswordRequired"])
            .NotEqual(change => change.Password).WithMessage(_ => localizer["Validation.NewPasswordMustDiffer"]);

        When(_ => currentUser.IsAuthenticated(), () =>
        {
            RuleFor(change => change.NewPassword)
                .MustAsync(IsUnusedAsync)
                .WithMessage(_ => localizer["Validation.PasswordRecentlyUsed"]);
        });

        RuleFor(change => change.ConfirmNewPassword)
            .Equal(change => change.NewPassword).WithMessage(_ => localizer["Validation.PasswordsDoNotMatch"]);

        async Task<bool> IsUnusedAsync(string candidate, CancellationToken cancellationToken)
        {
            string actor = currentUser.GetUserId().ToString("D", CultureInfo.InvariantCulture);
            bool used = await passwordHistoryService
                .IsPasswordInHistoryAsync(actor, candidate, cancellationToken)
                .ConfigureAwait(false);
            return !used;
        }
    }
}
