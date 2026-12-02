using FluentValidation;
using GhaylStack.Modules.Organizations.Contracts.v1;
using GhaylStack.Modules.Organizations.Localization;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Organizations.Features.v1.SaveUnitType;

public sealed class SaveUnitTypeCommandValidator : AbstractValidator<SaveUnitTypeCommand>
{
    public SaveUnitTypeCommandValidator(IStringLocalizer<OrganizationsResources> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(160).WithName(localizer["Organizations.Field.Name"]);
        RuleFor(x => x.ArabicName).MaximumLength(160).WithName(localizer["Organizations.Field.ArabicName"]);
    }
}
