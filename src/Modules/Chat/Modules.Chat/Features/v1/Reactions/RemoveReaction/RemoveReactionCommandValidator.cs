using FluentValidation;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;

namespace GhaylStack.Modules.Chat.Features.v1.Reactions.RemoveReaction;

public sealed class RemoveReactionCommandValidator : AbstractValidator<RemoveReactionCommand>
{
    public RemoveReactionCommandValidator()
    {
        RuleFor(static command => command.MessageId).NotEmpty();
        RuleFor(static command => command.Emoji)
            .NotEmpty()
            .MaximumLength(64);
    }
}
