using FluentValidation;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using GhaylStack.Modules.Chat.Features.v1.Validation;

namespace GhaylStack.Modules.Chat.Features.v1.Messages.EditMessage;

public sealed class EditMessageCommandValidator : AbstractValidator<EditMessageCommand>
{
    public EditMessageCommandValidator()
    {
        RuleFor(command => command.MessageId).NotEmpty();
        ChatTextRules.Require(RuleFor(command => command.Body), ChatTextRules.BodyLimit);
    }
}
