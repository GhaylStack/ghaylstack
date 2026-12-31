using FluentValidation;
using GhaylStack.Modules.Files.Contracts.v1.Queries;

namespace GhaylStack.Modules.Files.Features.v1.ListSharedFiles;

public sealed class ListSharedFilesQueryValidator : AbstractValidator<ListSharedFilesQuery>
{
    public ListSharedFilesQueryValidator()
    {
        FileListPaging.Active.Apply(
            RuleFor(static query => query.Page),
            RuleFor(static query => query.PageSize));
    }
}
