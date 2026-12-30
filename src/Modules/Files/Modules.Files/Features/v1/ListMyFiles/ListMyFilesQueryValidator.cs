using FluentValidation;
using GhaylStack.Modules.Files.Contracts.v1.Queries;

namespace GhaylStack.Modules.Files.Features.v1.ListMyFiles;

public sealed class ListMyFilesQueryValidator : AbstractValidator<ListMyFilesQuery>
{
    public ListMyFilesQueryValidator()
    {
        FileListPaging.Active.Apply(
            RuleFor(static query => query.Page),
            RuleFor(static query => query.PageSize));
    }
}
