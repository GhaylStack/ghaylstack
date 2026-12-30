using FluentValidation;
using GhaylStack.Modules.Chat.Contracts.v1.Queries;

namespace GhaylStack.Modules.Chat.Features.v1.Messages.ListChannelMessages;

public sealed class ListChannelMessagesQueryValidator : AbstractValidator<ListChannelMessagesQuery>
{
    public ListChannelMessagesQueryValidator()
    {
        RuleFor(query => query.ChannelId).NotEmpty();
        RuleFor(query => query.PageSize).WithinChatPageSizeLimits();
    }
}
