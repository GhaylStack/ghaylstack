using FluentValidation;
using GhaylStack.Modules.Files.Contracts.v1.Queries;

namespace GhaylStack.Modules.Files.Features.v1.ListSharedFiles;

public sealed class ListSharedFilesQueryValidator : AbstractValidator<ListSharedFilesQuery>
{
    public ListSharedFilesQueryValidator()
    {
        RuleFor(static query => query.Page).GreaterThanOrEqualTo(1);
        RuleFor(static query => query.PageSize).InclusiveBetween(1, 100);
    }
}
