using FluentValidation;
using GhaylStack.Modules.Files.Contracts.v1.Queries;

namespace GhaylStack.Modules.Files.Features.v1.ListMyFiles;

public sealed class ListMyFilesQueryValidator : AbstractValidator<ListMyFilesQuery>
{
    public ListMyFilesQueryValidator()
    {
        RuleFor(static query => query.Page).GreaterThanOrEqualTo(1);
        RuleFor(static query => query.PageSize).InclusiveBetween(1, 100);
    }
}
