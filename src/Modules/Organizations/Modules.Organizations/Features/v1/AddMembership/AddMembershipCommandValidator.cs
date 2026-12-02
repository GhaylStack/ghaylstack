using FluentValidation;
using GhaylStack.Modules.Organizations.Contracts.v1;
using GhaylStack.Modules.Organizations.Localization;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Organizations.Features.v1.AddMembership;

public sealed class AddMembershipCommandValidator : AbstractValidator<AddMembershipCommand>
{
    public AddMembershipCommandValidator(IStringLocalizer<OrganizationsResources> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        RuleFor(x => x.Id).NotEmpty().WithName(localizer["Organizations.Field.Id"]);
        RuleFor(x => x.UserId).NotEmpty().WithName(localizer["Organizations.Field.UserId"]);
        RuleFor(x => x.ValidFromUtc).NotEmpty().WithName(localizer["Organizations.Field.ValidFromUtc"]);
        RuleFor(x => x.ValidUntilUtc).Must((x, end) => end is null || end > x.ValidFromUtc)
            .WithMessage(_ => localizer["Organizations.Period"]);
    }
}
