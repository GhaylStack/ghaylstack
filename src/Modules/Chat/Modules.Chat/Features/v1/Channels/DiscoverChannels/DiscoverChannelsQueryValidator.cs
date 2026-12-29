using FluentValidation;
using GhaylStack.Modules.Chat.Contracts.v1.Queries;

namespace GhaylStack.Modules.Chat.Features.v1.Channels.DiscoverChannels;

public sealed class DiscoverChannelsQueryValidator : AbstractValidator<DiscoverChannelsQuery>
{
    private const int MaximumResults = 200;
    private const int SearchLimit = 200;

    public DiscoverChannelsQueryValidator()
    {
        RuleFor(discovery => discovery.Page).GreaterThanOrEqualTo(1);
        RuleFor(discovery => discovery.PageSize).InclusiveBetween(1, MaximumResults);
        RuleFor(discovery => discovery.Search).MaximumLength(SearchLimit);
    }
}
