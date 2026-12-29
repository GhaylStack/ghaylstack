using System.Linq.Expressions;
using FluentValidation;
using GhaylStack.Framework.Persistence;
using GhaylStack.Modules.Multitenancy.Contracts;
using GhaylStack.Modules.Multitenancy.Contracts.v1.CreateTenant;
using GhaylStack.Modules.Multitenancy.Localization;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Multitenancy.Features.v1.CreateTenant;

public sealed class CreateTenantCommandValidator : AbstractValidator<CreateTenantCommand>
{
    private const int MinimumPasswordLength = 8;

    public CreateTenantCommandValidator(
        ITenantService tenantService,
        IConnectionStringValidator connectionStringValidator,
        IStringLocalizer<MultitenancyResources> localizer)
    {
        ArgumentNullException.ThrowIfNull(tenantService);
        ArgumentNullException.ThrowIfNull(connectionStringValidator);
        ArgumentNullException.ThrowIfNull(localizer);

        RequireAvailable(tenant => tenant.Id, tenantService.ExistsWithIdAsync, localizer);
        RequireAvailable(tenant => tenant.Name, tenantService.ExistsWithNameAsync, localizer);

        RuleFor(tenant => tenant.ConnectionString)
            .Cascade(CascadeMode.Stop)
            .Must(value => string.IsNullOrWhiteSpace(value) || connectionStringValidator.TryValidate(value))
            .WithMessage(_ => localizer["Validation.ConnectionStringInvalid"]);

        RuleFor(tenant => tenant.AdminEmail)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .EmailAddress();
        RuleFor(tenant => tenant.AdminPassword)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .MinimumLength(MinimumPasswordLength)
            .WithMessage(_ => localizer["Validation.AdminPasswordMinLength"]);

        RuleFor(tenant => tenant.PlanKey).OptionalPlanKey(localizer);
    }

    private void RequireAvailable(
        Expression<Func<CreateTenantCommand, string>> field,
        Func<string, CancellationToken, Task<bool>> exists,
        IStringLocalizer<MultitenancyResources> messages)
    {
        RuleFor(field)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .MustAsync(async (value, token) => !await exists(value, token).ConfigureAwait(false))
            .WithMessage((_, value) => messages["Validation.TenantAlreadyExists", value]);
    }
}
