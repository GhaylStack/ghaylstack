using FluentValidation;
using GhaylStack.Modules.Files.Contracts.v1.Queries;

namespace GhaylStack.Modules.Files.Features.v1.ListTrashedFiles;

public sealed class ListTrashedFilesQueryValidator : AbstractValidator<ListTrashedFilesQuery>
{
    public ListTrashedFilesQueryValidator()
    {
        RuleFor(static query => query.PageNumber).GreaterThanOrEqualTo(1);
        RuleFor(static query => query.PageSize).InclusiveBetween(1, 200);
    }
}
