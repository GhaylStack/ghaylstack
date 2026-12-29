using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Features.v1;

internal static class IdentityRules
{
    internal static void RequireUserId<T, TId>(
        this IRuleBuilderInitial<T, TId> id,
        IStringLocalizer<SharedResources> messages) =>
        id.NotEmpty().WithMessage(_ => messages["Validation.UserIdRequired"]);

    internal static void LimitRevocationReason<T>(
        this IRuleBuilderInitial<T, string?> reason,
        IStringLocalizer<SharedResources>? messages)
    {
        const string key = "Validation.ReasonMaxLength";
        reason.MaximumLength(500).WithMessage(_ => messages?[key].Value ?? key);
    }
}
