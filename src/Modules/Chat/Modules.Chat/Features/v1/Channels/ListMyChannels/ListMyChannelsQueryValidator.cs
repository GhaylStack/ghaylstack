using FluentValidation;
using GhaylStack.Modules.Chat.Contracts.v1.Queries;

namespace GhaylStack.Modules.Chat.Features.v1.Channels.ListMyChannels;

public sealed class ListMyChannelsQueryValidator : AbstractValidator<ListMyChannelsQuery>
{
    public ListMyChannelsQueryValidator()
    {
        RuleFor(static query => query.Page).GreaterThanOrEqualTo(1);
        RuleFor(static query => query.PageSize).InclusiveBetween(1, 200);
    }
}
