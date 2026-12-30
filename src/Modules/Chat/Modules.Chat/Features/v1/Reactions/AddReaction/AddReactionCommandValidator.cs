using FluentValidation;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;

namespace GhaylStack.Modules.Chat.Features.v1.Reactions.AddReaction;

public sealed class AddReactionCommandValidator : AbstractValidator<AddReactionCommand>
{
    public AddReactionCommandValidator()
    {
        RuleFor(static command => command.MessageId).NotEmpty();
        RuleFor(static command => command.Emoji)
            .NotEmpty()
            .MaximumLength(64);
    }
}
