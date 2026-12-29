using FluentValidation;
using GhaylStack.Modules.Catalog.Contracts.v1.Categories;

namespace GhaylStack.Modules.Catalog.Features.v1.Categories.UpdateCategory;

public sealed class UpdateCategoryCommandValidator : AbstractValidator<UpdateCategoryCommand>
{
    public UpdateCategoryCommandValidator()
    {
        RuleFor(category => category.CategoryId).NotEmpty();
        this.CheckListing(category => category.Name, category => category.Description);
    }
}
