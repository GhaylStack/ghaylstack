using FluentValidation;
using GhaylStack.Modules.Chat.Contracts.v1.Queries;

namespace GhaylStack.Modules.Chat.Features.v1.Search;

public sealed class SearchMessagesQueryValidator : AbstractValidator<SearchMessagesQuery>
{
    private const int QueryLimit = 500;
    private const int MaximumResults = 100;

    public SearchMessagesQueryValidator()
    {
        RuleFor(search => search.Q).NotEmpty().MaximumLength(QueryLimit);
        RuleFor(search => search.Page).GreaterThanOrEqualTo(1);
        RuleFor(search => search.PageSize).InclusiveBetween(1, MaximumResults);
    }
}
