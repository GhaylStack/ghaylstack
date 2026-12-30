using FluentValidation;
using GhaylStack.Modules.Catalog.Contracts.v1.Categories;

namespace GhaylStack.Modules.Catalog.Features.v1.Categories.CreateCategory;

public sealed class CreateCategoryCommandValidator : AbstractValidator<CreateCategoryCommand>
{
    public CreateCategoryCommandValidator()
    {
        this.RequireText(category => category.Name, maxLength: 128);
        RuleFor(category => category.Description).MaximumLength(1024);
    }
}
