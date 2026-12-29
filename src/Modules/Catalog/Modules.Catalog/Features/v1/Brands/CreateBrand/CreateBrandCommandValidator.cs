using FluentValidation;
using GhaylStack.Modules.Catalog.Contracts.v1.Brands;

namespace GhaylStack.Modules.Catalog.Features.v1.Brands.CreateBrand;

public sealed class CreateBrandCommandValidator : AbstractValidator<CreateBrandCommand>
{
    public CreateBrandCommandValidator()
    {
        this.CheckListing(brand => brand.Name, brand => brand.Description);
        RuleFor(brand => brand.LogoUrl).MaximumLength(512);
    }
}
