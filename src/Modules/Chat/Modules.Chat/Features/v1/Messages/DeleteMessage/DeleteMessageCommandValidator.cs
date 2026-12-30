using FluentValidation;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;

namespace GhaylStack.Modules.Chat.Features.v1.Messages.DeleteMessage;

public sealed class DeleteMessageCommandValidator : AbstractValidator<DeleteMessageCommand>
{
    public DeleteMessageCommandValidator()
    {
        RuleFor(static command => command.MessageId).NotEmpty();
    }
}
