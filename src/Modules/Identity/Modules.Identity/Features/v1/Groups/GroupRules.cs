using System.Linq.Expressions;
using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Features.v1.Groups;

internal static class GroupRules
{
    internal static void RequireGroupId<T>(
        this IRuleBuilderInitial<T, Guid> id,
        IStringLocalizer<SharedResources> messages) =>
        id.NotEmpty().WithMessage(_ => messages["Validation.GroupIdRequired"]);

    internal static void CheckGroupDetails<T>(
        this AbstractValidator<T> group,
        IStringLocalizer<SharedResources> messages,
        Expression<Func<T, string>> name,
        Expression<Func<T, string?>> description)
    {
        group.RuleFor(name)
            .NotEmpty().WithMessage(_ => messages["Validation.GroupNameRequired"])
            .MaximumLength(256).WithMessage(_ => messages["Validation.GroupNameMaxLength"]);
        group.RuleFor(description)
            .MaximumLength(1024).WithMessage(_ => messages["Validation.DescriptionMaxLength"]);
    }
}
