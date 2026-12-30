using FluentValidation;
using GhaylStack.Modules.Catalog.Contracts.v1.Categories;

namespace GhaylStack.Modules.Catalog.Features.v1.Categories.CreateCategory;

public sealed class CreateCategoryCommandValidator : AbstractValidator<CreateCategoryCommand>
{
    public CreateCategoryCommandValidator()
    {
        RuleFor(static command => command.Name)
            .NotEmpty()
            .MaximumLength(128);
        RuleFor(static command => command.Description).MaximumLength(1024);
    }
}
