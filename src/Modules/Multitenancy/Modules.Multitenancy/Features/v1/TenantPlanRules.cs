using System.Text.RegularExpressions;
using FluentValidation;
using GhaylStack.Modules.Multitenancy.Localization;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Multitenancy.Features.v1;

internal static partial class TenantPlanRules
{
    internal static void OptionalPlanKey<T>(
        this IRuleBuilderInitial<T, string?> field,
        IStringLocalizer<MultitenancyResources> messages)
    {
        field.Must(value => string.IsNullOrWhiteSpace(value) || PlanKey().IsMatch(value))
            .WithMessage(_ => messages["Validation.PlanKeySlug"]);
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,62}[a-z0-9]$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex PlanKey();
}
