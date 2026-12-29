using FluentValidation;
using GhaylStack.Modules.Catalog.Contracts.v1.Brands;

namespace GhaylStack.Modules.Catalog.Features.v1.Brands.UpdateBrand;

public sealed class UpdateBrandCommandValidator : AbstractValidator<UpdateBrandCommand>
{
    public UpdateBrandCommandValidator()
    {
        RuleFor(brand => brand.BrandId).NotEmpty();
        this.CheckListing(brand => brand.Name, brand => brand.Description);
        RuleFor(brand => brand.LogoUrl).MaximumLength(512);
    }
}
