using System;
using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Modules.Identity.Contracts.v1.Roles.GetRoles;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Features.v1.Roles.GetRoles
{
    public sealed class GetRolesQueryValidator : AbstractValidator<GetRolesQuery>
    {
        public GetRolesQueryValidator(IStringLocalizer<SharedResources> localizer)
        {
            // Leave omitted values for the handler to default.
            IdentityPageRules.Apply(
                RuleFor(query => query.PageNumber),
                RuleFor(query => query.PageSize),
                static field => field.GreaterThanOrEqualTo(1),
                localizer);
        }
    }
}

namespace GhaylStack.Modules.Identity.Features.v1
{
    internal static class IdentityPageRules
    {
        // Each caller binds the comparison for its native int or int? properties.
        internal static void Apply<TQuery, TValue>(
            IRuleBuilder<TQuery, TValue> pageNumber,
            IRuleBuilder<TQuery, TValue> pageSize,
            Func<IRuleBuilder<TQuery, TValue>, IRuleBuilderOptions<TQuery, TValue>> minimum,
            IStringLocalizer<SharedResources> localizer)
        {
            minimum(pageNumber).WithMessage(_ => localizer["Validation.PageNumberMinimum"].Value);
            minimum(pageSize).WithMessage(_ => localizer["Validation.PageSizeMinimum"].Value);
        }
    }
}
