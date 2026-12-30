using FluentValidation;
using GhaylStack.Modules.Chat.Contracts.v1.Queries;

namespace GhaylStack.Modules.Chat.Features.v1.Messages.ListMessageReplies;

public sealed class ListMessageRepliesQueryValidator : AbstractValidator<ListMessageRepliesQuery>
{
    public ListMessageRepliesQueryValidator()
    {
        RuleFor(static query => query.ParentMessageId).NotEmpty();
        RuleFor(static query => query.PageSize).InclusiveBetween(1, 200);
    }
}
