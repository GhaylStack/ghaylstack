using FluentValidation;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;

namespace GhaylStack.Modules.Chat.Features.v1.Messages.EditMessage;

public sealed class EditMessageCommandValidator : AbstractValidator<EditMessageCommand>
{
    public EditMessageCommandValidator()
    {
        RuleFor(static command => command.MessageId).NotEmpty();
        RuleFor(static command => command.Body)
            .NotEmpty()
            .MaximumLength(32_768);
    }
}
